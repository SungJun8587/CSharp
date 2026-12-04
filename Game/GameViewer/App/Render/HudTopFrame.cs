//***************************************************************************
// HudTopFrame.cs : 전투 화면 왼쪽 위 UI 틀. Assets/hud/hud_top.png(금색 용 장식 틀: 영웅/판다 경험치 막대 두 줄과 양 끝의 원 구멍 4개,
//                  재화 3칸 + 전투력 + 도움말 알약 5칸)를 왼쪽 위에 놓고, 그림의 어두운 구멍 자리에 코드로 그린 내용을 얹는다.
//                  그림이 없으면 Ready 가 false 라서 예전 코드 그림 윗줄(HudRenderer)을 그대로 쓴다.
//                  아래 좌표는 모두 틀 그림(2186x199) 기준이고, 화면 폭에 맞춰 같은 배율로 줄여 쓴다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace GameViewer.App.Render
{
    public static class HudTopFrame
    {
        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");

        /// <summary>틀을 놓는 배율의 위/아래 한계(1 = 그림 크기 그대로). 화면 폭이 모자라면 오른쪽 창 단추 줄 앞까지만 쓰도록 줄인다.</summary>
        public const float MaxScale = 0.84f, MinScale = 0.26f;
        private const float Margin = 2f;
        private const int ImgW = 2186, ImgH = 199;          // 알약 사이마다 16px 빈 바탕을 끼운 그림(Tools/widen_hud_top.py)

        // 원 구멍(가운데 x, y, 반지름): [0] 영웅 초상, [1] 판다 초상, [2] 영웅 레벨, [3] 판다 레벨
        private static readonly float[][] Circles =
        {
            new float[] { 74f, 63f, 39.5f }, new float[] { 74f, 145f, 39.5f }, new float[] { 894f, 63f, 39.5f }, new float[] { 894f, 144f, 39.5f },
        };
        // 막대(유리관): 틀 그림에 가득 찬 모양으로 그려져 있다. [0] 영웅(파랑), [1] 판다(초록)
        private static readonly RectangleF[] Tubes = { new RectangleF(118, 40, 732, 47), new RectangleF(118, 122, 732, 46) };
        // 알약 5칸(비어 있는 홈): 0 골드, 1 레드 다이아, 2 블루 다이아, 3 전투력, 4 도움말. 아이콘과 숫자는 코드가 그린다
        private static readonly RectangleF[] Pills =
        {
            new RectangleF(985, 64, 215, 50), new RectangleF(1237, 64, 206, 50), new RectangleF(1476, 64, 196, 50), new RectangleF(1706, 64, 192, 50), new RectangleF(1934, 64, 204, 50),
        };

        private static Bitmap _src;
        private static bool _tried;
        private static Bitmap _scaled;
        private static int _sw, _sh;

        /// <summary>마지막으로 계산한 틀의 아래 끝 y(보스 체력바 등이 이 아래에 놓인다).</summary>
        public static float LastBottom { get; private set; }

        /// <summary>이번 프레임에 틀로 윗줄을 그렸는가(HudRenderer 가 채운다). 위쪽 가운데 배너들이 이 아래로 비켜 서는 데 쓴다.</summary>
        public static bool Active;

        /// <summary>틀이 차지한 아래 끝 y(틀을 쓰지 않으면 0).</summary>
        public static float Inset { get { return Active ? LastBottom : 0f; } }

        private static Bitmap Source
        {
            get
            {
                if (_tried) return _src;
                _tried = true;
                try { _src = GfxImages.LoadCopy(Path.Combine(Path.Combine(Dir, "hud"), "hud_top.png")); }
                catch (Exception) { _src = null; }
                if (_src != null && (_src.Width != ImgW || _src.Height != ImgH)) { _src.Dispose(); _src = null; }       // 좌표가 이 크기를 기준으로 하므로 다른 크기면 쓰지 않는다
                return _src;
            }
        }

        private static Bitmap _cp;
        private static bool _cpTried;

        /// <summary>전투력 알약의 아이콘(Assets/hud/combat_power.png, 칼 두 자루와 방패 문장). 없으면 null(코드로 그린 칼 문양으로 대신한다).</summary>
        public static Bitmap CombatIcon
        {
            get
            {
                if (_cpTried) return _cp;
                _cpTried = true;
                try { _cp = GfxImages.LoadCopy(Path.Combine(Path.Combine(Dir, "hud"), "combat_power.png")); } catch (Exception) { _cp = null; }
                return _cp;
            }
        }

        /// <summary>틀 그림이 있어 새 윗줄 UI를 쓰는가.</summary>
        public static bool Ready { get { return Source != null; } }

        private static void Metrics(ViewState v, out float s, out float ox, out float oy)
        {
            float avail = (v.DockLeft > 0f ? v.DockLeft : v.Width - 280f) - 12f - Margin;
            float target = Math.Clamp(0.48f * v.Height / 1080f * v.Settings.TopHudScalePercent / 100f, MinScale, MaxScale);
            float raw = PcHudLayout.TopScale(avail, v.Height, ImgW, ImgH, target);
            s = Math.Max(1f, (float)Math.Floor(raw * ImgH)) / ImgH;
            ox = Margin; oy = Margin;
            LastBottom = oy + ImgH * s;
        }

        /// <summary>지금 화면 폭에서의 배율(글씨 크기를 맞추는 데 쓴다).</summary>
        public static float Scale(ViewState v) { float s, ox, oy; Metrics(v, out s, out ox, out oy); return s; }

        private static RectangleF Map(ViewState v, RectangleF r)
        {
            float s, ox, oy; Metrics(v, out s, out ox, out oy);
            return new RectangleF(ox + r.X * s, oy + r.Y * s, r.Width * s, r.Height * s);
        }

        /// <summary>틀의 아래 끝 y. 이 아래로 정보 창과 보스 체력바가 내려간다.</summary>
        public static float Bottom(ViewState v) { float s, ox, oy; Metrics(v, out s, out ox, out oy); return oy + ImgH * s; }

        /// <summary>경험치 유리관의 화면 영역(pet = false 영웅, true 판다).</summary>
        public static RectangleF Tube(ViewState v, bool pet) { return Map(v, Tubes[pet ? 1 : 0]); }

        /// <summary>원 구멍의 가운데와 반지름(level = false 초상 자리, true 레벨 자리).</summary>
        public static void Circle(ViewState v, bool pet, bool level, out float cx, out float cy, out float r)
        {
            float s, ox, oy; Metrics(v, out s, out ox, out oy);
            float[] c = Circles[(level ? 2 : 0) + (pet ? 1 : 0)];
            cx = ox + c[0] * s; cy = oy + c[1] * s; r = Math.Max(0.5f, c[2] * s - 1f);
        }

        /// <summary>알약 i 의 홈 전체.</summary>
        public static RectangleF Pill(ViewState v, int i) { return Map(v, Pills[i]); }

        /// <summary>알약 i 의 글자 자리(왼쪽 아이콘 자리를 뺀 나머지).</summary>
        public static RectangleF Text(ViewState v, int i)
        {
            RectangleF p = Map(v, Pills[i]);
            float ic = p.Height * 1.1f;
            return new RectangleF(p.X + ic, p.Y, p.Width - ic, p.Height);
        }

        /// <summary>알약 i 왼쪽의 아이콘 가운데와 반지름(재화 코인이 날아와 닿는 자리).</summary>
        public static void Icon(ViewState v, int i, out float cx, out float cy, out float r)
        {
            RectangleF p = Map(v, Pills[i]);
            cx = p.X + p.Height * 0.62f; cy = p.Y + p.Height / 2f; r = p.Height * 0.60f;
        }

        /// <summary>알약 줄의 아래 끝 y(알약 아래에 뜨는 숫자 연출이 이 아래에서 시작한다).</summary>
        public static float PillBottom(ViewState v) { RectangleF p = Map(v, Pills[0]); return p.Bottom + 4f; }

        public static RectangleF CombatHit(ViewState v) { RectangleF p = Map(v, Pills[3]); p.Inflate(3f, 3f); return p; }
        public static RectangleF HelpHit(ViewState v) { RectangleF p = Map(v, Pills[4]); p.Inflate(3f, 3f); return p; }

        private static void EnsureScaled(ViewState v)
        {
            float s, ox, oy; Metrics(v, out s, out ox, out oy);
            int w = (int)Math.Round(ImgW * s), h = (int)Math.Round(ImgH * s);
            if (_scaled != null && _sw == w && _sh == h) return;
            if (_scaled != null) _scaled.Dispose();
            _scaled = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (GdiGfx dg = GdiGfx.FromImage(_scaled))
            {
                dg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                dg.SmoothingMode = SmoothingMode.AntiAlias;
                dg.DrawImage(_src, new RectangleF(0, 0, w, h));
            }
            _sw = w; _sh = h;
        }

        /// <summary>틀을 그린다. 막대/원/알약 내용은 이 다음에 그린다.</summary>
        public static void Draw(IGfx g, ViewState v)
        {
            if (Source == null) return;
            EnsureScaled(v);
            float s, ox, oy; Metrics(v, out s, out ox, out oy);
            g.DrawImageUnscaled(_scaled, (int)Math.Round(ox), (int)Math.Round(oy));
        }
    }
}
