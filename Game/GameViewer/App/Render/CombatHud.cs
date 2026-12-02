//***************************************************************************
// CombatHud.cs : 전투 중 화면에 덮는 정보 - 보스 체력바(페이즈 눈금/격노/시전), 대상 창, 파티 창, 위험 지역 경고,
// 페이즈 알림 배너, 화면 밖 보스 방향 표시. 서버 패킷에 없는 보스 정보는 보스 데이터(Boss/BossPhase)와 체력 비율로 추정한 것이다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.World;

namespace GameViewer.App.Render
{
    public sealed class CombatHud
    {
        private readonly Resources _res;
        private readonly LiveHud _live;
        public CombatHud(Resources res) { _res = res; _live = new LiveHud(res); }

        /// <summary>화면에 크게 보여줄 보스. 지금 화면 안에 보이는 보스만 대상이다: 선택한 보스가 보이면 그것, 아니면 내게 가장 가까운 살아 있는 보스. 시야 밖이면 null(체력바를 그리지 않는다).</summary>
        public static Entity ActiveBoss(ViewerSession s, ViewState v, long now)
        {
            WorldModel w = s.World;
            Entity sel = w.Find(v.SelectedId);
            if (sel != null && sel.IsBoss && !sel.Dead && OnScreen(sel, v, now)) return sel;
            float sx = 0, sy = 0; bool has = s.SelfPos(now, out sx, out sy);
            Entity best = null; float bd = float.MaxValue;
            foreach (KeyValuePair<ulong, Entity> kv in w.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsBoss || e.Dead || !OnScreen(e, v, now)) continue;
                float x, y; e.PosAt(now, out x, out y);
                float d = has ? (x - sx) * (x - sx) + (y - sy) * (y - sy) : 0f;
                if (d < bd) { bd = d; best = e; }
            }
            return best;
        }

        /// <summary>엔티티가 지금 화면 안(창 가장자리 포함)에 있는가.</summary>
        private static bool OnScreen(Entity e, ViewState v, long now)
        {
            float x, y; e.PosAt(now, out x, out y);
            float px, py; v.ToScreen(x, y, out px, out py);
            return px >= 0f && px <= v.Width && py >= 0f && py <= v.Height;
        }

        public void Draw(IGfx g, ViewerSession s, ViewState v, long now)
        {
            if (s.State != SessionState.InZone) return;
            Entity boss = ActiveBoss(s, v, now);
            if (boss != null) DrawBossBar(g, s, boss, v, now);
            DrawTargetFrame(g, s, v, now);
            DrawPartyFrames(g, s, v, now);
            DrawOffscreenBoss(g, s, v, now);
            DrawDanger(g, s, v, now, boss != null ? 124 + HudRenderer.BossDrop : Math.Max(20f, HudTopFrame.Inset - 4f));
            DrawBanners(g, s, v, now);
        }

        // ------------------------------------------------------------------ 보스 체력바

        private void DrawBossBar(IGfx g, ViewerSession s, Entity boss, ViewState v, long now)
        {
            float zl, zr; HudRenderer.BossArea(v, out zl, out zr);          // 화면 가로 중앙(경험치바와 재화 표시에 닿지 않는 폭 안)
            float w = Math.Min(520f, zr - zl - 56f), h = 26f;
            float x = zl + (zr - zl - w) / 2, y = 60f + HudRenderer.BossDrop;      // 맨 윗줄(경험치바/재화) 아래
            float ratio = boss.MaxHp > 0 ? Math.Max(0f, Math.Min(1f, boss.Hp / (float)boss.MaxHp)) : 0f;
            float ghost = boss.MaxHp > 0 ? Math.Max(ratio, Math.Min(1f, boss.GhostHp / (float)boss.MaxHp)) : ratio;
            bool enraged = boss.IsEnraged;
            int phases = boss.Boss != null ? Math.Max(1, boss.Boss.Phases.Count) : 1;

            // 이름 줄
            string name = "★ " + s.World.NameOf(boss);
            _res.OutlinedText(g, name, _res.Huge, Color.FromArgb(255, 226, 120), x, y - 52, _left);
            if (phases > 1)
            {
                string ph = boss.BossPhase + " / " + phases + " 페이즈";
                _res.OutlinedText(g, ph, _res.Bold, Color.FromArgb(255, 245, 220), x + w, y - 40, _right);
            }
            if (enraged)
            {
                float pulse = 0.6f + 0.4f * (float)Math.Sin(now / 130.0);
                using (GraphicsPath bp = P.RoundPath(x + w - 150, y - 42, 62, 20, 8)) g.FillPath(_res.Brush((int)(220 * pulse), 220, 30, 24), bp);
                g.DrawString("격노", _res.Bold, _res.Brush(Color.White), new RectangleF(x + w - 150, y - 42, 62, 20), _res.Center);
            }

            // 바 본체: 금빛(격노 시 붉은) 프레임 + 알약형 체력바
            Color accent = enraged ? Color.FromArgb(240, 70, 56) : Color.FromArgb(222, 188, 112);
            if (enraged)
            {
                int ga = 50 + (int)(60 * (0.5 + 0.5 * Math.Sin(now / 130.0)));
                using (GraphicsPath gl = P.RoundPath(x - 9, y - 9, w + 18, h + 18, 14)) g.DrawPath(_res.Pen(ga, 255, 60, 40, 6f), gl);
            }
            float cyb = y + h / 2f;
            for (int sd = -1; sd <= 1; sd += 2)                                       // 좌우로 뻗는 금빛 날개 선
            {
                float ex = sd < 0 ? x - 12 : x + w + 12, tx = sd < 0 ? ex - 110 : ex + 110;
                using (LinearGradientBrush wl = GfxBrush.Linear(new RectangleF(Math.Min(ex, tx), cyb - 2, 110, 4), sd < 0 ? Color.FromArgb(0, accent) : Color.FromArgb(230, accent), sd < 0 ? Color.FromArgb(230, accent) : Color.FromArgb(0, accent), 0f))
                    g.FillRectangle(wl, Math.Min(ex, tx), cyb - 1.5f, 110, 3f);
                g.FillPolygon(_res.Brush(Color.FromArgb(200, accent)), new PointF[] { new PointF(ex + sd * 2, cyb), new PointF(ex - sd * 12, cyb - 9), new PointF(ex - sd * 12, cyb + 9) });
            }
            Ui.Frame(g, _res, x - 7, y - 7, w + 14, h + 14, 11, accent);
            using (GraphicsPath inner = P.RoundPath(x - 3, y - 3, w + 6, h + 6, 9)) g.DrawPath(_res.Pen(Color.FromArgb(150, Col.Light(accent, 0.2f)), 1.2f), inner);
            Color c1 = enraged ? Color.FromArgb(255, 110, 70) : Color.FromArgb(244, 104, 88);
            Color c2 = enraged ? Color.FromArgb(138, 14, 14) : Color.FromArgb(120, 18, 30);
            Ui.HpBar(g, _res, x, y, w, h, ratio, ghost, c1, c2, true);
            GfxState bs = g.Save();                                              // 채워진 부분 위를 지나가는 빛 띠 + 10% 눈금
            using (GraphicsPath tp = P.RoundPath(x, y, w, h, 9f)) g.SetClip(tp, CombineMode.Intersect);
            float fw = w * ratio;
            if (fw > 12f)
            {
                float bandX = x - 90f + (now % 2800) / 2800f * (fw + 90f);
                using (LinearGradientBrush sb = GfxBrush.Linear(new RectangleF(bandX, y, 90f, h), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 0f))
                {
                    ColorBlend cbd = new ColorBlend(3);
                    cbd.Colors = new Color[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) };
                    cbd.Positions = new float[] { 0f, 0.5f, 1f };
                    sb.InterpolationColors = cbd;
                    g.SetClip(new RectangleF(x, y, fw, h), CombineMode.Intersect);
                    g.FillRectangle(sb, bandX, y, 90f, h);
                }
            }
            g.Restore(bs);
            for (int k = 1; k < 10; ++k) g.DrawLine(_res.Pen(k == 5 ? 120 : 70, 0, 0, 0, 1f), x + w * k / 10f, y + 2, x + w * k / 10f, y + h - 2);
            WorldRenderer.DrawPhaseTicks(g, boss, x, y + 2, w, h - 4);
            float mx = x + w / 2f, my = y - 9f;                                       // 위쪽 가운데 왕관 장식
            g.FillPolygon(_res.Brush(Color.FromArgb(235, accent)), new PointF[] { new PointF(mx - 20, my + 2), new PointF(mx - 20, my - 6), new PointF(mx - 10, my - 1), new PointF(mx, my - 10), new PointF(mx + 10, my - 1), new PointF(mx + 20, my - 6), new PointF(mx + 20, my + 2) });
            g.DrawPolygon(_res.Pen(200, 40, 26, 8, 1.2f), new PointF[] { new PointF(mx - 20, my + 2), new PointF(mx - 20, my - 6), new PointF(mx - 10, my - 1), new PointF(mx, my - 10), new PointF(mx + 10, my - 1), new PointF(mx + 20, my - 6), new PointF(mx + 20, my + 2) });
            g.FillEllipse(_res.Brush(255, enraged ? 255 : 120, enraged ? 90 : 200, enraged ? 60 : 255), mx - 3, my - 4, 6, 6);
            DrawPhaseLabels(g, boss, x, y, w, h);
            // 좌우 장식 마름모
            PointF[] dl = { new PointF(x - 14, y + h / 2), new PointF(x - 6, y + h / 2 - 6), new PointF(x + 2, y + h / 2), new PointF(x - 6, y + h / 2 + 6) };
            PointF[] dr = { new PointF(x + w + 14, y + h / 2), new PointF(x + w + 6, y + h / 2 - 6), new PointF(x + w - 2, y + h / 2), new PointF(x + w + 6, y + h / 2 + 6) };
            g.FillPolygon(_res.Brush(accent), dl); g.FillPolygon(_res.Brush(accent), dr);
            string txt = boss.Hp.ToString("N0") + " / " + boss.MaxHp.ToString("N0") + "  (" + (ratio * 100f).ToString("0") + "%)";
            _res.OutlinedText(g, txt, _res.Normal, Color.White, x + w / 2, y + 4, _center2);

            // 시전 중이면 어떤 스킬인지, 몇 초 남았는지
            if (boss.Casting && boss.CastTimeMs > 0)
            {
                float p = Math.Max(0f, Math.Min(1f, (now - boss.CastStartMs) / (float)boss.CastTimeMs));
                float cy = y + h + 12, cw = w * 0.62f, cx = x + (w - cw) / 2;
                Ui.HpBar(g, _res, cx, cy, cw, 12, p, p, Color.FromArgb(255, 190, 90), Color.FromArgb(214, 84, 26), true);
                float left = Math.Max(0f, (boss.CastTimeMs - (now - boss.CastStartMs)) / 1000f);
                _res.OutlinedText(g, s.Data.SkillName(boss.CastSkillId) + "  " + left.ToString("0.0") + "s", _res.Normal, Color.FromArgb(255, 226, 190), x + w / 2, cy + 14, _center2);
            }
        }

        /// <summary>바 아래에 페이즈 경계(P2, P3 ...)를 표시하고, 도달한 것은 금색, 남은 것은 회색으로 보여준다. 왼쪽에는 다음 페이즈까지의 체력 구간을 적는다.</summary>
        private void DrawPhaseLabels(IGfx g, Entity boss, float x, float y, float w, float h)
        {
            if (boss.Boss == null || boss.Boss.Phases.Count == 0) return;
            uint nextPct = 0; int nextPhase = 0;
            for (int i = 0; i < boss.Boss.Phases.Count; ++i)
            {
                BossPhaseRow ph = boss.Boss.Phases[i];
                if (ph.Phase <= 1 || ph.HpBelowPercent == 0 || ph.HpBelowPercent >= 100) continue;
                bool reached = boss.BossPhase >= (int)ph.Phase;
                float tx = x + w * ph.HpBelowPercent / 100f;
                _res.OutlinedText(g, "P" + ph.Phase, _res.Small, reached ? Color.FromArgb(255, 214, 110) : Color.FromArgb(170, 176, 184), tx, y + h + 1, _center2);
                if (!reached && (nextPhase == 0 || (int)ph.Phase < nextPhase)) { nextPhase = (int)ph.Phase; nextPct = ph.HpBelowPercent; }
            }
            string note = nextPhase > 0 ? "다음 P" + nextPhase + "  체력 " + nextPct + "% 이하" : "최종 페이즈";
            _res.OutlinedText(g, note, _res.Small, nextPhase > 0 ? Color.FromArgb(230, 220, 200) : Color.FromArgb(255, 150, 130), x, y + h + 1, _left);
        }

        // ------------------------------------------------------------------ 대상 창 / 파티 창

        /// <summary>대상 창이 끝나는 y(대상이 없으면 0). 그 아래에 추적창을 둔다.</summary>
        public static float TargetBottom { get; private set; }
        /// <summary>대상 창의 닫기 단추 영역(대상이 없으면 빈 영역). 누르면 대상을 해제한다(GameCanvas).</summary>
        public static RectangleF TargetCloseRect { get; private set; }
        /// <summary>파티 창이 끝나는 y(없으면 0).</summary>
        public static float PartyBottom { get; private set; }

        private void DrawTargetFrame(IGfx g, ViewerSession s, ViewState v, long now)
        {
            Entity t = s.World.Find(v.SelectedId);
            TargetBottom = 0f; TargetCloseRect = RectangleF.Empty;
            if (t == null) return;
            float x = 10, y = HudRenderer.LeftStackBottom + 8f, w = 250, h = 62;          // 왼쪽 위 막대와 정보 카드 아래
            TargetBottom = y + h;
            TargetCloseRect = new RectangleF(x + w - 23f, y + 5f, 17f, 17f);
            Ui.Frame(g, _res, x, y, w, h, 10, t.IsBoss ? Color.FromArgb(222, 188, 112) : (t.IsMonster ? Color.FromArgb(214, 110, 96) : Color.FromArgb(120, 170, 230)));
            string name = s.World.NameOf(t);
            Color nc = t.IsBoss ? Color.FromArgb(255, 214, 90) : (t.IsMonster ? Color.FromArgb(255, 200, 200) : Color.FromArgb(190, 225, 255));
            StrengthTier tier = StrengthTier.Unknown;
            if (t.IsMonster && !t.IsBoss && !t.Dead) tier = s.Data.MonsterTier(t.TemplateId, s.World.MyCombatPower);
            float nameX = x + 12;
            if (tier != StrengthTier.Unknown) { StrengthColors.DrawMark(g, _res, tier, nameX + 6f, y + 14f, 11f); nameX += 18f; }       // 이름 앞 강함 마크
            _res.OutlinedText(g, (t.IsBoss ? "★ " : "") + name + (t.Dead ? " (사망)" : ""), _res.Bold, nc, nameX, y + 5, _left);
            if (t.IsMonster && !t.Dead)
            {
                uint mp = s.Data.MonsterPower(t.TemplateId);
                StrengthTier textTier = s.Data.MonsterTier(t.TemplateId, s.World.MyCombatPower);
                if (textTier != StrengthTier.Unknown)
                    _res.OutlinedText(g, MonsterStrength.Label(textTier) + "  전투력 " + mp.ToString("N0"), _res.Small, StrengthColors.Of(textTier, Color.White), x + w - 32, y + 7, _right);
            }
            float ratio = t.MaxHp > 0 ? Math.Max(0f, Math.Min(1f, t.Hp / (float)t.MaxHp)) : 0f;
            float ghost = t.MaxHp > 0 ? Math.Max(ratio, Math.Min(1f, t.GhostHp / (float)t.MaxHp)) : ratio;
            Color tt, tb;
            if (t.IsMonster) Ui.FoeColors(out tt, out tb); else Ui.HpColors(ratio, out tt, out tb);
            Ui.HpBar(g, _res, x + 10, y + 26, w - 20, 14, ratio, ghost, tt, tb, true);
            _res.OutlinedText(g, t.Hp.ToString("N0") + " / " + t.MaxHp.ToString("N0"), _res.Small, Color.White, x + w / 2, y + 26, _center2);
            float sx, sy;
            if (s.SelfPos(now, out sx, out sy))
            {
                float tx, ty; t.PosAt(now, out tx, out ty);
                float d = (float)Math.Sqrt((tx - sx) * (tx - sx) + (ty - sy) * (ty - sy));
                g.DrawString("거리 " + d.ToString("0.0"), _res.Small, _res.Brush(Color.FromArgb(190, 210, 190)), x + 12, y + 43);
            }
            _live.DrawStatusRow(g, s.Data, t, x + 84, y + 41, 18f, 7, now, false);
            Ui.CloseButton(g, _res, TargetCloseRect, v.HasMouse && TargetCloseRect.Contains(v.MouseX, v.MouseY), t.IsBoss ? Color.FromArgb(222, 188, 112) : (t.IsMonster ? Color.FromArgb(214, 110, 96) : Color.FromArgb(120, 170, 230)));
        }

        private void DrawPartyFrames(IGfx g, ViewerSession s, ViewState v, long now)
        {
            WorldModel w = s.World;
            PartyBottom = 0f;
            List<Entity> list = new List<Entity>();
            foreach (KeyValuePair<ulong, Entity> kv in w.Entities)
                if (kv.Value.IsPlayer && kv.Key != w.SelfId) list.Add(kv.Value);
            if (list.Count == 0) return;
            list.Sort(delegate (Entity a, Entity b) { return a.Id.CompareTo(b.Id); });
            float x = 10, y = Math.Max(HudRenderer.LeftStackBottom, TargetBottom) + 8f;
            int n = Math.Min(5, list.Count);
            PartyBottom = y + 10 + n * 24;
            Ui.Frame(g, _res, x, y, 250, 10 + n * 24, 10, Color.FromArgb(120, 170, 230));
            for (int i = 0; i < n; ++i)
            {
                Entity e = list[i];
                float yy = y + 5 + i * 24;
                float ratio = e.MaxHp > 0 ? Math.Max(0f, Math.Min(1f, e.Hp / (float)e.MaxHp)) : 0f;
                float ghost = e.MaxHp > 0 ? Math.Max(ratio, Math.Min(1f, e.GhostHp / (float)e.MaxHp)) : ratio;
                Color nc = e.Dead ? Color.FromArgb(140, 140, 140) : Color.FromArgb(190, 225, 255);
                int rk = w.RankIconOf(e, s.Data.Ranks.Count > 0);
                if (rk >= 0) RankIcon.Draw(g, _res, rk, x + 15, yy + 9, 20f);
                _res.OutlinedText(g, w.NameOf(e), _res.Small, nc, x + (rk >= 0 ? 28 : 12), yy + 2, _left);
                Color pt, pb;
                if (e.Dead) { pt = Color.FromArgb(120, 120, 124); pb = Color.FromArgb(50, 50, 56); } else Ui.HpColors(ratio, out pt, out pb);
                Ui.HpBar(g, _res, x + 108, yy + 3, 132, 11, ratio, ghost, pt, pb, true);
                if (e.Casting) Ui.HpBar(g, _res, x + 108, yy + 15, 132, 4, Math.Max(0f, Math.Min(1f, (now - e.CastStartMs) / (float)Math.Max(1u, e.CastTimeMs))), 0f, Color.FromArgb(214, 170, 255), Color.FromArgb(112, 60, 190), false);
            }
        }

        // ------------------------------------------------------------------ 화면 밖 보스 / 위험 지역 / 배너

        private void DrawOffscreenBoss(IGfx g, ViewerSession s, ViewState v, long now)
        {
            float sx, sy;
            if (!s.SelfPos(now, out sx, out sy)) return;
            foreach (KeyValuePair<ulong, Entity> kv in s.World.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsBoss || e.Dead) continue;
                float x, y; e.PosAt(now, out x, out y);
                float px, py; v.ToScreen(x, y, out px, out py);
                if (px > 30 && px < v.Width - 30 && py > 30 && py < v.Height - 30) continue;
                float cx = v.Width / 2f, cy = v.Height / 2f;
                float dx = px - cx, dy = py - cy;
                float k = Math.Min((v.Width / 2f - 46) / Math.Max(1f, Math.Abs(dx)), (v.Height / 2f - 70) / Math.Max(1f, Math.Abs(dy)));
                float ix = cx + dx * k, iy = cy + dy * k;
                float ang = (float)Math.Atan2(dy, dx);
                PointF[] tri = {
                    new PointF(ix + (float)Math.Cos(ang) * 16, iy + (float)Math.Sin(ang) * 16),
                    new PointF(ix + (float)Math.Cos(ang + 2.5) * 12, iy + (float)Math.Sin(ang + 2.5) * 12),
                    new PointF(ix + (float)Math.Cos(ang - 2.5) * 12, iy + (float)Math.Sin(ang - 2.5) * 12) };
                int a = 170 + (int)(70 * Math.Sin(now / 200.0));
                g.FillPolygon(_res.Brush(Color.FromArgb(Math.Min(255, a), 255, 200, 70)), tri);
                g.DrawPolygon(_res.Pen(230, 60, 40, 10, 1.5f), tri);
                float d = (float)Math.Sqrt((x - sx) * (x - sx) + (y - sy) * (y - sy));
                _res.OutlinedText(g, "★ " + s.World.NameOf(e) + " " + d.ToString("0") + "m", _res.Small, Color.FromArgb(255, 226, 140), ix - (float)Math.Cos(ang) * 40, iy - (float)Math.Sin(ang) * 22 - 6, _center2);
            }
        }

        /// <summary>내가 보스(또는 누군가)의 시전 예고 지역 안에 있으면 화면 가장자리를 붉게 깜빡이고 경고한다.</summary>
        private void DrawDanger(IGfx g, ViewerSession s, ViewState v, long now, float textY)
        {
            WorldModel w = s.World;
            if (w.Self == null || w.Self.Dead) return;
            float sx, sy;
            if (!s.SelfPos(now, out sx, out sy)) return;
            bool danger = false;
            for (int i = 0; i < w.Effects.Count; ++i)
            {
                ViewEffect fx = w.Effects[i];
                if (fx.Kind != EffectKind.Telegraph || fx.EntityId == w.SelfId) continue;
                float dx = sx - fx.X, dy = sy - fx.Y;
                if (dx * dx + dy * dy <= fx.Radius * fx.Radius) { danger = true; break; }
            }
            if (danger)
            {
                int a = 60 + (int)(55 * (0.5 + 0.5 * Math.Sin(now / 90.0)));
                int e = 70;
                using (LinearGradientBrush t = GfxBrush.Linear(new Rectangle(0, 0, v.Width, e + 1), Color.FromArgb(a * 2, 230, 20, 20), Color.FromArgb(0, 230, 20, 20), LinearGradientMode.Vertical))
                    g.FillRectangle(t, 0, 0, v.Width, e);
                using (LinearGradientBrush b = GfxBrush.Linear(new Rectangle(0, v.Height - e - 1, v.Width, e + 1), Color.FromArgb(0, 230, 20, 20), Color.FromArgb(a * 2, 230, 20, 20), LinearGradientMode.Vertical))
                    g.FillRectangle(b, 0, v.Height - e, v.Width, e);
                _res.OutlinedText(g, "위험! 범위 밖으로 벗어나세요", _res.Big, Color.FromArgb(255, 120, 100), v.Width / 2f, textY + 30, _center2);
            }
        }

        private void DrawBanners(IGfx g, ViewerSession s, ViewState v, long now)
        {
            WorldModel w = s.World;
            for (int i = 0; i < w.Effects.Count; ++i)
            {
                ViewEffect fx = w.Effects[i];
                if (fx.Kind != EffectKind.Banner) continue;
                float p = fx.Progress(now);
                float inT = Math.Min(1f, p / 0.12f), outT = p > 0.78f ? (1f - p) / 0.22f : 1f;
                float a = Math.Max(0f, Math.Min(1f, Math.Min(inT, outT)));
                float cy = v.Height * 0.30f;
                float hh = 64f * (0.4f + 0.6f * inT);
                bool warn = fx.Variant == 1;
                if (warn)
                {
                    // 경보: 붉은 띠가 깜빡이고 위아래로 경고 줄무늬
                    float blink = 0.55f + 0.45f * (float)Math.Sin(now / 70.0);
                    g.FillRectangle(_res.Brush((int)(190 * a * blink), 150, 6, 6), 0, cy - hh / 2, v.Width, hh);
                    g.DrawLine(_res.Pen((int)(230 * a), 255, 90, 70, 3f), 0, cy - hh / 2, v.Width, cy - hh / 2);
                    g.DrawLine(_res.Pen((int)(230 * a), 255, 90, 70, 3f), 0, cy + hh / 2, v.Width, cy + hh / 2);
                    for (int sx = -40 + (int)((now / 12) % 40); sx < v.Width; sx += 40)
                    {
                        g.DrawLine(_res.Pen((int)(120 * a), 255, 200, 60, 6f), sx, cy - hh / 2 - 8, sx + 14, cy - hh / 2 - 2);
                        g.DrawLine(_res.Pen((int)(120 * a), 255, 200, 60, 6f), sx, cy + hh / 2 + 2, sx + 14, cy + hh / 2 + 8);
                    }
                    _res.OutlinedText(g, "\u26A0 " + (fx.Text ?? ""), _res.Huge, Color.FromArgb(Resources.Clamp((int)(255 * a)), 255, 236, 200), v.Width / 2f, cy - 2, _center2);
                    continue;
                }
                g.FillRectangle(_res.Brush((int)(150 * a), 20, 4, 4), 0, cy - hh / 2, v.Width, hh);
                g.DrawLine(_res.Pen((int)(200 * a), 255, 210, 120, 2f), 0, cy - hh / 2, v.Width, cy - hh / 2);
                g.DrawLine(_res.Pen((int)(200 * a), 255, 210, 120, 2f), 0, cy + hh / 2, v.Width, cy + hh / 2);
                _res.OutlinedText(g, fx.Text ?? "", _res.Huge, Color.FromArgb(Resources.Clamp((int)(255 * a)), 255, 232, 170), v.Width / 2f, cy - 2, _center2);
            }
        }

        private void Panel(IGfx g, float x, float y, float w, float h)
        {
            g.FillRectangle(_res.Brush(150, 10, 16, 12), x, y, w, h);
            g.DrawRectangle(_res.Pen(120, 200, 220, 190, 1f), x, y, w, h);
        }

        private readonly StringFormat _left = new StringFormat();
        private readonly StringFormat _right = new StringFormat { Alignment = StringAlignment.Far };
        private readonly StringFormat _center2 = new StringFormat { Alignment = StringAlignment.Center };
    }
}
