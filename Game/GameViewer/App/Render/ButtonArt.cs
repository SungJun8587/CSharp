//***************************************************************************
// ButtonArt.cs : 창 안 단추 바탕 그림(Assets/ui/btn_steel.png, btn_gold.png: 왼쪽 끝 23 | 가운데 늘리는 줄 14 | 오른쪽 끝 23, 높이 96).
//                UiIconKind.ButtonFace(id 0 강철, 1 금빛)로 요청받아 단추 크기에 맞춰 세 조각을 이어 그린다. 글자/아이콘은 UI 코드가 얹는다.
//                그림이 없으면 Available 이 false 라서 코드로 그린 단추 모양을 쓴다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace GameViewer.App.Render
{
    public static class ButtonArt
    {
        private const int Cap = 23, Mid = 14, ArtH = 96, ArtW = 60, Kinds = 2;
        public static string Dir = Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets"), "ui");
        private static readonly Bitmap[] Strip = new Bitmap[Kinds];
        private static bool _tried;
        private static readonly string[] Names = { "btn_steel.png", "btn_gold.png" };

        private static void Load()
        {
            if (_tried) return;
            _tried = true;
            for (int k = 0; k < Kinds; ++k)
            {
                try
                {
                    Bitmap b = GfxImages.LoadCopy(Path.Combine(Dir, Names[k]));
                    if (b != null && (b.Width != ArtW || b.Height != ArtH)) { b.Dispose(); b = null; }
                    Strip[k] = b;
                }
                catch (Exception) { Strip[k] = null; }
            }
        }

        public static bool Available { get { Load(); return Strip[0] != null && Strip[1] != null; } }

        public static void Draw(IGfx g, RectangleF r, int kind)
        {
            Load();
            if (kind < 0 || kind >= Kinds || Strip[kind] == null || r.Width < 4 || r.Height < 4) return;
            Bitmap s = Strip[kind];
            float sc = r.Height / ArtH, cap = Math.Min(Cap * sc, r.Width / 2f), x = r.X;
            InterpolationMode old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(s, new RectangleF(x, r.Y, cap, r.Height), new RectangleF(0, 0, Cap, ArtH), GraphicsUnit.Pixel, null);
            float midW = r.Width - 2 * cap;
            if (midW > 0.5f) g.DrawImage(s, new RectangleF(x + cap - 0.5f, r.Y, midW + 1f, r.Height), new RectangleF(Cap, 0, Mid, ArtH), GraphicsUnit.Pixel, null);
            g.DrawImage(s, new RectangleF(r.Right - cap, r.Y, cap, r.Height), new RectangleF(Cap + Mid, 0, Cap, ArtH), GraphicsUnit.Pixel, null);
            g.InterpolationMode = old;
        }
    }
}
