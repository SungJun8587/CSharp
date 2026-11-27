using System.Collections.Generic;
using Game.MapCore;
using GameViewer.Core.Logic;

namespace GameViewer.Tests
{
    /// <summary>지역(MapRegion): 타원 포함 판정, 들락거림 방지(히스테리시스), 이름 알림 시간, 존 1 대나무 군락 데이터.</summary>
    public static class RegionTests
    {
        static List<MapRegion> One() { return new List<MapRegion> { new MapRegion { Name = "대나무 군락", Icon = "bamboo", X = 100, Y = 100, Rx = 50, Ry = 20 } }; }

        public static void Contains()
        {
            MapRegion r = One()[0];
            T.Check(r.Contains(100, 100) && r.Contains(149, 100) && r.Contains(100, 119), "inside ellipse");
            T.Check(!r.Contains(151, 100) && !r.Contains(100, 121) && !r.Contains(140, 115), "outside ellipse");
            T.Check(r.Contains(155, 100, 1.1f) && !r.Contains(155, 100, 0.9f), "scale");
            T.Check(!new MapRegion { Rx = 0, Ry = 5 }.Contains(0, 0), "zero radius never contains");
        }

        public static void Tracking()
        {
            List<MapRegion> rs = One(); RegionTracker t = new RegionTracker(); MapRegion shown;
            t.Update(rs, 0, 0, 0);
            T.Check(t.Current == null && t.BannerAlpha(10, out shown) == 0f, "outside: nothing");
            t.Update(rs, 100, 100, 1000);
            T.Check(t.Current == rs[0], "entered");
            T.Check(t.BannerAlpha(1000, out shown) < 0.01f && shown == rs[0], "banner starts transparent");
            T.Eq(1f, t.BannerAlpha(1000 + RegionTracker.InMs + 100, out shown), "banner held");
            T.Check(t.BannerAlpha(1000 + RegionTracker.TotalMs + 1, out shown) == 0f, "banner gone");
            t.Update(rs, 152, 100, 5000);                                                      // 경계 바로 바깥(1.08 배 안): 아직 안에 있다
            T.Check(t.Current == rs[0], "hysteresis on leave");
            t.Update(rs, 160, 100, 5100);
            T.Check(t.Current == null, "left");
            t.Update(rs, 100, 100, 5200);                                                      // 막 나왔다 곧바로 재진입: 알림 반복 없음
            T.Check(t.Current == rs[0] && t.BannerAlpha(5200 + RegionTracker.InMs + 100, out shown) == 0f, "no repeat banner right after leaving");
            t.Update(rs, 200, 100, 6000); t.Update(rs, 100, 100, 6000 + RegionTracker.SameRegionGapMs + 10);
            T.Eq(1f, t.BannerAlpha(6000 + RegionTracker.SameRegionGapMs + 10 + RegionTracker.InMs + 100, out shown), "banner again after the gap");
            t.Reset(); T.Check(t.Current == null && t.BannerAlpha(0, out shown) == 0f, "reset");
            t.Update(null, 1, 1, 1);                                                           // null 목록도 안전
        }

        public static void Zone1Bamboo()
        {
            string path = null;                                                                     // 서버의 진짜 GameData(시험용 fixture 에는 맵이 없다)를 실행 위치에서 위로 올라가며 찾는다
            for (string d = System.AppDomain.CurrentDomain.BaseDirectory; d != null && path == null; d = System.IO.Path.GetDirectoryName(d))
            {
                string c = GameViewer.Core.Data.GameData.MapPath(System.IO.Path.Combine(d, "GameData"), 1);
                if (System.IO.File.Exists(c)) path = c;
            }
            if (path == null) { System.Console.WriteLine("  (skip: GameData/Maps/zone1.map.json not found above the test folder)"); return; }
            string err; MapFile m = MapIo.Load(path, out err);
            T.Check(m != null, "zone1 map loads " + err);
            MapRegion r = m.Regions.Find(x => x.Name == Zone1Map.BambooRegionName);
            T.Check(r != null && r.Icon == "bamboo" && r.X == Zone1Map.BambooX && r.Rx == Zone1Map.BambooRx, "zone1 has the bamboo region");
            T.Eq(1, m.Regions.FindAll(x => x.Name == Zone1Map.BambooRegionName).Count, "single region");
            T.Check(r.Contains(Zone1Map.BambooX, Zone1Map.BambooY), "region contains the grove center");
        }
    }
}
