//***************************************************************************
// MonsterIcons.cs : Assets/monstericons/monster_<몬스터 ID>.png 를 읽어 두는 캐시. 없으면 null (월드맵은 아이콘 없이 원과 이름만 그린다).
// 아이콘은 Tools/make_monster_icons.py 가 3D 모델에서 만든다(96x96, 투명 배경).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace GameViewer.App.Render
{
    public static class MonsterIcons
    {
        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");
        private static readonly Dictionary<uint, Bitmap> Cache = new Dictionary<uint, Bitmap>();

        public static Bitmap Get(uint monsterId)
        {
            Bitmap b;
            lock (Cache)
            {
                if (Cache.TryGetValue(monsterId, out b)) return b;
                try { b = GfxImages.LoadCopy(Path.Combine(Path.Combine(Dir, "monstericons"), "monster_" + monsterId + ".png")); }
                catch (Exception) { b = null; }
                Cache[monsterId] = b;
                return b;
            }
        }
    }
}
