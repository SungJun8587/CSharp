//***************************************************************************
// GateRenderer.cs : 존 사이 관문(ZoneLink)을 그린다. 존 가장자리의 두 돌기둥, 바닥에 번지는 빛, 바깥쪽을 가리키는 화살표, 건너편 존 이름.
// 바닥 지형이 건너편 존 색으로 섞이는 것은 GroundRenderer 가 ZoneGates 로 한다.
//***************************************************************************
using System;
using System.Drawing;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;

namespace GameViewer.App.Render
{
    public sealed class GateRenderer
    {
        private readonly Resources _res;
        private readonly EffectRenderer _fx;
        public GateRenderer(Resources res, EffectRenderer fx) { _res = res; _fx = fx; }

        private static Color Accent(MapKind k)
        {
            switch (k)
            {
                case MapKind.Desert: return Color.FromArgb(255, 214, 120);
                case MapKind.Snow: return Color.FromArgb(170, 225, 255);
                case MapKind.Volcano: return Color.FromArgb(255, 140, 70);
                case MapKind.Swamp: return Color.FromArgb(170, 230, 120);
                case MapKind.Ruins: return Color.FromArgb(230, 200, 150);
                case MapKind.Coast: return Color.FromArgb(120, 230, 240);
                case MapKind.Crystal: return Color.FromArgb(240, 140, 255);
                case MapKind.Sky: return Color.FromArgb(210, 230, 255);
                case MapKind.Dark: return Color.FromArgb(190, 130, 255);
                default: return Color.FromArgb(130, 230, 130);
            }
        }

        private static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
        private static int Q(float a) { return Math.Max(0, Math.Min(255, ((int)a) & ~15)); }
        private static uint Hash(int x, uint salt) { uint h = (uint)x * 2654435761u + salt * 2246822519u; h = (h ^ (h >> 15)) * 2246822519u; return h ^ (h >> 13); }

        public void Draw(IGfx g, GameData d, ViewState v, long now)
        {
            if (d.Gates.Count == 0) return;
            for (int i = 0; i < d.Gates.Count; ++i)
            {
                ZoneGate gt = d.Gates[i];
                float cx, cy; ZoneGates.CenterOf(gt, d.WorldMinX, d.WorldMinY, d.WorldMaxX, d.WorldMaxY, out cx, out cy);
                bool loc = v.BeginLocal(cx, cy);
                float sx = v.ToScreenX(cx), sy = v.ToScreenY(cy);
                if (sx < -300 || sx > v.Width + 300 || sy < -300 || sy > v.Height + 300) { if (loc) v.EndLocal(); continue; }
                float ox = gt.Edge == 'E' ? 1f : gt.Edge == 'W' ? -1f : 0f, oy = gt.Edge == 'S' ? 1f : gt.Edge == 'N' ? -1f : 0f;     // 바깥 방향
                float px = -oy, py = ox;                                                                                           // 가장자리를 따르는 방향
                MapKind nk = ZoneTheme.For(gt.TargetZone); Color ac = Accent(nk);
                Color sp = Color.FromArgb(150, 120, 255);                                                                           // 바깥 우주 쪽 보랏빛
                float pulse = 0.65f + 0.35f * (float)Math.Sin(now / 380.0 + i);
                float half = gt.Width * 0.5f;
                float H = v.Px(4.6f);                                                                                              // 기둥 높이(화면 픽셀)

                DrawGroundRunes(g, v, cx, cy, ox, oy, px, py, half, ac, sp, pulse, now);
                DrawCurtain(g, v, cx, cy, px, py, ox, oy, half, H, ac, sp, pulse, now, i);
                for (int s = -1; s <= 1; s += 2) DrawPillar(g, v, cx + px * half * s, cy + py * half * s, H, ac, pulse, now, s);
                DrawLintel(g, v, cx, cy, px, py, ox, oy, half, H, ac, sp, pulse);
                DrawArrows(g, v, cx, cy, ox, oy, px, py, ac, now);
                DrawPlate(g, ZoneTheme.NameOf(gt.TargetZone) + (gt.Edge == 'E' ? " →" : gt.Edge == 'W' ? "← " : gt.Edge == 'N' ? " ↑" : " ↓"), ac, sx + ox * v.Px(6.5f), sy - H * 0.62f + oy * v.Px(2.5f), pulse);       // 이름판은 바깥(우주) 쪽에 띄워 문지기 이름표와 겹치지 않게 한다
                if (loc) v.EndLocal();
            }
        }

        /// <summary>바닥: 번지는 빛 + 겹 고리 두 개와 천천히 도는 룬 눈금.</summary>
        private void DrawGroundRunes(IGfx g, ViewState v, float cx, float cy, float ox, float oy, float px, float py, float half, Color ac, Color sp, float pulse, long now)
        {
            float sx = v.ToScreenX(cx), sy = v.ToScreenY(cy);
            _fx.Glow(g, ac, sx, sy, v.Px(half * 1.5f), v.Px(half * 0.9f), 0.5f * pulse);
            _fx.Glow(g, sp, sx + v.Px(ox * 2.2f), sy + v.Px(oy * 1.2f), v.Px(half * 1.0f), v.Px(half * 0.6f), 0.35f * pulse);
            float across = 2.6f, along = half * 1.15f;
            PointF[] outer = new PointF[40], inner = new PointF[40];
            for (int k = 0; k < 40; ++k)
            {
                double t = k * Math.PI * 2 / 40;
                float cc = (float)Math.Cos(t), ss = (float)Math.Sin(t);
                outer[k] = new PointF(v.ToScreenX(cx + ox * across * cc + px * along * ss), v.ToScreenY(cy + oy * across * cc + py * along * ss));
                inner[k] = new PointF(v.ToScreenX(cx + ox * across * 0.72f * cc + px * along * 0.72f * ss), v.ToScreenY(cy + oy * across * 0.72f * cc + py * along * 0.72f * ss));
            }
            g.DrawPolygon(_res.Pen(Q(150 * pulse + 40), ac.R, ac.G, ac.B, 2.2f), outer);
            g.DrawPolygon(_res.Pen(Q(110 * pulse + 30), sp.R, sp.G, sp.B, 1.4f), inner);
            double spin = now / 2600.0;
            for (int k = 0; k < 12; ++k)                                    // 두 고리 사이의 룬 눈금
            {
                double t = spin + k * Math.PI / 6;
                float c0 = (float)Math.Cos(t), s0 = (float)Math.Sin(t);
                float x0 = v.ToScreenX(cx + ox * across * 0.74f * c0 + px * along * 0.74f * s0), y0 = v.ToScreenY(cy + oy * across * 0.74f * c0 + py * along * 0.74f * s0);
                float x1 = v.ToScreenX(cx + ox * across * 0.97f * c0 + px * along * 0.97f * s0), y1 = v.ToScreenY(cy + oy * across * 0.97f * c0 + py * along * 0.97f * s0);
                g.DrawLine(_res.Pen(Q(170 * (0.5f + 0.5f * (float)Math.Sin(now / 500.0 + k))), 235, 245, 255, 1.6f), x0, y0, x1, y1);
            }
        }

        /// <summary>기둥 사이의 빛 장막: 아래가 짙고 위로 옅어지며, 바닥에서 솟는 빛줄기와 떠오르는 알갱이가 있다.</summary>
        private void DrawCurtain(IGfx g, ViewState v, float cx, float cy, float px, float py, float ox, float oy, float half, float H, Color ac, Color sp, float pulse, long now, int gi)
        {
            float ax = v.ToScreenX(cx - px * half), ay = v.ToScreenY(cy - py * half), bx = v.ToScreenX(cx + px * half), by = v.ToScreenY(cy + py * half);
            float t = v.Px(0.9f);                                           // 장막의 두께(옆에서 봐도 면이 보이게)
            float tx = ox * t, ty = oy * t * 0.6f;
            PointF[] quad = { new PointF(ax - tx, ay - ty), new PointF(bx - tx, by - ty), new PointF(bx + tx, by + ty - H), new PointF(ax + tx, ay + ty - H) };
            float top = Math.Min(Math.Min(ay, by) - H, Math.Min(ay, by)), bot = Math.Max(ay, by);
            float left = Math.Min(Math.Min(ax, bx) - Math.Abs(tx), Math.Min(ax, bx)), wid = Math.Abs(bx - ax) + Math.Abs(tx) * 2f + 2f;
            using (System.Drawing.Drawing2D.LinearGradientBrush lb = new System.Drawing.Drawing2D.LinearGradientBrush(new RectangleF(left, top, Math.Max(2f, wid), Math.Max(2f, bot - top)), Color.FromArgb(0, ac), Color.FromArgb(Q(120 + 60 * pulse), ac), 90f))
                g.FillPolygon(lb, quad);
            for (int k = 0; k < 11; ++k)                                    // 솟는 빛줄기
            {
                float u = (k + 0.5f) / 11f;
                float fx = Lerp(ax, bx, u), fy = Lerp(ay, by, u);
                float flick = 0.5f + 0.5f * (float)Math.Sin(now / 260.0 + k * 1.9 + gi);
                float len = H * (0.45f + 0.55f * flick);
                for (int seg = 0; seg < 3; ++seg)
                {
                    float s0 = seg / 3f, s1 = (seg + 1) / 3f;
                    g.DrawLine(_res.Pen(Q(170 * flick * (1f - s0)), 225, 255, 235, 2f - seg * 0.5f), fx, fy - len * s0, fx, fy - len * s1);
                }
            }
            float mx = (ax + bx) * 0.5f, my = (ay + by) * 0.5f - H * 0.5f;     // 틈의 중심: 밝은 핵
            _fx.Glow(g, sp, mx + tx * 0.5f, my, v.Px(2.4f), v.Px(3.0f), 0.55f * pulse);
            _fx.Glow(g, Color.White, mx, my, v.Px(0.9f), v.Px(1.6f), 0.5f * pulse);
            for (int k = 0; k < 16; ++k)                                    // 떠오르는 알갱이
            {
                uint h = Hash(k + gi * 31, 0x5Du);
                float u = (h & 1023) / 1023f;
                float ph = (float)(((now / (1500.0 + ((h >> 10) & 7) * 220.0)) + ((h >> 13) & 255) / 255.0) % 1.0);
                float x = Lerp(ax, bx, u) + (float)Math.Sin(ph * 6.28 + k) * v.Px(0.35f) + tx * ph, y = Lerp(ay, by, u) - ph * H * 1.15f;
                float al = (float)Math.Sin(ph * Math.PI), r = 1.2f + ((h >> 21) & 3) * 0.6f;
                g.FillEllipse(_res.Brush(Q(70 * al), ac.R, ac.G, ac.B), x - r * 2.2f, y - r * 2.2f, r * 4.4f, r * 4.4f);
                g.FillEllipse(_res.Brush(Q(230 * al), 245, 255, 245), x - r * 0.5f, y - r * 0.5f, r, r);
            }
        }

        /// <summary>돌기둥 하나: 받침, 결이 있는 몸통(룬이 숨 쉬듯 빛난다), 머릿돌, 꼭대기 수정.</summary>
        private void DrawPillar(IGfx g, ViewState v, float wx, float wy, float H, Color ac, float pulse, long now, int side)
        {
            float bx = v.ToScreenX(wx), by = v.ToScreenY(wy), w = v.Px(0.62f);
            g.FillEllipse(_res.Brush(80, 0, 0, 0), bx - w * 2.1f, by - w * 0.5f, w * 4.2f, w * 1.0f);                                      // 그림자
            using (System.Drawing.Drawing2D.LinearGradientBrush pb = new System.Drawing.Drawing2D.LinearGradientBrush(new RectangleF(bx - w * 1.5f, by - w * 1.0f, w * 3f, w * 1.0f), Color.FromArgb(150, 152, 168), Color.FromArgb(62, 64, 82), 0f))
                g.FillRectangle(pb, bx - w * 1.5f, by - w * 1.0f, w * 3f, w * 1.0f);                                                        // 받침
            g.FillRectangle(_res.Brush(255, 176, 180, 196), bx - w * 1.5f, by - w * 1.0f, w * 3f, Math.Max(1.5f, w * 0.14f));
            float sh0 = by - H, shH = H - w * 1.0f;
            using (System.Drawing.Drawing2D.LinearGradientBrush lb = new System.Drawing.Drawing2D.LinearGradientBrush(new RectangleF(bx - w, sh0, w * 2, shH), Color.FromArgb(168, 172, 190), Color.FromArgb(60, 62, 82), 0f))
                g.FillRectangle(lb, bx - w, sh0, w * 2, shH);                                                                              // 몸통
            g.FillRectangle(_res.Brush(90, 255, 255, 255), bx - w, sh0, Math.Max(1.5f, w * 0.18f), shH);                                      // 빛 받는 모서리
            for (int k = 1; k <= 4; ++k) g.DrawLine(_res.Pen(110, 20, 22, 34, 1.2f), bx - w, sh0 + shH * k / 5f, bx + w, sh0 + shH * k / 5f);   // 돌 마디
            for (int k = 0; k < 3; ++k)                                                                                                     // 룬: 아래에서 위로 차례로 빛난다
            {
                float ph = 0.5f + 0.5f * (float)Math.Sin(now / 420.0 - k * 0.9 + side);
                float ry = sh0 + shH * (0.22f + 0.24f * k);
                g.FillRectangle(_res.Brush(Q(60 + 190 * ph), ac.R, ac.G, ac.B), bx - w * 0.28f, ry, w * 0.56f, Math.Max(3f, shH * 0.07f));
            }
            g.DrawRectangle(_res.Pen(150, 18, 18, 28, 1.4f), bx - w, sh0, w * 2, shH);
            using (System.Drawing.Drawing2D.LinearGradientBrush cb = new System.Drawing.Drawing2D.LinearGradientBrush(new RectangleF(bx - w * 1.4f, by - H - w * 0.6f, w * 2.8f, w * 0.7f), Color.FromArgb(150, 154, 170), Color.FromArgb(86, 88, 108), 90f))
                g.FillRectangle(cb, bx - w * 1.4f, by - H - w * 0.6f, w * 2.8f, w * 0.7f);                                                  // 머릿돌
            float ox2 = bx, oy2 = by - H - w * 1.5f;
            _fx.Glow(g, ac, ox2, oy2, v.Px(1.2f) * (0.8f + 0.35f * pulse), v.Px(1.2f) * (0.8f + 0.35f * pulse), 0.95f);                   // 수정의 번짐
            float r = w * 0.8f;
            PointF[] gem = { new PointF(ox2, oy2 - r * 1.3f), new PointF(ox2 + r * 0.8f, oy2), new PointF(ox2, oy2 + r * 1.1f), new PointF(ox2 - r * 0.8f, oy2) };
            g.FillPolygon(_res.Brush(255, ac.R, ac.G, ac.B), gem);
            g.FillPolygon(_res.Brush(150, 255, 255, 255), new PointF[] { gem[0], gem[1], new PointF(ox2, oy2) });
            g.DrawPolygon(_res.Pen(180, 20, 30, 24, 1.2f), gem);
        }

        /// <summary>두 기둥 머리를 잇는 빛의 문미: 굵은 어두운 활 위에 빛줄을 겹치고 한가운데 쐐기돌 보석을 둔다.</summary>
        private void DrawLintel(IGfx g, ViewState v, float cx, float cy, float px, float py, float ox, float oy, float half, float H, Color ac, Color sp, float pulse)
        {
            float w = v.Px(0.62f), lift = v.Px(1.7f);
            float ax = v.ToScreenX(cx - px * half), ay = v.ToScreenY(cy - py * half) - H - w * 1.5f, bx = v.ToScreenX(cx + px * half), by = v.ToScreenY(cy + py * half) - H - w * 1.5f;
            float mx = (ax + bx) * 0.5f + ox * v.Px(0.5f), my = (ay + by) * 0.5f - lift + oy * v.Px(0.3f);
            float c1x = Lerp(ax, mx, 0.55f), c1y = Lerp(ay, my, 0.85f) - lift * 0.35f, c2x = Lerp(bx, mx, 0.55f), c2y = Lerp(by, my, 0.85f) - lift * 0.35f;
            g.DrawBezier(_res.Pen(150, 14, 14, 24, 7f), ax, ay, c1x, c1y, c2x, c2y, bx, by);
            g.DrawBezier(_res.Pen(Q(70 + 40 * pulse), ac.R, ac.G, ac.B, 6f), ax, ay, c1x, c1y, c2x, c2y, bx, by);
            g.DrawBezier(_res.Pen(Q(150 + 70 * pulse), sp.R, sp.G, sp.B, 3.4f), ax, ay, c1x, c1y, c2x, c2y, bx, by);
            g.DrawBezier(_res.Pen(235, 235, 250, 245, 1.5f), ax, ay, c1x, c1y, c2x, c2y, bx, by);
            _fx.Glow(g, ac, mx, my, v.Px(1.1f), v.Px(1.1f), 0.8f * pulse);
            float r = v.Px(0.42f);
            PointF[] gem = { new PointF(mx, my - r * 1.4f), new PointF(mx + r, my), new PointF(mx, my + r * 1.2f), new PointF(mx - r, my) };
            g.FillPolygon(_res.Brush(255, 245, 250, 240), gem);
            g.DrawPolygon(_res.Pen(200, 24, 40, 30, 1.2f), gem);
        }

        /// <summary>바깥을 가리키며 흘러가는 쐐기 모양 화살표(끝으로 갈수록 옅어진다).</summary>
        private void DrawArrows(IGfx g, ViewState v, float cx, float cy, float ox, float oy, float px, float py, Color ac, long now)
        {
            for (int k = 0; k < 4; ++k)
            {
                float ph = (float)(((now / 900.0) + k * 0.25) % 1.0);
                float dist = -9f + ph * 14f;                       // 안쪽 9 에서 바깥 5 까지 흘러간다
                float ax = cx + ox * dist, ay = cy + oy * dist;
                float al = (float)Math.Sin(ph * Math.PI);
                float asz = 1.5f;
                PointF p0 = new PointF(v.ToScreenX(ax - ox * asz - px * asz), v.ToScreenY(ay - oy * asz - py * asz));
                PointF p1 = new PointF(v.ToScreenX(ax + ox * asz), v.ToScreenY(ay + oy * asz));
                PointF p2 = new PointF(v.ToScreenX(ax - ox * asz + px * asz), v.ToScreenY(ay - oy * asz + py * asz));
                g.DrawLine(_res.Pen(Q(90 * al), ac.R, ac.G, ac.B, 6f), p0.X, p0.Y, p1.X, p1.Y); g.DrawLine(_res.Pen(Q(90 * al), ac.R, ac.G, ac.B, 6f), p1.X, p1.Y, p2.X, p2.Y);
                Pen pn = _res.Pen(Q(230 * al), 235, 255, 240, 2.4f);
                g.DrawLine(pn, p0.X, p0.Y, p1.X, p1.Y); g.DrawLine(pn, p1.X, p1.Y, p2.X, p2.Y);
            }
        }

        /// <summary>건너편 존 이름판: 어두운 둥근 판에 존 색 테두리와 아래 장식선.</summary>
        private void DrawPlate(IGfx g, string label, Color ac, float x, float y, float pulse)
        {
            float tw = g.MeasureString(label, _res.Bold).Width, w = Math.Max(92f, tw + 36f), h = 26f;
            float l = x - w / 2f, t = y - h / 2f;
            using (System.Drawing.Drawing2D.GraphicsPath pl = P.RoundPath(l, t, w, h, 9f))
            {
                using (System.Drawing.Drawing2D.LinearGradientBrush bg = GfxBrush.Linear(new RectangleF(l, t - 1, w, h + 2), Color.FromArgb(210, 34, 30, 56), Color.FromArgb(220, 8, 8, 22), 90f)) g.FillPath(bg, pl);
                g.DrawPath(_res.Pen(230, 12, 10, 24, 2.6f), pl);
                g.DrawPath(_res.Pen(Q(150 + 80 * pulse), ac.R, ac.G, ac.B, 1.4f), pl);
            }
            g.FillRectangle(_res.Brush(170, ac.R, ac.G, ac.B), l + 10f, t + h - 5f, w - 20f, 1.2f);
            _res.OutlinedText(g, label, _res.Bold, ac, x, y - 7f, _res.Center);
        }
    }
}
