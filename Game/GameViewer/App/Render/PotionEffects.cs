//***************************************************************************
// PotionEffects.cs : 물약을 마실 때 영웅 둘레의 연출. 규칙(시간 곡선)은 Core/Logic/PotionFx.cs 에 있고 여기서는 그리기만 한다.
//   - 바닥: 발에서 솟는 고리(체력 초록, 마나 파랑, 고급은 금빛 한 겹 더)
//   - 공중: 손 높이로 올라가 기울어지는 병과 물방울(자동 사용은 생략), 십자 반짝임/소용돌이, 지속 회복 동안 옅게 이어지는 기운과 끝 번쩍임,
//           고급 물약의 별 조각과 짧은 전신 빛
// 상태를 갖지 않는다(시작 시각 + 해시 난수로 같은 시각이면 같은 그림).
//***************************************************************************
using System;
using System.Drawing;
using GameViewer.Core;
using GameViewer.Core.Logic;
using GameViewer.Core.World;
using Core.Gfx;

namespace GameViewer.App.Render
{
    public sealed class PotionEffects
    {
        private readonly Resources _res;
        private readonly EffectRenderer _fx;
        public PotionEffects(Resources res, EffectRenderer fx) { _res = res; _fx = fx; }

        private static float H01(ViewEffect fx, int i) { return Noise.Hash01(i * 13 + (int)(fx.StartMs & 0x7FFF), i + 5, 0x2Bu); }

        private static void Tint(uint id, out int r, out int g, out int b)
        {
            if (PotionFx.IsGrand(id)) { r = 255; g = 214; b = 90; }
            else if (PotionFx.IsHp(id)) { r = 110; g = 255; b = 150; }
            else { r = 110; g = 180; b = 255; }
        }

        // ------------------------------------------------------------------ 바닥

        public void Ground(IGfx g, WorldModel w, ViewEffect fx, ViewState v, long now)
        {
            float sx, sy; EffectRenderer.LevelUpAnchor(w, fx, v, now, out sx, out sy);
            uint id = (uint)fx.Value; long t = now - fx.StartMs;
            float au = PotionFx.Aura(t, fx.DurMs, id) + PotionFx.EndFlash(t, id) * 0.6f;
            if (au <= 0f) return;
            int cr, cg, cb; Tint(id, out cr, out cg, out cb);
            float R = v.Px(PotionFx.IsGrand(id) ? 1.5f : 1.1f);
            _fx.Glow(g, Color.FromArgb(255, cr, cg, cb), sx, sy, R * 1.25f, R * 0.55f, 0.3f + 0.5f * Math.Min(1f, au));
            int rings = PotionFx.IsGrand(id) ? 3 : 2;
            for (int i = 0; i < rings; ++i)                                        // 발에서 위로 올라가듯 좁아지며 사라지는 고리
            {
                float ph = (t / 900f + i / (float)rings) % 1f;
                if (t > 900 && PotionFx.HotMs(id) <= 0) break;                    // 즉시 회복은 첫 한 바퀴만
                float rr = R * (1.1f - 0.55f * ph), lift = v.Px(1.9f) * ph;
                int a = (int)(190 * au * (1f - ph));
                g.DrawEllipse(_res.Pen(Resources.Clamp(a), cr, cg, cb, 2.4f * (1f - ph) + 1f), sx - rr, sy - lift - rr * 0.38f, rr * 2f, rr * 0.76f);
            }
            if (PotionFx.IsGrand(id) && t < 700)                                   // 고급: 금빛 퍼지는 고리
            {
                float p = t / 700f, rr = R * (0.6f + 1.4f * p);
                g.DrawEllipse(_res.Pen((int)(230 * (1f - p)), 255, 232, 130, 3.4f * (1f - p) + 1f), sx - rr, sy - rr * 0.4f, rr * 2f, rr * 0.8f);
            }
        }

        // ------------------------------------------------------------------ 공중

        public void Air(IGfx g, WorldModel w, ViewEffect fx, ViewState v, long now)
        {
            float sx, sy; EffectRenderer.LevelUpAnchor(w, fx, v, now, out sx, out sy);
            Entity me = w.Find(fx.EntityId);
            float bodyH = v.Px(me != null ? CreatureRenderer.LookOf(me).H : 2.2f);
            uint id = (uint)fx.Value; long t = now - fx.StartMs; bool hp = PotionFx.IsHp(id), grand = PotionFx.IsGrand(id);
            int cr, cg, cb; Tint(id, out cr, out cg, out cb);
            float au = PotionFx.Aura(t, fx.DurMs, id);

            // 마시는 병(수동 사용만): 손 높이로 올라가 기울어지고 물방울이 튄다
            float rise, tilt, ba; PotionFx.Bottle(t, out rise, out tilt, out ba);
            if (fx.Variant == 0 && ba > 0f)
            {
                float hx = sx + v.Px(0.55f), hy = sy - bodyH * (0.35f + 0.3f * rise), sz = Math.Max(16f, v.Px(0.9f));
                GfxState st = g.Save();
                g.TranslateTransform(hx, hy);
                g.RotateTransform(tilt);
                Color liquid = hp ? Color.FromArgb(232, 70, 80) : Color.FromArgb(86, 132, 244);
                if (ba < 1f) { /* 알파는 크기로 대신한다(병 그림에 알파 인자가 없다) */ g.ScaleTransform(0.6f + 0.4f * ba, 0.6f + 0.4f * ba); }
                BarArt.Bottle(g, _res, -sz * 0.5f, -sz * 0.9f, sz, sz * 1.2f, liquid, grand, hp);
                g.Restore(st);
                if (t > 260 && t < 560)                                            // 기울어진 병 입구에서 떨어지는 물방울
                    for (int i = 0; i < 4; ++i)
                    {
                        float k = ((t - 260) / 300f + i * 0.25f) % 1f;
                        g.FillEllipse(_res.Brush((int)(210 * (1f - k)), liquid.R, liquid.G, liquid.B), hx - sz * 0.5f - 2f + (i - 1.5f) * 2f, hy - sz * 0.3f + k * sz * 0.9f, 3.4f, 4.6f);
                    }
            }

            if (au <= 0f && PotionFx.EndFlash(t, id) <= 0f) return;
            // 몸을 감싸는 빛
            float cy = sy - bodyH * 0.5f;
            if (t < 520) _fx.Glow(g, Color.FromArgb(255, cr, cg, cb), sx, cy, bodyH * 0.45f, bodyH * 0.6f, (grand ? 0.75f : 0.5f) * (1f - t / 520f) + 0.1f * au);
            else if (au > 0f) _fx.Glow(g, Color.FromArgb(255, cr, cg, cb), sx, cy, bodyH * 0.32f, bodyH * 0.5f, 0.18f * au / 0.4f);

            if (hp)                                                                // 체력: 십자 반짝임이 떠오른다
            {
                int n = grand ? 8 : 5;
                for (int i = 0; i < n; ++i)
                {
                    float ph = (t / 1000f * (0.8f + 0.5f * H01(fx, i)) + H01(fx, i + 20)) % 1f;
                    float x = sx + (H01(fx, i + 40) - 0.5f) * v.Px(1.5f), y = sy - bodyH * (0.1f + 0.9f * ph);
                    float c = 0.5f + 0.5f * (float)Math.Sin(ph * Math.PI);
                    _fx.Spark(g, x, y, v.Px(0.12f) * (0.6f + 0.8f * H01(fx, i + 60)), (int)(230 * au * c), cr, cg, cb);
                }
            }
            else                                                                   // 마나: 몸을 감아 오르는 푸른 소용돌이
            {
                int n = grand ? 14 : 9;
                for (int i = 0; i < n; ++i)
                {
                    float ph = (t / 1100f + i / (float)n) % 1f, ang = ph * 12.5f + i;
                    float x = sx + (float)Math.Cos(ang) * v.Px(0.8f) * (1f - 0.4f * ph), y = sy - bodyH * ph * 0.95f + (float)Math.Sin(ang) * v.Px(0.18f);
                    float depth = (float)Math.Sin(ang);
                    int a = (int)(220 * au * (0.4f + 0.6f * (depth * 0.5f + 0.5f)) * (1f - ph * 0.5f));
                    g.FillEllipse(_res.Brush(Resources.Clamp(a), cr, cg, cb), x - 2.4f, y - 2.4f, 4.8f, 4.8f);
                }
            }

            float ef = PotionFx.EndFlash(t, id);                                    // 지속 회복의 마지막: 한 번 더 번쩍
            if (ef > 0f)
            {
                _fx.Glow(g, Color.FromArgb(255, 220, 255, 230), sx, cy, bodyH * (0.5f + 0.2f * ef), bodyH * 0.7f, 0.5f * ef);
                for (int i = 0; i < 5; ++i) _fx.Spark(g, sx + (H01(fx, i + 80) - 0.5f) * v.Px(1.4f), sy - bodyH * (0.2f + 0.7f * H01(fx, i + 90)), v.Px(0.16f), (int)(240 * ef), cr, cg, cb);
            }

            if (grand && t < 900)                                                   // 고급: 별 조각이 사방으로 흩어진다
            {
                float p = t / 900f, e = 1f - (1f - p) * (1f - p);
                for (int i = 0; i < 7; ++i)
                {
                    float ang = i * 0.9f + H01(fx, i + 100), d = v.Px(0.5f + 1.3f * H01(fx, i + 110)) * e;
                    PointF[] star = new PointF[10];
                    float x = sx + (float)Math.Cos(ang) * d, y = cy + (float)Math.Sin(ang) * d * 0.9f - v.Px(0.5f) * e, rr = Math.Max(3f, v.Px(0.17f)) * (1f - 0.5f * p);
                    for (int k = 0; k < 10; ++k) { double a = -Math.PI / 2 + k * Math.PI / 5; float q = (k % 2 == 0) ? rr : rr * 0.42f; star[k] = new PointF(x + (float)Math.Cos(a) * q, y + (float)Math.Sin(a) * q); }
                    g.FillPolygon(_res.Brush((int)(235 * (1f - p)), 255, 226, 110), star);
                }
            }
        }
    }
}
