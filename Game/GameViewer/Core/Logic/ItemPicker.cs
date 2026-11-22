//***************************************************************************
// ItemPicker.cs : 지면 아이템 줍기(UI 비의존).
//  - Request(id): 사용자가 아이템을 눌렀다. 닿을 때까지 걸어가서 줍기를 요청한다.
//  - 자동 줍기(설정): 가까이(AutoRange) 있는 아이템을 알아서 줍는다.
// 거리/소유권(처치자 우선 시간)/가방 자리는 서버가 검증한다. 거부된 아이템은 WorldModel 이 한동안 막아 두어 같은 요청을 거듭 보내지 않는다.
//***************************************************************************
using GameViewer.Core.World;

namespace GameViewer.Core.Logic
{
    public sealed class ItemPicker
    {
        public const float PickRange = 2.4f;     // 이 안이면 줍기를 요청한다 (서버의 PickupRange 3.0 + 허용 오차보다 안쪽)
        public const float AutoRange = 2.0f;     // 자동 줍기가 보는 거리
        public const long RetryMs = 400;         // 요청 사이의 최소 간격(서버 응답 대기)
        public const long MoveRetryMs = 350;     // 걸어가는 중 목적지를 다시 알리는 간격

        private readonly ViewerSession _s;
        private ulong _target;
        private long _nextSend, _nextMove;

        public ItemPicker(ViewerSession session) { _s = session; }

        /// <summary>지금 걸어가서 주우려는 아이템(없으면 0).</summary>
        public ulong Target { get { return _target; } }

        public void Request(ulong entityId, long now) { _target = entityId; _nextMove = 0; _nextSend = 0; }
        public void Cancel() { _target = 0; }

        public void Update(ViewSettings cfg, long now)
        {
            if (_s.State != SessionState.InZone) { _target = 0; return; }
            WorldModel w = _s.World;
            Entity me = w.Self;
            if (me == null || me.Dead) { _target = 0; return; }
            float px, py; me.PosAt(now, out px, out py);

            if (_target != 0)
            {
                Entity t = w.Find(_target);
                if (t == null || !t.IsItem || w.PickupBlocked(_target, now)) { _target = 0; }
                else
                {
                    float tx, ty; t.PosAt(now, out tx, out ty);
                    float dx = tx - px, dy = ty - py, d = (float)System.Math.Sqrt(dx * dx + dy * dy);
                    if (d <= PickRange)
                    {
                        if (now >= _nextSend) { _nextSend = now + RetryMs; _s.Pickup(_target); }
                    }
                    else if (now >= _nextMove)
                    {
                        _nextMove = now + MoveRetryMs;
                        _s.MoveTo(tx, ty, now, true);
                    }
                    return;
                }
            }

            if (cfg == null || !cfg.AutoPickup || now < _nextSend) return;
            Entity best = null; float bd = AutoRange * AutoRange;
            foreach (System.Collections.Generic.KeyValuePair<ulong, Entity> kv in w.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsItem || w.PickupBlocked(e.Id, now)) continue;
                float ex, ey; e.PosAt(now, out ex, out ey);
                float dx = ex - px, dy = ey - py, d2 = dx * dx + dy * dy;
                if (d2 <= bd) { bd = d2; best = e; }
            }
            if (best != null) { _nextSend = now + RetryMs; _s.Pickup(best.Id); }
        }
    }
}
