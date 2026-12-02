//***************************************************************************
// ServerInventory.cs : 가방 창을 서버가 준 보유 목록에 연결한다.
//  - 목록은 UiBag.SyncFrom(WorldModel.Items)로 채운다(서버는 종류별 총량만 알고, 칸 위치/정렬은 클라이언트 표시일 뿐이다).
//  - 사용은 서버에 요청하고 결과(수량/재사용 대기/실패 사유)는 서버 통지로 돌아온다.
//  - 서버에 없는 기능(버리기, 장비 장착)은 막고 이유를 알려 준다.
//***************************************************************************
using System;
using Core.Ui;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Ui
{
    public sealed class ServerInventoryBackend : IInventoryBackend, IBagExpander, IItemUseBackend
    {
        private readonly UiBag _bag;
        private readonly Func<ViewerSession> _session;
        private Action<UiResult> _expandDone;
        private int _expandSeq;

        public ServerInventoryBackend(UiBag bag, Func<ViewerSession> session) { _bag = bag; _session = session; }

        public void Move(int from, int to) { _bag.Move(from, to); }
        public void Sort() { _bag.Sort(); }

        public void Use(int slot, Action<UiResult> done)
        {
            UseItem(slot >= 0 && slot < _bag.SlotCount ? _bag.Id[slot] : 0, done);
        }

        /// <summary>아이템 번호로 쓴다(물약 줄처럼 칸이 없는 아이템도 쓴다).</summary>
        public void UseItem(uint id, Action<UiResult> done)
        {
            ItemInfo info = id != 0 ? _bag.Catalog.Get(id) : null;
            ViewerSession s = _session();
            if (info == null) { done(UiResult.Fail("사용할 수 없는 아이템입니다")); return; }
            if (info.Kind == ItemKind.Equip) { done(UiResult.Fail("장비 장착은 아직 지원하지 않습니다")); return; }
            if (info.Kind != ItemKind.Consumable) { done(UiResult.Fail("사용할 수 없는 아이템입니다")); return; }
            if (s == null || s.State != SessionState.InZone) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); return; }
            s.UseItem(id);                         // 수량/재사용 대기/효과는 서버가 검증하고, 결과는 로그와 가방에 반영된다
            done(UiResult.Success());
        }

        /// <summary>가방을 한 단계 늘리도록 서버에 요청한다. 재화 차감과 판정은 서버가 하고, 결과는 Pump 가 받아 done 으로 돌려준다.</summary>
        public void Expand(Action<UiResult> done)
        {
            ViewerSession s = _session();
            if (s == null || s.State != SessionState.InZone) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); return; }
            if (_expandDone != null) { done(UiResult.Fail("처리 중입니다")); return; }
            _expandSeq = s.World.BagExpandSeq;
            if (!s.ExpandBag()) { done(UiResult.Fail("요청을 보낼 수 없습니다")); return; }
            _expandDone = done;
        }

        public void Pump()
        {
            ViewerSession s = _expandDone != null ? _session() : null;
            if (s == null || s.World.BagExpandSeq == _expandSeq || s.World.LastBagExpand == null) return;
            ZcBagExpandRes r = s.World.LastBagExpand; Action<UiResult> d = _expandDone; _expandDone = null;
            string text = ZcBagExpandRes.Text(r.Result, r.Slots);
            d(r.Result == (byte)BagExpandResult.Ok ? UiResult.Success(text) : UiResult.Fail(text));
        }

        public void Discard(int slot, uint count, Action<UiResult> done) { done(UiResult.Fail("버리기는 아직 서버가 지원하지 않습니다")); }
    }
}
