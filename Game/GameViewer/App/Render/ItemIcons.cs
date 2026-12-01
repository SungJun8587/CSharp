//***************************************************************************
// ItemIcons.cs : Assets/itemicons/item_<아이템 ID>.png 를 읽어 두는 캐시(강화석, 승급 조각 등). 없으면 null (코드로 그린 그림으로 대신한다).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace GameViewer.App.Render
{
    public static class ItemIcons
    {
        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");
        private static readonly Dictionary<uint, Bitmap> Cache = new Dictionary<uint, Bitmap>();

        public static Bitmap Get(uint itemId)
        {
            Bitmap b;
            lock (Cache)
            {
                if (Cache.TryGetValue(itemId, out b)) return b;
                try { b = GfxImages.LoadCopy(Path.Combine(Path.Combine(Dir, "itemicons"), "item_" + itemId + ".png")); }
                catch (Exception) { b = null; }
                Cache[itemId] = b;
                return b;
            }
        }
    }
}
