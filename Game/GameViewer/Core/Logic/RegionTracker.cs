//***************************************************************************
// RegionTracker.cs : 영웅이 어느 지역(MapRegion: "대나무 군락" 등)에 있는지 따라가고, 들어선 순간부터 이름 알림(배너)의 불투명도를 돌려준다.
//   경계에서 들락거려도 알림이 계속 뜨지 않게, 들어설 때는 반지름 0.92 배 안쪽, 나갈 때는 1.08 배 바깥이어야 바뀐다.
//   같은 지역에 다시 들어서면 SameRegionGapMs 가 지나야 알림을 다시 띄운다.
//***************************************************************************
using System.Collections.Generic;
using Game.MapCore;

namespace GameViewer.Core.Logic
{
    public sealed class RegionTracker
    {
        public const int InMs = 350, HoldMs = 1900, OutMs = 700, SameRegionGapMs = 20000;
        public const int TotalMs = InMs + HoldMs + OutMs;

        public MapRegion Current { get; private set; }
        private MapRegion _shown; private long _shownMs = -1, _lastLeftMs = -SameRegionGapMs;
        private MapRegion _lastLeft;

        public void Reset() { Current = null; _shown = null; _shownMs = -1; _lastLeft = null; _lastLeftMs = -SameRegionGapMs; }

        /// <summary>영웅 위치로 지금 지역을 갱신한다. regions 가 null 이거나 비면 지역 없음.</summary>
        public void Update(IList<MapRegion> regions, float x, float y, long now)
        {
            if (Current != null && Current.Contains(x, y, 1.08f)) return;                       // 아직 안 나갔다
            if (Current != null) { _lastLeft = Current; _lastLeftMs = now; Current = null; }
            if (regions == null) return;
            for (int i = 0; i < regions.Count; ++i)
            {
                MapRegion r = regions[i];
                if (!r.Contains(x, y, 0.92f)) continue;
                Current = r;
                if (r != _lastLeft || now - _lastLeftMs >= SameRegionGapMs) { _shown = r; _shownMs = now; }       // 막 나온 곳에 곧바로 다시 들어서면 알림을 반복하지 않는다
                return;
            }
        }

        /// <summary>알림에 보일 지역(없으면 null)과 불투명도 0..1.</summary>
        public float BannerAlpha(long now, out MapRegion region)
        {
            region = _shown;
            if (_shown == null || _shownMs < 0) return 0f;
            long age = now - _shownMs;
            if (age < 0 || age >= TotalMs) return 0f;
            if (age < InMs) { float t = age / (float)InMs; return t * t * (3f - 2f * t); }
            if (age < InMs + HoldMs) return 1f;
            float u = (age - InMs - HoldMs) / (float)OutMs; return 1f - u * u * (3f - 2f * u);
        }
    }
}
