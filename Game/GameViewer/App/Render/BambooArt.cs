//***************************************************************************
// BambooArt.cs : 대나무 아이템 그림(5001 대나무 / 5002 황금 대나무). 마디가 있는 줄기 셋과 잎, 황금은 금빛 줄기에 후광과 반짝임.
//                가방/상점 칸, 바닥에 떨어진 아이템, 줍기 연출, 획득 알림이 같은 그림을 쓴다. (cx, cy)가 가운데, r 이 반지름.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    public static class BambooArt
    {
        public static bool Is(uint id) { return id == 5001 || id == 5002; }

        public static void Draw(IGfx g, Resources res, uint id, float cx, float cy, float r, long now)
        {
            bool gold = id == 5002;
            Color light = gold ? Color.FromArgb(255, 255, 240, 150) : Color.FromArgb(255, 176, 228, 96);
            Color dark = gold ? Color.FromArgb(255, 196, 132, 18) : Color.FromArgb(255, 40, 112, 50);
            Color node = gold ? Color.FromArgb(255, 120, 74, 8) : Color.FromArgb(255, 22, 70, 32);
            Color leafL = gold ? Color.FromArgb(255, 230, 236, 110) : Color.FromArgb(255, 150, 216, 84);
            Color leafD = gold ? Color.FromArgb(255, 150, 160, 30) : Color.FromArgb(255, 36, 130, 60);
            if (gold)                                                       // 후광: 겹친 원으로 부드럽게 번지는 금빛
                for (int k = 0; k < 4; ++k)
                {
                    float hr = r * (1.25f - 0.22f * k);
                    g.FillEllipse(res.Brush(26 + 14 * k, 255, 214, 90), cx - hr, cy - hr, hr * 2f, hr * 2f);
                }
            g.FillEllipse(res.Brush(70, 0, 0, 0), cx - r * 0.78f, cy + r * 0.82f, r * 1.56f, r * 0.22f);        // 바닥 그림자

            // 줄기 셋: 뒤(왼쪽, 짧고 어둡게), 뒤(오른쪽), 앞(가운데, 가장 크게). 바닥에서 위로 살짝 벌어진다.
            Stalk(g, res, cx - r * 0.34f, cy + r * 0.86f, cx - r * 0.50f, cy - r * 0.62f, r * 0.17f, Mix(light, dark, 0.35f), Mix(dark, node, 0.3f), node, 3);
            Stalk(g, res, cx + r * 0.38f, cy + r * 0.86f, cx + r * 0.52f, cy - r * 0.46f, r * 0.16f, Mix(light, dark, 0.35f), Mix(dark, node, 0.3f), node, 3);
            Leaf(g, res, cx - r * 0.50f, cy - r * 0.40f, -2.5f, r * 0.62f, r * 0.15f, leafL, leafD);
            Leaf(g, res, cx + r * 0.52f, cy - r * 0.24f, -0.55f, r * 0.58f, r * 0.14f, leafL, leafD);
            Stalk(g, res, cx, cy + r * 0.92f, cx + r * 0.04f, cy - r * 0.92f, r * 0.21f, light, dark, node, 4);
            Leaf(g, res, cx + r * 0.04f, cy - r * 0.55f, -2.1f, r * 0.74f, r * 0.17f, leafL, leafD);
            Leaf(g, res, cx + r * 0.04f, cy - r * 0.30f, -0.95f, r * 0.7f, r * 0.16f, leafL, leafD);
            Leaf(g, res, cx + r * 0.04f, cy - r * 0.92f, -1.4f, r * 0.6f, r * 0.14f, leafL, leafD);
            if (gold)                                                       // 반짝임 세 개(시간에 따라 깜빡인다)
                for (int i = 0; i < 3; ++i)
                {
                    float tw = 0.5f + 0.5f * (float)Math.Sin(now / 260.0 + i * 2.1);
                    float sx = cx + r * (i == 0 ? -0.82f : (i == 1 ? 0.8f : 0.1f)), sy = cy + r * (i == 0 ? -0.2f : (i == 1 ? -0.7f : -1.12f)), sz = r * (0.14f + 0.12f * tw);
                    int al = (int)(140 + 115 * tw);
                    g.DrawLine(res.Pen(al, 255, 248, 200, 1.4f), sx - sz, sy, sx + sz, sy);
                    g.DrawLine(res.Pen(al, 255, 248, 200, 1.4f), sx, sy - sz, sx, sy + sz);
                    g.FillEllipse(res.Brush(al, 255, 255, 235), sx - 1.2f, sy - 1.2f, 2.4f, 2.4f);
                }
        }

        private static Color Mix(Color a, Color b, float t) { return Color.FromArgb(255, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }

        /// <summary>마디가 있는 줄기 하나. 마디마다 줄기가 살짝 불룩하고 어두운 띠가 둘러진다. 왼쪽이 밝고 오른쪽이 어두운 원통 느낌.</summary>
        private static void Stalk(IGfx g, Resources res, float bx, float by, float tx, float ty, float hw, Color light, Color dark, Color node, int segs)
        {
            float dx = tx - bx, dy = ty - by, len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 1f) return;
            float ux = dx / len, uy = dy / len, px = -uy, py = ux;                       // 진행 방향과 수직 방향(왼쪽이 +)
            for (int i = 0; i < segs; ++i)
            {
                float a = i / (float)segs + (i == 0 ? 0f : 0.012f), b = (i + 1) / (float)segs - 0.012f;
                float ax = bx + dx * a, ay = by + dy * a, ex = bx + dx * b, ey = by + dy * b;
                PointF[] q = { new PointF(ax + px * hw, ay + py * hw), new PointF(ex + px * hw, ey + py * hw), new PointF(ex - px * hw, ey - py * hw), new PointF(ax - px * hw, ay - py * hw) };
                float minX = Math.Min(Math.Min(q[0].X, q[1].X), Math.Min(q[2].X, q[3].X)), maxX = Math.Max(Math.Max(q[0].X, q[1].X), Math.Max(q[2].X, q[3].X));
                float minY = Math.Min(Math.Min(q[0].Y, q[1].Y), Math.Min(q[2].Y, q[3].Y)), maxY = Math.Max(Math.Max(q[0].Y, q[1].Y), Math.Max(q[2].Y, q[3].Y));
                using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(minX - 0.5f, minY, maxX - minX + 1f, maxY - minY + 1f), light, dark, 0f)) g.FillPolygon(br, q);
                g.DrawLine(res.Pen(120, 255, 255, 255, Math.Max(1f, hw * 0.28f)), ax + px * hw * 0.45f, ay + py * hw * 0.45f, ex + px * hw * 0.45f, ey + py * hw * 0.45f);     // 세로 하이라이트
                g.DrawPolygon(res.Pen(200, node.R, node.G, node.B, 1f), q);
                float nx = ex + ux * 0.5f, ny = ey + uy * 0.5f, nw = hw * 1.18f;           // 마디: 살짝 넓은 어두운 띠 + 윗선
                PointF[] band = { new PointF(nx + px * nw - ux * hw * 0.16f, ny + py * nw - uy * hw * 0.16f), new PointF(nx + px * nw + ux * hw * 0.16f, ny + py * nw + uy * hw * 0.16f), new PointF(nx - px * nw + ux * hw * 0.16f, ny - py * nw + uy * hw * 0.16f), new PointF(nx - px * nw - ux * hw * 0.16f, ny - py * nw - uy * hw * 0.16f) };
                g.FillPolygon(res.Brush(255, node.R, node.G, node.B), band);
                g.DrawLine(res.Pen(150, 255, 255, 255, 1f), nx + px * nw, ny + py * nw - uy * 0.5f - 1f, nx - px * nw * 0.2f, ny - py * nw * 0.2f - 1f);
            }
        }

        /// <summary>끝이 뾰족한 대나무 잎 하나. (x, y)에서 각도 ang(라디안, 위쪽이 음수)로 length 만큼 뻗고 중간이 불룩하다.</summary>
        private static void Leaf(IGfx g, Resources res, float x, float y, float ang, float length, float halfW, Color light, Color dark)
        {
            float ux = (float)Math.Cos(ang), uy = (float)Math.Sin(ang), px = -uy, py = ux;
            const int n = 7;
            PointF[] pts = new PointF[n * 2];
            for (int i = 0; i < n; ++i)
            {
                float t = i / (float)(n - 1), w = halfW * (float)Math.Sin(Math.PI * Math.Pow(t, 0.8)) * (1f - 0.25f * t);
                float cxp = x + ux * length * t, cyp = y + uy * length * t + length * 0.16f * t * t;                 // 끝이 아래로 살짝 처진다
                pts[i] = new PointF(cxp + px * w, cyp + py * w);
                pts[n * 2 - 1 - i] = new PointF(cxp - px * w, cyp - py * w);
            }
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (PointF p in pts) { minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y); }
            using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(minX, minY, Math.Max(1f, maxX - minX), Math.Max(1f, maxY - minY) + 1f), light, dark, 60f)) g.FillPolygon(br, pts);
            g.DrawPolygon(res.Pen(200, dark.R / 2, dark.G / 2, dark.B / 2, 1f), pts);
            g.DrawLine(res.Pen(130, 255, 255, 230, 1f), x, y, x + ux * length * 0.9f, y + uy * length * 0.9f + length * 0.16f * 0.81f);          // 잎맥
        }
    }
}
