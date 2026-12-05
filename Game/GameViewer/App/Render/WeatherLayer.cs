//***************************************************************************
// WeatherLayer.cs : 날씨와 낮밤. 비(깊이가 다른 세 겹 빗줄기, 튀는 물방울, 바닥 안개), 눈(세 겹 눈송이, 눈보라), 모래바람, 안개, 번개(하늘 번쩍임 + 갈라지는 번개 줄기),
//                   해질녘/밤 색조(하늘에서 땅으로 번지는 그라데이션)와 가장자리 어두움.
// 값은 Core 의 WeatherRules 가 정하고 여기서는 그리기만 한다. 전부 시간의 함수라 상태가 없고 프레임마다 메모리를 잡지 않는다.
// 화면 좌표로 HUD 보다 아래에 그린다(HUD 가독성은 그대로).
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core.Logic;
using GameViewer.Core.World;

namespace GameViewer.App.Render
{
    public sealed class WeatherLayer
    {
        private readonly Resources _res;
        public WeatherLayer(Resources res) { _res = res; }

        public WeatherState Last;
        private readonly PointF[] _lightningPoints = new PointF[11];
        private readonly PointF[] _lightningBranch = new PointF[5];

        private static float Sin(double x) { return (float)Math.Sin(x); }
        private static int A(float a) { return Resources.Clamp((int)a); }
        private static float Hash(int i, int s) { return Noise.Hash01(i, s * 7 + 3, 0x5Bu); }
        private static float Saturate(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }

        /// <summary>한 번에 그릴 입자 수의 기준(화질별).</summary>
        private static int Budget(GfxQuality q, int low, int med, int high) { return q == GfxQuality.High ? high : (q == GfxQuality.Medium ? med : low); }

        public void Draw(IGfx g, ViewState v, long now, MapKind kind, uint zone, bool screenFx)
        {
            WeatherState w = WeatherRules.At(kind, zone, now);
            Last = w;
            if (!w.Any) return;
            int W = v.Width, H = v.Height;
            GfxQuality q = v.Settings.Quality;

            DrawTimeOfDay(g, W, H, w);
            if (w.Fog > 0.01f) DrawFog(g, W, H, now, kind, w.Fog * (zone == 2 ? 0.48f : 0.75f));
            if (w.Dust > 0.01f) DrawDust(g, W, H, now, q, w.Dust * (zone == 2 ? 0.40f : 1f));
            if (w.Rain > 0.01f)
            {
                DrawOvercast(g, W, H, w.Rain, w.Storm);
                DrawRain(g, W, H, now, q, w.Rain, w.Storm);
            }
            if (w.Snow > 0.01f) DrawSnow(g, W, H, now, q, w.Snow);
            float lt = screenFx ? WeatherRules.Lightning(w.Storm, zone, now) : 0f;
            if (lt > 0.01f) DrawLightning(g, W, H, now, zone, lt);

            // 가장자리가 어두워지는 정도: 밤/비/폭풍/모래바람이 짙을수록 시야가 좁아 보인다
            float edge = Math.Max(Math.Max(w.Night * 0.75f, w.Rain * 0.5f + w.Storm * 0.3f), Math.Max(w.Dust * 0.6f, w.Snow * 0.3f));
            if (q != GfxQuality.Low && edge > 0.02f)
            {
                Color tint = w.Dust > w.Rain && w.Dust > w.Night ? Color.FromArgb(70, 40, 12) : (w.Night >= w.Rain ? Color.FromArgb(2, 6, 28) : Color.FromArgb(8, 12, 22));
                DrawVignette(g, W, H, tint, edge * 82f);
            }
        }

        // ------------------------------------------------------------------ 도우미

        private void VGrad(IGfx g, float x, float y, float w, float h, Color top, Color bottom)
        {
            if (w <= 0f || h <= 0f || (top.A == 0 && bottom.A == 0)) return;
            using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(x, y - 1f, w, h + 2f), top, bottom, 90f)) g.FillRectangle(b, x, y, w, h);
        }

        private void HGrad(IGfx g, float x, float y, float w, float h, Color left, Color right)
        {
            if (w <= 0f || h <= 0f || (left.A == 0 && right.A == 0)) return;
            using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(x - 1f, y, w + 2f, h), left, right, 0f)) g.FillRectangle(b, x, y, w, h);
        }

        /// <summary>네 가장자리에서 안쪽으로 옅어지는 어둠.</summary>
        private void DrawVignette(IGfx g, int W, int H, Color c, float alpha)
        {
            Color c0 = Color.FromArgb(A(alpha), c), c1 = Color.FromArgb(0, c);
            float t = H * 0.2f, s = W * 0.14f;
            VGrad(g, 0, 0, W, t, c0, c1); VGrad(g, 0, H - t, W, t, c1, c0);
            HGrad(g, 0, 0, s, H, c0, c1); HGrad(g, W - s, 0, s, H, c1, c0);
        }

        /// <summary>부드러운 덩어리: 겹친 세 타원으로 가장자리를 풀어 준다.</summary>
        private void Puff(IGfx g, Color c, float cx, float cy, float rx, float ry, float alpha)
        {
            for (int k = 0; k < 3; ++k)
            {
                float s = 1f - k * 0.28f;
                g.FillEllipse(_res.Brush(Color.FromArgb(A(alpha * (0.34f + 0.3f * k)), c)), cx - rx * s, cy - ry * s, rx * s * 2f, ry * s * 2f);
            }
        }

        // ------------------------------------------------------------------ 낮밤

        private void DrawTimeOfDay(IGfx g, int W, int H, WeatherState w)
        {
            if (w.Night > 0.01f)
            {
                VGrad(g, 0, 0, W, H, Color.FromArgb(A(88 * w.Night), 12, 22, 48), Color.FromArgb(A(56 * w.Night), 24, 38, 62));       // 하늘 쪽이 더 깊은 남색
                g.FillRectangle(_res.Brush(A(4 * w.Night), 100, 135, 210), 0, 0, W, H);                                              // 달빛 같은 푸른 기운
            }
            if (w.Dusk > 0.01f)
            {
                VGrad(g, 0, 0, W, H, Color.FromArgb(A(24 * w.Dusk), 125, 90, 125), Color.FromArgb(A(36 * w.Dusk), 255, 180, 110));     // 위는 보랏빛, 아래(지평선 쪽)는 주황
            }
        }

        // ------------------------------------------------------------------ 안개

        private static Color FogColor(MapKind k)
        {
            switch (k)
            {
                case MapKind.Desert: return Color.FromArgb(214, 176, 110);
                case MapKind.Snow: return Color.FromArgb(226, 236, 248);
                case MapKind.Swamp: return Color.FromArgb(150, 176, 140);
                case MapKind.Ruins: return Color.FromArgb(176, 176, 186);
                default: return Color.FromArgb(206, 216, 222);
            }
        }

        private void DrawFog(IGfx g, int W, int H, long now, MapKind kind, float fog)
        {
            Color c = FogColor(kind);
            VGrad(g, 0, 0, W, H, Color.FromArgb(A(18 * fog), c), Color.FromArgb(A(52 * fog), c));            // 아래로 갈수록 짙다
            // 천천히 흘러가는 안개 덩어리: 위층은 느리고 옅고 높으며, 아래층은 빠르고 짙고 낮다
            for (int i = 0; i < 8; ++i)
            {
                float depth = i / 7f;
                float ph = (now / (64000f - depth * 30000f) + i * 0.37f) % 1f;
                float cx = -W * 0.35f + ph * W * 1.7f;
                float cy = H * (0.34f + 0.52f * depth) + Sin(now / 4300.0 + i * 1.9) * H * 0.025f;
                float rx = W * (0.30f + 0.06f * (i % 3)) * (0.9f + 0.3f * depth), ry = H * (0.10f + 0.07f * depth);
                float a = 48f * fog * (0.45f + 0.55f * depth) * (0.75f + 0.25f * Sin(now / 3100.0 + i));
                Puff(g, c, cx, cy, rx, ry, a);
            }
        }

        // ------------------------------------------------------------------ 모래바람

        private void DrawDust(IGfx g, int W, int H, long now, GfxQuality q, float dust)
        {
            VGrad(g, 0, 0, W, H, Color.FromArgb(A(26 * dust), 190, 140, 80), Color.FromArgb(A(96 * dust), 214, 168, 98));
            // 휘몰아치는 모래 덩어리
            for (int i = 0; i < 6; ++i)
            {
                float sp = 24000f - i * 2200f, ph = (now / sp + i * 0.31f) % 1f;
                float cx = -W * 0.3f + ph * W * 1.6f, cy = H * (0.25f + 0.13f * i) + Sin(now / 1900.0 + i * 1.3) * H * 0.03f;
                Puff(g, Color.FromArgb(206, 160, 90), cx, cy, W * (0.34f + 0.05f * (i % 2)), H * 0.1f, 70f * dust);
            }
            // 바람에 날리는 가는 모래 줄기와 알갱이
            int n = (int)(Budget(q, 24, 56, 110) * (0.4f + 0.6f * dust) * (1f + dust));
            for (int i = 0; i < n; ++i)
            {
                float sp = 650f + 750f * Hash(i, 1) + 500f * dust;
                float x = (now * sp / 1000f + Hash(i, 2) * (W + 400f)) % (W + 400f) - 200f;
                float y = Hash(i, 3) * H + Sin(now / 700.0 + i) * 6f;
                float len = 50f + 130f * Hash(i, 4);
                int al = A((30f + 70f * Hash(i, 5)) * dust);
                g.DrawLine(_res.Pen(al, 236, 200, 130, 1f + 1.3f * Hash(i, 6)), x, y, x - len, y - len * 0.06f);
                if ((i & 3) == 0) g.FillEllipse(_res.Brush(A(150 * dust), 232, 196, 124), x, y, 2.2f, 2.2f);
            }
        }

        // ------------------------------------------------------------------ 비

        /// <summary>비구름: 하늘 쪽이 어둡고 전체가 푸르게 가라앉는다. 바닥에는 물안개가 낀다.</summary>
        private void DrawOvercast(IGfx g, int W, int H, float rain, float storm)
        {
            g.FillRectangle(_res.Brush(A(30 * rain + 24 * storm), 24, 34, 54), 0, 0, W, H);
            VGrad(g, 0, 0, W, H * 0.6f, Color.FromArgb(A(120 * rain + 50 * storm), 16, 22, 36), Color.FromArgb(0, 16, 22, 36));
            VGrad(g, 0, H * 0.78f, W, H * 0.22f, Color.FromArgb(0, 150, 170, 190), Color.FromArgb(A(50 * rain), 150, 170, 190));
        }

        private void DrawRain(IGfx g, int W, int H, long now, GfxQuality q, float rain, float storm)
        {
            int n = (int)(Budget(q, 48, 120, 200) * (0.35f + 0.65f * rain) * (1f + 0.5f * storm));
            float gust = 1f + 0.28f * Sin(now / 2300.0) + 0.14f * Sin(now / 870.0 + 1.0);               // 바람이 세졌다 약해졌다
            float slant = (0.20f + 0.14f * storm) * gust;
            float baseLen = 18f + 12f * rain + 10f * storm;
            for (int i = 0; i < n; ++i)
            {
                int m = i % 10, layer = m < 5 ? 0 : (m < 9 ? 1 : 2);                                      // 먼 것 5 : 중간 4 : 가까운 것 1
                float sp = (900f + (i % 5) * 140f + 400f * storm) * (layer == 0 ? 0.7f : (layer == 1 ? 1f : 1.4f));
                float len = baseLen * (layer == 0 ? 0.55f : (layer == 1 ? 1f : 1.7f));
                float wd = layer == 0 ? 1f : (layer == 1 ? 1.5f : 2.4f);
                float al = (layer == 0 ? 0.42f : (layer == 1 ? 0.75f : 1f)) * (0.55f + 0.45f * rain);
                float ph = ((now * sp / 1000f / (H + 60f)) + Hash(i, 11)) % 1f;
                float y = ph * (H + 60f) - 30f;
                float x = Hash(i, 12) * (W + 160f) - 80f - slant * y * 0.4f;
                float hx = x - slant * len, hy = y + len;                                                  // 머리(아래 끝)
                if (Math.Max(x, hx) < 0 || Math.Min(x, hx) > W || y > H || hy < 0) continue;
                g.DrawLine(_res.Pen(A(120f * al), 190, 208, 232, wd), x, y, hx, hy);                        // 꼬리는 옅게
                if (q != GfxQuality.Low || layer != 0) g.DrawLine(_res.Pen(A(235f * al), 226, 238, 252, wd), x + (hx - x) * 0.55f, y + (hy - y) * 0.55f, hx, hy);   // 머리는 밝게
            }
            // 바닥에 닿아 퍼지는 물결과 튀어 오르는 물방울
            int sp2 = n / 4;
            for (int i = 0; i < sp2; ++i)
            {
                float ph = ((now / 520f) + Hash(i, 21) * 3f) % 1f;
                if (ph > 0.62f) continue;
                float u = ph / 0.62f;
                int cyc = (int)(now / 520) % 7;
                float x = Noise.Hash01(i + cyc * 31, 2, 14) * W, y = H * (0.5f + 0.5f * Noise.Hash01(i, 7, 15));
                float r = 2f + 8f * u, depth = (y / H - 0.5f) * 2f;                                         // 아래쪽(가까운 곳)일수록 크다
                r *= 0.7f + 0.6f * depth;
                g.DrawEllipse(_res.Pen(A(130f * (1f - u)), 214, 228, 248, 1.1f), x - r, y - r * 0.32f, r * 2, r * 0.64f);
                if (u < 0.45f && depth > 0.2f)
                    for (int d = 0; d < 3; ++d)
                    {
                        float dir = (d - 1) * 0.9f, up = 11f * u * (1f - u) * 4f;
                        g.FillEllipse(_res.Brush(A(200f * (1f - u * 1.6f)), 226, 238, 252), x + dir * 9f * u - 1f, y - up - 1f, 2f, 2f);
                    }
            }
        }

        // ------------------------------------------------------------------ 번개

        private void DrawLightning(IGfx g, int W, int H, long now, uint zone, float lt)
        {
            g.FillRectangle(_res.Brush(A(46f * lt), 235, 240, 255), 0, 0, W, H);
            VGrad(g, 0, 0, W, H * 0.75f, Color.FromArgb(A(190f * lt), 226, 232, 255), Color.FromArgb(0, 226, 232, 255));        // 하늘이 번쩍인다
            if (lt < 0.3f) return;
            // 갈라지는 번개 줄기: 번쩍이는 한 번(6초 구간)마다 같은 모양
            int win = (int)(now / 6000);
            float bx = W * (0.15f + 0.7f * Noise.Hash01(win, (int)zone, 21u)), by = 0f, bottom = H * (0.42f + 0.2f * Noise.Hash01(win, (int)zone, 22u));
            int segs = 10; float sy = bottom / segs;
            PointF[] pts = _lightningPoints; pts[0] = new PointF(bx, by);
            float x = bx;
            for (int i = 1; i <= segs; ++i)
            {
                x += (Noise.Hash01(win * 17 + i, (int)zone, 23u) - 0.5f) * 90f;
                pts[i] = new PointF(x, i * sy);
            }
            float a = Saturate(lt * 1.3f);
            g.DrawLines(_res.Pen(A(60f * a), 190, 205, 255, 12f), pts);
            g.DrawLines(_res.Pen(A(150f * a), 214, 224, 255, 5f), pts);
            g.DrawLines(_res.Pen(A(255f * a), 255, 255, 255, 1.8f), pts);
            int bi = 4 + (win % 3);                                                                        // 가지: 줄기 중간에서 비스듬히 갈라진다
            float dir = Noise.Hash01(win, (int)zone, 24u) < 0.5f ? -1f : 1f;
            PointF[] br = _lightningBranch; br[0] = pts[bi];
            for (int i = 1; i < 5; ++i) br[i] = new PointF(br[i - 1].X + dir * (22f + 20f * Noise.Hash01(win + i, bi, 25u)), br[i - 1].Y + sy * 0.8f);
            g.DrawLines(_res.Pen(A(120f * a), 214, 224, 255, 3.5f), br);
            g.DrawLines(_res.Pen(A(240f * a), 255, 255, 255, 1.2f), br);
        }

        // ------------------------------------------------------------------ 눈

        private void DrawSnow(IGfx g, int W, int H, long now, GfxQuality q, float snow)
        {
            float blizzard = LevelUpTimeline.SmoothStep(0.72f, 1f, snow);
            float gust = 1f + 0.3f * Sin(now / 2700.0) + 0.12f * Sin(now / 1100.0 + 2.0);
            float wind = (0.12f + 0.95f * blizzard) * gust;
            g.FillRectangle(_res.Brush(A(30 * snow + 40 * blizzard), 226, 236, 250), 0, 0, W, H);
            VGrad(g, 0, H * 0.7f, W, H * 0.3f, Color.FromArgb(0, 240, 246, 255), Color.FromArgb(A(72 * snow), 240, 246, 255));
            if (blizzard > 0.2f)                                                                           // 눈보라: 옆으로 휩쓰는 하얀 안개
                for (int i = 0; i < 4; ++i)
                {
                    float ph = (now / (9000f - i * 1200f) + i * 0.27f) % 1f;
                    Puff(g, Color.FromArgb(236, 242, 252), -W * 0.3f + ph * W * 1.6f, H * (0.3f + 0.17f * i), W * 0.36f, H * 0.08f, 90f * blizzard);
                }
            int n = (int)(Budget(q, 46, 100, 180) * (0.4f + 0.6f * snow) * (1f + 0.6f * blizzard));
            for (int i = 0; i < n; ++i)
            {
                int m = i % 8, layer = m < 4 ? 0 : (m < 7 ? 1 : 2);                                       // 먼 것 4 : 중간 3 : 가까운 것 1
                float size = layer == 0 ? 1.5f + Hash(i, 31) : (layer == 1 ? 2.4f + 1.4f * Hash(i, 31) : 4.2f + 2.6f * Hash(i, 31));
                float fall = (layer == 0 ? 36f : (layer == 1 ? 74f : 130f)) * (0.8f + 0.4f * Hash(i, 32)) * (1f + 0.9f * blizzard);
                float ph = ((now * fall / 1000f / (H + 40f)) + Hash(i, 33)) % 1f;
                float y = ph * (H + 40f) - 20f;
                float amp = layer == 0 ? 10f : (layer == 1 ? 20f : 34f);
                float sway = Sin(now / 1000.0 * (0.7 + 0.9 * Hash(i, 34)) + Hash(i, 35) * 6.283) * amp;
                float x = Hash(i, 36) * (W + 240f) - 120f + sway + wind * y * 0.5f;
                int al = A((layer == 0 ? 140f : (layer == 1 ? 200f : 235f)) * (0.55f + 0.45f * snow));
                if (blizzard > 0.35f && layer > 0)                                                         // 눈보라는 가로로 긁히듯 날린다
                    g.DrawLine(_res.Pen(A(al * 0.6f), 240, 246, 255, size * 0.8f), x, y, x - wind * size * 14f, y - size * 2f);
                if (layer == 2) g.FillEllipse(_res.Brush(A(al * 0.22f), 240, 246, 255), x - size * 1.7f, y - size * 1.7f, size * 3.4f, size * 3.4f);   // 가까운 눈송이는 흐릿하게 번진다
                g.FillEllipse(_res.Brush(al, 248, 251, 255), x - size / 2f, y - size / 2f, size, size);
            }
        }
    }
}
