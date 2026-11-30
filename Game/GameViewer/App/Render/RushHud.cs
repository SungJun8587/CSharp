//***************************************************************************
// RushHud.cs : B 키 "보스에게 돌진" 연출.
//   - 화면 가장자리에서 영웅이 달리는 반대 방향으로 흐르는 속도선, 좌우 붉은 기운
//   - 영웅 발밑의 회전 고리, 경로(장애물 우회 경유점 포함)를 따라 목표로 흐르는 화살표 리본
//   - 보스 위치의 빛기둥 + 잠금 표식 + 이름표/체력(보이는 보스일 때), 화면 밖이면 가장자리 방향 화살표
//   - 위쪽 배너: 금속 테두리, 흐르는 빛, 이름/남은 거리/도착 예상 시간, 진행 막대. 끝나면 결과(도착/위험/중단)로 잠깐 바뀌었다 사라진다
// 규칙은 Core/Logic/BossRush.cs 에 있고 여기서는 그리기만 한다.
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
    public sealed class RushHud
    {
        private const long InMs = 260, OutMs = 1300;        // 배너가 내려오는 시간 / 결과를 보여 주는 시간
        private const float Gap = 34f;                      // 경로 화살표 간격(px)

        private readonly Resources _res;
        private readonly List<PointF> _pts = new List<PointF>(32);
        private readonly StringFormat _left = new StringFormat(), _right = new StringFormat { Alignment = StringAlignment.Far };
        private bool _wasActive;
        private long _t0 = -1, _endMs = -1;                 // 돌진이 보이기 시작한 시각 / 끝난 것을 알아챈 시각
        private RushStep _endStep;
        private string _name = "";
        private float _lastDist, _lastProg;
        private uint _scrolls;                  // 순간이동 캡슐 수(이동 중에만 갱신)

        /// <summary>순간이동 단추 자리(배너 아래 가운데). 눌림 판정과 그리기가 같이 쓴다.</summary>
        public static RectangleF TeleportRect(ViewState v) { return new RectangleF((v.Width - 168f) / 2f, 54f + 68f + 28f, 168f, 30f); }

        /// <summary>이 이동에서 단추가 보이는가(NPC/보스로 가는 중이고 캡슐이 있다).</summary>
        public static bool TeleportShown(ViewerSession s, BossRush r) { return TeleportScroll.Applicable(r) && s.World.ItemCount(TeleportScroll.ItemId) > 0; }

        public RushHud(Resources res) { _res = res; }

        public void Draw(IGfx g, ViewerSession s, ViewState v, long now)
        {
            BossRush r = v.Rush;
            if (r == null || s.State != SessionState.InZone) { _wasActive = false; return; }
            if (r.Active && !_wasActive) { _t0 = now; _endMs = -1; }
            if (!r.Active && _wasActive) { _endMs = now; _endStep = r.LastEnd; }
            _wasActive = r.Active;

            if (r.Active)
            {
                float sx, sy;
                if (s.World.Self == null || s.World.Self.Dead || !s.SelfPos(now, out sx, out sy)) return;
                _name = r.BossName.Length > 0 ? r.BossName : (r.AtSpawn ? "보스 출현 위치" : "보스");
                _lastDist = r.Distance;
                _scrolls = s.World.ItemCount(TeleportScroll.ItemId);
                _lastProg = r.StartDistance > 1f ? Math.Max(0f, Math.Min(1f, 1f - r.Distance / r.StartDistance)) : 0f;
                float pulse = 0.5f + 0.5f * (float)Math.Sin(now / 160.0);
                float tx, ty, hx, hy;
                v.ToScreen(r.TargetX, r.TargetY, out tx, out ty);
                v.ToScreen(sx, sy, out hx, out hy);
                if (v.Settings.ShowScreenFx && !r.IsPlace) { DrawEdges(g, v, pulse); DrawSpeedLines(g, v, hx, hy, tx, ty, now); }       // 붉은 기운/속도선은 보스 돌진 연출(지점 이동은 조용하게)
                float pathLen = DrawRoute(g, r, v, sx, sy, now);
                DrawHeroRing(g, v, hx, hy, tx, ty, now);
                DrawTarget(g, s, r, v, tx, ty, now, pulse);
                float speed = s.World.Self.Speed;
                DrawBanner(g, r, v, now, pulse, speed > 0.1f ? pathLen / speed : -1f, false);
                return;
            }
            if (_endMs >= 0 && now - _endMs < OutMs)
            {
                if (v.Settings.ShowScreenFx && _endStep == RushStep.Arrived) DrawArrivalFlash(g, v, now - _endMs);
                DrawBanner(g, r, v, now, 0.5f, -1f, true);
            }
        }

        // ------------------------------------------------------------------ 화면 효과

        private void DrawEdges(IGfx g, ViewState v, float pulse)
        {
            int e = (int)(v.Width * 0.08f), a = (int)(30f + 28f * pulse);
            Color edge = Color.FromArgb(a, 255, 90, 36), clear = Color.FromArgb(0, 255, 90, 36);
            using (LinearGradientBrush l = GfxBrush.Linear(new Rectangle(0, 0, e + 1, v.Height), edge, clear, LinearGradientMode.Horizontal)) g.FillRectangle(l, 0, 0, e, v.Height);
            using (LinearGradientBrush rt = GfxBrush.Linear(new Rectangle(v.Width - e - 1, 0, e + 1, v.Height), clear, edge, LinearGradientMode.Horizontal)) g.FillRectangle(rt, v.Width - e, 0, e, v.Height);
        }

        /// <summary>달리는 방향의 반대로 흘러가는 속도선. 화면 가운데는 비워서 영웅/보스를 가리지 않는다.</summary>
        private void DrawSpeedLines(IGfx g, ViewState v, float hx, float hy, float tx, float ty, long now)
        {
            float dx = tx - hx, dy = ty - hy, d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d < 20f) { dx = 0f; dy = 1f; } else { dx /= d; dy /= d; }
            float cx = v.Width / 2f, cy = v.Height / 2f, span = (float)Math.Sqrt(cx * cx + cy * cy) * 2f;
            const int N = 20;
            for (int i = 0; i < N; ++i)
            {
                uint h = (uint)i * 2654435761u;
                float off = ((h >> 4) % 1000) / 1000f - 0.5f;                       // 진행 방향에 수직인 위치(-0.5..0.5)
                float len = 70f + ((h >> 14) % 100), spd = 1.4f + ((h >> 20) % 100) / 100f;
                float t = (now * 0.0011f * spd + i * 0.173f) % 1f;                  // 0..1 로 한 바퀴
                float along = (0.5f - t) * span;                                    // 진행 방향 반대로 흐른다
                float px = cx + dx * along + (-dy) * off * span * 0.9f, py = cy + dy * along + dx * off * span * 0.9f;
                float ex = (px - cx) / cx, ey = (py - cy) / cy;
                float dist = (float)Math.Sqrt(ex * ex + ey * ey);                   // 가운데에서 멀수록 진하게
                if (dist < 0.45f || dist > 1.5f) continue;
                int al = Resources.Clamp((int)(95f * Math.Min(1f, (dist - 0.45f) / 0.4f) * Math.Sin(Math.PI * t)));
                if (al < 6) continue;
                g.DrawLine(_res.Pen(al, 255, 214, 160, 1.6f), px, py, px - dx * len, py - dy * len);
            }
        }

        private void DrawArrivalFlash(IGfx g, ViewState v, long since)
        {
            float k = 1f - since / 700f;
            if (k <= 0f) return;
            int e = (int)(Math.Min(v.Width, v.Height) * 0.22f), a = (int)(120 * k);
            Color edge = Color.FromArgb(a, 255, 214, 110), clear = Color.FromArgb(0, 255, 214, 110);
            using (LinearGradientBrush t = GfxBrush.Linear(new Rectangle(0, 0, v.Width, e + 1), edge, clear, LinearGradientMode.Vertical)) g.FillRectangle(t, 0, 0, v.Width, e);
            using (LinearGradientBrush b = GfxBrush.Linear(new Rectangle(0, v.Height - e - 1, v.Width, e + 1), clear, edge, LinearGradientMode.Vertical)) g.FillRectangle(b, 0, v.Height - e, v.Width, e);
        }

        // ------------------------------------------------------------------ 영웅 고리 / 경로

        private void DrawHeroRing(IGfx g, ViewState v, float hx, float hy, float tx, float ty, long now)
        {
            float rx = Math.Max(16f, v.Px(1.15f)), ry = rx * 0.52f, spin = now / 5f;
            g.DrawEllipse(_res.Pen(60, 255, 150, 70, 5f), hx - rx, hy - ry, rx * 2f, ry * 2f);
            for (int i = 0; i < 3; ++i) g.DrawArc(_res.Pen(235, 255, 206, 120, 2.4f), hx - rx, hy - ry, rx * 2f, ry * 2f, spin + i * 120f, 62f);
            float dx = tx - hx, dy = ty - hy, d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d > rx * 2f)                                                          // 가는 방향을 가리키는 작은 화살촉
            {
                dx /= d; dy /= d;
                float ax = hx + dx * (rx + 9f), ay = hy + dy * (ry + 6f), px = -dy, py = dx;
                PointF[] tri = { new PointF(ax + dx * 9f, ay + dy * 6f), new PointF(ax + px * 6f, ay + py * 4f), new PointF(ax - px * 6f, ay - py * 4f) };
                g.FillPolygon(_res.Brush(235, 255, 226, 150), tri);
            }
        }

        /// <summary>영웅 -> 남은 경유점 -> 목표를 이은 리본. 진행 방향으로 향한 화살표가 목표 쪽으로 흐른다. 남은 경로 길이(월드 단위)를 돌려준다.</summary>
        private float DrawRoute(IGfx g, BossRush r, ViewState v, float sx, float sy, long now)
        {
            _pts.Clear();
            float px, py, worldLen = 0f, lx = sx, ly = sy;
            v.ToScreen(sx, sy, out px, out py);
            _pts.Add(new PointF(px, py));
            int n = r.WaypointCount;
            for (int i = 0; i < n; ++i)
            {
                RoutePoint w = r.Waypoint(i);
                v.ToScreen(w.X, w.Y, out px, out py);
                _pts.Add(new PointF(px, py));
                worldLen += Dist(lx, ly, w.X, w.Y); lx = w.X; ly = w.Y;
            }
            v.ToScreen(r.TargetX, r.TargetY, out px, out py);
            PointF last = _pts[_pts.Count - 1];
            if (n == 0 || Math.Abs(last.X - px) + Math.Abs(last.Y - py) > 2f) { _pts.Add(new PointF(px, py)); worldLen += Dist(lx, ly, r.TargetX, r.TargetY); }
            if (_pts.Count < 2) return worldLen;

            PointF[] line = _pts.ToArray();
            g.DrawLines(_res.Pen(40, 255, 110, 50, 9f), line);
            g.DrawLines(_res.Pen(70, 255, 190, 120, 3f), line);
            g.DrawLines(_res.Pen(120, 255, 236, 200, 1.2f), line);

            float total = 0f;
            for (int i = 1; i < _pts.Count; ++i) total += Len(_pts[i - 1], _pts[i]);
            if (total < 10f) return worldLen;
            float phase = (now / 11f) % Gap, walked = 0f;
            for (int i = 1; i < _pts.Count; ++i)
            {
                PointF a = _pts[i - 1], b = _pts[i];
                float seg = Len(a, b);
                if (seg < 0.5f) continue;
                float ux = (b.X - a.X) / seg, uy = (b.Y - a.Y) / seg, nx = -uy, ny = ux;
                float t = phase - walked;
                while (t < 0f) t += Gap;
                for (; t < seg; t += Gap)
                {
                    float d = (walked + t) / total;                                   // 0(영웅) .. 1(목표)
                    float fade = Math.Min(1f, (walked + t) / 44f) * Math.Min(1f, (total - walked - t) / 30f + 0.35f);
                    float sz = 4.5f + 4.5f * d, cx = a.X + ux * t, cy = a.Y + uy * t;
                    int al = Resources.Clamp((int)((130f + 120f * d) * fade));
                    int gr = (int)(236f - 90f * d), bl = (int)(190f - 130f * d);      // 하얀빛 주황 -> 짙은 주황
                    PointF[] glow = {
                        new PointF(cx + ux * sz * 1.5f, cy + uy * sz * 1.5f),
                        new PointF(cx - ux * sz * 1.1f + nx * sz * 1.5f, cy - uy * sz * 1.1f + ny * sz * 1.5f),
                        new PointF(cx - ux * sz * 1.1f - nx * sz * 1.5f, cy - uy * sz * 1.1f - ny * sz * 1.5f) };
                    PointF[] ch = {
                        new PointF(cx + ux * sz, cy + uy * sz),
                        new PointF(cx - ux * sz * 0.6f + nx * sz, cy - uy * sz * 0.6f + ny * sz),
                        new PointF(cx - ux * sz * 0.1f, cy - uy * sz * 0.1f),
                        new PointF(cx - ux * sz * 0.6f - nx * sz, cy - uy * sz * 0.6f - ny * sz) };
                    g.FillPolygon(_res.Brush(Resources.Clamp(al / 3), 255, 120, 50), glow);
                    g.FillPolygon(_res.Brush(al, 255, gr, bl), ch);
                }
                walked += seg;
            }
            return worldLen;
        }

        private static float Len(PointF a, PointF b) { float dx = b.X - a.X, dy = b.Y - a.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }
        private static float Dist(float ax, float ay, float bx, float by) { float dx = ax - bx, dy = ay - by; return (float)Math.Sqrt(dx * dx + dy * dy); }

        // ------------------------------------------------------------------ 목표 표식

        private void DrawTarget(IGfx g, ViewerSession s, BossRush r, ViewState v, float tx, float ty, long now, float pulse)
        {
            float cx = v.Width / 2f, cy = v.Height / 2f;
            bool inside = tx > 30f && tx < v.Width - 30f && ty > 130f && ty < v.Height - 90f;
            if (inside)
            {
                float rad = 24f + 4f * pulse, spin = now / 9f;
                float bh = 150f;                                                      // 빛기둥: 목표에서 위로 올라가다 사라진다
                using (LinearGradientBrush beam = GfxBrush.Linear(new RectangleF(tx - 9f, ty - bh, 18f, bh + 1f), Color.FromArgb(0, 255, 150, 70), Color.FromArgb(120, 255, 190, 110), LinearGradientMode.Vertical))
                    g.FillRectangle(beam, tx - 9f, ty - bh, 18f, bh);
                using (LinearGradientBrush core = GfxBrush.Linear(new RectangleF(tx - 2f, ty - bh, 4f, bh + 1f), Color.FromArgb(0, 255, 240, 200), Color.FromArgb(230, 255, 240, 200), LinearGradientMode.Vertical))
                    g.FillRectangle(core, tx - 2f, ty - bh, 4f, bh);
                g.FillEllipse(_res.Brush(40, 255, 110, 50), tx - rad * 1.5f, ty - rad * 0.8f, rad * 3f, rad * 1.6f);       // 바닥 잠금 고리
                g.DrawEllipse(_res.Pen(Resources.Clamp((int)(150 + 70 * pulse)), 255, 90, 56, 2.6f), tx - rad, ty - rad * 0.55f, rad * 2f, rad * 1.1f);
                for (int i = 0; i < 4; ++i) g.DrawArc(_res.Pen(240, 255, 226, 150, 3f), tx - rad * 1.45f, ty - rad * 0.8f, rad * 2.9f, rad * 1.6f, -spin + i * 90f, 38f);
                float my = ty - bh - 6f + (float)Math.Sin(now / 260.0) * 3f;              // 기둥 끝의 마름모 표식(위아래로 살짝 흔들린다)
                PointF[] dia = { new PointF(tx, my - 11f), new PointF(tx + 8f, my), new PointF(tx, my + 11f), new PointF(tx - 8f, my) };
                g.FillPolygon(_res.Brush(250, 255, 120, 54), dia);
                g.DrawPolygon(_res.Pen(255, 255, 240, 200, 1.6f), dia);
                DrawTag(g, s, r, tx, my - 18f);
                return;
            }
            float dx = tx - cx, dy = ty - cy;
            float k = Math.Min((cx - 60f) / Math.Max(1f, Math.Abs(dx)), (cy - 120f) / Math.Max(1f, Math.Abs(dy)));
            float ix = cx + dx * k, iy = cy + dy * k, ang = (float)Math.Atan2(dy, dx), sz = 16f + 4f * pulse;
            g.FillEllipse(_res.Brush(55, 255, 100, 50), ix - sz * 2f, iy - sz * 2f, sz * 4f, sz * 4f);
            for (int j = 0; j < 2; ++j)                                               // 겹쳐진 두 개의 화살촉(뒤쪽이 흐릿)
            {
                float back = j * sz * 0.8f;
                float ox = ix - (float)Math.Cos(ang) * back, oy = iy - (float)Math.Sin(ang) * back;
                PointF[] tri = {
                    new PointF(ox + (float)Math.Cos(ang) * sz * 1.4f, oy + (float)Math.Sin(ang) * sz * 1.4f),
                    new PointF(ox + (float)Math.Cos(ang + 2.45) * sz, oy + (float)Math.Sin(ang + 2.45) * sz),
                    new PointF(ox + (float)Math.Cos(ang - 2.45) * sz, oy + (float)Math.Sin(ang - 2.45) * sz) };
                g.FillPolygon(_res.Brush(j == 0 ? 245 : 120, 255, 120, 56), tri);
                if (j == 0) g.DrawPolygon(_res.Pen(255, 255, 240, 200, 2f), tri);
            }
            float lx = ix - (float)Math.Cos(ang) * sz * 2.7f, ly = iy - (float)Math.Sin(ang) * sz * 2.7f;
            _res.OutlinedText(g, r.Distance.ToString("0") + "m", _res.Bold, Color.FromArgb(255, 236, 196), lx, ly, _res.Center);
        }

        /// <summary>목표 위 이름표. 살아 있는 보스가 시야에 있으면 체력 막대도 붙는다.</summary>
        private void DrawTag(IGfx g, ViewerSession s, BossRush r, float x, float bottom)
        {
            Entity boss = r.BossId != 0 ? s.World.Find(r.BossId) : null;
            bool hasHp = boss != null && !boss.Dead && boss.MaxHp > 0;
            float w = 150f, h = hasHp ? 38f : 24f, y = bottom - h;
            g.FillRectangle(_res.Brush(200, 14, 8, 8), x - w / 2f, y, w, h);
            g.FillRectangle(_res.Brush(235, 255, 150, 70), x - w / 2f, y, w, 2f);
            g.DrawRectangle(_res.Pen(160, 255, 170, 90, 1f), x - w / 2f, y, w, h);
            _res.OutlinedText(g, _name, _res.Bold, Color.FromArgb(255, 236, 200), x, y + 12f, _res.Center);
            if (hasHp)
            {
                float ratio = Math.Max(0f, Math.Min(1f, boss.Hp / (float)boss.MaxHp)), bw = w - 20f, bx = x - bw / 2f, by = y + 25f;
                g.FillRectangle(_res.Brush(200, 0, 0, 0), bx, by, bw, 7f);
                using (LinearGradientBrush hb = GfxBrush.Linear(new RectangleF(bx, by, Math.Max(1f, bw * ratio), 8f), Color.FromArgb(255, 255, 110, 90), Color.FromArgb(255, 196, 30, 40), LinearGradientMode.Vertical))
                    g.FillRectangle(hb, bx, by, bw * ratio, 7f);
                g.DrawRectangle(_res.Pen(200, 255, 220, 190, 1f), bx, by, bw, 7f);
            }
        }

        // ------------------------------------------------------------------ 배너

        private void DrawTeleportButton(IGfx g, ViewState v, long now, Func<int, int> Al)
        {
            RectangleF b = TeleportRect(v);
            float glow = 0.5f + 0.5f * (float)Math.Sin(now / 300.0);
            g.FillRectangle(_res.Brush(Al(110), 0, 0, 0), b.X + 2, b.Y + 3, b.Width, b.Height);
            using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(b.X, b.Y, b.Width, b.Height + 1f), Color.FromArgb(Al(240), 38, 78, 96), Color.FromArgb(Al(240), 14, 30, 42), LinearGradientMode.Vertical))
                g.FillRectangle(bg, b.X, b.Y, b.Width, b.Height);
            g.DrawRectangle(_res.Pen(Al((int)(190 + 60 * glow)), 110, 225, 235, 1.6f), b.X + 0.8f, b.Y + 0.8f, b.Width - 1.6f, b.Height - 1.6f);
            _res.OutlinedText(g, "순간이동 ×" + _scrolls, _res.Small, Color.FromArgb(Al(255), 210, 250, 252), b.X + b.Width / 2f, b.Y + 8f, _res.Center);
        }

        private void DrawBanner(IGfx g, BossRush r, ViewState v, long now, float pulse, float etaSec, bool outro)
        {
            float k;                                                                  // 나타남/사라짐: 위에서 내려오고, 결과를 보여 준 뒤 옅어진다
            if (!outro) k = _t0 >= 0 ? Math.Min(1f, (now - _t0) / (float)InMs) : 1f;
            else { long o = now - _endMs; k = o < OutMs - 280 ? 1f : Math.Max(0f, (OutMs - o) / 280f); }
            if (k <= 0f) return;
            float ease = 1f - (1f - k) * (1f - k);
            float w = 420f, h = 68f, x = (v.Width - w) / 2f, y = 54f - (1f - ease) * 30f;

            Color accent, accent2; string title, sub;
            if (!outro) { if (r.IsPlace) { accent = Color.FromArgb(96, 200, 214); accent2 = Color.FromArgb(176, 236, 240); } else { accent = Color.FromArgb(255, 150, 60); accent2 = Color.FromArgb(255, 226, 150); } title = _name; sub = null; }
            else switch (_endStep)
                {
                    case RushStep.Arrived: accent = Color.FromArgb(255, 206, 90); accent2 = Color.FromArgb(255, 244, 190); title = "목표 도착"; sub = _name; break;
                    case RushStep.Danger: accent = Color.FromArgb(240, 70, 60); accent2 = Color.FromArgb(255, 170, 150); title = "위험 - 돌진 중단"; sub = "체력 물약이 없습니다"; break;
                    case RushStep.NoBoss: accent = Color.FromArgb(150, 160, 180); accent2 = Color.FromArgb(215, 222, 235); title = "보스를 찾지 못했습니다"; sub = "이 존에 보스가 없거나 재출현 대기 중"; break;
                    case RushStep.TimedOut: accent = Color.FromArgb(150, 160, 180); accent2 = Color.FromArgb(215, 222, 235); title = r.IsPlace ? "이동 중단" : "돌진 중단"; sub = r.IsPlace ? "지점에 닿지 못했습니다" : r.Npc != null ? "만나러 가지 못했습니다" : "보스에게 닿지 못했습니다"; break;
                    default: accent = Color.FromArgb(150, 160, 180); accent2 = Color.FromArgb(215, 222, 235); title = r.IsPlace ? "이동 중단" : "돌진 중단"; sub = _name; break;
                }
            int Al(int a) { return Resources.Clamp((int)(a * ease)); }

            g.FillRectangle(_res.Brush(Al(120), 0, 0, 0), x + 3, y + 5, w, h);       // 그림자 + 금속 판
            using (LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(x, y, w, h + 1f), Color.FromArgb(Al(240), 62, 30, 22), Color.FromArgb(Al(240), 18, 10, 12), LinearGradientMode.Vertical))
                g.FillRectangle(bg, x, y, w, h);
            using (LinearGradientBrush sh = GfxBrush.Linear(new RectangleF(x, y, w, h * 0.45f + 1f), Color.FromArgb(Al(55), 255, 220, 180), Color.FromArgb(0, 255, 220, 180), LinearGradientMode.Vertical))
                g.FillRectangle(sh, x, y, w, h * 0.45f);
            g.DrawRectangle(_res.Pen(Al(235), 12, 6, 8, 3f), x, y, w, h);
            g.DrawRectangle(_res.Pen(Al(230), accent.R, accent.G, accent.B, 1.4f), x + 1.5f, y + 1.5f, w - 3f, h - 3f);
            g.FillRectangle(_res.Brush(Al(255), accent.R, accent.G, accent.B), x + 10, y, w - 20, 2.5f);                  // 위쪽 금띠
            for (int i = 0; i < 2; ++i)                                                                                    // 좌우 마름모 장식
            {
                float ox = i == 0 ? x - 5f : x + w + 5f, oy = y + h / 2f;
                PointF[] d = { new PointF(ox, oy - 8f), new PointF(ox + 6f, oy), new PointF(ox, oy + 8f), new PointF(ox - 6f, oy) };
                g.FillPolygon(_res.Brush(Al(255), accent.R, accent.G, accent.B), d);
                g.DrawPolygon(_res.Pen(Al(255), 20, 8, 8, 1.2f), d);
            }
            if (!outro)                                                                                                    // 판 위를 가로지르는 빛줄기
            {
                float sw = ((now % 2200) / 2200f) * (w + 120f) - 60f;
                PointF[] band = { new PointF(x + sw, y + 2), new PointF(x + sw + 26f, y + 2), new PointF(x + sw + 6f, y + h - 2), new PointF(x + sw - 20f, y + h - 2) };
                GfxState st = g.Save();
                g.SetClip(new RectangleF(x + 2, y + 2, w - 4, h - 4), CombineMode.Intersect);
                g.FillPolygon(_res.Brush(Al(36), 255, 240, 210), band);
                g.Restore(st);
            }

            for (int i = 0; i < 3; ++i)                                                                                    // 왼쪽 큰 화살표 3개(차례로 밝아진다)
            {
                float ph = outro ? 0f : (now / 110f - i) % 3f;
                if (ph < 0f) ph += 3f;
                int al = outro ? 230 : (int)(70 + 185 * (1f - ph / 3f));
                float bx = x + 18f + i * 14f, by = y + h / 2f - 3f;
                PointF[] ch = { new PointF(bx, by - 11f), new PointF(bx + 11f, by), new PointF(bx, by + 11f), new PointF(bx + 4.5f, by) };
                g.FillPolygon(_res.Brush(Al(al), accent.R, accent.G, accent.B), ch);
            }

            float tx0 = x + 72f;
            _res.OutlinedText(g, outro ? (sub ?? "") : (r.Npc != null ? (r.Caption.Length > 0 ? r.Caption : "G U I D E") : r.IsPlace ? "M O V E" : "B O S S   R U S H"), _res.Small, Color.FromArgb(Al(255), accent2.R, accent2.G, accent2.B), tx0, y + 8f, _left);
            _res.OutlinedText(g, title, _res.Big, Color.FromArgb(Al(255), 255, 244, 224), tx0, y + 27f, _left);
            if (outro) return;

            g.DrawString(_lastDist.ToString("0") + "m", _res.Big, _res.Brush(Al(255), 255, 232, 190), new RectangleF(x + w - 134f, y + 7f, 122f, 24f), _right);
            if (etaSec > 0f) g.DrawString("약 " + Math.Max(1, (int)Math.Round(etaSec)) + "초", _res.Small, _res.Brush(Al(215), 235, 205, 175), new RectangleF(x + w - 134f, y + 32f, 122f, 16f), _right);
            float px = x + 5f, pw = w - 10f, py = y + h - 9f, fw = pw * _lastProg;                                          // 진행 막대 + 앞쪽 반짝임
            g.FillRectangle(_res.Brush(Al(150), 0, 0, 0), px, py, pw, 6f);
            using (LinearGradientBrush pb = GfxBrush.Linear(new RectangleF(px, py, Math.Max(2f, fw), 6f), Color.FromArgb(Al(255), 255, 110, 40), Color.FromArgb(Al(255), 255, 214, 120), LinearGradientMode.Horizontal))
                g.FillRectangle(pb, px, py, fw, 6f);
            g.FillEllipse(_res.Brush(Al((int)(110 + 100 * pulse)), 255, 240, 200), px + fw - 5f, py - 2.5f, 10f, 10f);
            if (!r.IsPlace && _scrolls > 0) DrawTeleportButton(g, v, now, Al);
            long since = _t0 >= 0 ? now - _t0 : 0;
            int ha = (int)Math.Max(60f, 200f - since / 40f);                                                              // 처음엔 또렷하다가 옅어지는 멈춤 안내
            _res.OutlinedText(g, "아무 키 / 클릭: 멈춤", _res.Small, Color.FromArgb(Al(ha), 235, 215, 190), x + w / 2f, y + h + 13f, _res.Center);
        }
    }
}
