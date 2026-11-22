//***************************************************************************
// TensionHud.cs : 긴박감 연출 - 저체력 붉은 맥동, 화면 밖에서 달려오는 적 화살표, 연속 처치 알림.
// 규칙(언제/얼마나)은 Core/Logic/Tension.cs 에 있고 여기서는 그리기만 한다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core;
using GameViewer.Core.Logic;
using GameViewer.Core.World;

namespace GameViewer.App.Render
{
    public sealed class TensionHud
    {
        private readonly Resources _res;
        private readonly List<Entity> _threats = new List<Entity>(16);
        private readonly StringFormat _center = new StringFormat { Alignment = StringAlignment.Center };
        public TensionHud(Resources res) { _res = res; }

        public void Draw(IGfx g, ViewerSession s, ViewState v, long now)
        {
            if (s.State != SessionState.InZone) return;
            WorldModel w = s.World;
            if (v.Settings.ShowScreenFx)
            {
                if (w.Self != null && !w.Self.Dead) DrawLowHp(g, w.Self, v, now);
                DrawRescue(g, w, v, now);
                DrawHitFlash(g, w, v, now);
                DrawImpactFlash(g, w, v, now);
                DrawBossSlash(g, w, v, now);
            }
            DrawThreats(g, s, v, now);
            DrawStreak(g, w, v, now);
            DrawLevelUp(g, w, v, now);
        }

        // ------------------------------------------------------------------ 저체력

        /// <summary>체력이 낮을수록 화면 가장자리가 더 넓고 진하게 붉어지고, 심장 박동에 맞춰 맥동한다.</summary>
        private void DrawLowHp(IGfx g, Entity self, ViewState v, long now)
        {
            float level = Tension.Level(self.Hp, self.MaxHp);
            if (level <= 0f) return;
            float pulse = Tension.Pulse(now, Tension.HeartPeriodMs(level));
            int a = (int)((22f + 105f * level) * (0.3f + 0.7f * pulse));
            if (a < 8) return;
            if (a > 235) a = 235;
            int e = (int)(Math.Min(v.Width, v.Height) * (0.11f + 0.09f * level + 0.04f * pulse));
            Color edge = Color.FromArgb(a, 190, 8, 12), clear = Color.FromArgb(0, 190, 8, 12);
            using (LinearGradientBrush t = GfxBrush.Linear(new Rectangle(0, 0, v.Width, e + 1), edge, clear, LinearGradientMode.Vertical))
                g.FillRectangle(t, 0, 0, v.Width, e);
            using (LinearGradientBrush b = GfxBrush.Linear(new Rectangle(0, v.Height - e - 1, v.Width, e + 1), clear, edge, LinearGradientMode.Vertical))
                g.FillRectangle(b, 0, v.Height - e, v.Width, e);
            using (LinearGradientBrush l = GfxBrush.Linear(new Rectangle(0, 0, e + 1, v.Height), edge, clear, LinearGradientMode.Horizontal))
                g.FillRectangle(l, 0, 0, e, v.Height);
            using (LinearGradientBrush r = GfxBrush.Linear(new Rectangle(v.Width - e - 1, 0, e + 1, v.Height), clear, edge, LinearGradientMode.Horizontal))
                g.FillRectangle(r, v.Width - e, 0, e, v.Height);
            if (level > 0.55f)
            {
                // 매우 위험: 박동 순간 화면 전체가 살짝 붉게 번쩍인다
                int fa = (int)(16f * (level - 0.55f) / 0.45f * pulse);
                if (fa > 3) g.FillRectangle(_res.Brush(fa, 200, 10, 10), 0, 0, v.Width, v.Height);
                _res.OutlinedText(g, "체력 위험!", _res.Big, Color.FromArgb(Resources.Clamp(150 + (int)(100 * pulse)), 255, 90, 80), v.Width / 2f, v.Height * 0.74f, _center);
            }
        }

        // ------------------------------------------------------------------ 위기 탈출

        /// <summary>물약 등으로 저체력 구역을 벗어난 직후: 붉은 가장자리가 서서히 걷히고 초록빛이 화면 가장자리에서 번졌다 사라진다.</summary>
        private void DrawRescue(IGfx g, WorldModel w, ViewState v, long now)
        {
            float k = PotionFx.RescueFade(now - w.RescueMs);
            if (k <= 0f) return;
            int e = (int)(Math.Min(v.Width, v.Height) * (0.12f + 0.08f * w.RescueLevel));
            int ra = (int)((20f + 95f * w.RescueLevel) * k * k), ga = (int)(110f * k * (1f - 0.35f * k));
            Color red = Color.FromArgb(Resources.Clamp(ra), 190, 8, 12), grn = Color.FromArgb(Resources.Clamp(ga), 170, 255, 200), clear = Color.FromArgb(0, 190, 8, 12), clearG = Color.FromArgb(0, 170, 255, 200);
            for (int pass = 0; pass < 2; ++pass)
            {
                Color edge = pass == 0 ? red : grn, none = pass == 0 ? clear : clearG;
                int ee = pass == 0 ? e : (int)(e * (1.3f - 0.5f * k));
                using (LinearGradientBrush t = GfxBrush.Linear(new Rectangle(0, 0, v.Width, ee + 1), edge, none, LinearGradientMode.Vertical)) g.FillRectangle(t, 0, 0, v.Width, ee);
                using (LinearGradientBrush b = GfxBrush.Linear(new Rectangle(0, v.Height - ee - 1, v.Width, ee + 1), none, edge, LinearGradientMode.Vertical)) g.FillRectangle(b, 0, v.Height - ee, v.Width, ee);
                using (LinearGradientBrush l = GfxBrush.Linear(new Rectangle(0, 0, ee + 1, v.Height), edge, none, LinearGradientMode.Horizontal)) g.FillRectangle(l, 0, 0, ee, v.Height);
                using (LinearGradientBrush r = GfxBrush.Linear(new Rectangle(v.Width - ee - 1, 0, ee + 1, v.Height), none, edge, LinearGradientMode.Horizontal)) g.FillRectangle(r, v.Width - ee, 0, ee, v.Height);
            }
            if (k > 0.5f) g.FillRectangle(_res.Brush((int)(26 * (k - 0.5f) * 2f), 220, 255, 230), 0, 0, v.Width, v.Height);   // 숨을 돌리는 순간의 옅은 하얀 번쩍
        }

        // ------------------------------------------------------------------ 피격 번쩍임

        /// <summary>내가 맞은 순간 화면 가장자리가 붉게 번쩍인다. 센 타격일수록 진하고 오래 가며, 때린 쪽 가장자리가 더 붉다.</summary>
        private void DrawHitFlash(IGfx g, WorldModel w, ViewState v, long now)
        {
            long age = now - w.SelfHitMs;
            int life = 180 + (int)(260 * Math.Min(1f, w.SelfHitRatio * 4f));
            if (age < 0 || age >= life || w.Self == null) return;
            float k = 1f - age / (float)life;
            float power = 0.35f + 0.65f * Math.Min(1f, w.SelfHitRatio * 4f);
            float fb = v.Settings.FeedbackScale;
            int baseA = (int)(115f * power * k * fb);
            int e = (int)(Math.Min(v.Width, v.Height) * (0.10f + 0.12f * power));
            float dx = -w.Self.HitDirX, dy = -w.Self.HitDirY;        // 화면에서 공격자가 있는 쪽
            bool known = dx != 0f || dy != 0f;
            Color clear = Color.FromArgb(0, 200, 10, 14);
            for (int side = 0; side < 4; ++side)
            {
                float f = 1f;
                if (known)
                {
                    float dot = side == 0 ? -dy : (side == 1 ? dy : (side == 2 ? -dx : dx));     // 0 위 1 아래 2 왼쪽 3 오른쪽
                    f = 0.35f + 0.65f * Math.Max(0f, dot);
                }
                Color edge = Color.FromArgb(Resources.Clamp((int)(baseA * f)), 214, 10, 14);
                if (edge.A < 4) continue;
                Rectangle r; LinearGradientMode mode; Color c0, c1;
                switch (side)
                {
                    case 0: r = new Rectangle(0, 0, v.Width, e + 1); mode = LinearGradientMode.Vertical; c0 = edge; c1 = clear; break;
                    case 1: r = new Rectangle(0, v.Height - e - 1, v.Width, e + 1); mode = LinearGradientMode.Vertical; c0 = clear; c1 = edge; break;
                    case 2: r = new Rectangle(0, 0, e + 1, v.Height); mode = LinearGradientMode.Horizontal; c0 = edge; c1 = clear; break;
                    default: r = new Rectangle(v.Width - e - 1, 0, e + 1, v.Height); mode = LinearGradientMode.Horizontal; c0 = clear; c1 = edge; break;
                }
                using (LinearGradientBrush b = GfxBrush.Linear(r, c0, c1, mode))
                    g.FillRectangle(b, r.X, r.Y, side < 2 ? r.Width : e, side < 2 ? e : r.Height);
            }
            if (w.SelfHitRatio >= 0.12f && fb > 0f) g.FillRectangle(_res.Brush((int)(26f * k * fb), 230, 20, 20), 0, 0, v.Width, v.Height);     // 큰 타격: 화면 전체가 살짝 붉게
        }

        // ------------------------------------------------------------------ 보스 착탄 / 할퀸 자국

        /// <summary>보스 범위 스킬이 터진 순간 화면이 따뜻하게 번쩍인다(범위 안이면 더 진하고 가장자리까지 번진다).</summary>
        private void DrawImpactFlash(IGfx g, WorldModel w, ViewState v, long now)
        {
            long age = now - w.ImpactMs;
            const int Life = 260;
            if (age < 0 || age >= Life) return;
            float k = 1f - age / (float)Life, fb = v.Settings.FeedbackScale;
            int a = (int)(150f * w.ImpactPower * k * k * fb);
            if (a < 3) return;
            g.FillRectangle(_res.Brush(a, 255, 238, 204), 0, 0, v.Width, v.Height);
            if (w.ImpactPower > 0.9f)
            {
                int e = (int)(Math.Min(v.Width, v.Height) * 0.2f), ea = (int)(120f * k * fb);
                Color edge = Color.FromArgb(ea, 255, 120, 40), clear = Color.FromArgb(0, 255, 120, 40);
                using (LinearGradientBrush l = GfxBrush.Linear(new Rectangle(0, 0, e + 1, v.Height), edge, clear, LinearGradientMode.Horizontal)) g.FillRectangle(l, 0, 0, e, v.Height);
                using (LinearGradientBrush r = GfxBrush.Linear(new Rectangle(v.Width - e - 1, 0, e + 1, v.Height), clear, edge, LinearGradientMode.Horizontal)) g.FillRectangle(r, v.Width - e, 0, e, v.Height);
            }
        }

        /// <summary>보스에게 맞은 순간 화면에 사선으로 할퀸 빛 자국 셋이 그어졌다 사라진다. 맞은 방향이 알려지면 그 방향에 수직으로 긋는다.</summary>
        private void DrawBossSlash(IGfx g, WorldModel w, ViewState v, long now)
        {
            long age = now - w.BossHitMs;
            const int Life = 420;
            if (age < 0 || age >= Life || w.Self == null) return;
            float fb = v.Settings.FeedbackScale;
            if (fb <= 0f) return;
            float grow = Math.Min(1f, age / 110f), fade = age < 160 ? 1f : 1f - (age - 160) / (float)(Life - 160);
            float ang = (w.Self.HitDirX != 0f || w.Self.HitDirY != 0f) ? (float)Math.Atan2(w.Self.HitDirY, w.Self.HitDirX) + 1.5708f : -0.6f;
            float ux = (float)Math.Cos(ang), uy = (float)Math.Sin(ang), nx = -uy, ny = ux;
            float cx = v.Width / 2f, cy = v.Height / 2f, len = Math.Min(v.Width, v.Height) * (0.55f + 0.5f * Math.Min(1f, w.BossHitRatio * 4f));
            for (int i = -1; i <= 1; ++i)
            {
                float ox = nx * i * 46f, oy = ny * i * 46f, half = len * (i == 0 ? 1f : 0.78f);
                float x0 = cx + ox - ux * half, y0 = cy + oy - uy * half, x1 = x0 + ux * half * 2f * grow, y1 = y0 + uy * half * 2f * grow;
                int a = (int)(200f * fade * fb);
                g.DrawLine(_res.Pen(a / 2, 230, 24, 24, 12f * fade + 3f), x0, y0, x1, y1);
                g.DrawLine(_res.Pen(a, 255, 236, 220, 3.5f * fade + 1f), x0, y0, x1, y1);
            }
        }

        // ------------------------------------------------------------------ 화면 밖 위협

        /// <summary>화면 밖에서 나를 향해 달려오는 적의 방향을 가장자리 화살표로 알린다. 가까울수록 크고 진하다.</summary>
        private void DrawThreats(IGfx g, ViewerSession s, ViewState v, long now)
        {
            WorldModel w = s.World;
            float sx, sy;
            if (w.Self == null || w.Self.Dead || !s.SelfPos(now, out sx, out sy)) return;
            Tension.Threats(w, sx, sy, now, 34f, (v.Width / 2f - 20f) / (float)v.Scale, (v.Height / 2f - 20f) / (float)v.Scale, _threats, 10);
            if (_threats.Count == 0) return;
            float cx = v.Width / 2f, cy = v.Height / 2f;
            float blink = 0.5f + 0.5f * (float)Math.Sin(now / 130.0);
            for (int i = 0; i < _threats.Count; ++i)
            {
                Entity e = _threats[i];
                float x, y; e.PosAt(now, out x, out y);
                float tsx, tsy; v.ToScreen(x, y, out tsx, out tsy);
                float dx = tsx - cx, dy = tsy - cy;
                float k = Math.Min((cx - 40f) / Math.Max(1f, Math.Abs(dx)), (cy - 60f) / Math.Max(1f, Math.Abs(dy)));
                float ix = cx + dx * k, iy = cy + dy * k;
                float ang = (float)Math.Atan2(dy, dx);
                float dist = (float)Math.Sqrt((x - sx) * (x - sx) + (y - sy) * (y - sy));
                float near = 1f - Math.Min(1f, dist / 34f);                     // 가까울수록 1
                float sz = 9f + 11f * near;
                int a = (int)((110f + 110f * near) * (0.6f + 0.4f * blink));
                PointF[] tri = {
                    new PointF(ix + (float)Math.Cos(ang) * sz * 1.3f, iy + (float)Math.Sin(ang) * sz * 1.3f),
                    new PointF(ix + (float)Math.Cos(ang + 2.5) * sz, iy + (float)Math.Sin(ang + 2.5) * sz),
                    new PointF(ix + (float)Math.Cos(ang - 2.5) * sz, iy + (float)Math.Sin(ang - 2.5) * sz) };
                g.FillPolygon(_res.Brush(Resources.Clamp(a + 30), 255, 90, 70), tri);
                g.DrawPolygon(_res.Pen(Resources.Clamp(a + 60), 255, 235, 200, 2f), tri);
            }
        }

        // ------------------------------------------------------------------ 레벨 업

        /// <summary>화면 위쪽 가운데에 커졌다 가라앉는 "LEVEL UP!"과 새 레벨. 효과가 끝나기 전에 서서히 사라진다.</summary>
        private void DrawLevelUp(IGfx g, WorldModel w, ViewState v, long now)
        {
            for (int i = 0; i < w.Effects.Count; ++i)
            {
                ViewEffect fx = w.Effects[i];
                if (fx.Kind != EffectKind.LevelUp || fx.Expired(now)) continue;
                float p = fx.Progress(now);
                float pop = 1f + 1.3f * Math.Max(0f, 1f - p * 7f) * Math.Max(0f, 1f - p * 7f);      // 크게 나타나 제자리로 내려앉는다
                float a = p > 0.78f ? (1f - p) / 0.22f : 1f;
                float cx = v.Width / 2f, cy = v.Height * 0.26f - p * 8f;
                if (p < 0.12f)                                                                        // 화면 전체가 금빛으로 번쩍
                    g.FillRectangle(_res.Brush((int)(80 * (1f - p / 0.12f)), 255, 240, 190), 0, 0, v.Width, v.Height);
                float fw = v.Width * 0.5f * Math.Min(1f, p * 5f);                                     // 좌우로 뻗는 빛줄기
                if (fw > 2f)
                {
                    using (System.Drawing.Drawing2D.LinearGradientBrush lb = new System.Drawing.Drawing2D.LinearGradientBrush(new RectangleF(cx - fw, cy - 3f, fw * 2f, 6f), Color.Transparent, Color.Transparent, 0f))
                    {
                        System.Drawing.Drawing2D.ColorBlend cb = new System.Drawing.Drawing2D.ColorBlend(3);
                        int fa = Resources.Clamp((int)(230 * a));
                        cb.Colors = new Color[] { Color.FromArgb(0, 255, 226, 120), Color.FromArgb(fa, 255, 246, 200), Color.FromArgb(0, 255, 226, 120) };
                        cb.Positions = new float[] { 0f, 0.5f, 1f };
                        lb.InterpolationColors = cb;
                        g.FillRectangle(lb, cx - fw, cy - 3f, fw * 2f, 6f);
                        g.FillRectangle(lb, cx - fw, cy - 1f, fw * 2f, 2f);
                    }
                }
                GfxState gs = g.Save();
                g.TranslateTransform(cx, cy);
                g.ScaleTransform(pop, pop);
                int ta = Resources.Clamp((int)(255 * a));
                _res.OutlinedText(g, fx.Text ?? "LEVEL UP!", _res.Huge, Color.FromArgb(ta, 255, 214, 90), 0f, 2f, _center);       // 아래에 깔리는 짙은 금색
                _res.OutlinedText(g, fx.Text ?? "LEVEL UP!", _res.Huge, Color.FromArgb(ta, 255, 240, 170), 0f, 0f, _center);
                float sh = (float)Math.Sin(p * 26f);                                                                               // 글자 위를 스치는 번쩍임
                if (p < 0.6f && sh > 0f) _res.OutlinedText(g, fx.Text ?? "LEVEL UP!", _res.Huge, Color.FromArgb(Resources.Clamp((int)(150 * sh * a)), 255, 255, 255), 0f, 0f, _center);
                float ow = 120f + 40f * Math.Min(1f, p * 6f);                                                                      // Lv 양옆 장식선과 마름모
                g.DrawLine(_res.Pen((int)(200 * a), 255, 226, 120, 2f), -ow - 70f, 56f, -70f, 56f);
                g.DrawLine(_res.Pen((int)(200 * a), 255, 226, 120, 2f), 70f, 56f, ow + 70f, 56f);
                g.FillPolygon(_res.Brush((int)(240 * a), 255, 244, 190), new PointF[] { new PointF(-66f, 56f), new PointF(-60f, 50f), new PointF(-54f, 56f), new PointF(-60f, 62f) });
                g.FillPolygon(_res.Brush((int)(240 * a), 255, 244, 190), new PointF[] { new PointF(66f, 56f), new PointF(60f, 50f), new PointF(54f, 56f), new PointF(60f, 62f) });
                _res.OutlinedText(g, "Lv " + fx.Value, _res.Big, Color.FromArgb(ta, 255, 250, 225), 0f, 46f, _center);
                g.Restore(gs);
            }
        }

        // ------------------------------------------------------------------ 연속 처치

        /// <summary>연속 처치 칭호(커졌다 줄어드는 알림)와, 이어지는 동안 남은 시간 막대.</summary>
        private void DrawStreak(IGfx g, WorldModel w, ViewState v, long now)
        {
            float cx = v.Width / 2f, y0 = v.Height * 0.17f;
            for (int i = 0; i < w.Effects.Count; ++i)
            {
                ViewEffect fx = w.Effects[i];
                if (fx.Kind != EffectKind.Streak || fx.Expired(now)) continue;
                float p = fx.Progress(now);
                int tier = KillStreak.Tier(fx.Value);
                float pop = 1f + (0.55f + 0.2f * tier) * Math.Max(0f, 1f - p * 7f);
                float a = p > 0.7f ? (1f - p) / 0.3f : 1f;
                Color c = tier == 0 ? Color.FromArgb(255, 236, 160) : (tier == 1 ? Color.FromArgb(255, 190, 90) : (tier == 2 ? Color.FromArgb(255, 120, 70) : Color.FromArgb(255, 80, 200)));
                float rise = p * 14f;
                GfxState gs = g.Save();
                g.TranslateTransform(cx, y0 - rise);
                g.ScaleTransform(pop, pop);
                _res.OutlinedText(g, fx.Text ?? "", _res.Huge, Color.FromArgb(Resources.Clamp((int)(255 * a)), c), 0f, 0f, _center);
                g.Restore(gs);
            }
            int n = w.Streak.Active(now);
            if (n >= 2)
            {
                float rem = w.Streak.Remaining(now);
                float bw = 150f, bx = cx - bw / 2f, by = y0 + 46f;
                _res.OutlinedText(g, "연속 x" + n, _res.Bold, Color.FromArgb(255, 226, 150), cx, by - 22f, _center);
                g.FillRectangle(_res.Brush(120, 10, 10, 10), bx, by, bw, 5f);
                g.FillRectangle(_res.Brush(230, rem > 0.3f ? 255 : 255, rem > 0.3f ? 200 : 90, 60), bx, by, bw * rem, 5f);
            }
        }
    }
}
