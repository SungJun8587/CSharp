//***************************************************************************
// EquipIcons.cs : Assets/equipicons/equip_<id>_<단계>.png 를 읽어 두는 캐시. id = 부위(0 무기, 1 갑옷, 2 투구, 3 신발, 4 장갑)
//                 또는 5 + 장신구 종류(5 반지, 6 목걸이, 7 귀걸이, 8 부적, 9 징표, 10 발찌), 단계 1~6(일반 ~ 신화), 128px 투명 배경.
//                 없으면 null (DockIcons 가 코드로 그린 그림으로 대신한다. 단계 0 = 빈 칸 실루엣은 항상 코드로 그린다).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace GameViewer.App.Render
{
    public static class EquipIcons
    {
        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");
        private static readonly Dictionary<int, Bitmap> Cache = new Dictionary<int, Bitmap>();

        public static Bitmap Get(int id, int tier)
        {
            if (id < 0 || id > 10 || tier < 1 || tier > 6) return null;
            int key = id * 8 + tier;
            Bitmap b;
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out b)) return b;
                try { b = GfxImages.LoadCopy(Path.Combine(Path.Combine(Dir, "equipicons"), "equip_" + id + "_" + tier + ".png")); }
                catch (Exception) { b = null; }
                Cache[key] = b;
                return b;
            }
        }
    }
}
