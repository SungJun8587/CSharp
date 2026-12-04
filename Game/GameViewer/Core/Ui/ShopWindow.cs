//***************************************************************************
// ShopWindow.cs : 상점 창. 구매 / 판매 / 패키지 탭, 목록, 상세(수량 조절, 합계, 부족 사유, 오늘 남은 구매 수), 처리 중 표시.
// 구매/판매/패키지는 IShopBackend 로 요청하고 결과 메시지를 토스트로 보여 준다(서버가 정답이므로 요청 중에는 버튼을 막는다).
// 판매를 받지 않는 서버(CanSell=false)는 판매 탭을 감추고, 패키지가 없으면 패키지 탭을 감춘다.
// 패키지는 캐릭터마다 한 번 산다. 산 패키지의 보상은 영웅 레벨이 닿으면 모두 받기 단추나 보상 줄을 두 번 눌러 받는다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    public sealed class ShopWindow : UiWindow
    {
        public const string WindowId = "shop";
        public const int ModeBuy = 0, ModeSell = 1, ModePack = 2;

        private readonly string _shopName;
        private readonly List<UiShopEntry> _entries;
        private readonly UiBag _bag;
        private readonly UiWallet _wallet;
        private readonly IShopBackend _backend;
        private readonly UiTabBar _tabs;
        private readonly int[] _modes;                                   // 탭 번호 -> 구매/판매/패키지
        private readonly UiScrollList _list;
        private readonly UiPanel _det, _pdet;
        private readonly UiIconView _icon, _pIcon;
        private readonly UiLabel _name, _kind, _desc, _limit, _unit, _total, _reason, _hint, _foot;
        private readonly UiLabel _pName, _pStatus, _pDesc, _pNote, _pHint;
        private readonly UiStepper _qty;
        private readonly UiButton _act, _pAct;
        private readonly UiScrollList _rewards;
        private readonly List<int> _sell = new List<int>();             // 판매 탭에 보이는 가방 칸 번호
        private bool _pending;

        public ShopWindow(string shopName, List<UiShopEntry> entries, UiBag bag, UiWallet wallet, IShopBackend backend) : base(WindowId, shopName, UiWindowSize.WideW, UiWindowSize.WideH)
        {
            _shopName = shopName; _entries = entries; _bag = bag; _wallet = wallet; _backend = backend;

            List<string> names = new List<string> { "구매" };
            List<int> modes = new List<int> { ModeBuy };
            if (backend.CanSell) { names.Add("판매"); modes.Add(ModeSell); }
            if (backend.Packages.Count > 0) { names.Add("패키지"); modes.Add(ModePack); }
            _modes = modes.ToArray();
            _tabs = Add(new UiTabBar(names.ToArray(), new UiRect(UiWindowSize.Pad, UiWindowSize.Top, 70 * names.Count, 28), delegate { OnTab(); }));
            _tabs.Badge = delegate (int i) { return i >= 0 && i < _modes.Length && _modes[i] == ModePack ? TotalClaimable() : 0; };
            Add(new UiCurrencyBar(new UiRect(UiWindowSize.WideW - UiWindowSize.Pad - 284, UiWindowSize.Top, 284, 28), delegate { return _wallet.List; }));

            _list = Add(new UiScrollList(new UiRect(UiWindowSize.Pad, 76, 400, 378), 54, delegate { return RowCount(); }));
            _list.DrawRow = DrawRow;
            _list.SelectChanged = delegate { _rewards.Selected = -1; _rewards.ScrollTo(0, true); Detail(); };
            _list.Activate = delegate { if (Mode != ModePack && _act.Enabled) DoAction(); };      // 패키지는 더블클릭으로 사지 않는다(한 번만 살 수 있고 값이 크다)

            // 구매/판매 상세
            _det = Add(new UiPanel(new UiRect(424, 76, 280, 378)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMetal });
            _icon = _det.Add(new UiIconView(new UiRect(14, 14, 60, 60)));
            _name = _det.Add(new UiLabel("", new UiRect(84, 16, 188, 22), new UiTextStyle(14, UiTheme.Text, UiAlign.Left, true)));
            _kind = _det.Add(new UiLabel("", new UiRect(84, 40, 188, 16), new UiTextStyle(11, UiTheme.TextDim)));
            _desc = _det.Add(new UiLabel("", new UiRect(14, 82, 252, 72), new UiTextStyle(12, UiTheme.Text, UiAlign.Left, false, true)));
            _limit = _det.Add(new UiLabel("", new UiRect(14, 154, 252, 16), new UiTextStyle(11, UiTheme.TextDim)));
            _unit = _det.Add(new UiLabel("", new UiRect(14, 172, 252, 18), new UiTextStyle(12, UiTheme.TextDim)));
            _qty = _det.Add(new UiStepper(14, 194, delegate { Detail(); }));
            _total = _det.Add(new UiLabel("", new UiRect(14, 258, 252, 22), new UiTextStyle(15, UiTheme.Gold, UiAlign.Right, true)));
            _reason = _det.Add(new UiLabel("", new UiRect(14, 284, 252, 18), new UiTextStyle(12, UiTheme.Bad, UiAlign.Right)));
            _act = _det.Add(new UiButton("구매", new UiRect(14, 322, 252, 36), DoAction) { Style = UiButtonStyle.Primary });
            _hint = _det.Add(new UiLabel("왼쪽 목록에서 물건을 고르세요.", new UiRect(14, 14, 252, 40), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true)));

            // 패키지 상세
            _pdet = Add(new UiPanel(new UiRect(424, 76, 280, 378)) { Fill = UiTheme.Surface, Border = UiTheme.BorderMetal });
            _pIcon = _pdet.Add(new UiIconView(new UiRect(14, 14, 48, 48)) { Kind = UiIconKind.Gift });
            _pName = _pdet.Add(new UiLabel("", new UiRect(72, 16, 196, 22), new UiTextStyle(14, UiTheme.Text, UiAlign.Left, true)));
            _pStatus = _pdet.Add(new UiLabel("", new UiRect(72, 40, 196, 16), new UiTextStyle(11, UiTheme.TextDim)));
            _pDesc = _pdet.Add(new UiLabel("", new UiRect(14, 68, 252, 62), new UiTextStyle(12, UiTheme.Text, UiAlign.Left, false, true)));
            _rewards = _pdet.Add(new UiScrollList(new UiRect(14, 134, 252, 170), 26, delegate { UiPackage p = SelPack(); return p != null ? p.Rewards.Count : 0; }));
            _rewards.DrawRow = DrawReward;
            _rewards.Activate = delegate (int i) { ClaimOne(i); };
            _pNote = _pdet.Add(new UiLabel("", new UiRect(14, 306, 252, 14), new UiTextStyle(10, UiTheme.TextDim)));
            _pAct = _pdet.Add(new UiButton("구매", new UiRect(14, 322, 252, 36), DoPackAction) { Style = UiButtonStyle.Primary });
            _pHint = _pdet.Add(new UiLabel("왼쪽 목록에서 패키지를 고르세요.", new UiRect(14, 14, 252, 40), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true)));

            _foot = Add(new UiLabel("", new UiRect(UiWindowSize.Pad, UiWindowSize.RowY, 400, 24), new UiTextStyle(11, UiTheme.TextDim)));
            _bag.Changed += OnModelChanged;
            _backend.Refresh();
            RebuildSell();
            Detail();
        }

        public UiScrollList List { get { return _list; } }
        public UiScrollList Rewards { get { return _rewards; } }
        public UiTabBar Tabs { get { return _tabs; } }
        public UiStepper Qty { get { return _qty; } }
        public UiButton Action { get { return _act; } }
        public UiButton PackAction { get { return _pAct; } }
        public bool Pending { get { return _pending; } }

        /// <summary>지금 탭: ModeBuy / ModeSell / ModePack.</summary>
        public int Mode { get { return _modes[Math.Max(0, Math.Min(_modes.Length - 1, _tabs.Selected))]; } }

        public override void OnClose() { _bag.Changed -= OnModelChanged; }

        public override void OnUpdate(UiContext ctx)
        {
            if (_backend.Pump()) { RebuildSell(); Detail(); }
        }

        private bool Buying { get { return Mode == ModeBuy; } }

        private int RowCount()
        {
            switch (Mode)
            {
                case ModeBuy: return _entries.Count;
                case ModeSell: return _sell.Count;
                default: return _backend.Packages.Count;
            }
        }

        private int TotalClaimable()
        {
            int n = 0;
            uint lv = _backend.HeroLevel;
            foreach (UiPackage p in _backend.Packages) n += p.Claimable(lv);
            return n;
        }

        private UiPackage SelPack()
        {
            int sel = _list.Selected;
            IList<UiPackage> ps = _backend.Packages;
            return Mode == ModePack && sel >= 0 && sel < ps.Count ? ps[sel] : null;
        }

        private void OnTab()
        {
            _list.Selected = -1; _list.ScrollTo(0, true);
            _rewards.Selected = -1; _rewards.ScrollTo(0, true);
            RebuildSell();
            Detail();
        }

        private void OnModelChanged() { RebuildSell(); Detail(); }

        private void RebuildSell()
        {
            int keep = _list != null && Mode == ModeSell && _list.Selected >= 0 && _list.Selected < _sell.Count ? _sell[_list.Selected] : -1;
            _sell.Clear();
            for (int i = 0; i < _bag.Unlocked; ++i)
            {
                if (_bag.Id[i] == 0) continue;
                ItemInfo info = _bag.Catalog.Get(_bag.Id[i]);
                if (info != null && info.SellPrice > 0) _sell.Add(i);
            }
            if (_list != null && Mode == ModeSell)
            {
                int idx = _sell.IndexOf(keep);
                if (idx < 0 && _list.Selected >= _sell.Count) idx = _sell.Count - 1;
                if (idx >= 0 || _list.Selected >= 0) _list.Selected = idx;
                _list.ScrollTo(_list.Scroll, false);
            }
        }

        // ---------------------------------------------------------------- 구매/판매

        private ItemInfo SelInfo(out uint itemId, out uint have, out uint unitPrice, out uint currency, out UiShopEntry entry)
        {
            itemId = 0; have = 0; unitPrice = 0; currency = 1; entry = null;
            int sel = _list.Selected;
            if (sel < 0) return null;
            if (Buying)
            {
                if (sel >= _entries.Count) return null;
                entry = _entries[sel];
                itemId = entry.ItemId; unitPrice = entry.Price; currency = entry.CurrencyId;
                have = _bag.CountOf(itemId);
            }
            else if (Mode == ModeSell)
            {
                if (sel >= _sell.Count) return null;
                int slot = _sell[sel];
                itemId = _bag.Id[slot]; have = _bag.Cnt[slot];
                ItemInfo si = _bag.Catalog.Get(itemId);
                unitPrice = si != null ? si.SellPrice : 0;
            }
            else return null;
            return _bag.Catalog.Get(itemId);
        }

        private void DrawRow(IUiCanvas c, int i, UiRect r, bool sel, bool hover)
        {
            if (Mode == ModePack) { DrawPackRow(c, i, r, sel, hover); return; }
            uint have, price, cur, itemId; UiShopEntry e = null;
            if (Buying) { if (i >= _entries.Count) return; e = _entries[i]; itemId = e.ItemId; price = e.Price; cur = e.CurrencyId; have = _bag.CountOf(itemId); }
            else
            {
                if (i >= _sell.Count) return;
                int slot = _sell[i]; itemId = _bag.Id[slot]; have = _bag.Cnt[slot]; cur = 1;
                ItemInfo si = _bag.Catalog.Get(itemId); price = si != null ? si.SellPrice : 0;
            }
            ItemInfo info = _bag.Catalog.Get(itemId);
            int g = info != null ? info.Grade : 0;
            DrawCard(c, r, sel, hover, UiTheme.Grade(g));
            UiRect ic = new UiRect(r.X + 6, r.Y + 5, 40, 40);
            UiDraw.SlotFrame(c, ic, true, g);
            c.Icon(UiIconKind.Item, itemId, ic.Inset(4, 4, 4, 4), g);
            string nm = info != null ? info.Name : "알 수 없음";
            if (e != null && e.Count > 1) nm += " ×" + e.Count;
            c.Text(nm, new UiRect(r.X + 54, r.Y + 6, r.W - 54 - 96, 18), new UiTextStyle(13, UiTheme.Grade(g), UiAlign.Left, true));
            string sub = info != null ? ItemInfo.KindName(info.Kind) : "";
            bool soldOut = false;
            if (Buying)
            {
                if (have > 0) sub += "  · 보유 " + have.ToString("N0", CultureInfo.InvariantCulture);
                if (e.Limited && e.DailyLeft != uint.MaxValue) { sub += "  · 오늘 " + e.DailyLeft + "/" + e.DailyLimit; soldOut = e.DailyLeft == 0; }
            }
            else sub += "  · " + have.ToString("N0", CultureInfo.InvariantCulture) + "개";
            c.Text(sub, new UiRect(r.X + 54, r.Y + 25, r.W - 54 - 96, 16), new UiTextStyle(11, soldOut ? UiTheme.Bad : UiTheme.TextDim));
            bool afford = !Buying || (!soldOut && _wallet.Get(cur) >= price);
            string ps = price.ToString("N0", CultureInfo.InvariantCulture);
            float w = UiTextMetrics.Width(ps, 13) + 4;
            c.Text(ps, new UiRect(r.Right - 8 - w, r.Y, w, r.H - 2), new UiTextStyle(13, afford ? UiTheme.Gold : UiTheme.Bad, UiAlign.Right, true));
            c.Icon(UiIconKind.Currency, cur, new UiRect(r.Right - 8 - w - 22, r.Y + (r.H - 2 - 18) / 2, 18, 18), 0);
        }

        private static void DrawCard(IUiCanvas c, UiRect r, bool sel, bool hover, int accent)
        {
            UiRect card = r.Inset(1, 1, 1, 1);
            c.Gradient(card, sel ? UiTheme.SurfaceSelected : unchecked((int)0xFF293642),
                sel ? unchecked((int)0xFF342D24) : unchecked((int)0xFF19242F), 5);
            c.Stroke(card, sel ? UiTheme.Gold : hover ? accent : unchecked((int)0xFF46535F), 1, 5);
            c.Fill(new UiRect(card.X + 1, card.Y + 5, 2, card.H - 10), accent, 1);
        }

        private void Detail()
        {
            bool pack = Mode == ModePack;
            _det.Visible = !pack; _pdet.Visible = pack;
            _foot.Text = pack ? "패키지는 캐릭터마다 한 번만 살 수 있습니다." : "더블클릭하면 한 번에 거래합니다.";
            if (pack) { PackDetail(); return; }

            uint itemId, have, unit, cur; UiShopEntry e;
            ItemInfo info = SelInfo(out itemId, out have, out unit, out cur, out e);
            bool has = info != null;
            _hint.Visible = !has;
            _icon.Visible = _name.Visible = _kind.Visible = _desc.Visible = _limit.Visible = _unit.Visible = _qty.Visible = _total.Visible = _reason.Visible = _act.Visible = has;
            if (!has) return;
            uint per = e != null ? Math.Max(1u, e.Count) : 1u;
            _icon.Id = itemId; _icon.Grade = info.Grade;
            _name.Text = info.Name + (per > 1 ? " ×" + per : ""); _name.Style = _name.Style.With(UiTheme.Grade(info.Grade));
            _kind.Text = UiTheme.GradeName(info.Grade) + " · " + ItemInfo.KindName(info.Kind);
            _desc.Text = info.Desc;
            bool limited = e != null && e.Limited;
            uint left = limited ? e.DailyLeft : uint.MaxValue;
            _limit.Text = limited && left != uint.MaxValue ? "오늘 남은 구매 수 " + left + " / " + e.DailyLimit : (limited ? "하루 " + e.DailyLimit + "회까지 살 수 있습니다" : "");
            _limit.Style = _limit.Style.With(limited && left == 0 ? UiTheme.Bad : UiTheme.TextDim);
            _unit.Text = (Buying ? (per > 1 ? "묶음 당 " : "개당 ") : "개당 판매가 ") + unit.ToString("N0", CultureInfo.InvariantCulture) + " " + UiWallet.Name(cur);

            ulong funds = _wallet.Get(cur);
            int maxQ;
            if (Buying)
            {
                ulong afford = unit == 0 ? 99 : funds / unit;
                ulong stack = Math.Max(1u, info.MaxStack / per);
                ulong lim = limited && left != uint.MaxValue ? left : 99;
                maxQ = (int)Math.Max(1, Math.Min(Math.Min(Math.Min(afford, 99), stack), lim));
            }
            else maxQ = (int)Math.Max(1u, Math.Min(have, (uint)int.MaxValue));
            _qty.SetRange(1, maxQ);

            ulong total = (ulong)unit * (ulong)_qty.Value;
            _total.Text = total.ToString("N0", CultureInfo.InvariantCulture) + " " + UiWallet.Name(cur);
            string reason = "";
            if (_pending) reason = "처리 중…";
            else if (Buying)
            {
                if (limited && left == 0) reason = "오늘은 더 살 수 없습니다";
                else if (funds < total) reason = UiWallet.Name(cur) + "이(가) 부족합니다";
                else if ((ulong)_qty.Value * per > uint.MaxValue || !_bag.CanAdd(itemId, (uint)_qty.Value * per)) reason = "가방에 공간이 부족합니다";
            }
            _total.Style = _total.Style.With(Buying && funds < total ? UiTheme.Bad : UiTheme.Gold);
            _reason.Text = reason;
            _reason.Style = _reason.Style.With(_pending ? UiTheme.TextDim : UiTheme.Bad);
            _act.Text = _pending ? "처리 중…" : (Buying ? "구매" : "판매");
            _act.Enabled = !_pending && reason.Length == 0;
        }

        private void DoAction()
        {
            uint itemId, have, unit, cur; UiShopEntry e;
            ItemInfo info = SelInfo(out itemId, out have, out unit, out cur, out e);
            if (info == null || _pending || !_act.Visible || Mode == ModePack) return;
            Detail();
            if (!_act.Enabled) return;
            uint count = (uint)_qty.Value;
            _pending = true;
            Detail();
            Action<UiResult> done = delegate (UiResult r)
            {
                _pending = false;
                UiManager m = Manager;
                if (m != null && r.Message.Length > 0) m.Toast(r.Message, r.Ok ? UiTheme.Text : UiTheme.Bad);
                if (r.Ok) _qty.Set(1);
                RebuildSell();
                Detail();
            };
            if (Buying) _backend.Buy(_list.Selected, count, done);
            else _backend.Sell(_sell[_list.Selected], count, done);
        }

        // ---------------------------------------------------------------- 패키지

        private void DrawPackRow(IUiCanvas c, int i, UiRect r, bool sel, bool hover)
        {
            IList<UiPackage> ps = _backend.Packages;
            if (i >= ps.Count) return;
            UiPackage p = ps[i];
            uint lv = _backend.HeroLevel;
            int grade = p.Owned ? 1 : 3;
            DrawCard(c, r, sel, hover, p.Owned ? UiTheme.Good : UiTheme.Gold);
            UiRect ic = new UiRect(r.X + 6, r.Y + 5, 40, 40);
            UiDraw.SlotFrame(c, ic, true, grade);
            c.Icon(UiIconKind.Gift, p.Id, ic.Inset(4, 4, 4, 4), grade);
            c.Text(p.Name, new UiRect(r.X + 54, r.Y + 6, r.W - 54 - 100, 18), new UiTextStyle(13, UiTheme.Text, UiAlign.Left, true));
            int claimable = p.Claimable(lv);
            string sub; int subColor = UiTheme.TextDim;
            if (p.Owned) { sub = "보유 · 수령 " + p.ClaimedCount + "/" + p.Rewards.Count; if (claimable > 0) subColor = UiTheme.Gold; }
            else if (lv < p.MinLevel) { sub = "레벨 " + p.MinLevel + " 이상 구매 가능"; subColor = UiTheme.Bad; }
            else sub = "보상 " + p.Rewards.Count + "종";
            c.Text(sub, new UiRect(r.X + 54, r.Y + 25, r.W - 54 - 100, 16), new UiTextStyle(11, subColor));
            if (p.Owned)
            {
                string t = claimable > 0 ? "받기 " + claimable : "보유 중";
                c.Text(t, new UiRect(r.Right - 96, r.Y, 88, r.H - 2), new UiTextStyle(13, claimable > 0 ? UiTheme.Gold : UiTheme.TextDim, UiAlign.Right, true));
            }
            else
            {
                bool afford = _wallet.Get(p.CurrencyId) >= p.Price;
                string ps2 = p.Price.ToString("N0", CultureInfo.InvariantCulture);
                float w = UiTextMetrics.Width(ps2, 13) + 4;
                c.Text(ps2, new UiRect(r.Right - 8 - w, r.Y, w, r.H - 2), new UiTextStyle(13, afford ? UiTheme.Gold : UiTheme.Bad, UiAlign.Right, true));
                c.Icon(UiIconKind.Currency, p.CurrencyId, new UiRect(r.Right - 8 - w - 22, r.Y + (r.H - 2 - 18) / 2, 18, 18), 0);
            }
        }

        /// <summary>보상 줄의 상태 글: 받음 / 받기 / 잠김(레벨 부족) / 아직 안 산 패키지는 빈 글.</summary>
        private string RewardState(UiPackage p, UiPackageReward rw, out int color)
        {
            color = UiTheme.TextDim;
            if (!p.Owned) return "";
            if (p.IsClaimed(rw)) { color = UiTheme.Good; return "받음"; }
            if (_backend.HeroLevel >= rw.Level) { color = UiTheme.Gold; return "받기"; }
            return "잠김";
        }

        private void DrawReward(IUiCanvas c, int i, UiRect r, bool sel, bool hover)
        {
            UiPackage p = SelPack();
            if (p == null || i >= p.Rewards.Count) return;
            UiPackageReward rw = p.Rewards[i];
            c.Text(rw.Level == 0 ? "즉시" : "Lv " + rw.Level, new UiRect(r.X + 6, r.Y, 40, r.H), new UiTextStyle(11, UiTheme.TextDim, UiAlign.Left, true));
            UiRect ic = new UiRect(r.X + 46, r.Y + (r.H - 20) / 2, 20, 20);
            string nm; int grade = 0;
            if (rw.IsCurrency) { c.Icon(UiIconKind.Currency, rw.Id, ic, 0); nm = UiWallet.Name(rw.Id); }
            else
            {
                ItemInfo info = _bag.Catalog.Get(rw.Id);
                grade = info != null ? info.Grade : 0;
                c.Icon(UiIconKind.Item, rw.Id, ic, grade);
                nm = info != null ? info.Name : "알 수 없음";
            }
            int sc; string st = RewardState(p, rw, out sc);
            bool done = p.Owned && p.IsClaimed(rw);
            c.Text(nm + " ×" + rw.Count.ToString("N0", CultureInfo.InvariantCulture), new UiRect(r.X + 72, r.Y, r.W - 72 - 44 - 8, r.H), new UiTextStyle(12, done ? UiTheme.TextDim : (rw.IsCurrency ? UiTheme.Text : UiTheme.Grade(grade)), UiAlign.Left, false));
            if (st.Length > 0) c.Text(st, new UiRect(r.Right - 8 - 44, r.Y, 44, r.H), new UiTextStyle(11, sc, UiAlign.Right, true));
        }

        private void PackDetail()
        {
            UiPackage p = SelPack();
            bool has = p != null;
            _pHint.Visible = !has;
            _pIcon.Visible = _pName.Visible = _pStatus.Visible = _pDesc.Visible = _rewards.Visible = _pNote.Visible = _pAct.Visible = has;
            if (!has) return;
            uint lv = _backend.HeroLevel;
            _pIcon.Id = p.Id; _pIcon.Grade = p.Owned ? 1 : 3;
            _pName.Text = p.Name;
            _pDesc.Text = p.Desc;
            if (p.Owned)
            {
                int n = p.Claimable(lv);
                _pStatus.Text = "보유 중 · 수령 " + p.ClaimedCount + "/" + p.Rewards.Count;
                _pNote.Text = "보상을 두 번 누르면 하나씩 받습니다."; _pNote.Style = _pNote.Style.With(UiTheme.TextDim);
                _pAct.Text = _pending ? "처리 중…" : (n > 0 ? "받을 수 있는 보상 모두 받기 (" + n + ")" : (p.ClaimedCount >= p.Rewards.Count ? "모두 받았습니다" : "받을 수 있는 보상이 없습니다"));
                _pAct.Enabled = !_pending && n > 0;
            }
            else
            {
                ulong funds = _wallet.Get(p.CurrencyId);
                string reason = "";
                if (_pending) reason = "처리 중…";
                else if (lv < p.MinLevel) reason = "레벨 " + p.MinLevel + " 이상부터 살 수 있습니다";
                else if (funds < p.Price) reason = UiWallet.Name(p.CurrencyId) + "이(가) 부족합니다";
                _pStatus.Text = p.MinLevel > 1 ? "레벨 " + p.MinLevel + " 이상 구매 가능" : "구매 가능";
                _pNote.Text = reason.Length > 0 ? reason : "즉시 보상은 구매하면 바로 받습니다.";
                _pNote.Style = _pNote.Style.With(reason.Length > 0 && !_pending ? UiTheme.Bad : UiTheme.TextDim);
                _pAct.Text = _pending ? "처리 중…" : "구매 · " + p.Price.ToString("N0", CultureInfo.InvariantCulture) + " " + UiWallet.Name(p.CurrencyId);
                _pAct.Enabled = !_pending && reason.Length == 0;
            }
        }

        private void DoPackAction()
        {
            UiPackage p = SelPack();
            if (p == null || _pending) return;
            PackDetail();
            if (!_pAct.Enabled) return;
            int index = _list.Selected;
            if (p.Owned) { RunPackage(delegate (Action<UiResult> done) { _backend.Claim(index, 0, done); }); return; }
            // 한 번만 살 수 있는 값이 큰 구매라서 한 번 더 확인한다.
            UiManager m = Manager;
            string msg = "「" + p.Name + "」을(를) " + p.Price.ToString("N0", CultureInfo.InvariantCulture) + " " + UiWallet.Name(p.CurrencyId) + "에 구매합니다.\n패키지는 캐릭터마다 한 번만 살 수 있습니다.";
            uint confirmedId = p.Id, confirmedPrice = p.Price, confirmedCurrency = p.CurrencyId;
            Action buy = delegate
            {
                UiPackage current = SelPack();
                if (_pending || _list.Selected != index || current == null || current.Owned ||
                    current.Id != confirmedId || current.Price != confirmedPrice || current.CurrencyId != confirmedCurrency) return;
                PackDetail();
                if (_pAct.Enabled) RunPackage(delegate (Action<UiResult> done) { _backend.BuyPackage(index, done); });
            };
            if (m != null) UiDialog.Confirm(m, "패키지 구매", msg, "구매", buy);
            else buy();
        }

        private void ClaimOne(int row)
        {
            UiPackage p = SelPack();
            if (p == null || _pending || !p.Owned || row < 0 || row >= p.Rewards.Count) return;
            UiPackageReward rw = p.Rewards[row];
            if (p.IsClaimed(rw) || _backend.HeroLevel < rw.Level) return;
            int index = _list.Selected;
            RunPackage(delegate (Action<UiResult> done) { _backend.Claim(index, rw.No, done); });
        }

        private void RunPackage(Action<Action<UiResult>> request)
        {
            _pending = true;
            Detail();
            Action<UiResult> done = delegate (UiResult r)
            {
                _pending = false;
                UiManager m = Manager;
                if (m != null && r.Message.Length > 0) m.Toast(r.Message, r.Ok ? UiTheme.Text : UiTheme.Bad);
                Detail();
            };
            request(done);
        }

        public override bool OnKeyDown(int vk)
        {
            if (vk == 38) { _list.SelectRow(Math.Max(0, _list.Selected - 1)); return true; }
            if (vk == 40) { _list.SelectRow(_list.Selected + 1); return true; }
            if (Mode == ModePack)
            {
                UiPackage p = SelPack();
                if (vk == 13) { if (p != null && p.Owned && _pAct.Enabled) DoPackAction(); return true; }     // Enter 는 보상 받기만(구매는 단추로)
                return false;
            }
            if (vk == 37) { _qty.Set(_qty.Value - 1); return true; }
            if (vk == 39) { _qty.Set(_qty.Value + 1); return true; }
            if (vk == 13) { if (_act.Visible && _act.Enabled) DoAction(); return true; }
            return false;
        }
    }
}
