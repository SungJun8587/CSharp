//***************************************************************************
// LevelUpFx.cs : 레벨 업 연출 그리기. 시간 곡선은 Core/Logic/LevelUpTimeline.cs 에 있고 여기서는 그리기만 한다.
//   - 바닥(Ground): 발밑 금빛 번짐, 사방으로 뻗는 빛살, 퍼지는 충격 고리, 돌아가는 룬 마법진(이중 원, 눈금, 엇갈린 별, 마름모)
//   - 공중(Air): 부드러운 3겹 빛기둥, 기둥을 타고 올라가는 광륜, 시작 순간의 별빛 폭발, 별/마름모/불씨 입자(꼬리 포함), 몸을 감싸는 기운
//   - 화면(Banner): 금빛 테두리 번짐, 가로 띠 위로 돌아가는 햇살, 커졌다 내려앉는 LEVEL UP!, 이전 레벨 -> 새 레벨로 넘어가는 문장(휘장) 숫자, 반짝임
// 상태를 갖지 않는다(시작 시각 + 해시 난수로 같은 시각이면 같은 그림).
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core;
using GameViewer.Core.Logic;
using GameViewer.Core.World;
using Core.Gfx;

namespace GameViewer.App.Render
{
    public sealed class LevelUpFx
    {
        private readonly Resources _res;
        private readonly EffectRenderer _fx;          // 바닥/공중 연출은 광원 번짐/빛기둥을 EffectRenderer 에서 빌려 쓴다(화면 글자는 필요 없어 null 이어도 된다)
        private readonly StringFormat _center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        private const float Squash = 0.45f;           // 바닥 원을 눕히는 비율

        public LevelUpFx(Resources res, EffectRenderer fx) { _res = res; _fx = fx; }

        private static float H(ViewEffect fx, int i) { return Noise.Hash01(i * 11 + (int)(fx.StartMs & 0x7FFF), (int)(fx.EntityId & 0xFF) + i * 3, 0x6Du); }
        private static float Sin(double x) { return (float)Math.Sin(x); }
        private static float Cos(double x) { return (float)Math.Cos(x); }
        private static int A(float a, float k) { return Resources.Clamp((int)(a * k)); }

        /// <summary>네 갈래 별(가운데가 잘록한 마름모 별).</summary>
        private void Star(IGfx g, float x, float y, float r, int a, int cr, int cg, int cb, float rot)
        {
            if (a <= 0 || r < 0.6f) return;
            PointF[] pts = new PointF[8];
            for (int i = 0; i < 8; ++i)
            {
                float ang = rot + i * (float)Math.PI / 4f, rr = (i & 1) == 0 ? r : r * 0.22f;
                pts[i] = new PointF(x + Cos(ang) * rr, y + Sin(ang) * rr);
            }
            g.FillEllipse(_res.Brush(a / 4, cr, cg, cb), x - r * 0.8f, y - r * 0.8f, r * 1.6f, r * 1.6f);
            g.FillPolygon(_res.Brush(a, cr, cg, cb), pts);
            g.FillEllipse(_res.Brush(a, 255, 255, 245), x - r * 0.16f, y - r * 0.16f, r * 0.32f, r * 0.32f);
        }

        private static PointF Ring(float sx, float sy, float R, float ang) { return new PointF(sx + Cos(ang) * R, sy + Sin(ang) * R * Squash); }

        // ------------------------------------------------------------------ 바닥

        public void Ground(IGfx g, WorldModel w, ViewEffect fx, ViewState v, long now)
        {
            float sx, sy; EffectRenderer.LevelUpAnchor(w, fx, v, now, out sx, out sy);
            float p = fx.Progress(now);
            float breathe = 0.88f + 0.12f * Sin(p * 20f);

            // 발밑 번짐: 금빛 바탕 위에 시작 순간만 하얀 심지
            float glow = Math.Max(0f, p < 0.1f ? p / 0.1f : 1f - (p - 0.1f) / 0.9f);
            _fx.Glow(g, Color.FromArgb(255, 214, 100), sx, sy, v.Px(3.4f) * breathe, v.Px(2.0f) * breathe, glow * 0.95f);
            float fl = LevelUpTimeline.Flash(p);
            if (fl > 0f) _fx.Glow(g, Color.FromArgb(255, 252, 235), sx, sy, v.Px(2.4f), v.Px(1.4f), fl);

            // 사방으로 뻗는 빛살: 천천히 돈다
            float rayK = LevelUpTimeline.EaseOut(p / 0.25f) * (p < 0.7f ? 1f : Math.Max(0f, (1f - p) / 0.3f));
            if (rayK > 0.01f)
            {
                const int Rays = 18;
                for (int k = 0; k < Rays; ++k)
                {
                    float ang = p * 1.2f + k * 6.2831853f / Rays, half = 0.07f + 0.04f * H(fx, k + 90);
                    float len = v.Px(2.4f + 3.0f * H(fx, k + 120)) * rayK, r0 = v.Px(0.9f);
                    PointF tip = Ring(sx, sy, len, ang);
                    PointF l = Ring(sx, sy, r0, ang - half * 2.2f), r = Ring(sx, sy, r0, ang + half * 2.2f);
                    g.FillPolygon(_res.Brush(A(rayK, 78f), 255, 228, 140), new PointF[] { l, tip, r });
                }
            }

            // 충격 고리: 굵게 시작해 얇아지며 퍼진다(둘, 시간차)
            for (int k = 0; k < 2; ++k)
            {
                float q = (p - k * 0.07f) / 0.34f;
                if (q <= 0f || q >= 1f) continue;
                float e = LevelUpTimeline.EaseOut(q), rr = v.Px(0.6f + (5.4f - k * 1.2f) * e);
                g.DrawEllipse(_res.Pen(A(1f - q, 90f), 255, 226, 130, (9f - k * 3f) * (1f - q) + 3f), sx - rr, sy - rr * Squash, rr * 2, rr * 2 * Squash);
                g.DrawEllipse(_res.Pen(A(1f - q, 235f), 255, 250, 225, 4f * (1f - q) + 1.2f), sx - rr, sy - rr * Squash, rr * 2, rr * 2 * Squash);
            }

            // 룬 마법진
            float ra = LevelUpTimeline.RuneAlpha(p);
            if (ra > 0.01f)
            {
                float R = v.Px(1.95f) * LevelUpTimeline.RuneScale(p), spin = p * 5.2f;
                g.DrawEllipse(_res.Pen(A(ra, 230f), 255, 214, 110, 2.6f), sx - R, sy - R * Squash, R * 2, R * 2 * Squash);
                g.DrawEllipse(_res.Pen(A(ra, 150f), 255, 238, 176, 1.3f), sx - R * 0.78f, sy - R * 0.78f * Squash, R * 1.56f, R * 1.56f * Squash);
                g.DrawEllipse(_res.Pen(A(ra, 110f), 255, 220, 130, 1.1f), sx - R * 1.12f, sy - R * 1.12f * Squash, R * 2.24f, R * 2.24f * Squash);
                // 바깥 눈금: 긴 것/짧은 것이 번갈아
                for (int k = 0; k < 24; ++k)
                {
                    float ang = spin + k * 6.2831853f / 24f, a0 = (k & 1) == 0 ? 0.82f : 0.9f;
                    PointF p0 = Ring(sx, sy, R * a0, ang), p1 = Ring(sx, sy, R * 1.04f, ang);
                    g.DrawLine(_res.Pen(A(ra, (k & 1) == 0 ? 210f : 140f), 255, 226, 130, (k & 1) == 0 ? 1.8f : 1.1f), p0.X, p0.Y, p1.X, p1.Y);
                }
                // 엇갈려 반대로 도는 별 두 개(정사각형 둘을 겹친 8각 별)
                for (int s = 0; s < 2; ++s)
                {
                    PointF[] sq = new PointF[4];
                    for (int k = 0; k < 4; ++k) sq[k] = Ring(sx, sy, R * 0.7f, -spin * 0.6f + s * (float)Math.PI / 4f + k * (float)Math.PI / 2f);
                    g.DrawPolygon(_res.Pen(A(ra, 170f), 255, 232, 160, 1.4f), sq);
                }
                // 바깥 마름모 보석 네 개와 작은 점 여덟 개
                for (int k = 0; k < 4; ++k)
                {
                    PointF c = Ring(sx, sy, R * 1.28f, spin * 0.5f + k * (float)Math.PI / 2f); float d = v.Px(0.2f);
                    g.FillPolygon(_res.Brush(A(ra, 240f), 255, 246, 196), new PointF[] { new PointF(c.X, c.Y - d), new PointF(c.X + d, c.Y), new PointF(c.X, c.Y + d), new PointF(c.X - d, c.Y) });
                    g.FillEllipse(_res.Brush(A(ra, 70f), 255, 226, 120), c.X - d * 1.8f, c.Y - d * 1.8f, d * 3.6f, d * 3.6f);
                }
                for (int k = 0; k < 8; ++k)
                {
                    PointF c = Ring(sx, sy, R * 1.16f, -spin * 0.5f + (k + 0.5f) * (float)Math.PI / 4f); float d = v.Px(0.05f) + 0.8f;
                    g.FillEllipse(_res.Brush(A(ra, 200f), 255, 236, 170), c.X - d, c.Y - d, d * 2, d * 2);
                }
            }
        }

        // ------------------------------------------------------------------ 공중

        public void Air(IGfx g, WorldModel w, ViewEffect fx, ViewState v, long now)
        {
            float sx, sy; EffectRenderer.LevelUpAnchor(w, fx, v, now, out sx, out sy);
            float p = fx.Progress(now);
            float rise = LevelUpTimeline.PillarRise(p), fade = LevelUpTimeline.PillarAlpha(p);
            float flick = 0.9f + 0.1f * Sin(p * 70f + 1.3f);

            // 빛기둥: 바깥 후광 - 중간 금빛 - 흰 심지. 위로 갈수록 가늘고 옅다. 발밑에는 번짐이 모인다.
            if (fade > 0.01f)
            {
                float ph = v.Px(10f) * rise, bw = 1f - 0.3f * p;
                _fx.Beam(g, Color.FromArgb(255, 196, 70), sx, sy, sy - ph, v.Px(1.8f) * bw, fade * 0.55f * flick);
                _fx.Beam(g, Color.FromArgb(255, 224, 120), sx, sy, sy - ph, v.Px(1.05f) * bw, fade * 0.85f * flick);
                _fx.Beam(g, Color.FromArgb(255, 252, 236), sx, sy, sy - ph, v.Px(0.4f) * bw, fade * flick);
                _fx.Glow(g, Color.FromArgb(255, 226, 130), sx, sy - v.Px(0.5f), v.Px(1.6f), v.Px(1.1f), fade * 0.9f);
                _fx.Glow(g, Color.FromArgb(255, 226, 130), sx, sy - v.Px(1.0f), v.Px(1.3f), v.Px(1.8f), fade * 0.45f);       // 몸을 감싸는 기운(세로로 긴 번짐)
            }

            // 기둥을 타고 올라가는 광륜
            for (int k = 0; k < 5; ++k)
            {
                float q = p * 1.7f - k * 0.16f;
                if (q <= 0f || q >= 1f) continue;
                float y = sy - v.Px(0.3f + 7.8f * q), rr = v.Px(1.55f * (1f - 0.5f * q)), a = 1f - q;
                g.DrawEllipse(_res.Pen(A(a, 80f), 255, 226, 130, 6f * a + 2f), sx - rr, y - rr * 0.34f, rr * 2, rr * 0.68f);
                g.DrawEllipse(_res.Pen(A(a, 235f), 255, 248, 214, 2.2f * a + 1f), sx - rr, y - rr * 0.34f, rr * 2, rr * 0.68f);
            }

            // 시작 순간: 가슴 높이에서 터지는 별빛과 둥글게 퍼지는 충격
            float bl = p / 0.22f;
            if (bl > 0f && bl < 1f)
            {
                float cy = sy - v.Px(1.1f), e = LevelUpTimeline.EaseOut(bl), a = 1f - bl;
                Star(g, sx, cy, v.Px(1.9f) * (1f - 0.35f * bl), A(a, 255f), 255, 244, 190, 0f);
                Star(g, sx, cy, v.Px(1.2f) * (1f - 0.35f * bl), A(a, 230f), 255, 255, 240, (float)Math.PI / 4f);
                float rr = v.Px(0.5f + 3.4f * e);
                g.DrawEllipse(_res.Pen(A(a, 200f), 255, 244, 200, 3.4f * a + 1f), sx - rr, cy - rr, rr * 2, rr * 2);
                for (int k = 0; k < 10; ++k)
                {
                    float ang = k * 0.6283185f + 0.3f, r0 = v.Px(0.6f) + rr * 0.55f, r1 = v.Px(0.9f) + rr * (1.0f + 0.5f * H(fx, k + 5));
                    g.DrawLine(_res.Pen(A(a, 190f), 255, 240, 180, 1.8f * a + 0.8f), sx + Cos(ang) * r0, cy + Sin(ang) * r0, sx + Cos(ang) * r1, cy + Sin(ang) * r1);
                }
            }

            // 떠오르는 입자: 별 / 꼬리 달린 불씨 / 돌아가는 마름모
            for (int k = 0; k < 38; ++k)
            {
                float t0 = H(fx, k) * 0.5f, q = (p - t0) / 0.5f;
                if (q <= 0f || q >= 1f) continue;
                float a0 = H(fx, k + 100) * 6.2831853f, r0 = v.Px(0.5f + 1.5f * H(fx, k + 200)) * (1f - 0.45f * q);
                float lift = v.Px(0.3f + (3.6f + 5.2f * H(fx, k + 300)) * q);
                float x = sx + Cos(a0) * r0 + Sin(q * 6f + k) * v.Px(0.13f), y = sy - lift;
                float size = v.Px(0.06f + 0.13f * H(fx, k + 400)) * (1f - 0.45f * q);
                int al = A(Math.Min(1f, (1f - q) * 1.6f), 245f);
                float hue = H(fx, k + 500);
                int cr = 255, cg = hue < 0.5f ? 232 : 246, cb = hue < 0.5f ? 140 : 205;
                switch (k % 3)
                {
                    case 0: Star(g, x, y, size * 1.9f, al, cr, cg, cb, q * 2.5f); break;
                    case 1:
                    {
                        float qb = Math.Max(0f, q - 0.07f), yb = sy - v.Px(0.3f + (3.6f + 5.2f * H(fx, k + 300)) * qb), xb = sx + Cos(a0) * v.Px(0.5f + 1.5f * H(fx, k + 200)) * (1f - 0.45f * qb);
                        g.DrawLine(_res.Pen(al / 3, cr, cg, cb, size * 1.1f), xb, yb, x, y);
                        g.FillEllipse(_res.Brush(al / 3, 255, 220, 110), x - size * 2.2f, y - size * 2.2f, size * 4.4f, size * 4.4f);
                        g.FillEllipse(_res.Brush(al, 255, 246, 200), x - size, y - size, size * 2, size * 2);
                        break;
                    }
                    default:
                    {
                        float sq = Math.Abs(Cos(q * 9f + k)) * 0.8f + 0.2f;      // 돌면서 얇아졌다 두꺼워지는 마름모
                        g.FillPolygon(_res.Brush(al, cr, cg, cb), new PointF[] { new PointF(x, y - size * 1.7f), new PointF(x + size * sq, y), new PointF(x, y + size * 1.7f), new PointF(x - size * sq, y) });
                        break;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ 화면

        /// <summary>화면 위쪽 가운데의 알림. fx.Value 가 새 레벨이고 이전 레벨(Value - 1)에서 새 레벨로 숫자가 넘어간다.</summary>
        public void Banner(IGfx g, ViewEffect fx, ViewState v, long now)
        {
            float p = fx.Progress(now), ba = LevelUpTimeline.BannerAlpha(p);
            if (ba <= 0.001f) return;
            float W = v.Width, Hh = v.Height, cx = W / 2f, cy = Hh * 0.27f - p * 8f;

            // 화면 전체 섬광 + 가장자리 금빛 번짐
            float fl = LevelUpTimeline.Flash(p);
            if (fl > 0f) g.FillRectangle(_res.Brush(A(fl, 120f), 255, 244, 205), 0, 0, W, Hh);
            float vg = LevelUpTimeline.Vignette(p);
            if (vg > 0.01f)
            {
                int va = A(vg, 120f); float t = Hh * 0.22f, sd = W * 0.14f;
                Color c0 = Color.FromArgb(va, 255, 214, 110), c1 = Color.FromArgb(0, 255, 214, 110);
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(0, 0, W, t), c0, c1, 90f)) g.FillRectangle(b, 0, 0, W, t);
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(0, Hh - t, W, t), c1, c0, 90f)) g.FillRectangle(b, 0, Hh - t, W, t);
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(0, 0, sd, Hh), c0, c1, 0f)) g.FillRectangle(b, 0, 0, sd, Hh);
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(W - sd, 0, sd, Hh), c1, c0, 0f)) g.FillRectangle(b, W - sd, 0, sd, Hh);
            }

            // 가로 띠: 가운데가 진하고 양끝이 투명하다. 위아래에 금빛 가는 선.
            float bandH = 170f * LevelUpTimeline.EaseOut(p / 0.14f);
            if (bandH > 2f)
            {
                RectangleF br = new RectangleF(0, cy + 22f - bandH / 2f, W, bandH);
                using (LinearGradientBrush b = new LinearGradientBrush(br, Color.Transparent, Color.Transparent, 0f))
                {
                    ColorBlend cb = new ColorBlend(5);
                    cb.Positions = new float[] { 0f, 0.18f, 0.5f, 0.82f, 1f };
                    cb.Colors = new Color[] { Color.FromArgb(0, 12, 10, 4), Color.FromArgb(A(ba, 120f), 12, 10, 4), Color.FromArgb(A(ba, 150f), 12, 10, 4), Color.FromArgb(A(ba, 120f), 12, 10, 4), Color.FromArgb(0, 12, 10, 4) };
                    b.InterpolationColors = cb; g.FillRectangle(b, br);
                }
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(0, br.Top, W, 2f), Color.Transparent, Color.Transparent, 0f))
                {
                    ColorBlend cb = new ColorBlend(3); cb.Positions = new float[] { 0f, 0.5f, 1f };
                    cb.Colors = new Color[] { Color.FromArgb(0, 255, 226, 130), Color.FromArgb(A(ba, 230f), 255, 236, 160), Color.FromArgb(0, 255, 226, 130) };
                    b.InterpolationColors = cb; g.FillRectangle(b, 0, br.Top, W, 2f); g.FillRectangle(b, 0, br.Bottom - 2f, W, 2f);
                }
            }

            // 돌아가는 햇살(엠블럼 뒤)
            float ex = cx, ey = cy + 62f, sun = LevelUpTimeline.EaseOut(p / 0.2f);
            if (sun > 0.01f)
            {
                const int Rays = 16; float len = 190f * sun, spin = p * 0.9f;
                for (int k = 0; k < Rays; ++k)
                {
                    float ang = spin + k * 6.2831853f / Rays, half = 0.05f;
                    g.FillPolygon(_res.Brush(A(ba, (k & 1) == 0 ? 52f : 30f), 255, 226, 130), new PointF[] { new PointF(ex, ey), new PointF(ex + Cos(ang - half) * len, ey + Sin(ang - half) * len * 0.55f), new PointF(ex + Cos(ang + half) * len, ey + Sin(ang + half) * len * 0.55f) });
                }
                for (int k = 0; k < 4; ++k) { float rr = 72f - k * 14f; g.FillEllipse(_res.Brush(A(ba * sun, 22f), 255, 232, 150), ex - rr, ey - rr * 0.8f, rr * 2, rr * 1.6f); }
            }

            // 글자: 커졌다 내려앉는다. 짙은 금색 그림자 -> 밝은 금색 -> 스치는 번쩍임.
            string title = fx.Text ?? "LEVEL UP!";
            GfxState gs = g.Save();
            g.TranslateTransform(cx, cy - 4f);
            float pop = LevelUpTimeline.Pop(p); g.ScaleTransform(pop, pop);
            int ta = A(ba, 255f);
            _res.OutlinedText(g, title, _res.Huge, Color.FromArgb(ta, 214, 140, 30), 0f, 3f, _center);
            _res.OutlinedText(g, title, _res.Huge, Color.FromArgb(ta, 255, 214, 90), 0f, 1f, _center);
            _res.OutlinedText(g, title, _res.Huge, Color.FromArgb(ta, 255, 244, 184), 0f, -1f, _center);
            float sh = Sin(p * 24f);
            if (p < 0.55f && sh > 0f) _res.OutlinedText(g, title, _res.Huge, Color.FromArgb(A(ba * sh, 140f), 255, 255, 255), 0f, -1f, _center);
            g.Restore(gs);

            // 엠블럼: 어두운 원판 + 금테 + 보석 여덟 개 + 숫자(이전 -> 새 레벨)
            float R = 31f * LevelUpTimeline.EaseOut(Math.Min(1f, p / 0.12f));
            if (R > 3f)
            {
                g.FillEllipse(_res.Brush(A(ba, 230f), 14, 12, 8), ex - R, ey - R, R * 2, R * 2);
                g.DrawEllipse(_res.Pen(A(ba, 255f), 244, 200, 90, 3f), ex - R, ey - R, R * 2, R * 2);
                g.DrawEllipse(_res.Pen(A(ba, 160f), 255, 236, 170, 1.2f), ex - R + 5f, ey - R + 5f, R * 2 - 10f, R * 2 - 10f);
                for (int k = 0; k < 8; ++k)
                {
                    float ang = p * 1.5f + k * (float)Math.PI / 4f, d = (k & 1) == 0 ? 4.2f : 2.8f, gx = ex + Cos(ang) * (R + 7f), gy = ey + Sin(ang) * (R + 7f);
                    g.FillPolygon(_res.Brush(A(ba, 240f), 255, 244, 190), new PointF[] { new PointF(gx, gy - d), new PointF(gx + d, gy), new PointF(gx, gy + d), new PointF(gx - d, gy) });
                }
                GfxState cs = g.Save();
                using (GraphicsPath clip = P.EllipsePath(ex, ey, R - 3f, R - 3f)) g.SetClip(clip, CombineMode.Intersect);
                float roll = fx.Value > 1 ? LevelUpTimeline.NumberRoll(p) : 1f;
                if (roll < 1f) _res.OutlinedText(g, (fx.Value - 1).ToString(), _res.Big, Color.FromArgb(A(ba * (1f - roll), 255f), 200, 190, 160), ex, ey + 3f - roll * 26f, _center);
                _res.OutlinedText(g, fx.Value.ToString(), _res.Big, Color.FromArgb(A(ba * roll, 255f), 255, 250, 225), ex, ey + 3f + (1f - roll) * 26f, _center);
                g.Restore(cs);
                _res.OutlinedText(g, "LV", _res.Small, Color.FromArgb(A(ba, 255f), 244, 200, 90), ex, ey - R - 13f, _center);
            }

            // 양옆 장식선: 끝으로 갈수록 옅어지고 끝에 마름모와 별
            float ow = (150f + 60f * LevelUpTimeline.EaseOut(p / 0.25f));
            for (int s = -1; s <= 1; s += 2)
            {
                float x0 = ex + s * (R + 22f), x1 = ex + s * (R + 22f + ow);
                RectangleF lr = new RectangleF(Math.Min(x0, x1), ey - 1f, Math.Abs(x1 - x0), 2f);
                using (LinearGradientBrush b = new LinearGradientBrush(lr, Color.Transparent, Color.Transparent, 0f))
                {
                    ColorBlend cb = new ColorBlend(2); cb.Positions = new float[] { 0f, 1f };
                    cb.Colors = s < 0 ? new Color[] { Color.FromArgb(0, 255, 226, 130), Color.FromArgb(A(ba, 230f), 255, 236, 160) } : new Color[] { Color.FromArgb(A(ba, 230f), 255, 236, 160), Color.FromArgb(0, 255, 226, 130) };
                    b.InterpolationColors = cb; g.FillRectangle(b, lr);
                }
                float d = 5f; float gx = ex + s * (R + 18f);
                g.FillPolygon(_res.Brush(A(ba, 240f), 255, 244, 190), new PointF[] { new PointF(gx, ey - d), new PointF(gx + d, ey), new PointF(gx, ey + d), new PointF(gx - d, ey) });
            }

            // 글자와 엠블럼 둘레에서 깜박이는 별
            for (int k = 0; k < 12; ++k)
            {
                float tw = Sin(p * 18f + k * 2.1f) * 0.5f + 0.5f;
                float ox = (H(fx, k + 700) - 0.5f) * 360f, oy = (H(fx, k + 800) - 0.5f) * 120f - 6f, sr = 3f + 5f * H(fx, k + 900);
                Star(g, cx + ox, cy + 30f + oy, sr * (0.5f + tw), A(ba * tw, 230f), 255, 240, 180, 0f);
            }

            // 보조 문구
            float sa = LevelUpTimeline.SmoothStep(0.2f, 0.32f, p) * ba;
            if (sa > 0.01f) _res.OutlinedText(g, "능력치가 올랐습니다", _res.Normal, Color.FromArgb(A(sa, 255f), 255, 244, 210), cx, ey + R + 24f, _center);
        }
    }
}
