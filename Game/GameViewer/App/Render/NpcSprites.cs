//***************************************************************************
// NpcSprites.cs : Assets/npcs/npc_<모습>.png(전신, 400x400)와 npc_<모습>_face.png(머리/어깨 초상)를 읽어 두는 캐시.
//                 Tools/render_npcs.py 가 만든다. 그림이 없으면 null (NpcArt.cs 의 코드로 그린 그림으로 대신 그린다).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace GameViewer.App.Render
{
    public static class NpcSprites
    {
        public static string Dir = Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets"), "npcs");
        private static readonly Dictionary<int, Bitmap> Cache = new Dictionary<int, Bitmap>();

        /// <summary>전신 그림(발밑은 그림 아래에서 8% 위, 가운데). face 가 true 면 초상 그림.</summary>
        public static Bitmap Get(int look, bool face)
        {
            int key = look * 2 + (face ? 1 : 0);
            Bitmap b;
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out b)) return b;
                try { b = GfxImages.LoadCopy(Path.Combine(Dir, "npc_" + look + (face ? "_face" : "") + ".png")); }
                catch (Exception) { b = null; }
                Cache[key] = b;
                return b;
            }
        }
    }
}
