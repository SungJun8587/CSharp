//***************************************************************************
// GlyphArt.cs : 창 안 글자 앞에 붙는 작은 아이콘 그림(Assets/ui/glyphs.png, 64px 칸 8열). UiIconKind.Glyph(id = 칸 번호)로 요청받아 그린다.
//               그림이 없으면 Available 이 false 라서 창은 아이콘 없이 글만 그린다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace GameViewer.App.Render
{
    public static class GlyphArt
    {
        public const int Cell = 64, Cols = 8;
        public static string Dir = Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets"), "ui");
        private static Bitmap _sheet;
        private static bool _tried;

        private static Bitmap Sheet
        {
            get
            {
                if (_tried) return _sheet;
                _tried = true;
                try { _sheet = GfxImages.LoadCopy(Path.Combine(Dir, "glyphs.png")); } catch (Exception) { _sheet = null; }
                return _sheet;
            }
        }

        public static bool Available { get { return Sheet != null; } }

        public static void Draw(IGfx g, RectangleF r, int id)
        {
            Bitmap s = Sheet;
            if (s == null || id < 0) return;
            int cx = (id % Cols) * Cell, cy = (id / Cols) * Cell;
            if (cx + Cell > s.Width || cy + Cell > s.Height) return;
            InterpolationMode old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(s, r, new RectangleF(cx, cy, Cell, Cell), GraphicsUnit.Pixel, null);
            g.InterpolationMode = old;
        }
    }
}
