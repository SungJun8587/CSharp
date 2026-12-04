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
        public const uint WorldMapId = 0xD0D, GuildId = 0xD0E, MenuId = 0xD0F;

        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");
        private static readonly Dictionary<string, Bitmap> Cache = new Dictionary<string, Bitmap>();

        private static string NameOf(UiIconKind k)
        {
            switch (k)
            {
                case UiIconKind.Hero: return "hero";
                case UiIconKind.Rank: return "rank";
                case UiIconKind.Equip: return "equip";
                case UiIconKind.Power: return "power";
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

        public static Bitmap Get(UiIconKind kind, uint id = Id)
        {
            Bitmap b;
            lock (Cache)
            {
                string n = id >= 20 && id <= 25 && kind == UiIconKind.DockFrame ? new[] { "frame_normal", "frame_hover", "frame_pressed", "frame_selected", "frame_panel", "frame_badge" }[(int)id - 20] : id == WorldMapId ? "worldmap" : id == GuildId ? "guild" : id == MenuId ? "menu" : NameOf(kind);
                if (n == null) return null;
                if (Cache.TryGetValue(n, out b)) return b;
                try { b = n == null ? null : GfxImages.LoadCopy(Path.Combine(Path.Combine(Dir, "dockicons"), (n.StartsWith("frame_", StringComparison.Ordinal) ? n : "dock_" + n) + ".png")); }
                catch (Exception) { b = null; }
                Cache[n] = b;
                return b;
            }
        }
    }
}
