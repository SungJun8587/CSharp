//***************************************************************************
// HudFrame.cs : 전투 화면 하단 UI 틀. Assets/hud/hud_frame.png(금테 슬레이트 틀: 양 끝의 HP/MP 구슬 구멍 + 스킬 칸 9개)를 화면 아래 가운데에 놓고,
//               그림의 구멍 자리에 구슬/칸 내용을 코드로 그린다. 그림에 없는 자동 전투 단추(왼쪽)와 물약/순간이동 캡슐 칸(오른쪽)은
//               같은 금테 양식으로 코드가 그린 판(DrawAutoRing, DrawQuickPlate)이다.
//               그림 파일이 없으면 Ready 가 false 라서 예전 코드 그림 하단 UI(HudRenderer)를 그대로 쓴다.
//               아래 좌표는 모두 틀 그림(1384x230) 기준이고, 화면 폭에 맞춰 같은 배율로 줄여 쓴다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace GameViewer.App.Render
{
    public static class HudFrame
    {
        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");

        /// <summary>틀 묶음(자동 전투 단추 + 틀 + 물약 칸)의 배율 한계(1 = 그림 크기 그대로). 화면 폭에서 400 을 뺀 만큼(오른쪽 아래 미니맵을 비운다)만 쓴다.</summary>
        public const float MaxScale = 1.0f, MinScale = 0.3f;
        private const float BottomMargin = 6f;
        private const int ImgW = 1384, ImgH = 230;

        // 틀 바깥에 코드로 그리는 것들(틀 그림 크기 기준): 자동 전투 단추 지름, 물약 칸 한 변과 판의 여백
        private const float AutoD = 118f, GapA = 10f, GapQ = 10f, QSize = 92f, QGap = 12f, QPad = 14f;
        private const float GroupW = AutoD + GapA + ImgW + GapQ + 3f * QSize + 2f * QGap + 2f * QPad;

        private static readonly float[] SkillX = { 234, 339, 444, 549, 653, 756, 859, 964, 1068 };
        private const float SkillY = 65f, SkillW = 87f, SkillH = 93f;
        private static readonly float[] HpOrb = { 114f, 117f, 79f }, MpOrb = { 1273f, 117f, 76f };      // 구멍 가운데 x, y, 반지름

        /// <summary>스킬 칸 수(0 = 기본 공격, 1.. = 스킬).</summary>
        public const int SkillHoleCount = 9;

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
                try { _src = GfxImages.LoadCopy(Path.Combine(Path.Combine(Dir, "hud"), "hud_frame.png")); }
                catch (Exception) { _src = null; }
                if (_src != null && (_src.Width != ImgW || _src.Height != ImgH)) { _src.Dispose(); _src = null; }       // 좌표가 이 크기를 기준으로 하므로 다른 크기면 쓰지 않는다
                return _src;
            }
        }

        /// <summary>틀 그림이 있어 새 하단 UI를 쓰는가.</summary>
        public static bool Ready { get { return Source != null; } }

        private static void Metrics(ViewState v, out float s, out float gx, out float fx, out float fy)
        {
            // Preserve the existing desktop scale at 1080p, grow on larger displays.
            // Reserve 200 px on each side for the log and 180 px minimap.
            float target = Math.Max(0.3f, Math.Min(MaxScale, 0.74f * v.Height / 1080f * v.Settings.CombatHudScalePercent / 100f));
            float side = Math.Min(200f, v.Width * 0.22f);
            float available = Math.Max(1f, v.Width - 2f * side - 12f);
            s = Math.Max(1f / ImgH, Math.Min(target, Math.Min(available / GroupW, Math.Max(1f, v.Height - 12f) / ImgH)));
            // Quantize to artwork height pixels so resizing and bitmap caching agree.
            s = Math.Max(1f, (float)Math.Floor(s * ImgH)) / ImgH;
            gx = (float)Math.Floor((v.Width - GroupW * s) / 2f);
            fx = (float)Math.Floor(gx + (AutoD + GapA) * s);
            fy = (float)Math.Floor(v.Height - BottomMargin - ImgH * s);
        }

        private static RectangleF Map(ViewState v, float x, float y, float w, float h)
        {
            float s, gx, fx, fy; Metrics(v, out s, out gx, out fx, out fy);
            return new RectangleF(fx + x * s, fy + y * s, w * s, h * s);
        }

        /// <summary>묶음의 맨 위 y(틀 위쪽 장식 끝). 이보다 위에 상태 줄과 시전 막대를 놓는다.</summary>
        public static float Top(ViewState v) { float s, gx, fx, fy; Metrics(v, out s, out gx, out fx, out fy); return fy; }

        /// <summary>묶음의 왼쪽 끝 x(자동 전투 단추 왼쪽. 왼쪽 아래 로그 창이 이 앞까지만 쓴다).</summary>
        public static float LeftEdge(ViewState v) { float s, gx, fx, fy; Metrics(v, out s, out gx, out fx, out fy); return gx; }

        private static RectangleF Square(RectangleF r)
        {
            float side = (float)Math.Round(r.Width);
            return new RectangleF((float)Math.Round(r.X + (r.Width - side) / 2f), (float)Math.Round(r.Y + (r.Height - side) / 2f), side, side);
        }

        /// <summary>스킬 칸 i (0 = 기본 공격, 1..8 = 스킬)의 자리(구멍 가운데의 정사각형).</summary>
        public static RectangleF SkillSlot(ViewState v, int i)
        {
            i = Math.Max(0, Math.Min(SkillHoleCount - 1, i));
            return Square(Map(v, SkillX[i], SkillY, SkillW, SkillH));
        }

        private static float CenterY(ViewState v) { return Map(v, 0, 117f, 0, 0).Y; }

        private static RectangleF QuickRect(ViewState v)
        {
            float s, gx, fx, fy; Metrics(v, out s, out gx, out fx, out fy);
            float h = QSize + 2f * QPad, w = 3f * QSize + 2f * QGap + 2f * QPad;
            return new RectangleF((float)Math.Round(fx + (ImgW + GapQ) * s), (float)Math.Round(CenterY(v) - h * s / 2f), (float)Math.Round(w * s), (float)Math.Round(h * s));
        }

        /// <summary>물약 칸 k (0 = 체력, 1 = 마나, 2 = 순간이동 캡슐)의 자리.</summary>
        public static RectangleF PotionSlot(ViewState v, int k)
        {
            float s, gx, fx, fy; Metrics(v, out s, out gx, out fx, out fy);
            RectangleF q = QuickRect(v);
            float side = (float)Math.Round(QSize * s);
            return new RectangleF((float)Math.Round(q.X + (QPad + Math.Max(0, Math.Min(2, k)) * (QSize + QGap)) * s), (float)Math.Round(q.Y + QPad * s), side, side);
        }

        /// <summary>HP(hp = true)/MP 구슬 구멍의 가운데와 반지름.</summary>
        public static void Orb(ViewState v, bool hp, out float cx, out float cy, out float r)
        {
            float[] o = hp ? HpOrb : MpOrb;
            RectangleF m = Map(v, o[0], o[1], 0, 0);
            float s, gx, fx, fy; Metrics(v, out s, out gx, out fx, out fy);
            cx = m.X; cy = m.Y; r = o[2] * s - 0.5f;
        }

        /// <summary>자동 전투 단추의 가운데와 안쪽 반지름(금테 고리 안쪽).</summary>
        public static void Auto(ViewState v, out float cx, out float cy, out float r)
        {
            float s, gx, fx, fy; Metrics(v, out s, out gx, out fx, out fy);
            cx = gx + AutoD * s / 2f; cy = CenterY(v); r = (AutoD / 2f - 7f) * s;
        }

        /// <summary>Hit test uses the same outer ring radius as the rendered frame.</summary>
        public static bool AutoHit(ViewState v, float x, float y)
        {
            float cx, cy, r; Auto(v, out cx, out cy, out r);
            float s, gx, fx, fy; Metrics(v, out s, out gx, out fx, out fy);
            float dx = x - cx, dy = y - cy, outer = AutoD * s / 2f;
            return dx * dx + dy * dy <= outer * outer;
        }

        private static void EnsureScaled(ViewState v)
        {
            float s, gx, fx, fy; Metrics(v, out s, out gx, out fx, out fy);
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

        /// <summary>틀과 코드로 그린 판(자동 전투 고리, 물약 칸 판)을 그린다. 구슬/칸 내용은 이 다음에 그린다.</summary>
        public static void Draw(IGfx g, Resources res, ViewState v)
        {
            if (Source == null) return;
            EnsureScaled(v);
            float s, gx, fx, fy; Metrics(v, out s, out gx, out fx, out fy);
            g.DrawImageUnscaled(_scaled, (int)fx, (int)fy);
            float acx, acy, ar; Auto(v, out acx, out acy, out ar);
            DrawAutoRing(g, res, acx, acy, AutoD * s / 2f);
            DrawQuickPlate(g, res, v, s);
            EnsureDetails();
            if (_autoRing != null) g.DrawImage(_autoRing, acx - AutoD * s / 2f, acy - AutoD * s / 2f, AutoD * s, AutoD * s);
            if (_quickPlate != null) g.DrawImage(_quickPlate, QuickRect(v));
        }

        private static Bitmap _autoRing, _quickPlate;
        private static bool _detailsTried;
        private static void EnsureDetails()
        {
            if (_detailsTried) return;
            _detailsTried = true;
            try { _autoRing = GfxImages.LoadCopy(Path.Combine(Dir, "hud", "hud_auto_ring.png")); } catch (Exception) { }
            try { _quickPlate = GfxImages.LoadCopy(Path.Combine(Dir, "hud", "hud_quick_plate.png")); } catch (Exception) { }
        }

        private static readonly Color GoldHi = Color.FromArgb(255, 246, 214, 130), GoldLo = Color.FromArgb(255, 150, 104, 40);

        /// <summary>작은 파란 마름모 보석(틀 그림의 장식과 같은 양식).</summary>
        private static void Diamond(IGfx g, Resources res, float cx, float cy, float w, float h)
        {
            PointF[] pts = { new PointF(cx, cy - h / 2f), new PointF(cx + w / 2f, cy), new PointF(cx, cy + h / 2f), new PointF(cx - w / 2f, cy) };
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddPolygon(pts);
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(cx - w / 2f, cy - h / 2f, w, h), Color.FromArgb(255, 150, 214, 255), Color.FromArgb(255, 24, 92, 214), 90f)) g.FillPath(b, p);
                g.DrawPath(res.Pen(235, 255, 232, 160, 1f), p);
            }
        }

        /// <summary>자동 전투 단추의 바깥 금테 고리와 바닥 그림자(틀 그림의 구슬 링과 같은 양식). 단추 몸통은 AutoButtonHud 가 안쪽에 그린다.</summary>
        private static void DrawAutoRing(IGfx g, Resources res, float cx, float cy, float r)
        {
            g.FillEllipse(res.Brush(96, 0, 0, 0), cx - r + 1f, cy - r + 3.5f, 2 * r, 2 * r);
            RectangleF o = new RectangleF(cx - r, cy - r, 2 * r, 2 * r);
            using (LinearGradientBrush rim = GfxBrush.Linear(o, GoldHi, GoldLo, 60f)) g.FillEllipse(rim, o);
            g.DrawEllipse(res.Pen(220, 48, 30, 6, 1.4f), o.X, o.Y, o.Width, o.Height);
            float t = Math.Max(3f, r * 0.17f);
            RectangleF m = new RectangleF(cx - r + t, cy - r + t, 2 * (r - t), 2 * (r - t));
            using (LinearGradientBrush gl = GfxBrush.Linear(m, Color.FromArgb(255, 54, 62, 82), Color.FromArgb(255, 14, 17, 26), 90f)) g.FillEllipse(gl, m);
            g.DrawEllipse(res.Pen(200, 255, 236, 170, 1f), m.X - 0.5f, m.Y - 0.5f, m.Width + 1f, m.Height + 1f);
            g.DrawArc(res.Pen(130, 255, 255, 255, 1.4f), cx - r + 2f, cy - r + 2f, 2 * r - 4f, 2 * r - 4f, 200f, 100f);        // 테두리 윗면 광택
            Diamond(g, res, cx, cy - r + 1f, Math.Max(8f, r * 0.34f), Math.Max(10f, r * 0.42f));
        }

        /// <summary>물약 2칸 + 순간이동 캡슐 칸을 담는 금테 슬레이트 판(틀 그림과 같은 색). 칸마다 파인 홈과 금테를 둔다.</summary>
        private static void DrawQuickPlate(IGfx g, Resources res, ViewState v, float s)
        {
            RectangleF q = QuickRect(v);
            float rad = Math.Max(6f, 22f * s);
            using (GraphicsPath sh = P.RoundPath(q.X, q.Y + 3.5f, q.Width, q.Height, rad)) g.FillPath(res.Brush(96, 0, 0, 0), sh);
            using (GraphicsPath body = P.RoundPath(q.X, q.Y, q.Width, q.Height, rad))
            {
                using (LinearGradientBrush bb = GfxBrush.Linear(new RectangleF(q.X, q.Y - 1f, q.Width, q.Height + 2f), Color.FromArgb(255, 58, 68, 90), Color.FromArgb(255, 22, 27, 38), 90f)) g.FillPath(bb, body);
                GfxState st = g.Save();
                g.SetClip(body, CombineMode.Intersect);
                using (LinearGradientBrush gl = GfxBrush.Linear(new RectangleF(q.X, q.Y, q.Width, q.Height * 0.42f + 1f), Color.FromArgb(50, 255, 255, 255), Color.FromArgb(4, 255, 255, 255), 90f))
                    g.FillRectangle(gl, q.X, q.Y, q.Width, q.Height * 0.42f);
                g.Restore(st);
                using (LinearGradientBrush gold = GfxBrush.Linear(new RectangleF(q.X, q.Y - 1f, q.Width, q.Height + 2f), GoldHi, GoldLo, 90f))
                using (Pen gp = new Pen(gold, Math.Max(2f, 4f * s))) g.DrawPath(gp, body);
                g.DrawPath(res.Pen(230, 20, 12, 4, 1.2f), body);
                using (GraphicsPath inner = P.RoundPath(q.X + 4f * s + 1f, q.Y + 4f * s + 1f, q.Width - 8f * s - 2f, q.Height - 8f * s - 2f, Math.Max(3f, rad - 4f * s)))
                    g.DrawPath(res.Pen(110, 255, 226, 150, 1f), inner);
            }
            for (int k = 0; k < 3; ++k)                                                      // 칸마다 파인 홈 + 금테(틀 그림의 스킬 칸과 같은 모양)
            {
                RectangleF p = PotionSlot(v, k);
                float pad = Math.Max(2f, 5f * s);
                RectangleF w = new RectangleF(p.X - pad, p.Y - pad, p.Width + 2 * pad, p.Height + 2 * pad);
                float wr = Math.Max(4f, 14f * s);
                using (GraphicsPath wp = P.RoundPath(w.X, w.Y, w.Width, w.Height, wr))
                {
                    using (LinearGradientBrush wb = GfxBrush.Linear(w, Color.FromArgb(255, 30, 31, 36), Color.FromArgb(255, 10, 11, 14), 90f)) g.FillPath(wb, wp);
                    using (LinearGradientBrush wg = GfxBrush.Linear(w, GoldHi, GoldLo, 90f))
                    using (Pen wpn = new Pen(wg, Math.Max(1.4f, 3f * s))) g.DrawPath(wpn, wp);
                }
            }
        }
    }
}
