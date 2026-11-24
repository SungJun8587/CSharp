//***************************************************************************
// PetAttackFx.cs : 판다 공격 장면 연출. 웅크리기 -> 구르기 -> 쿵 -> 튕김 -> 어질어질 단계마다 판다 색(단계 강조색)으로 그린다.
//   Windup  바닥에 도는 마법진과 안쪽으로 모이는 빛 알갱이, 몸에 차오르는 빛
//   Roll    바닥에 남는 끝이 가늘어지는 궤적 리본, 앞에서 뒤로 흐르는 속도선, 몸을 감싼 혜성 빛, 흩날리는 대나무 잎
//   Bump    충격 지점의 섬광, 별빛, 방사 선, 중력 불꽃, 별/잎 조각, 바닥에 퍼지는 충격 고리와 갈라짐, 판다 발바닥 자국
//   Dizzy   머리 위를 도는 별
// 상태를 두지 않는다: PetFollow 가 내는 PetLook(단계, 진행, 충격 후 시간, 출발/충격 지점)과 해시 난수만으로 매 프레임 같은 모습을 계산한다.
// Ground 는 몸보다 먼저(바닥 층), Air 는 모든 엔티티 위에(공중 층) 부른다. 부딪힌 몬스터에 가려지지 않게 충격 연출은 공중 층에 있다.
//***************************************************************************
using System;
using System.Drawing;
using GameViewer.Core.Logic;
using Core.Gfx;

namespace GameViewer.App.Render
{
    public sealed class PetAttackFx
    {
        private readonly Resources _res;
        private readonly EffectRenderer _fx;
        private const float TwoPi = 6.2831853f;
        private const float ImpactDur = 560f;            // 충격 섬광/불꽃 길이(ms)
        private const float DecalDur = 900f;             // 바닥 발바닥 자국/갈라짐 길이(ms)
        private readonly PointF[] _star = new PointF[10];
        private readonly PointF[] _quad = new PointF[4];
        private readonly PointF[] _ribbon = new PointF[24];

        public PetAttackFx(Resources res, EffectRenderer fx) { _res = res; _fx = fx; }

        // ------------------------------------------------------------------ 도구

        private static Color Cc(int rgb, int a) { return Color.FromArgb(a < 0 ? 0 : (a > 255 ? 255 : a), (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        private static int QA(int a) { return Math.Max(0, Math.Min(255, (a + 8) & ~15)); }         // 알파를 16 단계로 묶어 펜/붓 캐시가 불어나지 않게 한다
        private Pen Pn(int rgb, int a, float width) { return _res.Pen(Cc(rgb, QA(a)), (float)Math.Round(Math.Max(0.5f, width) * 2f) / 2f); }
        private SolidBrush Br(int rgb, int a) { return _res.Brush(Cc(rgb, QA(a))); }
        private static float Clamp01(float v) { return Mx.Clamp01(v); }
        private static float Ease(float p) { return Mx.Ease(p); }
        private static float Sm(float f) { f = Clamp01(f); return f * f * (3f - 2f * f); }
        private static int Mix(int a, int b, float t) { return Mx.MixRgb(a, b, t); }
        private static float Rn(int sd, int i) { return Noise.Hash01(i * 7 + sd, i + (sd >> 3), 0x6Du); }
        private void Glow(IGfx g, int rgb, float cx, float cy, float rx, float ry, float k) { _fx.Glow(g, Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255), cx, cy, rx, ry, k); }
        private static int SeedOf(PetLook l) { return ((int)(l.FromX * 7f) * 31) ^ ((int)(l.FromY * 13f) * 17); }

        /// <summary>네 갈래 빛줄기 별(대각 두 줄은 약하게).</summary>
        private void Star4(IGfx g, int rgb, int a, float cx, float cy, float r, float rot, float w)
        {
            float c = (float)Math.Cos(rot), s = (float)Math.Sin(rot);
            Pen p = Pn(rgb, a, w);
            g.DrawLine(p, cx - c * r, cy - s * r, cx + c * r, cy + s * r);
            g.DrawLine(p, cx + s * r, cy - c * r, cx - s * r, cy + c * r);
            float d = r * 0.55f, c2 = (float)Math.Cos(rot + 0.785f), s2 = (float)Math.Sin(rot + 0.785f);
            Pen q = Pn(rgb, a / 2, Math.Max(0.5f, w - 1f));
            g.DrawLine(q, cx - c2 * d, cy - s2 * d, cx + c2 * d, cy + s2 * d);
            g.DrawLine(q, cx + s2 * d, cy - c2 * d, cx - s2 * d, cy + c2 * d);
        }

        /// <summary>꽉 찬 오각별(어질어질 별, 튀는 별 조각).</summary>
        private void Star5(IGfx g, int rgb, int a, float cx, float cy, float r, float rot)
        {
            for (int i = 0; i < 10; ++i)
            {
                float ang = rot + i * 0.62831853f - 1.5707963f, rr = (i & 1) == 0 ? r : r * 0.46f;
                _star[i] = new PointF(cx + (float)Math.Cos(ang) * rr, cy + (float)Math.Sin(ang) * rr);
            }
            g.FillPolygon(Br(rgb, a), _star);
        }

        /// <summary>대나무 잎: 길쭉한 마름모를 돌려 그린다.</summary>
        private void Leaf(IGfx g, int rgb, int a, float cx, float cy, float len, float rot)
        {
            float c = (float)Math.Cos(rot), s = (float)Math.Sin(rot), w = len * 0.32f;
            _quad[0] = new PointF(cx - c * len, cy - s * len);
            _quad[1] = new PointF(cx - s * w, cy + c * w);
            _quad[2] = new PointF(cx + c * len, cy + s * len);
            _quad[3] = new PointF(cx + s * w, cy - c * w);
            g.FillPolygon(Br(rgb, a), _quad);
        }

        // ------------------------------------------------------------------ 바닥 층

        /// <summary>몸보다 아래에 깔리는 것: 마법진, 구르는 궤적, 충격 고리/갈라짐/발바닥 자국.</summary>
        public void Ground(IGfx g, ViewState v, PetLook l, int tier, long now)
        {
            if (l.Phase == PetPhase.None) return;
            bool loc = v.BeginLocal(l.X, l.Y);
            try
            {
                int acc = PetView.AccentOf(tier) & 0xFFFFFF, lite = Mix(acc, 0xFFFFFF, 0.55f), dark = Mix(acc, 0x000000, 0.55f);
                int sd = SeedOf(l);
                float sx = v.ToScreenX(l.X), sy = v.ToScreenY(l.Y);
                Circle(g, v, l, acc, lite, sx, sy);
                Trail(g, v, l, acc, lite, sx, sy);
                if (l.ImpactMs >= 0f && l.ImpactMs < DecalDur) Decal(g, v, l, acc, lite, dark, sd);
            }
            catch (Exception) { /* 연출 오류는 무시한다 */ }
            finally { if (loc) v.EndLocal(); }
        }

        /// <summary>웅크릴 때 발밑에서 도는 마법진(굴러가기 시작하면 빠르게 사라진다).</summary>
        private void Circle(IGfx g, ViewState v, PetLook l, int acc, int lite, float sx, float sy)
        {
            float ci = l.Phase == PetPhase.Windup ? Sm(l.PhaseT * 1.4f) : l.Phase == PetPhase.Roll ? Clamp01(1f - l.PhaseT * 5f) : 0f;
            if (ci <= 0.02f) return;
            float rx = v.Px(1.75f) * (0.78f + 0.22f * ci), ry = rx * 0.5f;
            Glow(g, acc, sx, sy, rx * 1.3f, ry * 1.5f, 0.75f * ci);
            g.DrawEllipse(Pn(acc, (int)(210 * ci), 3f), sx - rx, sy - ry, rx * 2f, ry * 2f);
            g.DrawEllipse(Pn(lite, (int)(170 * ci), 1.5f), sx - rx * 0.66f, sy - ry * 0.66f, rx * 1.32f, ry * 1.32f);
            float spin = l.SceneMs * 0.0042f;
            for (int k = 0; k < 8; ++k)                                  // 도는 눈금
            {
                float a = spin + k * TwoPi / 8f, c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                g.DrawLine(Pn(lite, (int)(220 * ci), 2f), sx + c * rx * 0.80f, sy + s * ry * 0.80f, sx + c * rx * 1.02f, sy + s * ry * 1.02f);
            }
            for (int k = 0; k < 3; ++k)                                  // 안쪽에서 반대로 도는 삼각 문양
            {
                float a0 = -spin * 1.4f + k * TwoPi / 3f, a1 = a0 + TwoPi / 3f;
                g.DrawLine(Pn(acc, (int)(190 * ci), 2f), sx + (float)Math.Cos(a0) * rx * 0.58f, sy + (float)Math.Sin(a0) * ry * 0.58f, sx + (float)Math.Cos(a1) * rx * 0.58f, sy + (float)Math.Sin(a1) * ry * 0.58f);
            }
        }

        /// <summary>굴러온 길에 남는 리본: 몸 쪽이 굵고 꼬리 쪽이 가늘다. 부딪힌 뒤에 짧게 사라진다.</summary>
        private void Trail(IGfx g, ViewState v, PetLook l, int acc, int lite, float sx, float sy)
        {
            float fade = l.Phase == PetPhase.Roll ? 0.45f + 0.55f * l.Speed : l.Phase == PetPhase.Bump ? 1f - l.PhaseT : 0f;
            if (fade <= 0.03f) return;
            float tx = v.ToScreenX(l.FromX), ty = v.ToScreenY(l.FromY);
            float dx = sx - tx, dy = sy - ty, len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 6f) return;
            float maxLen = v.Px(5.5f);
            if (len > maxLen) { tx = sx - dx / len * maxLen; ty = sy - dy / len * maxLen; len = maxLen; dx = sx - tx; dy = sy - ty; }
            float px = -dy / len, py = dx / len, lift = v.Px(0.55f);
            for (int layer = 0; layer < 2; ++layer)
            {
                float w0 = v.Px(layer == 0 ? 0.62f : 0.26f) * (0.7f + 0.3f * fade);
                int n = 10;
                for (int i = 0; i <= n; ++i)
                {
                    float f = i / (float)n, cx = tx + dx * f, cy = ty + dy * f - lift * Math.Min(1f, f * 2f), hw = w0 * f * f;
                    _ribbon[i] = new PointF(cx + px * hw, cy + py * hw);
                    _ribbon[n + 1 + i] = new PointF(cx - px * hw, cy - py * hw);
                }
                // 두 줄을 이어 하나의 다각형으로: 앞쪽 줄 + 뒤쪽 줄을 거꾸로
                PointF[] poly = new PointF[(n + 1) * 2];
                for (int i = 0; i <= n; ++i) { poly[i] = _ribbon[i]; poly[n + 1 + i] = _ribbon[2 * n + 1 - i]; }
                g.FillPolygon(Br(layer == 0 ? acc : lite, (int)((layer == 0 ? 70 : 120) * fade)), poly);
            }
        }

        /// <summary>충격 지점 바닥: 퍼지는 고리 두 겹, 사방으로 갈라지는 금, 판다 발바닥 자국.</summary>
        private void Decal(IGfx g, ViewState v, PetLook l, int acc, int lite, int dark, int sd)
        {
            float tx = v.ToScreenX(l.TargetX), ty = v.ToScreenY(l.TargetY), im = l.ImpactMs;
            float fade = 1f - Clamp01(im / DecalDur);
            // 충격 고리
            for (int k = 0; k < 2; ++k)
            {
                float u = Clamp01((im - k * 90f) / 460f);
                if (u <= 0f || u >= 1f) continue;
                float r = v.Px(0.5f + (k == 0 ? 3.4f : 2.3f) * Ease(u));
                g.DrawEllipse(Pn(k == 0 ? lite : acc, (int)(230 * (1f - u)), 4.5f * (1f - u) + 1f), tx - r, ty - r * 0.5f, r * 2f, r);
            }
            // 갈라짐
            float cr = Ease(Clamp01(im / 170f));
            for (int k = 0; k < 7; ++k)
            {
                float a = k * TwoPi / 7f + Rn(sd, k + 200) * 0.6f, L = v.Px(0.7f + 1.3f * Rn(sd, k + 210)) * cr;
                float x1 = tx + (float)Math.Cos(a) * L * 0.35f, y1 = ty + (float)Math.Sin(a) * L * 0.18f, x2 = tx + (float)Math.Cos(a) * L, y2 = ty + (float)Math.Sin(a) * L * 0.5f;
                float jx = (Rn(sd, k + 220) - 0.5f) * L * 0.25f, jy = (Rn(sd, k + 230) - 0.5f) * L * 0.12f;
                g.DrawLine(Pn(dark, (int)(190 * fade), 2.5f), x1, y1, (x1 + x2) * 0.5f + jx, (y1 + y2) * 0.5f + jy);
                g.DrawLine(Pn(dark, (int)(190 * fade), 1.5f), (x1 + x2) * 0.5f + jx, (y1 + y2) * 0.5f + jy, x2, y2);
            }
            // 발바닥 자국: 커다란 바닥 살 + 발가락 네 개. 쿵 하고 커졌다가 자리 잡는다. 어두운 바닥에서도 보이게 밝은 테두리를 두른다
            float pop = im < 120f ? 0.55f + 0.65f * Ease(im / 120f) : 1.2f - 0.2f * Sm((im - 120f) / 160f);
            float s = v.Px(1.9f) * pop, K = 0.62f;                       // K: 바닥 원근(세로 눌림)
            int pa = (int)(210 * fade);
            if (pa <= 6) return;
            Glow(g, acc, tx, ty, s * 1.45f, s * 0.95f * K, 0.6f * fade);
            float padW = 1.0f * s, padH = 0.78f * s * K, padCy = ty + 0.2f * s * K;
            g.FillEllipse(Br(dark, pa), tx - padW * 0.5f, padCy - padH * 0.5f, padW, padH);
            g.DrawEllipse(Pn(lite, (int)(200 * fade), 2.5f), tx - padW * 0.5f, padCy - padH * 0.5f, padW, padH);
            float[] ox = { -0.66f, -0.24f, 0.24f, 0.66f }, oy = { -0.12f, -0.52f, -0.52f, -0.12f };
            for (int k = 0; k < 4; ++k)
            {
                float cx = tx + ox[k] * s, cy = ty + oy[k] * s * K, w = 0.38f * s, h = 0.48f * s * K;
                g.FillEllipse(Br(dark, pa), cx - w * 0.5f, cy - h * 0.5f, w, h);
                g.DrawEllipse(Pn(lite, (int)(200 * fade), 2.5f), cx - w * 0.5f, cy - h * 0.5f, w, h);
            }
        }

        // ------------------------------------------------------------------ 공중 층

        /// <summary>모든 엔티티 위에 얹는 것: 모이는 빛, 속도선/혜성 빛/잎, 충격 섬광과 불꽃, 어질어질 별.</summary>
        public void Air(IGfx g, ViewState v, PetLook l, int tier, long now)
        {
            if (l.Phase == PetPhase.None) return;
            bool loc = v.BeginLocal(l.X, l.Y);
            try
            {
                int acc = PetView.AccentOf(tier) & 0xFFFFFF, lite = Mix(acc, 0xFFFFFF, 0.55f);
                int sd = SeedOf(l);
                float sx = v.ToScreenX(l.X), sy = v.ToScreenY(l.Y);
                if (l.Phase == PetPhase.Windup) Charge(g, v, l, acc, lite, sx, sy, sd);
                if (l.Phase == PetPhase.Roll) Rush(g, v, l, acc, lite, sx, sy, sd);
                if (l.ImpactMs >= 0f && l.ImpactMs < ImpactDur) Burst(g, v, l, acc, lite, sd);
                Stars(g, v, l, acc, lite, sx, sy);
            }
            catch (Exception) { /* 연출 오류는 무시한다 */ }
            finally { if (loc) v.EndLocal(); }
        }

        /// <summary>웅크릴 때: 안쪽으로 소용돌이치며 모이는 빛 알갱이와 몸에 차오르는 빛.</summary>
        private void Charge(IGfx g, ViewState v, PetLook l, int acc, int lite, float sx, float sy, int sd)
        {
            float f = l.PhaseT, cy = sy - v.Px(0.95f);
            Glow(g, acc, sx, cy, v.Px(1.5f) * (0.5f + 0.7f * f), v.Px(1.5f) * (0.5f + 0.7f * f), 0.85f * f);
            for (int k = 0; k < 10; ++k)
            {
                float u = Clamp01(f * 1.25f - Rn(sd, k + 300) * 0.25f);                    // 알갱이마다 조금씩 다른 때에 모인다
                float R = v.Px(1.9f) * (1f - Ease(u)) + v.Px(0.15f), a = k * TwoPi / 10f + u * 5.2f;
                float px = sx + (float)Math.Cos(a) * R, py = cy + (float)Math.Sin(a) * R * 0.55f - v.Px(0.2f) * u;
                float r = v.Px(0.13f) * (0.7f + 0.6f * Rn(sd, k + 310)), al = u < 0.15f ? u / 0.15f : 1f;
                g.FillEllipse(Br(acc, (int)(70 * al)), px - r * 2f, py - r * 2f, r * 4f, r * 4f);
                g.FillEllipse(Br(lite, (int)(240 * al)), px - r, py - r, r * 2f, r * 2f);
            }
        }

        /// <summary>구를 때: 몸을 감싼 혜성 빛, 뒤로 흐르는 속도선, 흩날리는 대나무 잎.</summary>
        private void Rush(IGfx g, ViewState v, PetLook l, int acc, int lite, float sx, float sy, int sd)
        {
            float sp = 0.35f + 0.65f * l.Speed, cy = sy - v.Px(0.8f);
            float dx = l.DirX, dy = l.DirY, px = -dy, py = dx;
            Glow(g, acc, sx - dx * v.Px(0.6f), cy - dy * v.Px(0.6f), v.Px(1.7f), v.Px(1.35f), 0.7f * sp);
            for (int k = 0; k < 7; ++k)                                                    // 속도선
            {
                float lat = (k - 3f) * v.Px(0.3f) + (Rn(sd, k + 400) - 0.5f) * v.Px(0.18f);
                float u = (float)(((l.SceneMs * 0.0035f) + Rn(sd, k + 410)) % 1.0);          // 선마다 앞에서 뒤로 흐른다
                float back0 = v.Px(0.9f) + u * v.Px(1.6f), len = v.Px(0.8f + 1.6f * l.Speed) * (1f - u * 0.4f);
                float x0 = sx - dx * back0 + px * lat, y0 = cy - dy * back0 + py * lat;
                g.DrawLine(Pn(k % 2 == 0 ? lite : acc, (int)(190 * sp * (1f - u)), 2f), x0, y0, x0 - dx * len, y0 - dy * len);
            }
            for (int k = 0; k < 7; ++k)                                                    // 잎
            {
                float u = (float)(((l.SceneMs / 650f) + k / 7f) % 1.0);
                float back = v.Px(0.8f) + u * v.Px(3.2f), lat = (float)Math.Sin(u * 7f + k * 1.7f) * v.Px(0.9f) * (0.4f + u);
                float lx = sx - dx * back + px * lat, ly = cy - dy * back + py * lat - v.Px(0.5f) * u + v.Px(1.0f) * u * u;
                Leaf(g, k % 3 == 0 ? 0xB8E060 : 0x5CBF6A, (int)(220 * sp * (1f - u)), lx, ly, v.Px(0.2f) * (0.8f + 0.5f * Rn(sd, k + 420)), l.SceneMs * 0.012f + k * 1.3f);
            }
        }

        /// <summary>쿵: 충격 지점의 섬광, 별빛, 방사 선, 중력 불꽃, 별/잎 조각, 만화 같은 충격 선.</summary>
        private void Burst(IGfx g, ViewState v, PetLook l, int acc, int lite, int sd)
        {
            float p = Clamp01(l.ImpactMs / ImpactDur), e = Ease(p), fade = 1f - p;
            float sx = v.ToScreenX(l.TargetX), sy = v.ToScreenY(l.TargetY), cy = sy - v.Px(1.1f);
            float dirA = (float)Math.Atan2(l.DirY * 0.8f, l.DirX);                          // 맞은 쪽으로 더 길게 튄다
            if (p < 0.45f) Glow(g, 0xFFFFFF, sx, cy, v.Px(1.2f) * (0.6f + 0.9f * p), v.Px(1.2f) * (0.6f + 0.9f * p), 1f - p * 2.2f);
            Glow(g, acc, sx, cy, v.Px(2.1f) * (0.45f + 0.65f * e), v.Px(1.8f) * (0.45f + 0.65f * e), 0.95f * fade);
            Star4(g, lite, (int)(255 * fade), sx, cy, v.Px(1.7f) * (0.35f + 0.65f * e), p * 2.4f + Rn(sd, 90), 3f);
            if (p < 0.3f)                                                                   // 만화 같은 충격 선
            {
                float q = p / 0.3f;
                for (int k = 0; k < 10; ++k)
                {
                    float a = k * TwoPi / 10f + Rn(sd, k + 500) * 0.3f, r0 = v.Px(0.9f + 0.5f * q), r1 = r0 + v.Px(0.9f + 0.7f * Rn(sd, k + 510)) * (1f - q * 0.5f);
                    g.DrawLine(Pn(0xFFFFFF, (int)(230 * (1f - q)), 3.5f), sx + (float)Math.Cos(a) * r0, cy + (float)Math.Sin(a) * r0 * 0.8f, sx + (float)Math.Cos(a) * r1, cy + (float)Math.Sin(a) * r1 * 0.8f);
                }
            }
            for (int k = 0; k < 12; ++k)                                                    // 방사 선
            {
                float a = k % 3 == 0 ? dirA + (Rn(sd, k + 100) - 0.5f) * 1.6f : k * TwoPi / 12f + Rn(sd, k + 100) * 0.4f;
                float len0 = v.Px(0.4f + 0.5f * Rn(sd, k)) * (0.3f + e), len1 = v.Px(1.2f + 1.4f * Rn(sd, k + 20)) * e;
                g.DrawLine(Pn(k % 2 == 0 ? lite : acc, (int)(240 * fade), 2.5f), sx + (float)Math.Cos(a) * len0, cy + (float)Math.Sin(a) * len0 * 0.8f, sx + (float)Math.Cos(a) * (len0 + len1), cy + (float)Math.Sin(a) * (len0 + len1) * 0.8f);
            }
            for (int k = 0; k < 16; ++k)                                                    // 중력 불꽃
            {
                float a = k < 8 ? dirA + (Rn(sd, k + 40) - 0.5f) * 3.4f : Rn(sd, k + 40) * TwoPi;
                float spd = v.Px(1.6f + 3.2f * Rn(sd, k + 60));
                float px = sx + (float)Math.Cos(a) * spd * p, py = cy + (float)Math.Sin(a) * spd * p * 0.8f - v.Px(1.0f) * p + v.Px(2.8f) * p * p;
                int sc = Mix(acc, 0xFFFFFF, Rn(sd, k + 80) * 0.7f);
                float sr = v.Px(0.16f) * (1.25f - p);
                g.FillEllipse(Br(sc, (int)(80 * fade)), px - sr * 1.7f, py - sr * 1.7f, sr * 3.4f, sr * 3.4f);
                g.FillEllipse(Br(Mix(sc, 0xFFFFFF, 0.6f), (int)(245 * fade)), px - sr * 0.7f, py - sr * 0.7f, sr * 1.4f, sr * 1.4f);
            }
            for (int k = 0; k < 9; ++k)                                                     // 별 조각과 잎: 위로 튀었다가 떨어진다
            {
                float a = -1.5707963f + (Rn(sd, k + 600) - 0.5f) * 3.0f, spd = v.Px(1.8f + 2.2f * Rn(sd, k + 610));
                float px = sx + (float)Math.Cos(a) * spd * p, py = cy + (float)Math.Sin(a) * spd * p - v.Px(0.4f) * p + v.Px(4.2f) * p * p;
                float sz = v.Px(0.17f + 0.14f * Rn(sd, k + 620)), rot = p * (3f + 5f * Rn(sd, k + 630)) + k;
                int al = (int)(250 * Clamp01((1f - p) * 1.6f));
                if (k % 3 == 0) Leaf(g, 0x6BCB6F, al, px, py, sz * 1.5f, rot); else Star5(g, k % 3 == 1 ? 0xFFE27A : lite, al, px, py, sz, rot);
            }
        }

        /// <summary>어질어질: 머리 위 타원 궤도를 도는 별. 뒤쪽(위)을 지날 때는 작고 흐리고 앞쪽은 크고 밝다.</summary>
        private void Stars(IGfx g, ViewState v, PetLook l, int acc, int lite, float sx, float sy)
        {
            float it = l.Phase == PetPhase.Dizzy ? Clamp01(l.PhaseT / 0.12f) * Clamp01((1f - l.PhaseT) / 0.25f)
                     : l.Phase == PetPhase.Recoil ? Sm(l.PhaseT) * 0.5f : 0f;
            if (it <= 0.03f) return;
            float cx = sx, cy = sy - v.Px(PetView.Height * 1.02f + l.Hop), rx = v.Px(0.95f), ry = v.Px(0.3f);
            Glow(g, acc, cx, cy, rx * 1.1f, ry * 1.9f, 0.35f * it);
            for (int k = 0; k < 3; ++k)
            {
                float a = l.SceneMs * 0.0085f + k * TwoPi / 3f, s = (float)Math.Sin(a), c = (float)Math.Cos(a);
                float px = cx + c * rx, py = cy + s * ry, depth = 0.5f + 0.5f * s;            // s > 0 이 앞(아래)
                float r = v.Px(0.24f) * (0.7f + 0.45f * depth);
                int al = (int)(255 * it * (0.55f + 0.45f * depth));
                Glow(g, 0xFFE27A, px, py, r * 2.4f, r * 2.4f, 0.55f * it * depth);
                Star5(g, k == 0 ? 0xFFE27A : (k == 1 ? lite : 0xFFF4B0), al, px, py, r, l.SceneMs * 0.006f + k);
            }
        }
    }
}
