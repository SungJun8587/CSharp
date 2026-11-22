//***************************************************************************
// ServerInventory.cs : 가방 창을 서버가 준 보유 목록에 연결한다.
//  - 목록은 UiBag.SyncFrom(WorldModel.Items)로 채운다(서버는 종류별 총량만 알고, 칸 위치/정렬은 클라이언트 표시일 뿐이다).
//  - 사용은 서버에 요청하고 결과(수량/재사용 대기/실패 사유)는 서버 통지로 돌아온다.
//  - 서버에 없는 기능(버리기, 장비 장착)은 막고 이유를 알려 준다.
//***************************************************************************
using System;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    public sealed class ServerInventoryBackend : IInventoryBackend
    {
        private readonly UiBag _bag;
        private readonly Func<ViewerSession> _session;

        public ServerInventoryBackend(UiBag bag, Func<ViewerSession> session) { _bag = bag; _session = session; }

        public void Move(int from, int to) { _bag.Move(from, to); }
        public void Sort() { _bag.Sort(); }

        public void Use(int slot, Action<UiResult> done)
        {
            uint id = slot >= 0 && slot < _bag.SlotCount ? _bag.Id[slot] : 0;
            ItemInfo info = id != 0 ? _bag.Catalog.Get(id) : null;
            ViewerSession s = _session();
            if (info == null) { done(UiResult.Fail("사용할 수 없는 아이템입니다")); return; }
            if (info.Kind == ItemKind.Equip) { done(UiResult.Fail("장비 장착은 아직 지원하지 않습니다")); return; }
            if (info.Kind != ItemKind.Consumable) { done(UiResult.Fail("사용할 수 없는 아이템입니다")); return; }
            if (s == null || s.State != SessionState.InZone) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); return; }
            s.UseItem(id);                         // 수량/재사용 대기/효과는 서버가 검증하고, 결과는 로그와 가방에 반영된다
            done(UiResult.Success());
        }

        public void Discard(int slot, uint count, Action<UiResult> done) { done(UiResult.Fail("버리기는 아직 서버가 지원하지 않습니다")); }
    }
}
