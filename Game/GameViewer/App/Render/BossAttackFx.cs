//***************************************************************************
// BossAttackFx.cs : 보스 공격의 전조/착탄 연출. 규칙(세기 곡선, 범위 판정)은 Core/Logic/BossFx.cs 에 있고 여기서는 그리기만 한다.
//   - 기 모으기(시전 중): 몸으로 빨려 드는 빛줄기, 조여 드는 바닥 고리, 몸 둘레의 번짐, 터지기 직전 번쩍임
//   - 예고 장판 보강: 안쪽으로 행진하는 화살촉, 내가 범위 안이면 경고, 끝나기 직전 번쩍임
//   - 착탄: 퍼지는 겹 충격파와 방사 줄무늬(바닥), 중심 섬광과 날아오르는 파편(공중)
// 입력은 엔티티/효과와 시각뿐이고 상태를 갖지 않는다(같은 시각이면 같은 그림).
//***************************************************************************
using System;
using System.Drawing;
using GameViewer.Core;
using GameViewer.Core.Logic;
using GameViewer.Core.World;
using Core.Gfx;

namespace GameViewer.App.Render
{
    public sealed class BossAttackFx
    {
        private readonly Resources _res;
        private readonly EffectRenderer _fx;
        public BossAttackFx(Resources res, EffectRenderer fx) { _res = res; _fx = fx; }

        private static float H01(int a, int b) { return Noise.Hash01(a, b, 0x6Du); }

        // ------------------------------------------------------------------ 기 모으기

        /// <summary>보스가 스킬을 시전하는 동안 몸 둘레에 힘이 모이는 연출. bx 는 몸 가운데 x, sy 는 발 밑 y.</summary>
        public void DrawCharge(IGfx g, Entity e, ViewState v, Look look, float bx, float sy, long now, Color accent)
        {
            float p = AttackPose.CastProgress(e, now);
            if (p < 0f) return;
            float lv = BossFx.ChargeLevel(p);
            if (lv < 0.02f) return;
            float hw = v.Px(look.HalfW), bh = v.Px(look.H), cy = sy - bh * 0.42f;
            float rr = hw * (2.6f - 1.5f * lv);                                   // 조여 드는 바닥 고리
            g.DrawEllipse(_res.Pen((int)(60 + 150 * lv), accent.R, accent.G, accent.B, 2f + 2f * lv), bx - rr, sy - rr * 0.36f, rr * 2f, rr * 0.72f);
            int n = 14;
            for (int i = 0; i < n; ++i)                                           // 몸으로 빨려 드는 빛줄기
            {
                float ph = (p * 2.2f + H01(i, 1) + i / (float)n) % 1f;            // 0 바깥 -> 1 몸
                float ang = H01(i, 2) * 6.2832f, dist = hw * (3.2f - 2.6f * ph) + hw * 0.4f;
                float c = (float)Math.Cos(ang), s = (float)Math.Sin(ang) * 0.55f;
                float x1 = bx + c * dist, y1 = cy + s * dist, x0 = bx + c * (dist + hw * 0.55f), y0 = cy + s * (dist + hw * 0.55f);
                int al = (int)((50f + 190f * ph) * lv);
                g.DrawLine(_res.Pen(Resources.Clamp(al), 255, 236, 200, 1.4f + 1.6f * ph), x0, y0, x1, y1);
                g.FillEllipse(_res.Brush(Resources.Clamp(al), accent.R, accent.G, accent.B), x1 - 2f, y1 - 2f, 4f, 4f);
            }
            _fx.Glow(g, accent, bx, cy, hw * (1.1f + 0.7f * lv), bh * 0.55f, 0.15f + 0.55f * lv);
            float fl = BossFx.ChargeFlash(p);
            if (fl > 0f) _fx.Glow(g, Color.FromArgb(255, 255, 240, 220), bx, cy, hw * (1.6f + 0.6f * fl), bh * 0.7f, 0.25f + 0.6f * fl);
        }

        // ------------------------------------------------------------------ 예고 장판 보강

        /// <summary>기본 장판을 그린 뒤 얹는 것. p 는 시전 진행도, selfIn 은 내가 범위 안인지, hx/hy 는 영웅의 화면 좌표.</summary>
        public void DrawTelegraphExtras(IGfx g, ViewState v, long now, float sx, float sy, float r, float p, bool selfIn, float hx, float hy)
        {
            float ry = r * 0.8f;
            int n = v.Settings.Quality == GfxQuality.Low ? 8 : 16;
            for (int i = 0; i < n; ++i)                                           // 안쪽으로 행진하는 화살촉
            {
                double ang = i * Math.PI * 2 / n;
                float k = 1f - 0.16f * (((now / 420f) + (i % 2) * 0.5f) % 1f);
                float c = (float)Math.Cos(ang), sn = (float)Math.Sin(ang);
                float cx = sx + c * r * k, cy = sy + sn * ry * k;
                float dx = -c, dy = -sn * 0.8f, nx = -dy, ny = dx, s = Math.Max(5f, r * 0.045f);
                PointF[] tri = { new PointF(cx + dx * s, cy + dy * s), new PointF(cx - dx * s * 0.2f + nx * s * 0.8f, cy - dy * s * 0.2f + ny * s * 0.8f), new PointF(cx - dx * s * 0.2f - nx * s * 0.8f, cy - dy * s * 0.2f - ny * s * 0.8f) };
                g.FillPolygon(_res.Brush((int)(120 + 90 * p), 255, 120, 70), tri);
            }
            if (selfIn)                                                           // 내가 범위 안: 영웅 둘레 경고
            {
                float pulse = 0.5f + 0.5f * (float)Math.Sin(now / 80.0);
                g.DrawEllipse(_res.Pen((int)(150 + 100 * pulse), 255, 60, 50, 3f), sx - r - 2f, sy - ry - 2f, (r + 2f) * 2f, (ry + 2f) * 2f);
                float hr = Math.Max(18f, v.Px(1.2f));
                g.DrawEllipse(_res.Pen((int)(180 + 70 * pulse), 255, 70, 60, 3f), hx - hr, hy - hr * 0.5f, hr * 2f, hr);
                _res.OutlinedText(g, "위험!", _res.Huge, Color.FromArgb(255, 255, 90 + (int)(80 * pulse), 70), hx, hy - v.Px(2.7f), _res.Center);
            }
            float fl = BossFx.ChargeFlash(p);                                     // 터지기 직전 번쩍
            if (fl > 0f) g.FillEllipse(_res.Brush((int)(110 * fl), 255, 240, 210), sx - r, sy - ry, r * 2f, ry * 2f);
        }

        // ------------------------------------------------------------------ 착탄

        /// <summary>바닥: 겹 충격파와 바깥으로 달리는 방사 줄무늬.</summary>
        public void ImpactGround(IGfx g, ViewEffect fx, ViewState v, long now, float sx, float sy)
        {
            float p = fx.Progress(now), R = v.Px(fx.Radius);
            for (int i = 0; i < 2; ++i)
            {
                float pp = Math.Max(0f, Math.Min(1f, p * 1.7f - i * 0.2f));
                if (pp <= 0f || pp >= 1f) continue;
                float e = 1f - (1f - pp) * (1f - pp), rr = R * (0.12f + 1.0f * e);
                g.DrawEllipse(_res.Pen((int)(230 * (1f - pp)), 255, 226, 170, 6f * (1f - pp) + 1.5f), sx - rr, sy - rr * 0.8f, rr * 2f, rr * 1.6f);
            }
            if (p < 0.55f)
            {
                float q = p / 0.55f, e = 1f - (1f - q) * (1f - q);
                int n = 18;
                for (int i = 0; i < n; ++i)
                {
                    double ang = i * Math.PI * 2 / n + H01(i, (int)(fx.StartMs & 0x3FF)) * 0.3;
                    float r0 = R * (0.15f + 0.8f * e), r1 = r0 + R * (0.25f * (1f - q) + 0.06f);
                    float c = (float)Math.Cos(ang), s = (float)Math.Sin(ang) * 0.8f;
                    g.DrawLine(_res.Pen((int)(200 * (1f - q)), 255, 236, 200, 2.2f * (1f - q) + 1f), sx + c * r0, sy + s * r0, sx + c * r1, sy + s * r1);
                }
            }
        }

        /// <summary>공중: 중심 섬광과 위로 튀었다 떨어지는 파편.</summary>
        public void ImpactAir(IGfx g, ViewEffect fx, ViewState v, float p, float sx, float sy)
        {
            float R = v.Px(fx.Radius);
            if (p < 0.14f)
            {
                float k = 1f - p / 0.14f;
                _fx.Glow(g, Color.FromArgb(255, 255, 244, 220), sx, sy - R * 0.1f, R * (0.45f + 0.5f * (1f - k)), R * 0.4f, 0.4f + 0.6f * k);
            }
            int n = 12;
            for (int i = 0; i < n; ++i)
            {
                float ang = H01(i, 5 + (int)(fx.StartMs & 0xFF)) * 6.2832f, sp = 0.45f + 0.55f * H01(i, 9), big = 0.6f + 0.8f * H01(i, 13);
                float e = 1f - (1f - p) * (1f - p);
                float x = sx + (float)Math.Cos(ang) * R * sp * e * 0.9f, by = sy + (float)Math.Sin(ang) * R * sp * e * 0.7f;
                float y = by - (float)Math.Sin(Math.PI * Math.Min(1f, p * 1.15f)) * v.Px(2.6f) * sp;      // 포물선으로 솟았다 떨어진다
                float sz = Math.Max(2f, v.Px(0.16f) * big);
                int al = Resources.Clamp((int)(235 * (1f - p * p)));
                PointF[] rock = { new PointF(x - sz, y), new PointF(x - sz * 0.2f, y - sz), new PointF(x + sz, y - sz * 0.3f), new PointF(x + sz * 0.4f, y + sz * 0.8f) };
                g.FillPolygon(_res.Brush(al, 92, 76, 62), rock);
                g.DrawPolygon(_res.Pen(al, 30, 24, 20, 1f), rock);
            }
        }
    }
}
