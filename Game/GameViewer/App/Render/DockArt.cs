//***************************************************************************
// DockArt.cs : 오른쪽 위 창 열기 단추의 그림 파일 캐시. Assets/dockicons/dock_<이름>.png(둥근 판이 포함된 그림)를 읽어 두고,
//              파일이 없으면 null 을 돌려줘 코드로 그린 아이콘(DockIcons)으로 대신한다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using Core.Ui;

namespace GameViewer.App.Render
{
    public static class DockArt
    {
        /// <summary>독 단추가 아이콘 ID 로 넘기는 표식. 이 값이면 그림 파일을 먼저 찾고, 없으면 ID 0 으로 그려 본래 아이콘이 나온다.</summary>
        public const uint Id = 0xD0C;

        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");
        private static readonly Dictionary<UiIconKind, Bitmap> Cache = new Dictionary<UiIconKind, Bitmap>();

        private static string NameOf(UiIconKind k)
        {
            switch (k)
            {
                case UiIconKind.Hero: return "hero";
                case UiIconKind.Bag: return "bag";
                case UiIconKind.Enhance: return "enhance";
                case UiIconKind.Book: return "book";
                case UiIconKind.Pet: return "pet";
                case UiIconKind.Quest: return "quest";
                case UiIconKind.Calendar: return "calendar";
                case UiIconKind.Achieve: return "achieve";
                case UiIconKind.Mission: return "mission";
                case UiIconKind.Growth: return "growth";
                case UiIconKind.Shop: return "shop";
                case UiIconKind.Mail: return "mail";
                case UiIconKind.Cheat: return "cheat";
                case UiIconKind.Gear: return "gear";
            }
            return null;
        }

        public static Bitmap Get(UiIconKind kind)
        {
            Bitmap b;
            lock (Cache)
            {
                if (Cache.TryGetValue(kind, out b)) return b;
                string n = NameOf(kind);
                try { b = n == null ? null : GfxImages.LoadCopy(Path.Combine(Path.Combine(Dir, "dockicons"), "dock_" + n + ".png")); }
                catch (Exception) { b = null; }
                Cache[kind] = b;
                return b;
            }
        }
    }
}
