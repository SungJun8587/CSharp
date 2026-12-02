//***************************************************************************
// DockFrameArt.cs : 오른쪽 위 창 단추 판의 틀 그림(Assets/hud/hud_menu.png, 583x408). UiDock 이 Skinned 일 때
//                   UiIconKind.DockFrame 으로 이 그림을 요청한다(칸 자리와 접기 손잡이는 UiDock 이 그림 좌표로 계산한다).
//                   그림이 없으면 Available 이 false 라서 예전 코드 그림 판을 그대로 쓴다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace GameViewer.App.Render
{
    public static class DockFrameArt
    {
        public const int ImgW = 583, ImgH = 408;
        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");

        private static Bitmap _src;
        private static bool _tried;
        private static Bitmap _scaled;
        private static int _sw, _sh;

        private static Bitmap Source
        {
            get
            {
                if (_tried) return _src;
                _tried = true;
                try { _src = GfxImages.LoadCopy(Path.Combine(Path.Combine(Dir, "hud"), "hud_menu.png")); }
                catch (Exception) { _src = null; }
                if (_src != null && (_src.Width != ImgW || _src.Height != ImgH)) { _src.Dispose(); _src = null; }       // 좌표가 이 크기를 기준으로 하므로 다른 크기면 쓰지 않는다
                return _src;
            }
        }

        /// <summary>틀 그림이 있는가.</summary>
        public static bool Available { get { return Source != null; } }

        private static Bitmap _track;
        private static int _tw, _th;

        /// <summary>판 그림 오른쪽의 접기 홈(세로 막대)만 잘라 r 에 맞춰 그린다. 판이 접혔을 때 화면 가장자리에 놓아 펴진 상태와 같은 모양으로 보이게 한다. 좌표는 UiDock 의 SkTr* 기준(여백 6).</summary>
        public static void DrawTrack(IGfx g, RectangleF r)
        {
            if (Source == null) return;
            int w = (int)Math.Round(r.Width), h = (int)Math.Round(r.Height);
            if (w < 2 || h < 2) return;
            if (_track == null || _tw != w || _th != h)
            {
                if (_track != null) _track.Dispose();
                _track = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (GdiGfx sg = GdiGfx.FromImage(_track))
                {
                    sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    sg.SmoothingMode = SmoothingMode.AntiAlias;
                    sg.DrawImage(_src, new RectangleF(0, 0, w, h), new RectangleF(515, 45, 44, 320), GraphicsUnit.Pixel);
                }
                _tw = w; _th = h;
            }
            g.DrawImageUnscaled(_track, (int)Math.Round(r.X), (int)Math.Round(r.Y));
        }

        /// <summary>틀 그림을 r 에 맞춰 그린다(크기가 바뀔 때만 다시 줄인다).</summary>
        public static void Draw(IGfx g, RectangleF r)
        {
            if (Source == null) return;
            int w = (int)Math.Round(r.Width), h = (int)Math.Round(r.Height);
            if (w < 2 || h < 2) return;
            if (_scaled == null || _sw != w || _sh != h)
            {
                if (_scaled != null) _scaled.Dispose();
                _scaled = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (GdiGfx sg = GdiGfx.FromImage(_scaled))
                {
                    sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    sg.SmoothingMode = SmoothingMode.AntiAlias;
                    sg.DrawImage(_src, new RectangleF(0, 0, w, h));
                }
                _sw = w; _sh = h;
            }
            g.DrawImageUnscaled(_scaled, (int)Math.Round(r.X), (int)Math.Round(r.Y));
        }
    }
}
