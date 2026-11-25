//***************************************************************************
// Windows.cs : 게임 위에 띄우는 창 - 월드맵(M), 설정(F2), 탭 로그 창(L).
// 창의 배치(영역 계산)는 static 함수로 열어 두어 GameCanvas 가 같은 식으로 클릭을 판정한다.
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
    public sealed class WindowsHud
    {
        private readonly Resources _res;
        private readonly StringFormat _left = new StringFormat();
        private readonly StringFormat _right = new StringFormat { Alignment = StringAlignment.Far };
        private readonly StringFormat _center = new StringFormat { Alignment = StringAlignment.Center };
        private readonly StringFormat _clip = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        private readonly List<LogLine> _tmp = new List<LogLine>(32);
        public WindowsHud(Resources res) { _res = res; }

        // ================================================================== 월드맵

        public static RectangleF MapWindow(ViewState v)
        {
            float mx = Math.Min(60f, v.Width * 0.06f), my = Math.Min(40f, v.Height * 0.06f);
            return new RectangleF(mx, my, Math.Max(200f, v.Width - mx * 2), Math.Max(160f, v.Height - my * 2));
        }

        public static RectangleF MapArea(ViewState v)
        {
            RectangleF w = MapWindow(v);
            return new RectangleF(w.X + 14, w.Y + 46, w.Width - 28, w.Height - 46 - 60);        // 아래에 범례 두 줄(몬스터 강함 / 표식)
        }

        /// <summary>현재 보기 상태(확대/중심)로 월드맵 좌표 변환기를 만든다.</summary>
        public static MapProjection MapProj(GameData d, ViewState v)
        {
            RectangleF a = MapArea(v);
            MapProjection m = new MapProjection();
            m.PanelX = a.X; m.PanelY = a.Y; m.PanelW = a.Width; m.PanelH = a.Height;
            m.WorldMinX = d.WorldMinX; m.WorldMinY = d.WorldMinY; m.WorldMaxX = d.WorldMaxX; m.WorldMaxY = d.WorldMaxY;
            m.Zoom = v.MapZoom;
            m.CenterX = float.IsNaN(v.MapCx) ? (d.WorldMinX + d.WorldMaxX) * 0.5f : v.MapCx;
            m.CenterY = float.IsNaN(v.MapCy) ? (d.WorldMinY + d.WorldMaxY) * 0.5f : v.MapCy;
            m.Clamp();
            return m;
        }

        public void DrawWorldMap(IGfx g, ViewerSession s, ViewState v, long now)
        {
            GameData d = s.Data;
            g.FillRectangle(_res.Brush(165, 0, 0, 0), 0, 0, v.Width, v.Height);
            RectangleF win = MapWindow(v);
            MapColors pal = MapPalette.For(ZoneTheme.Current);
            Ui.Frame(g, _res, win.X, win.Y, win.Width, win.Height, 12, pal.Accent);

            // 제목 줄: 존 이름 + 사용법 칩
            _res.OutlinedText(g, "월드맵", _res.Big, Color.FromArgb(255, 238, 190), win.X + 18, win.Y + 10, _left);
            float tw = g.MeasureString("월드맵", _res.Big).Width;
            MapChip(g, "존 " + s.ZoneId + "  " + ZoneTheme.NameOf(s.ZoneId), win.X + 18 + tw + 12f, win.Y + 15f, false, Color.FromArgb(246, 232, 186), pal.Accent);
            MapChip(g, "휠 확대   드래그 이동   클릭 이동   M / Esc 닫기", win.Right - 16f, win.Y + 15f, true, Color.FromArgb(214, 224, 214), pal.Accent);

            MapProjection m = MapProj(d, v);
            RectangleF area = MapArea(v);
            float wx0 = d.WorldMinX, wy0 = d.WorldMinY;

            GfxState gs = g.Save();
            using (GraphicsPath ap = P.RoundPath(area.X, area.Y, area.Width, area.Height, 6f)) g.SetClip(ap, CombineMode.Replace);
            g.FillRectangle(_res.Brush(255, 6, 8, 10), area);
            float x0 = m.ToScreenX(d.WorldMinX), y0 = m.ToScreenY(d.WorldMinY), x1 = m.ToScreenX(d.WorldMaxX), y1 = m.ToScreenY(d.WorldMaxY);
            // 지형 바탕: 왼쪽 위가 밝은 대각선 그라데이션
            using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(x0, y0, Math.Max(1f, x1 - x0), Math.Max(1f, y1 - y0) + 1f), Col.Light(pal.Bg, 0.14f), Col.Dark(pal.Bg, 0.3f), LinearGradientMode.ForwardDiagonal))
                g.FillRectangle(bg, x0, y0, x1 - x0, y1 - y0);
            if (d.Map != null) MapOverview.Draw(g, d.Map, m.ToScreenX(0), m.ToScreenY(0), m.ToScreenX(d.Map.WorldWidth), m.ToScreenY(d.Map.WorldHeight));          // 맵 파일 존: 지형 바탕을 맵 그림으로
            DrawGrid(g, d, m, area);

            // 몬스터 서식지: 가운데가 진한 붉은 빛 + 얇은 점선 테두리
            for (int i = 0; i < d.Spawns.Count; ++i)
            {
                SpawnRow sp = d.Spawns[i];
                float cx = m.ToScreenX(sp.X), cy = m.ToScreenY(sp.Y), r = Math.Max(5f, sp.Radius * m.Scale);
                if (cx + r < area.X || cx - r > area.Right || cy + r < area.Y || cy - r > area.Bottom) continue;
                bool boss = d.Bosses.ContainsKey(sp.MonsterId);
                StrengthTier tier = d.MonsterTier(sp.MonsterId, s.World.MyCombatPower);
                Color hc = boss ? Color.FromArgb(255, 196, 64) : StrengthColors.Of(tier, Color.FromArgb(236, 92, 80));      // 서식지 색 = 내 전투력 대비 강함 단계
                using (GraphicsPath ep = P.EllipsePath(cx, cy, r, r))
                using (PathGradientBrush pb = new PathGradientBrush(ep))
                {
                    pb.CenterColor = Color.FromArgb(boss ? 110 : 84, hc);
                    pb.SurroundColors = new Color[] { Color.FromArgb(boss ? 28 : 14, hc) };
                    g.FillPath(pb, ep);
                }
                using (Pen dp = new Pen(Color.FromArgb(boss ? 170 : 110, hc), 1f)) { dp.DashStyle = DashStyle.Dot; g.DrawEllipse(dp, cx - r, cy - r, r * 2, r * 2); }
                Bitmap icon = MonsterIcons.Get(sp.MonsterId);
                float isz = Math.Max(16f, Math.Min(boss ? 32f : 26f, r * 1.5f));          // 서식지가 작게 보이면 아이콘도 작게
                if (icon != null)
                {
                    InterpolationMode oldIm = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(icon, new RectangleF(cx - isz / 2f, cy - isz / 2f - 3f, isz, isz));
                    g.InterpolationMode = oldIm;
                }
                if (boss || m.Zoom >= 1.8f)
                {
                    string nm = (boss ? "★ " : "") + d.MonsterName(sp.MonsterId) + (sp.Count > 1 ? " x" + sp.Count : "") + (tier != StrengthTier.Unknown ? "  [" + MonsterStrength.Label(tier) + "]" : "");
                    _res.OutlinedText(g, nm, _res.Small, boss ? Color.FromArgb(255, 226, 140) : StrengthColors.Of(tier, Color.FromArgb(255, 204, 198)), cx, icon != null ? cy + isz / 2f - 1f : cy - 7f, _center);
                }
            }
            // 장애물: 그림자 + 위가 밝은 그라데이션 + 윤곽
            for (int i = 0; i < d.Blocks.Count; ++i)
            {
                BlockRow b = d.Blocks[i];
                if (b.IsCircle)
                {
                    float r = Math.Max(2.2f, b.R * m.Scale), cx = m.ToScreenX(b.X), cy = m.ToScreenY(b.Y);
                    if (cx + r < area.X || cx - r > area.Right || cy + r < area.Y || cy - r > area.Bottom) continue;
                    g.FillEllipse(_res.Brush(80, 0, 0, 0), cx - r + 1f, cy - r + 1.6f, r * 2, r * 2);
                    g.FillEllipse(_res.Brush(pal.Tree), cx - r, cy - r, r * 2, r * 2);
                    g.FillEllipse(_res.Brush(Color.FromArgb(110, Col.Light(pal.Tree, 0.6f))), cx - r * 0.62f, cy - r * 0.7f, r * 1.0f, r * 0.85f);
                    g.DrawEllipse(_res.Pen(Color.FromArgb(160, Col.Dark(pal.Tree, 0.55f)), 1f), cx - r, cy - r, r * 2, r * 2);
                }
                else
                {
                    float bx = m.ToScreenX(b.X), by = m.ToScreenY(b.Y), bw = Math.Max(2.5f, b.W * m.Scale), bh = Math.Max(2.5f, b.H * m.Scale);
                    if (bx + bw < area.X || bx > area.Right || by + bh < area.Y || by > area.Bottom) continue;
                    bool pool = ZoneTheme.IsPool(ZoneTheme.CurrentZoneId, b.X, b.Y, b.W, b.H);
                    Color c = pool ? pal.Pool : pal.Rock;
                    float rad = Math.Min(3f, Math.Min(bw, bh) / 3f);
                    if (!pool) using (GraphicsPath sh = P.RoundPath(bx + 1f, by + 1.6f, bw, bh, rad)) g.FillPath(_res.Brush(80, 0, 0, 0), sh);
                    using (GraphicsPath rp = P.RoundPath(bx, by, bw, bh, rad))
                    {
                        using (LinearGradientBrush rb = GfxBrush.Linear(new RectangleF(bx, by, bw, bh + 1f), Col.Light(c, pool ? 0.22f : 0.3f), Col.Dark(c, 0.24f), LinearGradientMode.Vertical))
                            g.FillPath(rb, rp);
                        g.DrawPath(_res.Pen(Color.FromArgb(pool ? 130 : 170, Col.Dark(c, 0.6f)), 1f), rp);
                    }
                    if (pool && bw > 10f && bh > 10f)
                        for (int k2 = 1; k2 <= 2; ++k2) g.DrawLine(_res.Pen(Color.FromArgb(110, Col.Light(c, 0.7f)), 1f), bx + bw * 0.18f, by + bh * 0.3f * k2, bx + bw * (0.5f + 0.1f * k2), by + bh * 0.3f * k2);
                }
            }
            // 가장자리 비네트
            using (GraphicsPath vp = new GraphicsPath())
            {
                vp.AddRectangle(area);
                using (PathGradientBrush pb = new PathGradientBrush(vp))
                {
                    pb.CenterColor = Color.FromArgb(0, 0, 0, 0);
                    pb.SurroundColors = new Color[] { Color.FromArgb(90, 0, 0, 0) };
                    g.FillPath(pb, vp);
                }
            }
            // 관문
            for (int i = 0; i < d.Gates.Count; ++i) MapGate(g, d, d.Gates[i], m, area);

            // 엔티티: 아이템 -> 죽은 몬스터 -> 산 몬스터 -> 동료
            for (int pass = 0; pass < 4; ++pass)
                foreach (KeyValuePair<ulong, Entity> kv in s.World.Entities)
                {
                    Entity e = kv.Value;
                    if (e.Id == s.World.SelfId || (e.IsBoss && !e.Dead)) continue;
                    int layer = e.IsItem ? 0 : (e.IsMonster ? (e.Dead ? 1 : 2) : 3);
                    if (layer != pass) continue;
                    float ex, ey; e.PosAt(now, out ex, out ey);
                    float sx = m.ToScreenX(ex), sy = m.ToScreenY(ey);
                    if (sx < area.X - 6 || sx > area.Right + 6 || sy < area.Y - 6 || sy > area.Bottom + 6) continue;
                    if (pass == 0) MapMarks.Diamond(g, _res, sx, sy, 3.6f, Color.FromArgb(235, 255, 214, 90), Color.FromArgb(210, 70, 46, 6));
                    else if (pass == 1) g.FillEllipse(_res.Brush(110, 130, 130, 136), sx - 2.4f, sy - 2.4f, 4.8f, 4.8f);
                    else MapMarks.Dot(g, _res, sx, sy, e.IsMonster ? 3.6f : 4.6f, pass == 2 ? Color.FromArgb(255, 255, 84, 84) : Color.FromArgb(255, 112, 190, 255), pass == 2 ? Color.FromArgb(230, 70, 8, 8) : Color.FromArgb(230, 8, 30, 70));
                }
            // 보스
            foreach (KeyValuePair<ulong, Entity> kv in s.World.Entities)
            {
                Entity e = kv.Value;
                if (!e.IsBoss || e.Dead) continue;
                float ex, ey; e.PosAt(now, out ex, out ey);
                float sx = m.ToScreenX(ex), sy = m.ToScreenY(ey);
                float ph = (now % 1400) / 1400f, pr = 8f + 20f * ph;
                g.DrawEllipse(_res.Pen((int)(210 * (1f - ph)), 255, 200, 60, 1.8f), sx - pr, sy - pr, pr * 2, pr * 2);
                g.FillEllipse(_res.Brush(70, 255, 190, 50), sx - 13f, sy - 13f, 26f, 26f);
                MapMarks.Star(g, _res, sx, sy, 9f, Color.FromArgb(255, 255, 214, 74), Color.FromArgb(240, 90, 44, 0));
                _res.OutlinedText(g, s.World.NameOf(e), _res.Small, Color.FromArgb(255, 226, 140), sx, sy + 11, _center);
            }
            // 이동 목적지
            Entity meE = s.World.Self;
            if (meE != null && !meE.Dead && meE.Moving)
            {
                float mx, my; meE.PosAt(now, out mx, out my);
                float ox = m.ToScreenX(mx), oy = m.ToScreenY(my), dx = m.ToScreenX(meE.DestX), dy = m.ToScreenY(meE.DestY);
                g.DrawLine(_res.Pen(150, 0, 0, 0, 3.4f), ox, oy, dx, dy);
                using (Pen dp = new Pen(Color.FromArgb(230, 255, 240, 130), 1.6f)) { dp.DashStyle = DashStyle.Dash; g.DrawLine(dp, ox, oy, dx, dy); }
                float pr = 5f + 3f * (float)Math.Abs(Math.Sin(now / 220.0));
                g.DrawEllipse(_res.Pen(200, 255, 245, 140, 1.5f), dx - pr * 1.6f, dy - pr * 1.6f, pr * 3.2f, pr * 3.2f);
                g.DrawLine(_res.Pen(230, 0, 0, 0, 4f), dx - pr, dy - pr, dx + pr, dy + pr);
                g.DrawLine(_res.Pen(230, 0, 0, 0, 4f), dx - pr, dy + pr, dx + pr, dy - pr);
                g.DrawLine(_res.Pen(255, 255, 245, 140, 2.4f), dx - pr, dy - pr, dx + pr, dy + pr);
                g.DrawLine(_res.Pen(255, 255, 245, 140, 2.4f), dx - pr, dy + pr, dx + pr, dy - pr);
            }
            // 현재 화면 범위
            float vx0 = m.ToScreenX(v.ToWorldX(0)), vy0 = m.ToScreenY(v.ToWorldY(0)), vx1 = m.ToScreenX(v.ToWorldX(v.Width)), vy1 = m.ToScreenY(v.ToWorldY(v.Height));
            g.DrawRectangle(_res.Pen(110, 0, 0, 0, 3f), vx0, vy0, vx1 - vx0, vy1 - vy0);
            g.DrawRectangle(_res.Pen(225, 255, 255, 255, 1.2f), vx0, vy0, vx1 - vx0, vy1 - vy0);
            // 나
            if (meE != null && !meE.Dead)
            {
                float px, py; meE.PosAt(now, out px, out py);
                float sx = m.ToScreenX(px), sy = m.ToScreenY(py);
                float fx = meE.Moving ? meE.DestX - px : meE.FaceX, fy = meE.Moving ? meE.DestY - py : meE.FaceY;
                float fl = (float)Math.Sqrt(fx * fx + fy * fy);
                if (fl < 0.0001f) { fx = 0f; fy = -1f; } else { fx /= fl; fy /= fl; }
                float qx = -fy, qy = fx, glow = 15f + 2f * (float)Math.Sin(now / 300.0);
                using (GraphicsPath gp = P.EllipsePath(sx, sy, glow, glow))
                using (PathGradientBrush pb = new PathGradientBrush(gp))
                {
                    pb.CenterColor = Color.FromArgb(120, 255, 232, 90);
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, 255, 232, 90) };
                    g.FillPath(pb, gp);
                }
                PointF[] arrow = new PointF[]
                {
                    new PointF(sx + fx * 11f, sy + fy * 11f),
                    new PointF(sx - fx * 7f + qx * 7.4f, sy - fy * 7f + qy * 7.4f),
                    new PointF(sx - fx * 3f, sy - fy * 3f),
                    new PointF(sx - fx * 7f - qx * 7.4f, sy - fy * 7f - qy * 7.4f),
                };
                using (Pen o = new Pen(Color.FromArgb(235, 40, 26, 0), 3f) { LineJoin = LineJoin.Round }) g.DrawPolygon(o, arrow);
                g.FillPolygon(_res.Brush(255, 255, 236, 96), arrow);
                using (Pen hi = new Pen(Color.FromArgb(230, 255, 255, 220), 1.1f) { LineJoin = LineJoin.Round }) g.DrawPolygon(hi, arrow);
            }
            // 월드 경계
            g.DrawRectangle(_res.Pen(190, 220, 200, 150, 1.5f), x0, y0, x1 - x0, y1 - y0);
            // 축척 막대(왼쪽 아래): 100 월드 단위
            float sw = 100f * m.Scale, bx0 = area.X + 14f, by0 = area.Bottom - 16f;
            if (sw >= 20f && sw < area.Width * 0.5f)
            {
                g.DrawLine(_res.Pen(200, 0, 0, 0, 4f), bx0, by0, bx0 + sw, by0);
                g.DrawLine(_res.Pen(240, 236, 240, 226, 2f), bx0, by0, bx0 + sw, by0);
                g.DrawLine(_res.Pen(240, 236, 240, 226, 2f), bx0, by0 - 4f, bx0, by0 + 4f);
                g.DrawLine(_res.Pen(240, 236, 240, 226, 2f), bx0 + sw, by0 - 4f, bx0 + sw, by0 + 4f);
                _res.OutlinedText(g, "100", _res.Small, Color.FromArgb(236, 240, 226), bx0 + sw / 2f, by0 - 18f, _center);
            }
            g.Restore(gs);
            // 지도 테두리: 금속 + 안쪽 어두운 선
            using (GraphicsPath op = P.RoundPath(area.X - 1f, area.Y - 1f, area.Width + 2f, area.Height + 2f, 7f))
            using (LinearGradientBrush eb = GfxBrush.Linear(new RectangleF(area.X, area.Y, area.Width, area.Height + 1f), Color.FromArgb(255, 240, 212, 134), Color.FromArgb(255, 118, 82, 32), LinearGradientMode.Vertical))
            using (Pen ep = new Pen(eb, 2.4f))
                g.DrawPath(ep, op);
            using (GraphicsPath ip = P.RoundPath(area.X + 1.2f, area.Y + 1.2f, area.Width - 2.4f, area.Height - 2.4f, 6f))
                g.DrawPath(_res.Pen(150, 0, 0, 0, 1.2f), ip);

            // 마우스 아래 정보: 서식지 위면 몬스터 능력치 카드, 아니면 좌표 칩
            if (v.MouseX >= 0 && m.Contains(v.MouseX, v.MouseY))
            {
                float wx = m.ToWorldX(v.MouseX), wy = m.ToWorldY(v.MouseY);
                SpawnRow hit = null; float best = float.MaxValue;
                for (int i = 0; i < d.Spawns.Count; ++i)
                {
                    SpawnRow sp = d.Spawns[i];
                    float dx = wx - sp.X, dy = wy - sp.Y, d2 = dx * dx + dy * dy;
                    if (d2 <= sp.Radius * sp.Radius && d2 < best) { hit = sp; best = d2; }          // 겹치면 중심이 가까운 서식지
                }
                if (hit != null) DrawSpawnTip(g, d, s, hit, wx, wy, v.MouseX, v.MouseY, area);
                else
                {
                    string tip = "(" + wx.ToString("0") + ", " + wy.ToString("0") + ")";
                    float tw2 = g.MeasureString(tip, _res.Small).Width + 14;
                    float tx = Math.Min(v.MouseX + 14, area.Right - tw2 - 2), ty = Math.Min(v.MouseY + 16, area.Bottom - 24);
                    using (GraphicsPath tp = P.RoundPath(tx, ty, tw2, 21, 6f))
                    {
                        g.FillPath(_res.Brush(228, 10, 14, 18), tp);
                        g.DrawPath(_res.Pen(170, 226, 200, 130, 1f), tp);
                    }
                    g.DrawString(tip, _res.Small, _res.Brush(Color.White), tx + 7, ty + 4);
                }
            }

            // 범례 윗줄: 몬스터 강함(내 전투력 대비). 이름 앞 ◆ 와 서식지 색이 이 색이다
            float lgy = win.Bottom - 51f, lgx = win.X + 18f;
            g.DrawString("몬스터 강함 (내 전투력 대비)", _res.Small, _res.Brush(Color.FromArgb(200, 214, 204)), lgx, lgy + 1f);
            lgx += g.MeasureString("몬스터 강함 (내 전투력 대비)", _res.Small).Width + 14f;
            bool ranges = win.Width >= 760f;
            foreach (StrengthTier tr in new StrengthTier[] { StrengthTier.Weak, StrengthTier.Even, StrengthTier.Strong, StrengthTier.Deadly })
                lgx = LegendStrength(g, lgx, lgy, tr, ranges) + 14f;

            // 범례: 실제 표식 모양과 같게
            float ly = win.Bottom - 29f, lx = win.X + 18f;
            lx = LegendArrow(g, lx, ly, "나") + 14;
            lx = LegendDot(g, lx, ly, Color.FromArgb(112, 190, 255), "플레이어") + 14;
            lx = LegendDot(g, lx, ly, Color.FromArgb(255, 84, 84), "몬스터") + 14;
            lx = LegendStar(g, lx, ly, "보스") + 14;
            lx = Legend(g, lx, ly, Color.FromArgb(150, 236, 92, 80), "서식지") + 14;
            lx = Legend(g, lx, ly, pal.Pool, "물/용암") + 14;
            lx = Legend(g, lx, ly, pal.Rock, "장애물") + 14;
            MapChip(g, "확대 x" + m.Zoom.ToString("0.0"), win.Right - 16f, ly - 1f, true, Color.FromArgb(214, 224, 214), pal.Accent);
        }

        /// <summary>범례의 강함 한 칸: 마크(◆) + 단계 이름 + (넓으면) 비율 구간.</summary>
        private float LegendStrength(IGfx g, float x, float y, StrengthTier t, bool range)
        {
            StrengthColors.DrawMark(g, _res, t, x + 6f, y + 9f, 10f);
            string label = MonsterStrength.Label(t);
            g.DrawString(label, _res.Small, _res.Brush(StrengthColors.Of(t, Color.White)), x + 16f, y + 1f);
            float ex = x + 16f + g.MeasureString(label, _res.Small).Width;
            if (!range) return ex;
            string rng = MonsterStrength.RangeText(t);
            g.DrawString(rng, _res.Small, _res.Brush(Color.FromArgb(150, 166, 158)), ex + 4f, y + 1f);
            return ex + 4f + g.MeasureString(rng, _res.Small).Width;
        }

        /// <summary>월드맵에서 몬스터 서식지에 마우스를 올렸을 때의 카드: 아이콘 + 이름 + 서식지, 강함 단계와 전투력, 능력치 표, 좌표.</summary>
        private void DrawSpawnTip(IGfx g, GameData d, ViewerSession s, SpawnRow sp, float wx, float wy, float mouseX, float mouseY, RectangleF area)
        {
            MonsterRow mr = d.Monster(sp.MonsterId);
            bool boss = d.Bosses.ContainsKey(sp.MonsterId);
            uint mp = d.MonsterPower(sp.MonsterId), mine = s.World.MyCombatPower;
            StrengthTier tier = MonsterStrength.Tier(mp, mine);
            Color tc = boss ? Color.FromArgb(255, 196, 64) : StrengthColors.Of(tier, Color.FromArgb(236, 92, 80));
            List<KeyValuePair<string, string>> stats = MonsterStrength.StatLines(mr);
            const float W = 258f, PadX = 12f, HeadH = 46f, RowH = 19f;
            int rows = (stats.Count + 1) / 2;
            float powerH = mp > 0 ? 40f : 0f;
            float H = HeadH + powerH + (rows > 0 ? 8f + rows * RowH : 0f) + 24f;
            float tx = mouseX + 16f, ty = mouseY + 18f;
            if (tx + W > area.Right - 2f) tx = mouseX - W - 16f;
            if (tx < area.X + 2f) tx = area.X + 2f;
            if (ty + H > area.Bottom - 2f) ty = area.Bottom - H - 2f;
            if (ty < area.Y + 2f) ty = area.Y + 2f;

            using (GraphicsPath bgp = P.RoundPath(tx, ty, W, H, 8f))
            {
                g.FillPath(_res.Brush(240, 9, 13, 18), bgp);
                g.DrawPath(_res.Pen(200, 226, 200, 130, 1.2f), bgp);
            }
            g.FillRectangle(_res.Brush(Color.FromArgb(boss ? 230 : 210, tc)), tx + 10f, ty + 1.5f, W - 20f, 2.2f);          // 윗줄: 강함 색 띠

            // 머리: 아이콘, 이름, 서식지
            Bitmap icon = MonsterIcons.Get(sp.MonsterId);
            float nx = tx + PadX;
            if (icon != null)
            {
                InterpolationMode oldIm = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(icon, new RectangleF(tx + 8f, ty + 7f, 34f, 34f));
                g.InterpolationMode = oldIm;
                nx = tx + 48f;
            }
            g.DrawString((boss ? "★ " : "") + d.MonsterName(sp.MonsterId), _res.Bold, _res.Brush(boss ? Color.FromArgb(255, 226, 140) : Color.FromArgb(246, 240, 226)), new RectangleF(nx, ty + 8f, tx + W - nx - PadX, 20f), _clip);
            g.DrawString((boss ? "보스 서식지" : "서식지") + " · " + sp.Count + "마리", _res.Small, _res.Brush(Color.FromArgb(160, 174, 166)), nx, ty + 27f);
            float cy = ty + HeadH;

            // 강함 단계 + 전투력 (내 전투력을 모르면 단계 없이 전투력만)
            if (mp > 0)
            {
                g.FillRectangle(_res.Brush(40, 255, 255, 255), tx + PadX, cy, W - PadX * 2f, 1f);
                float lx0 = tx + PadX;
                if (tier != StrengthTier.Unknown)
                {
                    StrengthColors.DrawMark(g, _res, tier, lx0 + 6f, cy + 14f, 11f);
                    lx0 += 18f;
                    g.DrawString(MonsterStrength.Label(tier), _res.Bold, _res.Brush(tc), lx0, cy + 6f);
                }
                g.DrawString("전투력 " + mp.ToString("N0"), _res.Bold, _res.Brush(Color.FromArgb(236, 240, 232)), new RectangleF(tx + PadX, cy + 6f, W - PadX * 2f, 20f), _right);
                string ratio = tier != StrengthTier.Unknown ? MonsterStrength.RatioText(mp, mine) + "  (" + MonsterStrength.RangeText(tier) + ")" : "내 전투력을 아직 모릅니다";
                g.DrawString(ratio, _res.Small, _res.Brush(Color.FromArgb(150, 166, 158)), tx + PadX, cy + 23f);
                cy += powerH;
            }

            // 능력치 표: 2열
            if (rows > 0)
            {
                g.FillRectangle(_res.Brush(40, 255, 255, 255), tx + PadX, cy + 2f, W - PadX * 2f, 1f);
                float colW = (W - PadX * 2f - 16f) / 2f;
                for (int i = 0; i < stats.Count; ++i)
                {
                    float rx = tx + PadX + (i % 2) * (colW + 16f), ry = cy + 8f + (i / 2) * RowH;
                    g.DrawString(stats[i].Key, _res.Small, _res.Brush(Color.FromArgb(150, 166, 158)), rx, ry);
                    g.DrawString(stats[i].Value, _res.Small, _res.Brush(Color.FromArgb(236, 240, 232)), new RectangleF(rx, ry, colW, RowH), _right);
                }
                cy += 8f + rows * RowH;
            }
            g.DrawString("(" + wx.ToString("0") + ", " + wy.ToString("0") + ")", _res.Small, _res.Brush(Color.FromArgb(120, 134, 128)), tx + PadX, cy + 4f);
        }

        private void MapChip(IGfx g, string text, float x, float y, bool right, Color textColor, Color accent)
        {
            float cw = g.MeasureString(text, _res.Small).Width + 16f, ch = 20f, cx = right ? x - cw : x;
            using (GraphicsPath p = P.RoundPath(cx, y, cw, ch, 10f))
            {
                g.FillPath(_res.Brush(150, 6, 10, 16), p);
                g.DrawPath(_res.Pen(Color.FromArgb(130, accent), 1f), p);
            }
            g.DrawString(text, _res.Small, _res.Brush(textColor), new RectangleF(cx, y + 1f, cw, ch), _center);
        }

        /// <summary>월드 경계의 관문: 가장자리 빛 띠 + 바깥을 가리키는 화살표 + 건너편 존 이름 칩.</summary>
        private void MapGate(IGfx g, GameData d, ZoneGate gt, MapProjection m, RectangleF area)
        {
            float cx, cy; ZoneGates.CenterOf(gt, d.WorldMinX, d.WorldMinY, d.WorldMaxX, d.WorldMaxY, out cx, out cy);
            float gx = m.ToScreenX(cx), gy = m.ToScreenY(cy), half = Math.Max(8f, gt.Width * m.Scale * 0.5f);
            float ox = 0f, oy = 0f;
            switch (gt.Edge) { case 'W': ox = -1f; break; case 'E': ox = 1f; break; case 'N': oy = -1f; break; default: oy = 1f; break; }
            float ax = Math.Abs(oy), ay = Math.Abs(ox);
            Color ac = MapPalette.For(ZoneTheme.For(gt.TargetZone)).Accent;
            Color lit = Color.FromArgb(255, Math.Min(255, ac.R + 40), Math.Min(255, ac.G + 40), Math.Min(255, ac.B + 40));
            g.DrawLine(_res.Pen(Color.FromArgb(80, ac), 9f), gx - ax * half, gy - ay * half, gx + ax * half, gy + ay * half);
            g.DrawLine(_res.Pen(Color.FromArgb(160, 0, 0, 0), 4f), gx - ax * half, gy - ay * half, gx + ax * half, gy + ay * half);
            g.DrawLine(_res.Pen(lit, 2.4f), gx - ax * half, gy - ay * half, gx + ax * half, gy + ay * half);
            float bx = gx - ox * 12f, by = gy - oy * 12f;
            PointF[] tri = new PointF[]
            {
                new PointF(bx + ox * 8f, by + oy * 8f),
                new PointF(bx - ox * 4f + ay * 7f, by - oy * 4f + ax * 7f),
                new PointF(bx - ox * 4f - ay * 7f, by - oy * 4f - ax * 7f),
            };
            using (Pen o = new Pen(Color.FromArgb(220, 0, 0, 0), 2.6f) { LineJoin = LineJoin.Round }) g.DrawPolygon(o, tri);
            g.FillPolygon(_res.Brush(lit), tri);
            string name = ZoneTheme.NameOf(gt.TargetZone);
            if (string.IsNullOrEmpty(name)) return;
            float tw = g.MeasureString(name, _res.Small).Width + 14f, tx = gx - ox * 30f - tw / 2f, ty = gy - oy * 30f - 9f;
            tx = Math.Max(area.X + 4f, Math.Min(area.Right - tw - 4f, tx)); ty = Math.Max(area.Y + 4f, Math.Min(area.Bottom - 22f, ty));
            using (GraphicsPath p = P.RoundPath(tx, ty, tw, 18f, 9f))
            {
                g.FillPath(_res.Brush(170, 6, 10, 16), p);
                g.DrawPath(_res.Pen(Color.FromArgb(170, lit), 1f), p);
            }
            g.DrawString(name, _res.Small, _res.Brush(lit), new RectangleF(tx, ty + 1f, tw, 18f), _center);
        }

        private float LegendDot(IGfx g, float x, float y, Color c, string text)
        {
            MapMarks.Dot(g, _res, x + 6f, y + 9f, 4.5f, c, Color.FromArgb(220, 8, 12, 20));
            g.DrawString(text, _res.Small, _res.Brush(Color.FromArgb(225, 232, 225)), x + 16, y + 1);
            return x + 16 + g.MeasureString(text, _res.Small).Width;
        }

        private float LegendStar(IGfx g, float x, float y, string text)
        {
            MapMarks.Star(g, _res, x + 6f, y + 9f, 6.5f, Color.FromArgb(255, 214, 74), Color.FromArgb(240, 90, 44, 0));
            g.DrawString(text, _res.Small, _res.Brush(Color.FromArgb(225, 232, 225)), x + 16, y + 1);
            return x + 16 + g.MeasureString(text, _res.Small).Width;
        }

        private float LegendArrow(IGfx g, float x, float y, string text)
        {
            PointF[] a = new PointF[] { new PointF(x + 6f, y + 1.5f), new PointF(x + 12f, y + 15f), new PointF(x + 6f, y + 11.5f), new PointF(x, y + 15f) };
            using (Pen o = new Pen(Color.FromArgb(235, 40, 26, 0), 2f) { LineJoin = LineJoin.Round }) g.DrawPolygon(o, a);
            g.FillPolygon(_res.Brush(Color.FromArgb(255, 236, 96)), a);
            g.DrawString(text, _res.Small, _res.Brush(Color.FromArgb(225, 232, 225)), x + 17, y + 1);
            return x + 17 + g.MeasureString(text, _res.Small).Width;
        }

        private float Legend(IGfx g, float x, float y, Color c, string text)
        {
            g.FillEllipse(_res.Brush(c), x, y + 3, 11, 11);
            g.DrawString(text, _res.Small, _res.Brush(Color.FromArgb(225, 232, 225)), x + 15, y + 1);
            return x + 15 + g.MeasureString(text, _res.Small).Width;
        }

        private void DrawGrid(IGfx g, GameData d, MapProjection m, RectangleF area)
        {
            float step = m.Zoom >= 4f ? 25f : (m.Zoom >= 2f ? 50f : 100f);
            float gx = (float)Math.Ceiling(d.WorldMinX / step) * step;
            for (; gx <= d.WorldMaxX; gx += step)
            {
                float sx = m.ToScreenX(gx);
                if (sx < area.X || sx > area.Right) continue;
                g.DrawLine(_res.Pen(40, 255, 255, 255, 1f), sx, m.ToScreenY(d.WorldMinY), sx, m.ToScreenY(d.WorldMaxY));
                _res.OutlinedText(g, gx.ToString("0"), _res.Small, Color.FromArgb(150, 220, 220, 210), sx + 2, area.Y + 2, _left);
            }
            float gy = (float)Math.Ceiling(d.WorldMinY / step) * step;
            for (; gy <= d.WorldMaxY; gy += step)
            {
                float sy = m.ToScreenY(gy);
                if (sy < area.Y || sy > area.Bottom) continue;
                g.DrawLine(_res.Pen(40, 255, 255, 255, 1f), m.ToScreenX(d.WorldMinX), sy, m.ToScreenX(d.WorldMaxX), sy);
                _res.OutlinedText(g, gy.ToString("0"), _res.Small, Color.FromArgb(150, 220, 220, 210), area.X + 2, sy + 1, _left);
            }
        }

        // ================================================================== 설정

        public static readonly string[] SettingNames = { "그래픽 품질", "효과음", "효과음 크기", "배경음악", "배경음악 크기", "FPS / 네트워크 정보", "피해 숫자", "화면 효과 (저체력/피격)", "화면 흔들림 줄이기", "타격감 세기", "날씨 / 낮밤", "키 설정" };
        public const int RowQuality = 0, RowSfx = 1, RowSfxVol = 2, RowBgm = 3, RowBgmVol = 4, RowFps = 5, RowDmg = 6, RowFx = 7, RowShake = 8, RowFeedback = 9, RowWeather = 10, RowKeys = 11;

        /// <summary>슬라이더 줄인가, 그렇다면 최댓값과 한 칸 크기.</summary>
        public static bool IsSlider(int row, out int max, out int step)
        {
            max = row == RowFeedback ? 150 : 100; step = row == RowFeedback ? 25 : 10;
            return row == RowSfxVol || row == RowBgmVol || row == RowFeedback;
        }

        public static RectangleF SettingsWindow(ViewState v)
        {
            float w = 500f, h = 62f + SettingNames.Length * 34f + 54f;
            return new RectangleF((v.Width - w) / 2f, Math.Max(10f, (v.Height - h) / 2f), w, h);
        }

        public static RectangleF SettingsRow(ViewState v, int i)
        {
            RectangleF win = SettingsWindow(v);
            return new RectangleF(win.X + 16, win.Y + 52 + i * 34f, win.Width - 32, 30f);
        }

        /// <summary>슬라이더 줄의 막대 영역(행 오른쪽 부분).</summary>
        public static RectangleF SliderTrack(ViewState v, int i)
        {
            RectangleF r = SettingsRow(v, i);
            return new RectangleF(r.Right - 218, r.Y + 11, 150, 8);
        }

        public void DrawSettings(IGfx g, ViewState v, long now)
        {
            ViewSettings st = v.Settings;
            g.FillRectangle(_res.Brush(150, 0, 0, 0), 0, 0, v.Width, v.Height);
            RectangleF win = SettingsWindow(v);
            Ui.Frame(g, _res, win.X, win.Y, win.Width, win.Height, 12, Color.FromArgb(222, 188, 112));
            _res.OutlinedText(g, "설정", _res.Big, Color.FromArgb(255, 238, 190), win.X + 18, win.Y + 14, _left);
            for (int i = 0; i < SettingNames.Length; ++i)
            {
                RectangleF r = SettingsRow(v, i);
                bool sel = i == v.SettingsIndex;
                if (sel) { g.FillRectangle(_res.Brush(70, 120, 180, 130), r); }
                g.DrawRectangle(_res.Pen(sel ? 200 : 70, 200, 220, 190, 1f), r.X, r.Y, r.Width, r.Height);
                g.DrawString(SettingNames[i], _res.Normal, _res.Brush(Color.FromArgb(245, 245, 235)), r.X + 12, r.Y + 6);
                if (i == RowBgm && st.BgmGain > 0f && v.BgmLabel != null) g.DrawString("♪ " + v.BgmLabel, _res.Small, _res.Brush(Color.FromArgb(150, 190, 220)), r.X + 96, r.Y + 8);
                string val;
                switch (i)
                {
                    case RowQuality: val = ViewSettings.QualityName(st.Quality); break;
                    case RowSfx: val = st.SfxOn ? "켜짐" : "꺼짐"; break;
                    case RowSfxVol: val = st.VolumePercent + "%"; break;
                    case RowBgm: val = st.BgmOn ? "켜짐" : "꺼짐"; break;
                    case RowBgmVol: val = st.BgmVolumePercent + "%"; break;
                    case RowFps: val = st.ShowFps ? "표시" : "숨김"; break;
                    case RowDmg: val = st.ShowDamageNumbers ? "표시" : "숨김"; break;
                    case RowFx: val = st.ShowScreenFx ? "켜짐" : "꺼짐"; break;
                    case RowShake: val = st.ReduceShake ? "켜짐" : "꺼짐"; break;
                    case RowWeather: val = st.WeatherOn ? "켜짐" : "꺼짐"; break;
                    case RowFeedback: val = st.FeedbackPercent + "%"; break;
                    default: val = "변경..."; break;
                }
                int smax, sstep;
                if (IsSlider(i, out smax, out sstep))
                {
                    RectangleF t = SliderTrack(v, i);
                    int cur = i == RowSfxVol ? st.VolumePercent : (i == RowBgmVol ? st.BgmVolumePercent : st.FeedbackPercent);
                    bool on = i == RowSfxVol ? st.SfxOn : (i == RowBgmVol ? st.BgmOn : true);
                    g.FillRectangle(_res.Brush(150, 10, 12, 14), t);
                    float fr = cur / (float)smax;
                    g.FillRectangle(_res.Brush(on ? Color.FromArgb(235, 222, 188, 112) : Color.FromArgb(140, 120, 120, 120)), t.X, t.Y, t.Width * fr, t.Height);
                    if (i == RowFeedback) g.DrawLine(_res.Pen(160, 255, 255, 255, 1f), t.X + t.Width * (100f / smax), t.Y - 3, t.X + t.Width * (100f / smax), t.Y + t.Height + 3);       // 기본(100%) 눈금
                    g.FillEllipse(_res.Brush(Color.White), t.X + t.Width * fr - 6, t.Y + t.Height / 2 - 6, 12, 12);
                    g.DrawString(val, _res.Bold, _res.Brush(Color.FromArgb(255, 232, 150)), new RectangleF(r.Right - 44, r.Y + 5, 42, 20), _right);
                }
                else
                {
                    bool good = i == RowQuality || i == RowKeys || val == "켜짐" || val == "표시";
                    Color vc = good ? Color.FromArgb(255, 232, 150) : Color.FromArgb(170, 176, 184);
                    g.DrawString(i == RowKeys ? val + "  >" : "<  " + val + "  >", _res.Bold, _res.Brush(vc), new RectangleF(r.X, r.Y + 5, r.Width - 12, 20), _right);
                }
            }
            string q = st.Quality == GfxQuality.Low ? "낮음: 대기 연출과 화면 가장자리 어둡게 하기를 끕니다" : (st.Quality == GfxQuality.Medium ? "중간: 대기 연출(안개/먼지/눈보라 등)을 끕니다" : "높음: 모든 연출을 그립니다");
            g.DrawString(q, _res.Small, _res.Brush(Color.FromArgb(190, 205, 190)), new RectangleF(win.X + 18, win.Bottom - 46, win.Width - 36, 16), _left);
            g.DrawString("↑↓ 선택    ←→ / 클릭 변경    Enter: 키 설정 열기    F2 / Esc 닫기    (바꾼 값은 바로 저장됩니다)", _res.Small, _res.Brush(Color.FromArgb(200, 210, 200)), new RectangleF(win.X + 18, win.Bottom - 26, win.Width - 36, 16), _left);
        }

        // ================================================================== 탭 로그 창

        public static RectangleF LogPanel(ViewState v, int skillCount)
        {
            float dockLeft = HudRenderer.DockLeft(v, skillCount);
            float w = Math.Max(260f, Math.Min(470f, dockLeft - 18f));
            float h = 198f;
            return new RectangleF(10f, v.Height - 10f - h, w, h);
        }

        public static RectangleF LogTabRect(ViewState v, int skillCount, int i)
        {
            RectangleF p = LogPanel(v, skillCount);
            float tw = (p.Width - 12f) / 4f;
            return new RectangleF(p.X + 6f + i * tw, p.Y + 4f, tw - 3f, 22f);
        }

        public static RectangleF ChatInputRect(ViewState v, int skillCount)
        {
            RectangleF p = LogPanel(v, skillCount);
            return new RectangleF(p.X + 6f, p.Bottom - 28f, p.Width - 12f, 22f);
        }

        public const int LogPanelLines = 8;

        public void DrawLogPanel(IGfx g, ViewerSession s, ViewState v, long now)
        {
            int skills = s.MySkills.Count;
            RectangleF p = LogPanel(v, skills);
            HudRenderer.Card(g, _res, p.X, p.Y, p.Width, p.Height, 190);
            for (int i = 0; i < 4; ++i)
            {
                RectangleF t = LogTabRect(v, skills, i);
                bool sel = (int)v.LogTabSel == i;
                HudRenderer.Row(g, _res, t, sel);
                string label = LogFilter.Names[i] + (i == 3 ? "(로컬)" : "");
                g.DrawString(label, _res.Small, _res.Brush(sel ? Color.White : Color.FromArgb(170, 182, 172)), new RectangleF(t.X, t.Y + 3, t.Width, 16), _center);
            }
            LogFilter.Select(s.World.Log, v.LogTabSel, LogPanelLines, v.LogScroll, _tmp);
            float y = p.Y + 32f;
            for (int i = 0; i < _tmp.Count; ++i)
            {
                LogLine l = _tmp[i];
                Color c = l.Level == 2 ? Color.FromArgb(255, 120, 120) : (l.Level == 1 ? Color.FromArgb(255, 214, 130) : (l.Cat == LogCat.Chat ? Color.FromArgb(170, 226, 255) : (l.Cat == LogCat.Combat ? Color.FromArgb(236, 232, 214) : Color.FromArgb(206, 222, 206))));
                g.DrawString(l.Text, _res.Small, _res.Brush(c), new RectangleF(p.X + 8, y, p.Width - 22, 16), _clip);
                y += 16f;
            }
            if (_tmp.Count == 0) g.DrawString("(표시할 내용이 없습니다)", _res.Small, _res.Brush(Color.FromArgb(130, 140, 132)), p.X + 10, p.Y + 34);
            int total = LogFilter.Count(s.World.Log, v.LogTabSel);
            if (total > LogPanelLines)
            {
                float th = 8 * 16f, bh = Math.Max(12f, th * LogPanelLines / total);
                float frac = total - LogPanelLines <= 0 ? 0f : v.LogScroll / (float)(total - LogPanelLines);
                g.FillRectangle(_res.Brush(110, 220, 230, 220), p.Right - 8, p.Y + 32 + (th - bh) * (1f - Math.Max(0f, Math.Min(1f, frac))), 3, bh);
            }
            RectangleF ci = ChatInputRect(v, skills);
            if (v.ChatActive) { /* 입력 칸은 컨트롤이 위에 그린다 */ }
            else g.DrawString("Enter: 채팅 입력 (서버로 보내지 않고 이 창에만 표시)", _res.Small, _res.Brush(Color.FromArgb(150, 165, 152)), ci.X + 2, ci.Y + 4);
        }

        // ================================================================== 키 설정

        public const int KeyRowsLeft = 16;       // 키 설정 창 왼쪽 열의 줄 수(나머지는 오른쪽 열). 동작이 늘면 두 열이 같은 높이가 되게 맞춘다

        public static RectangleF KeysWindow(ViewState v)
        {
            float w = 660f, h = Math.Min(v.Height - 20f, 70f + KeyRowsLeft * 30f + 70f);
            return new RectangleF((v.Width - w) / 2f, Math.Max(10f, (v.Height - h) / 2f), w, h);
        }

        private static float KeyPitch(ViewState v) { return Math.Max(20f, Math.Min(30f, (KeysWindow(v).Height - 130f) / KeyRowsLeft)); }

        /// <summary>동작(BindAction 번호) i 의 줄. 왼쪽 열 KeyRowsLeft 개는 일반 동작, 오른쪽 열은 나머지(스킬 1~9 등).</summary>
        public static RectangleF KeyRow(ViewState v, int i)
        {
            RectangleF win = KeysWindow(v);
            float pitch = KeyPitch(v), colW = win.Width / 2f - 24f;
            bool left = i < KeyRowsLeft;
            int r = left ? i : i - KeyRowsLeft;
            return new RectangleF(left ? win.X + 16f : win.X + win.Width / 2f + 8f, win.Y + 52f + r * pitch, colW, pitch - 3f);
        }

        /// <summary>"전부 기본값" 단추(오른쪽 열 아래).</summary>
        public static RectangleF KeysResetButton(ViewState v)
        {
            RectangleF last = KeyRow(v, KeyBindings.ActionCount - 1);
            return new RectangleF(last.X, last.Bottom + 12f, last.Width, 28f);
        }

        public void DrawKeys(IGfx g, ViewState v, long now)
        {
            ViewSettings st = v.Settings;
            g.FillRectangle(_res.Brush(170, 0, 0, 0), 0, 0, v.Width, v.Height);
            RectangleF win = KeysWindow(v);
            Ui.Frame(g, _res, win.X, win.Y, win.Width, win.Height, 12, Color.FromArgb(222, 188, 112));
            _res.OutlinedText(g, "키 설정", _res.Big, Color.FromArgb(255, 238, 190), win.X + 18, win.Y + 14, _left);
            g.DrawString("스킬 1~9 는 숫자패드 1~9 로도 쓸 수 있습니다", _res.Small, _res.Brush(Color.FromArgb(160, 175, 165)), new RectangleF(win.Right - 330, win.Y + 20, 312, 16), _right);
            for (int i = 0; i < KeyBindings.ActionCount; ++i)
            {
                BindAction a = (BindAction)i;
                RectangleF r = KeyRow(v, i);
                bool sel = i == v.KeysIndex, cap = sel && v.KeysCapture;
                if (sel) g.FillRectangle(_res.Brush(cap ? Color.FromArgb(110, 214, 170, 70) : Color.FromArgb(70, 120, 180, 130)), r);
                g.DrawRectangle(_res.Pen(sel ? 210 : 60, 200, 220, 190, 1f), r.X, r.Y, r.Width, r.Height);
                g.DrawString(KeyBindings.ActionName(a), _res.Normal, _res.Brush(Color.FromArgb(240, 242, 232)), r.X + 10, r.Y + (r.Height - 17f) / 2f);
                float kw = 104f;
                RectangleF kb = new RectangleF(r.Right - kw - 6f, r.Y + 2f, kw, r.Height - 4f);
                bool blink = ((now / 350) & 1) == 0;
                g.FillRectangle(_res.Brush(cap ? Color.FromArgb(blink ? 230 : 150, 40, 30, 10) : Color.FromArgb(200, 20, 24, 30)), kb);
                g.DrawRectangle(_res.Pen(cap ? Color.FromArgb(255, 255, 210, 110) : (st.Keys.IsDefault(a) ? Color.FromArgb(120, 200, 210, 200) : Color.FromArgb(230, 120, 220, 255)), cap ? 1.8f : 1f), kb.X, kb.Y, kb.Width, kb.Height);
                g.DrawString(cap ? "키를 누르세요" : KeyBindings.KeyName(st.Keys.Get(a)), cap ? _res.Small : _res.Bold, _res.Brush(cap ? Color.FromArgb(255, 226, 150) : (st.Keys.IsDefault(a) ? Color.FromArgb(235, 240, 235) : Color.FromArgb(150, 230, 255))), kb, _center);
            }
            RectangleF rb = KeysResetButton(v);
            g.FillRectangle(_res.Brush(160, 70, 40, 36), rb);
            g.DrawRectangle(_res.Pen(180, 230, 170, 150, 1f), rb.X, rb.Y, rb.Width, rb.Height);
            g.DrawString("전부 기본값으로 (R)", _res.Normal, _res.Brush(Color.FromArgb(255, 226, 214)), rb, _center);
            if (!string.IsNullOrEmpty(v.KeysMsg)) g.DrawString(v.KeysMsg, _res.Small, _res.Brush(Color.FromArgb(255, 226, 150)), new RectangleF(win.X + 18, win.Bottom - 50, win.Width - 36, 16), _left);
            g.DrawString("쓸 수 없는 키: Esc, 방향키, Shift/Ctrl/Alt, 숫자패드 1~9.  이미 쓰는 키를 고르면 두 동작이 키를 맞바꿉니다.  Ctrl+M(효과음 끄기)은 바꿀 수 없습니다.", _res.Small, _res.Brush(Color.FromArgb(165, 180, 170)), new RectangleF(rb.X, rb.Bottom + 10f, rb.Width, 64f), _left);
            g.DrawString("↑↓←→ 선택     Enter / 클릭: 새 키 지정     Delete: 이 항목 기본값     Esc: 뒤로", _res.Small, _res.Brush(Color.FromArgb(200, 210, 200)), new RectangleF(win.X + 18, win.Bottom - 28, win.Width - 36, 18), _left);
        }
    }
}
