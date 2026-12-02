//***************************************************************************
// WindowFrameArt.cs : 창 공통 틀 그림(Assets/ui/window_frame_<종류>.png, 756 x 1018 투명 배경: 0 = 별 배지, 1 = 가방 배지).
//                     UiWindow 가 Skinned 일 때 UiIconKind.WindowFrame(id = 종류)로 이 그림을 요청한다.
//                     그림을 0.5 배로 줄여 두고 모서리(배지, X 단추), 윗줄(가운데 보석), 아랫줄(가운데 보석), 옆줄을 잘라 창 크기에 맞춰 이어 붙인다.
//                     모서리와 보석은 늘리지 않고 줄 부분만 늘린다. 안쪽 바탕은 UiWindow 가 칠한다. 그림이 없거나 창이 너무 작으면 Available/Fits 가
//                     false 라서 예전 코드 그림 틀을 그대로 쓴다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace GameViewer.App.Render
{
    public static class WindowFrameArt
    {
        public const int ArtW = 756, ArtH = 1018, Kinds = 2;
        public const int MinW = 212, MinH = 190;

        // 줄인 그림(0.5 배) 좌표. 가운데 보석은 윗줄/아랫줄 모두 가로 80
        private const int CornerW = 59, TopH = 38, JewelW = 80, WingW = 18, WingH = 37, BotCornerW = 63, BotCornerH = 56, BotEdgeH = 29;
        /// <summary>제목 글자가 놓이는 영역(창 왼쪽 위 기준): 배지 오른쪽부터 가운데 보석 왼쪽까지, 창 너비의 절반을 넘지 않는다.</summary>
        public static RectangleF TitleArea(float w) { return new RectangleF(54, 6, Math.Max(40, w / 2 - 54 - 44), 26); }
        /// <summary>X 단추(그림에 구워져 있다)의 중심: 창 오른쪽 위에서 안쪽으로 24, 아래로 21.</summary>
        public const float CloseInX = 24, CloseY = 21, CloseR = 15;

        public static string Dir = Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets"), "ui");

        private static readonly Bitmap[] Half = new Bitmap[Kinds];
        private static bool _tried;
        private static readonly Dictionary<long, Bitmap> Cache = new Dictionary<long, Bitmap>();

        private static void Load()
        {
            if (_tried) return;
            _tried = true;
            for (int k = 0; k < Kinds; ++k)
            {
                try
                {
                    Bitmap src = GfxImages.LoadCopy(Path.Combine(Dir, "window_frame_" + k + ".png"));
                    if (src == null) continue;
                    if (src.Width != ArtW || src.Height != ArtH) { src.Dispose(); continue; }       // 좌표가 이 크기를 기준으로 한다
                    Bitmap h = new Bitmap(ArtW / 2, ArtH / 2, PixelFormat.Format32bppPArgb);
                    using (GdiGfx g = GdiGfx.FromImage(h))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, new RectangleF(0, 0, h.Width, h.Height));
                    }
                    src.Dispose();
                    Half[k] = h;
                }
                catch (Exception) { Half[k] = null; }
            }
        }

        /// <summary>틀 그림이 있는가(별 배지 틀이 기준).</summary>
        public static bool Available { get { Load(); return Half[0] != null; } }
        public static bool Fits(float w, float h) { return w >= MinW && h >= MinH; }

        private static Bitmap Compose(int kind, int w, int h)
        {
            Bitmap half = Half[kind] ?? Half[0];
            Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (GdiGfx g = GdiGfx.FromImage(b))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.None;
                int hw = ArtW / 2, hh = ArtH / 2, cx = (w - JewelW) / 2;
                // 윗줄: 모서리 둘, 가운데 보석, 사이 줄(늘린다)
                Put(g, half, new Rectangle(0, 0, CornerW, TopH), new Rectangle(0, 0, CornerW, TopH));
                Put(g, half, new Rectangle(w - CornerW, 0, CornerW, TopH), new Rectangle(hw - CornerW, 0, CornerW, TopH));
                Put(g, half, new Rectangle(cx, 0, JewelW, TopH), new Rectangle((hw - JewelW) / 2, 0, JewelW, TopH));
                Put(g, half, new Rectangle(CornerW, 0, cx - CornerW, TopH), new Rectangle(CornerW, 0, (hw - JewelW) / 2 - CornerW, TopH));
                Put(g, half, new Rectangle(cx + JewelW, 0, w - CornerW - cx - JewelW, TopH), new Rectangle((hw + JewelW) / 2, 0, hw - CornerW - (hw + JewelW) / 2, TopH));
                // 옆줄: 위쪽 곡선(탭 줄 옆)은 그대로, 아래는 늘린다
                int midY = TopH + WingH, midH = h - BotCornerH - midY;
                Put(g, half, new Rectangle(0, TopH, WingW, WingH), new Rectangle(0, TopH, WingW, WingH));
                Put(g, half, new Rectangle(w - WingW, TopH, WingW, WingH), new Rectangle(hw - WingW, TopH, WingW, WingH));
                if (midH > 0)
                {
                    Put(g, half, new Rectangle(0, midY, WingW, midH), new Rectangle(0, midY, WingW, 453 - midY));
                    Put(g, half, new Rectangle(w - WingW, midY, WingW, midH), new Rectangle(hw - WingW, midY, WingW, 453 - midY));
                }
                // 아랫줄: 모서리 둘, 가운데 보석, 사이 줄
                Put(g, half, new Rectangle(0, h - BotCornerH, BotCornerW, BotCornerH), new Rectangle(0, hh - BotCornerH, BotCornerW, BotCornerH));
                Put(g, half, new Rectangle(w - BotCornerW, h - BotCornerH, BotCornerW, BotCornerH), new Rectangle(hw - BotCornerW, hh - BotCornerH, BotCornerW, BotCornerH));
                Put(g, half, new Rectangle(cx, h - BotEdgeH, JewelW, BotEdgeH), new Rectangle((hw - JewelW) / 2, hh - BotEdgeH, JewelW, BotEdgeH));
                Put(g, half, new Rectangle(BotCornerW, h - BotEdgeH, cx - BotCornerW, BotEdgeH), new Rectangle(BotCornerW, hh - BotEdgeH, (hw - JewelW) / 2 - BotCornerW, BotEdgeH));
                Put(g, half, new Rectangle(cx + JewelW, h - BotEdgeH, w - BotCornerW - cx - JewelW, BotEdgeH), new Rectangle((hw + JewelW) / 2, hh - BotEdgeH, hw - BotCornerW - (hw + JewelW) / 2, BotEdgeH));
            }
            return b;
        }

        private static void Put(GdiGfx g, Bitmap src, Rectangle dst, Rectangle s)
        {
            if (dst.Width <= 0 || dst.Height <= 0 || s.Width <= 0 || s.Height <= 0) return;
            g.DrawImage(src, dst, s, GraphicsUnit.Pixel, null);
        }

        /// <summary>틀을 r 에 그린다(크기와 종류별로 한 번만 이어 붙인다).</summary>
        public static void Draw(IGfx g, RectangleF r, int kind)
        {
            Load();
            if (kind < 0 || kind >= Kinds || (Half[kind] == null && Half[0] == null)) return;
            int w = (int)Math.Round(r.Width), h = (int)Math.Round(r.Height);
            if (!Fits(w, h)) return;
            long key = ((long)kind << 40) | ((long)w << 20) | (long)h;
            Bitmap b;
            lock (Cache)
            {
                if (!Cache.TryGetValue(key, out b))
                {
                    if (Cache.Count >= 16) { foreach (Bitmap o in Cache.Values) o.Dispose(); Cache.Clear(); }
                    b = Compose(kind, w, h); Cache[key] = b;
                }
            }
            g.DrawImageUnscaled(b, (int)Math.Round(r.X), (int)Math.Round(r.Y));
        }
    }
}
