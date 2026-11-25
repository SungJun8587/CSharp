//***************************************************************************
// ServerShop.cs : 상점/패키지를 서버와 연결하는 IShopBackend.
// 구매/수령 요청을 보내고, 서버 응답(World.LastShopBuy / LastPackageRes)이 오면 done 을 부른다. 가방/지갑은 서버 통지가 채우므로 여기서 직접 바꾸지 않는다.
// 오늘 남은 구매 수와 산 패키지의 받은 보상은 World 의 상점 상태(ShopLeft / PackageMasks)를 Pump 에서 목록에 옮겨 적는다.
// 서버는 판매를 받지 않으므로 CanSell 은 false 다.
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Ui
{
    public sealed class ServerShopBackend : IShopBackend
    {
        private readonly List<UiShopEntry> _entries;
        private readonly List<UiPackage> _packages = new List<UiPackage>();
        private readonly Func<ViewerSession> _session;
        private Action<UiResult> _buyDone; private int _buySeq; private uint _buyProduct;
        private Action<UiResult> _packDone; private int _packSeq; private uint _packId; private byte _packOp;

        public ServerShopBackend(List<UiShopEntry> entries, Func<ViewerSession> session) { _entries = entries; _session = session; }

        public bool CanSell { get { return false; } }
        public IList<UiPackage> Packages { get { return _packages; } }
        public uint HeroLevel { get { ViewerSession s = _session(); return s != null ? s.World.MyLevel : 1; } }

        /// <summary>데이터 표(Shop/Package/PackageReward)로 상품 목록과 패키지 목록을 다시 만든다. 접속(또는 존 이동)으로 데이터가 바뀔 때 부른다.</summary>
        public void SyncData(GameData data)
        {
            _entries.Clear(); _packages.Clear();
            if (data == null) return;
            foreach (ShopProductRow r in data.ShopProducts)
                _entries.Add(new UiShopEntry { ProductId = r.Id, ItemId = r.ItemId, Count = Math.Max(1u, r.Count), Price = r.Price, CurrencyId = r.CurrencyId, DailyLimit = r.DailyLimit });
            foreach (ShopPackageRow r in data.ShopPackages)
            {
                UiPackage p = new UiPackage { Id = r.Id, Name = r.Name, Desc = r.Desc, CurrencyId = r.CurrencyId, Price = r.Price, MinLevel = r.MinLevel };
                foreach (ShopPackageRewardRow w in r.Rewards)
                    p.Rewards.Add(new UiPackageReward { No = w.No, Level = w.Level, IsCurrency = w.IsCurrency, Id = w.IsCurrency ? w.CurrencyId : w.ItemId, Count = w.Count });
                _packages.Add(p);
            }
        }

        public void Refresh() { ViewerSession s = _session(); if (s != null) s.RequestShopState(); }

        private static bool Live(ViewerSession s) { return s != null && s.State == SessionState.InZone; }

        public void Buy(int entry, uint count, Action<UiResult> done)
        {
            ViewerSession s = _session();
            UiShopEntry e = entry >= 0 && entry < _entries.Count ? _entries[entry] : null;
            if (e == null || count == 0 || count > ushort.MaxValue) { done(UiResult.Fail("판매하지 않는 물건입니다")); return; }
            if (!Live(s)) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); return; }
            if (_buyDone != null) { done(UiResult.Fail("이전 구매를 처리하는 중입니다")); return; }
            _buySeq = s.World.ShopBuySeq; _buyProduct = e.ProductId; _buyDone = done;
            if (!s.BuyProduct(e.ProductId, (ushort)count)) { _buyDone = null; done(UiResult.Fail("요청을 보내지 못했습니다")); }
        }

        public void Sell(int bagSlot, uint count, Action<UiResult> done) { done(UiResult.Fail("이 서버는 판매를 받지 않습니다")); }

        public void BuyPackage(int index, Action<UiResult> done) { SendPack(PackageOp.Buy, index, 0, done); }
        public void Claim(int index, uint no, Action<UiResult> done) { SendPack(no == 0 ? PackageOp.ClaimAll : PackageOp.Claim, index, no, done); }

        private void SendPack(PackageOp op, int index, uint no, Action<UiResult> done)
        {
            ViewerSession s = _session();
            UiPackage p = index >= 0 && index < _packages.Count ? _packages[index] : null;
            if (p == null) { done(UiResult.Fail("없는 패키지입니다")); return; }
            if (!Live(s)) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); return; }
            if (_packDone != null) { done(UiResult.Fail("이전 요청을 처리하는 중입니다")); return; }
            _packSeq = s.World.PackageSeq; _packId = p.Id; _packOp = (byte)op; _packDone = done;
            if (!s.SendPackage(op, p.Id, no)) { _packDone = null; done(UiResult.Fail("요청을 보내지 못했습니다")); }
        }

        public bool Pump()
        {
            ViewerSession s = _session();
            bool changed = false;
            if (!Live(s))
            {
                // 접속이 끊기면 기다리던 요청은 끝낼 수 없으므로 실패로 돌려 단추를 푼다
                if (_buyDone != null) { Action<UiResult> d = _buyDone; _buyDone = null; d(UiResult.Fail("서버와 연결이 끊겼습니다")); changed = true; }
                if (_packDone != null) { Action<UiResult> d = _packDone; _packDone = null; d(UiResult.Fail("서버와 연결이 끊겼습니다")); changed = true; }
                return changed;
            }
            WorldModel w = s.World;

            // 목록에 서버 상태 반영(오늘 남은 구매 수, 산 패키지와 받은 보상)
            foreach (UiShopEntry e in _entries)
            {
                uint left = uint.MaxValue;
                if (e.Limited && w.ShopStateKnown) { uint v; left = w.ShopLeft.TryGetValue(e.ProductId, out v) ? v : e.DailyLimit; }
                if (e.DailyLeft != left) { e.DailyLeft = left; changed = true; }
            }
            foreach (UiPackage p in _packages)
            {
                uint mask; bool owned = w.PackageMasks.TryGetValue(p.Id, out mask);
                if (!owned) mask = 0;
                if (p.Owned != owned || p.ClaimedMask != mask) { p.Owned = owned; p.ClaimedMask = mask; changed = true; }
            }

            if (_buyDone != null && w.ShopBuySeq != _buySeq && w.LastShopBuy != null)
            {
                ZcShopBuyRes r = w.LastShopBuy; Action<UiResult> d = _buyDone; _buyDone = null;
                if (r.Result == (byte)ShopBuyResult.Ok) d(UiResult.Success(ZcShopBuyRes.Text(r.Result)));
                else d(UiResult.Fail(ZcShopBuyRes.Text(r.Result)));
                changed = true;
            }
            if (_packDone != null && w.PackageSeq != _packSeq && w.LastPackageRes != null)
            {
                ZcPackageRes r = w.LastPackageRes; Action<UiResult> d = _packDone; _packDone = null;
                if (r.Result == (byte)PackageResult.Ok)
                {
                    string msg = r.Op == (byte)PackageOp.Buy ? "패키지를 구매했습니다" : (r.Granted > 1 ? "보상 " + r.Granted + "개를 받았습니다" : "보상을 받았습니다");
                    d(UiResult.Success(msg));
                }
                else d(UiResult.Fail(ZcPackageRes.Text(r.Result)));
                changed = true;
            }
            return changed;
        }
    }
}
