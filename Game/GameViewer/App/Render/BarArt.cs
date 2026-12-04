//***************************************************************************
// BarArt.cs : 하단 스킬바(독, 구슬 테두리와 유리, 스킬 칸 테두리, 키 캡, 비용 칩, 자물쇠, 물약 칸)의 그림 조각들.
// HudRenderer 가 부른다. 바뀌지 않는 것(독)은 호출하는 쪽이 비트맵에 한 번 그려 두고 붙인다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    public static class BarArt
    {
        // ------------------------------------------------------------------ 독(칸 전체를 감싸는 금속 판)

        public static void Dock(IGfx g, Resources res, float x, float y, float w, float h)
        {
            float r = 14f;
            for (int i = 3; i >= 1; --i)
                using (GraphicsPath sp = P.RoundPath(x - i, y - i + 2f, w + 2 * i, h + 2 * i, r + i))
                    g.FillPath(res.Brush(22, 0, 0, 0), sp);
            using (GraphicsPath p = P.RoundPath(x, y, w, h, r))
            {
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(x, y, w, h + 1f), Color.FromArgb(240, 54, 59, 73), Color.FromArgb(246, 14, 16, 24), LinearGradientMode.Vertical))
                    g.FillPath(b, p);
                GfxState st = g.Save();
                g.SetClip(p, CombineMode.Intersect);
                for (float ly = y + 3f; ly < y + h; ly += 3f)                                   // 결이 보이는 금속
                    g.DrawLine(res.Pen(9, 255, 255, 255, 1f), x, ly, x + w, ly);
                using (LinearGradientBrush sh = GfxBrush.Linear(new RectangleF(x, y, w, h * 0.45f + 1f), Color.FromArgb(56, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                    g.FillRectangle(sh, x, y, w, h * 0.45f);
                g.Restore(st);
                g.DrawPath(res.Pen(235, 6, 6, 10, 3.6f), p);
                using (LinearGradientBrush e = GfxBrush.Linear(new RectangleF(x, y, w, h + 1f), Color.FromArgb(255, 246, 220, 146), Color.FromArgb(255, 112, 78, 30), LinearGradientMode.Vertical))
                using (Pen pen = new Pen(e, 2.4f))
                    g.DrawPath(pen, p);
            }
            using (GraphicsPath ip = P.RoundPath(x + 3.4f, y + 3.4f, w - 6.8f, h - 6.8f, r - 3f))
                g.DrawPath(res.Pen(190, 0, 0, 0, 1.4f), ip);
            using (GraphicsPath ip2 = P.RoundPath(x + 4.8f, y + 4.8f, w - 9.6f, h - 9.6f, r - 4.5f))
                g.DrawPath(res.Pen(44, 255, 236, 190, 1f), ip2);
            float[] sx = { x + 7f, x + w - 7f };                                                  // 양 끝 장식 못
            for (int i = 0; i < 2; ++i)
            {
                g.FillEllipse(res.Brush(255, 60, 40, 12), sx[i] - 2.6f, y + h / 2f - 2.6f, 5.2f, 5.2f);
                g.FillEllipse(res.Brush(255, 244, 214, 128), sx[i] - 1.8f, y + h / 2f - 1.8f, 3.6f, 3.6f);
            }
        }

        // ------------------------------------------------------------------ 구슬

        /// <summary>구슬 바깥 금속 테두리(반지름 r). 안쪽 5px 가 테두리이고 그 안이 액체 자리다.</summary>
        public static void OrbRing(IGfx g, Resources res, float cx, float cy, float r)
        {
            RectangleF box = new RectangleF(cx - r, cy - r, r * 2, r * 2);
            g.FillEllipse(res.Brush(70, 0, 0, 0), cx - r - 2f, cy - r + 2f, r * 2 + 4f, r * 2 + 4f);
            using (LinearGradientBrush rb = GfxBrush.Linear(new RectangleF(box.X, box.Y, box.Width, box.Height + 1f), Color.FromArgb(255, 252, 230, 156), Color.FromArgb(255, 98, 66, 26), 90f))
                g.FillEllipse(rb, box);
            g.DrawEllipse(res.Pen(240, 255, 246, 200, 1.4f), box);                               // 바깥 밝은 선
            g.DrawEllipse(res.Pen(210, 56, 36, 8, 1.2f), cx - r + 4.6f, cy - r + 4.6f, r * 2 - 9.2f, r * 2 - 9.2f);   // 안쪽 홈
            for (int i = 0; i < 8; ++i)                                                          // 테두리의 못
            {
                double a = (i * 45 + 22.5) * Math.PI / 180.0;
                float px = cx + (float)Math.Cos(a) * (r - 2.4f), py = cy + (float)Math.Sin(a) * (r - 2.4f);
                g.FillEllipse(res.Brush(200, 70, 46, 14), px - 1.5f, py - 1.5f, 3f, 3f);
                g.FillEllipse(res.Brush(235, 255, 238, 170), px - 0.8f, py - 0.9f, 1.6f, 1.6f);
            }
            g.DrawEllipse(res.Pen(150, 12, 8, 4, 1f), cx - r - 0.5f, cy - r - 0.5f, r * 2 + 1f, r * 2 + 1f);   // 바깥 어두운 윤곽(금속이 떠 보이게)
            for (int i = 0; i < 4; ++i)                                                          // 위·오른·아래·왼쪽의 마름모 장식
            {
                double a = i * 90 * Math.PI / 180.0;
                float mx = cx + (float)Math.Cos(a) * (r - 2.4f), my = cy + (float)Math.Sin(a) * (r - 2.4f);
                PointF[] dia = { new PointF(mx, my - 3.6f), new PointF(mx + 3.6f, my), new PointF(mx, my + 3.6f), new PointF(mx - 3.6f, my) };
                g.FillPolygon(res.Brush(240, 92, 60, 18), dia);
                g.FillPolygon(res.Brush(255, 255, 232, 150), new PointF[] { new PointF(mx, my - 2.4f), new PointF(mx + 2.4f, my), new PointF(mx, my + 2.4f), new PointF(mx - 2.4f, my) });
            }
        }

        /// <summary>액체 위에 덮는 유리: 가장자리 어둠(구 모양), 위쪽 큰 광택, 작은 반사점, 아래쪽 반사광.</summary>
        public static void OrbGlass(IGfx g, Resources res, float cx, float cy, float ri)
        {
            using (GraphicsPath cp = P.EllipsePath(cx, cy, ri, ri))
            using (PathGradientBrush pb = new PathGradientBrush(cp))
            {
                pb.CenterColor = Color.FromArgb(0, 0, 0, 0);
                pb.SurroundColors = new Color[] { Color.FromArgb(125, 0, 0, 0) };
                g.FillPath(pb, cp);
            }
            RectangleF hl = new RectangleF(cx - ri * 0.66f, cy - ri * 0.92f, ri * 1.1f, ri * 0.62f);
            using (LinearGradientBrush hb = GfxBrush.Linear(new RectangleF(hl.X, hl.Y, hl.Width, hl.Height + 1f), Color.FromArgb(150, 255, 255, 255), Color.FromArgb(8, 255, 255, 255), LinearGradientMode.Vertical))
                g.FillEllipse(hb, hl);
            g.FillEllipse(res.Brush(210, 255, 255, 255), cx - ri * 0.56f, cy - ri * 0.66f, 4.2f, 3.2f);
            g.DrawArc(res.Pen(60, 255, 255, 255, 1.6f), cx - ri + 3f, cy - ri + 3f, ri * 2 - 6f, ri * 2 - 6f, 40, 100);
            g.DrawEllipse(res.Pen(210, 20, 14, 6, 1.6f), cx - ri, cy - ri, ri * 2, ri * 2);
        }

        /// <summary>액체 속에서 올라가는 거품. top 은 액체 윗면의 y, bottom 은 구슬 바닥의 y.</summary>
        public static void Bubbles(IGfx g, Resources res, float cx, float ri, float top, float bottom, long now)
        {
            if (bottom - top < 10f) return;
            for (int i = 0; i < 5; ++i)
            {
                double ph = (now / 2100.0 + i * 0.37) % 1.0;
                float by = bottom - (float)ph * (bottom - top);
                if (by < top + 4f) continue;
                float fx = (float)((i * 0.618) % 1.0);
                float bx = cx - ri * 0.55f + ri * 1.1f * fx + (float)Math.Sin(now / 500.0 + i) * 2.5f;
                int a = (int)(130 * Math.Min(1.0, (by - top) / 12.0));
                g.DrawEllipse(res.Pen(a, 255, 255, 255, 1f), bx - 1.6f, by - 1.6f, 3.2f, 3.2f);
            }
        }

        // ------------------------------------------------------------------ 스킬 칸

        /// <summary>칸 테두리: 바깥 어두운 윤곽 + 위가 밝고 아래가 어두운 금속 테두리 + 안쪽 흰 선(쿨다운이 끝나면 번쩍).</summary>
        public static void SlotFrame(IGfx g, Resources res, float x, float y, float size, Color rim, bool active, float flash)
        {
            using (GraphicsPath p = P.RoundPath(x, y, size, size, 8f))
            {
                g.DrawPath(res.Pen(225, 8, 8, 14, 3.8f), p);
                using (LinearGradientBrush e = GfxBrush.Linear(new RectangleF(x, y, size, size + 1f), Col.Light(rim, 0.45f), Col.Dark(rim, 0.45f), LinearGradientMode.Vertical))
                using (Pen pen = new Pen(e, active ? 2.8f : 2.2f))
                    g.DrawPath(pen, p);
            }
            using (GraphicsPath ip = P.RoundPath(x + 2.4f, y + 2.4f, size - 4.8f, size - 4.8f, 6f))
                g.DrawPath(res.Pen((int)(80 + 150 * flash), 255, 255, 255, 1f), ip);
            using (GraphicsPath lp = P.RoundPath(x + 3.4f, y + 3.4f, size - 6.8f, size - 6.8f, 5f))
                g.DrawPath(res.Pen(70, 0, 0, 0, 1f), lp);
            GfxState fs = g.Save();                                                              // 아래쪽이 어두워지는 안쪽 그림자 + 위쪽 얇은 광택(칸이 눌려 들어간 느낌)
            using (GraphicsPath cp = P.RoundPath(x + 2f, y + 2f, size - 4f, size - 4f, 6f))
                g.SetClip(cp, CombineMode.Intersect);
            using (LinearGradientBrush ib = GfxBrush.Linear(new RectangleF(x, y + size * 0.62f, size, size * 0.38f + 1f), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(78, 0, 0, 0), LinearGradientMode.Vertical))
                g.FillRectangle(ib, x, y + size * 0.62f, size, size * 0.38f);
            using (LinearGradientBrush tb = GfxBrush.Linear(new RectangleF(x, y, size, size * 0.2f + 1f), Color.FromArgb(46, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                g.FillRectangle(tb, x, y, size, size * 0.2f);
            g.Restore(fs);
            float[] gx = { x + 4.2f, x + size - 4.2f }, gy = { y + size - 4.2f };                // 아래 두 모서리의 작은 보석 못
            for (int i = 0; i < 2; ++i)
            {
                g.FillEllipse(res.Brush(220, 40, 26, 8), gx[i] - 2.2f, gy[0] - 2.2f, 4.4f, 4.4f);
                g.FillEllipse(res.Brush(Color.FromArgb(230, Col.Light(rim, 0.55f))), gx[i] - 1.4f, gy[0] - 1.5f, 2.8f, 2.8f);
            }
        }

        /// <summary>왼쪽 위 모서리에 걸치는 키 캡. (x, y)는 캡의 왼쪽 위.</summary>
        public static void KeyCap(IGfx g, Resources res, float x, float y, string key, Color rim)
        {
            float kw = Math.Max(18f, g.MeasureString(key, res.Bold).Width + 6f), kh = 16f;
            using (GraphicsPath kp = P.RoundPath(x, y, kw, kh, 5f))
            {
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(x, y, kw, kh + 1f), Color.FromArgb(250, 56, 60, 74), Color.FromArgb(250, 18, 20, 28), LinearGradientMode.Vertical))
                    g.FillPath(b, kp);
                g.DrawPath(res.Pen(Color.FromArgb(225, rim), 1.3f), kp);
            }
            g.DrawString(key, res.Bold, res.Brush(Color.FromArgb(255, 255, 232, 140)), new RectangleF(x, y, kw, kh + 1f), res.Center);
        }

        /// <summary>오른쪽 아래 작은 칩(MP 비용, 물약 수량). (right, bottom)은 칩의 오른쪽 아래.</summary>
        public static void Badge(IGfx g, Resources res, float right, float bottom, string text, Color fg)
        {
            float tw = g.MeasureString(text, res.Small).Width, w = Math.Max(14f, tw + 6f), h = 14f;
            float x = right - w, y = bottom - h;
            using (GraphicsPath p = P.RoundPath(x, y, w, h, 6f))
            {
                g.FillPath(res.Brush(205, 6, 8, 14), p);
                g.DrawPath(res.Pen(Color.FromArgb(120, fg), 1f), p);
            }
            g.DrawString(text, res.Small, res.Brush(fg), new RectangleF(x, y, w, h + 1f), res.Center);
        }

        /// <summary>금색 자물쇠. (cx, cy)는 몸통의 가운데, s 는 배율(1 = 가로 18px).</summary>
        public static void Lock(IGfx g, Resources res, float cx, float cy, float s)
        {
            using (Pen sp = new Pen(Color.FromArgb(240, 236, 208, 130), 2.6f * s))
                g.DrawArc(sp, cx - 6f * s, cy - 15f * s, 12f * s, 14f * s, 180, 180);
            using (GraphicsPath bp = P.RoundPath(cx - 9f * s, cy - 6f * s, 18f * s, 13f * s, 3f * s))
            {
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(cx - 9f * s, cy - 6f * s, 18f * s, 13f * s + 1f), Color.FromArgb(255, 250, 226, 150), Color.FromArgb(255, 160, 112, 40), LinearGradientMode.Vertical))
                    g.FillPath(b, bp);
                g.DrawPath(res.Pen(230, 40, 26, 8, 1.2f), bp);
            }
            g.FillEllipse(res.Brush(255, 44, 30, 12), cx - 1.8f * s, cy - 2.6f * s, 3.6f * s, 3.6f * s);
            g.FillRectangle(res.Brush(255, 44, 30, 12), cx - 0.9f * s, cy - 0.6f * s, 1.8f * s, 4f * s);
        }

        // ------------------------------------------------------------------ 물약

        /// <summary>유리 플라스크 윤곽(목 + 어깨 + 둥근 몸통). 박스 (x,y,w,h) 안에 맞춘다.</summary>
        private static GraphicsPath FlaskPath(float x, float y, float w, float h)
        {
            float nl = x + w * 0.37f, nr = x + w * 0.63f, nt = y + h * 0.13f, nb = y + h * 0.36f, sy = y + h * 0.68f;
            GraphicsPath p = new GraphicsPath();
            p.AddLine(nl, nt, nl, nb);
            p.AddBezier(nl, nb, nl, y + h * 0.5f, x, y + h * 0.46f, x, sy);
            p.AddBezier(x, sy, x, y + h * 0.9f, x + w * 0.22f, y + h, x + w * 0.5f, y + h);
            p.AddBezier(x + w * 0.5f, y + h, x + w * 0.78f, y + h, x + w, y + h * 0.9f, x + w, sy);
            p.AddBezier(x + w, sy, x + w, y + h * 0.46f, nr, y + h * 0.5f, nr, nb);
            p.AddLine(nr, nb, nr, nt);
            p.CloseFigure();
            return p;
        }

        /// <summary>유리 플라스크 물약: 바닥 그림자, 유리 몸통, 물결 치는 액체(거품), 몸통의 문양(체력=하트, 마나=별), 금속 목 고리, 결이 있는 코르크, 유리 광택. grand 면 금색 고리/마개와 반짝임.</summary>
        public static void Bottle(IGfx g, Resources res, float x, float y, float w, float h, Color liquid, bool grand, bool hp)
        {
            float nl = x + w * 0.37f, nw = w * 0.26f, nt = y + h * 0.13f, nb = y + h * 0.36f;
            // 바닥 그림자
            g.FillEllipse(res.Brush(70, 0, 0, 0), x + w * 0.1f, y + h * 0.93f, w * 0.8f, h * 0.09f);
            // 마개 뒤의 발광(액체 색)
            using (GraphicsPath gp = P.EllipsePath(x + w * 0.5f, y + h * 0.7f, w * 0.62f, h * 0.4f))
            using (PathGradientBrush pb = new PathGradientBrush(gp))
            {
                pb.CenterColor = Color.FromArgb(grand ? 90 : 60, liquid.R, liquid.G, liquid.B);
                pb.SurroundColors = new Color[] { Color.FromArgb(0, liquid.R, liquid.G, liquid.B) };
                g.FillPath(pb, gp);
            }
            using (GraphicsPath fp = FlaskPath(x, y, w, h))
            {
                // 유리 바탕: 옅은 푸른 회색, 가장자리가 짙다
                using (LinearGradientBrush gb = GfxBrush.Linear(new RectangleF(x, y, w, h + 1f), Color.FromArgb(235, 120, 138, 168), Color.FromArgb(235, 36, 44, 64), LinearGradientMode.Vertical))
                    g.FillPath(gb, fp);
                GfxState st = g.Save();
                g.SetClip(fp, CombineMode.Intersect);
                // 액체: 수면(wave) 아래를 채운다
                float ly = y + h * 0.56f, amp = h * 0.018f;
                PointF[] top = new PointF[9];
                for (int i = 0; i < 9; ++i) top[i] = new PointF(x - 1f + (w + 2f) * i / 8f, ly + (float)Math.Sin(i * 1.3 + (hp ? 0.4 : 1.6)) * amp);
                using (GraphicsPath lp = new GraphicsPath())
                {
                    lp.AddCurve(top, 0.5f);
                    lp.AddLine(x + w + 1f, ly, x + w + 1f, y + h + 1f);
                    lp.AddLine(x - 1f, y + h + 1f, x - 1f, ly);
                    lp.CloseFigure();
                    using (LinearGradientBrush lb = GfxBrush.Linear(new RectangleF(x, ly - amp, w, y + h - ly + amp + 1f), Col.Light(liquid, 0.45f), Col.Dark(liquid, 0.5f), LinearGradientMode.Vertical))
                        g.FillPath(lb, lp);
                }
                g.DrawCurve(res.Pen(210, 255, 255, 255, 1.3f), top, 0.5f);
                // 몸통 가장자리의 짙은 음영(구체감)과 바닥의 밝은 반사
                using (GraphicsPath ep = P.EllipsePath(x + w * 0.5f, y + h * 0.68f, w * 0.5f, h * 0.34f))
                using (PathGradientBrush eb = new PathGradientBrush(ep))
                {
                    eb.CenterColor = Color.FromArgb(0, 0, 0, 0);
                    eb.SurroundColors = new Color[] { Color.FromArgb(110, 6, 8, 18) };
                    g.FillPath(eb, ep);
                }
                g.FillEllipse(res.Brush(70, 255, 255, 255), x + w * 0.3f, y + h * 0.88f, w * 0.4f, h * 0.08f);
                // 거품
                g.DrawEllipse(res.Pen(190, 255, 255, 255, 1f), x + w * 0.62f, y + h * 0.72f, w * 0.1f, w * 0.1f);
                g.DrawEllipse(res.Pen(170, 255, 255, 255, 1f), x + w * 0.5f, y + h * 0.64f, w * 0.06f, w * 0.06f);
                g.DrawEllipse(res.Pen(150, 255, 255, 255, 1f), x + w * 0.7f, y + h * 0.84f, w * 0.06f, w * 0.06f);
                // 문양
                float cx = x + w * 0.46f, cy = y + h * 0.74f, u = w * 0.13f;
                if (hp)
                {
                    using (GraphicsPath hpth = new GraphicsPath())
                    {
                        hpth.AddBezier(cx, cy + u, cx - u * 1.8f, cy - u * 0.2f, cx - u * 0.9f, cy - u * 1.6f, cx, cy - u * 0.5f);
                        hpth.AddBezier(cx, cy - u * 0.5f, cx + u * 0.9f, cy - u * 1.6f, cx + u * 1.8f, cy - u * 0.2f, cx, cy + u);
                        g.FillPath(res.Brush(200, 255, 232, 232), hpth);
                    }
                }
                else
                {
                    PointF[] star = new PointF[8];
                    for (int i = 0; i < 8; ++i)
                    {
                        double a = -Math.PI / 2 + i * Math.PI / 4;
                        float rr = (i % 2 == 0) ? u * 1.5f : u * 0.5f;
                        star[i] = new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr);
                    }
                    g.FillPolygon(res.Brush(210, 232, 244, 255), star);
                }
                g.Restore(st);
                // 유리 광택: 왼쪽의 길고 휜 줄 + 오른쪽 작은 점
                using (GraphicsPath gl = new GraphicsPath())
                {
                    gl.AddBezier(x + w * 0.16f, y + h * 0.62f, x + w * 0.12f, y + h * 0.52f, x + w * 0.2f, y + h * 0.46f, x + w * 0.34f, y + h * 0.42f);
                    using (Pen gp2 = new Pen(Color.FromArgb(150, 255, 255, 255), Math.Max(1.5f, w * 0.07f))) { gp2.StartCap = LineCap.Round; gp2.EndCap = LineCap.Round; g.DrawPath(gp2, gl); }
                }
                g.FillEllipse(res.Brush(170, 255, 255, 255), x + w * 0.78f, y + h * 0.62f, w * 0.06f, w * 0.06f);
                g.DrawPath(res.Pen(240, 10, 10, 18, 1.5f), fp);
                g.DrawLine(res.Pen(110, 255, 255, 255, 1f), nl + 1.5f, nt + 2f, nl + 1.5f, nb - 2f);        // 목의 안쪽 밝은 선
            }
            // 목 고리(금속)
            Color m1 = grand ? Color.FromArgb(255, 255, 230, 130) : Color.FromArgb(255, 206, 212, 226);
            Color m2 = grand ? Color.FromArgb(255, 170, 112, 26) : Color.FromArgb(255, 108, 116, 140);
            RectangleF ring = new RectangleF(nl - w * 0.05f, nb - h * 0.07f, nw + w * 0.1f, h * 0.075f);
            using (GraphicsPath rp = P.RoundPath(ring.X, ring.Y, ring.Width, ring.Height, 2f))
            {
                using (LinearGradientBrush rb = GfxBrush.Linear(new RectangleF(ring.X, ring.Y, ring.Width, ring.Height + 1f), m1, m2, LinearGradientMode.Vertical))
                    g.FillPath(rb, rp);
                g.DrawPath(res.Pen(235, 12, 10, 18, 1.1f), rp);
            }
            // 코르크
            RectangleF cork = new RectangleF(nl - w * 0.04f, y, nw + w * 0.08f, h * 0.17f);
            using (GraphicsPath cp = P.RoundPath(cork.X, cork.Y, cork.Width, cork.Height, 3f))
            {
                Color c1 = grand ? Color.FromArgb(255, 252, 226, 120) : Color.FromArgb(255, 206, 156, 100);
                Color c2 = grand ? Color.FromArgb(255, 176, 118, 30) : Color.FromArgb(255, 112, 72, 40);
                using (LinearGradientBrush cb = GfxBrush.Linear(new RectangleF(cork.X, cork.Y, cork.Width, cork.Height + 1f), c1, c2, LinearGradientMode.Vertical))
                    g.FillPath(cb, cp);
                GfxState sc = g.Save();
                g.SetClip(cp, CombineMode.Intersect);
                for (int i = 1; i < 4; ++i)                                         // 코르크 결
                    g.DrawLine(res.Pen(70, 60, 34, 14, 1f), cork.X + cork.Width * i / 4f, cork.Y, cork.X + cork.Width * i / 4f - 1f, cork.Bottom);
                g.FillRectangle(res.Brush(90, 255, 255, 255), cork.X + 1f, cork.Y + 1f, cork.Width - 2f, Math.Max(1f, cork.Height * 0.2f));
                g.Restore(sc);
                g.DrawPath(res.Pen(240, 12, 10, 18, 1.2f), cp);
            }
            if (grand)
            {
                float sx = x + w * 0.94f, sy = y + h * 0.26f, u2 = w * 0.17f;
                g.DrawLine(res.Pen(250, 255, 246, 170, 1.6f), sx - u2, sy, sx + u2, sy);
                g.DrawLine(res.Pen(250, 255, 246, 170, 1.6f), sx, sy - u2, sx, sy + u2);
                g.DrawLine(res.Pen(190, 255, 246, 170, 1f), sx - u2 * 0.6f, sy - u2 * 0.6f, sx + u2 * 0.6f, sy + u2 * 0.6f);
                g.DrawLine(res.Pen(190, 255, 246, 170, 1f), sx - u2 * 0.6f, sy + u2 * 0.6f, sx + u2 * 0.6f, sy - u2 * 0.6f);
            }
        }

        /// <summary>물약 칸 하나(size x size). count 는 두 등급 합계, cdFrac 은 남은 재사용 대기 비율(0..1), key 는 단축키 이름.</summary>
        public const int LowStock = 5;                                    // 물약이 이 수량 이하이면 칸이 경고색으로 숨 쉰다

        private static float Hs(int a, int b) { uint h = (uint)(a * 374761393) + (uint)(b * 668265263); h = (h ^ (h >> 13)) * 1274126177u; return ((h ^ (h >> 16)) & 1023) / 1023f; }

        /// <summary>물약 칸이 쓸 수 있는 상태일 때의 잔잔한 효과(칸 밖으로 번지지 않는다): 병 속에서 작은 방울이 올라오며, 고급 물약은 금빛 반짝이가 깜빡인다.</summary>
        private static void PotionIdle(IGfx g, Resources res, float x, float y, float size, Color liquid, bool grand, long now)
        {
            GfxState st = g.Save();
            using (GraphicsPath cp = P.RoundPath(x + 3f, y + 3f, size - 6f, size - 6f, 6f)) g.SetClip(cp, CombineMode.Intersect);
            for (int i = 0; i < 3; ++i)                                  // 병 속 방울
            {
                float ph = (float)((now / (1500.0 + i * 330.0) + i * 0.37) % 1.0);
                float bx = x + size * (0.40f + 0.10f * i) + (float)Math.Sin(ph * 9.0 + i) * 2.2f, by = y + size * 0.78f - ph * size * 0.5f, bs = 1.6f + i * 0.5f;
                int a = (int)(170 * Math.Sin(ph * Math.PI));
                g.FillEllipse(res.Brush(a, 235, 245, 255), bx - bs / 2f, by - bs / 2f, bs, bs);
            }
            g.Restore(st);
            if (grand)                                                   // 고급: 금빛 반짝이가 두 곳에서 번갈아 깜빡인다
                for (int i = 0; i < 2; ++i)
                {
                    float ph = (float)((now / 1100.0 + i * 0.5) % 1.0), a = (float)Math.Sin(ph * Math.PI);
                    float sx = x + size * (i == 0 ? 0.78f : 0.2f), sy = y + size * (i == 0 ? 0.22f : 0.55f), ln = 2f + 4f * a;
                    Pen pn = res.Pen((int)(230 * a), 255, 240, 170, 1.2f);
                    g.DrawLine(pn, sx - ln, sy, sx + ln, sy); g.DrawLine(pn, sx, sy - ln, sx, sy + ln);
                }
        }

        /// <summary>둥근 사각형(반지름 rad)의 둘레 위 한 점. d 는 위쪽 변 왼쪽 끝에서 시계 방향으로 잰 거리(둘레로 감긴다).</summary>
        private static PointF RimPoint(float x, float y, float size, float rad, float d)
        {
            float a = size - 2f * rad, arc = (float)Math.PI * rad / 2f, total = 4f * a + 4f * arc;
            d = ((d % total) + total) % total;
            if (d < a) return new PointF(x + rad + d, y); d -= a;
            if (d < arc) { double t = d / arc * Math.PI / 2; return new PointF(x + size - rad + (float)Math.Sin(t) * rad, y + rad - (float)Math.Cos(t) * rad); } d -= arc;
            if (d < a) return new PointF(x + size, y + rad + d); d -= a;
            if (d < arc) { double t = d / arc * Math.PI / 2; return new PointF(x + size - rad + (float)Math.Cos(t) * rad, y + size - rad + (float)Math.Sin(t) * rad); } d -= arc;
            if (d < a) return new PointF(x + size - rad - d, y + size); d -= a;
            if (d < arc) { double t = d / arc * Math.PI / 2; return new PointF(x + rad - (float)Math.Sin(t) * rad, y + size - rad + (float)Math.Cos(t) * rad); } d -= arc;
            if (d < a) return new PointF(x, y + size - rad - d); d -= a;
            { double t = d / arc * Math.PI / 2; return new PointF(x + rad - (float)Math.Cos(t) * rad, y + rad - (float)Math.Sin(t) * rad); }
        }

        /// <summary>자동 사용을 켠 물약 칸: 숨 쉬는 초록 테두리(칸 바로 바깥 한 겹 포함) 위로 밝은 빛줄기 둘이 2.4초에 한 바퀴 돌고, 병 위로 비스듬한 빛이 2.4초마다 한 번 훑는다. 칸 둘레 2~3 픽셀 밖으로는 번지지 않는다.</summary>
        private static void PotionAutoGlow(IGfx g, Resources res, float x, float y, float size, long now)
        {
            const float Rad = 8f;
            float br = 0.5f + 0.5f * (float)Math.Sin(now / 420.0);
            using (GraphicsPath op = P.RoundPath(x - 1.5f, y - 1.5f, size + 3f, size + 3f, Rad + 1.5f)) g.DrawPath(res.Pen((int)(60 + 60 * br), 110, 255, 150, 2f), op);      // 바로 바깥 한 겹
            float ins = 2.2f, sz = size - 2f * ins, rr = Rad - ins, total = 4f * (sz - 2f * rr) + 2f * (float)Math.PI * rr, head = (float)(now % 2400) / 2400f * total;
            using (GraphicsPath bp = P.RoundPath(x + ins, y + ins, sz, sz, rr)) g.DrawPath(res.Pen((int)(120 + 70 * br), 110, 245, 150, 1.8f), bp);                  // 안쪽 초록 테
            for (int c = 0; c < 2; ++c)
            {
                float hd = head + c * total / 2f;
                for (int i = 0; i < 24; ++i)                                                      // 밝은 빛 꼬리
                {
                    float f = 1f - i / 24f;
                    PointF p0 = RimPoint(x + ins, y + ins, sz, rr, hd - i * 2.2f), p1 = RimPoint(x + ins, y + ins, sz, rr, hd - (i + 1) * 2.2f);
                    g.DrawLine(res.Pen((int)(110 * f), 120, 255, 160, 5f * f + 1.2f), p0.X, p0.Y, p1.X, p1.Y);
                    g.DrawLine(res.Pen((int)(255 * f), 235, 255, 225, 2.4f * f + 0.6f), p0.X, p0.Y, p1.X, p1.Y);
                }
            }
            float sw = (now % 2400) / 2400f;                                                      // 병 위를 훑는 비스듬한 빛(칸 안으로 자른다)
            if (sw < 0.5f)
            {
                float f = sw / 0.5f, bw = size * 0.3f, sx0 = x - bw + (size + bw * 2f) * f, al = (float)Math.Sin(f * Math.PI);
                GfxState st = g.Save();
                using (GraphicsPath cp = P.RoundPath(x, y, size, size, Rad)) g.SetClip(cp, CombineMode.Intersect);
                PointF[] band = { new PointF(sx0, y + size), new PointF(sx0 + bw, y + size), new PointF(sx0 + bw + size * 0.4f, y), new PointF(sx0 + size * 0.4f, y) };
                g.FillPolygon(res.Brush((int)(90 * al), 220, 255, 230), band);
                g.Restore(st);
            }
        }

        /// <summary>물약을 쓴 직후(use 1 -> 0, 약 0.76초): 칸 바깥까지 번지는 물약 색 빛, 두 겹으로 퍼지는 고리, 위로 솟았다 떨어지는 물방울 12개, 십자 반짝이 4개.</summary>
        private static void PotionBurst(IGfx g, Resources res, float x, float y, float size, Color liquid, bool grand, float use, long now)
        {
            float t = 1f - use, a = use, cx = x + size / 2f, cy = y + size / 2f;
            Color hi = Color.FromArgb(Math.Min(255, liquid.R + 90), Math.Min(255, liquid.G + 90), Math.Min(255, liquid.B + 90));
            float br = size * (0.6f + 0.4f * t);                                                  // 번지는 빛(둥근 방사형)
            using (GraphicsPath bp = P.EllipsePath(cx, cy, br, br))
            using (PathGradientBrush pb = new PathGradientBrush(bp))
            {
                pb.CenterColor = Color.FromArgb((int)(110 * a * a), liquid.R, liquid.G, liquid.B);
                pb.SurroundColors = new Color[] { Color.FromArgb(0, liquid.R, liquid.G, liquid.B) };
                g.FillPath(pb, bp);
            }
            for (int i = 0; i < 2; ++i)                                                            // 퍼지는 고리 두 겹(두 번째는 늦게 시작)
            {
                float tt = Math.Max(0f, Math.Min(1f, (t - i * 0.18f) / (1f - i * 0.18f)));
                if (tt <= 0f) continue;
                float rr = size * (0.4f + 0.5f * tt), al = (1f - tt);
                g.DrawEllipse(res.Pen((int)(210 * al), i == 0 ? 255 : hi.R, i == 0 ? 248 : hi.G, i == 0 ? 220 : hi.B, 2.4f - 1.2f * tt), cx - rr, cy - rr, rr * 2f, rr * 2f);
            }
            int n = grand ? 9 : 7;
            for (int i = 0; i < n; ++i)                                                            // 물방울: 위쪽으로 솟구쳤다가 중력으로 떨어진다
            {
                float ang = (-150f + 120f * Hs(i, 3) ) * (float)Math.PI / 180f, sp = size * (0.55f + 0.7f * Hs(i, 5));
                float px = cx + (float)Math.Cos(ang) * sp * t * 0.9f, py = cy + (float)Math.Sin(ang) * sp * t * 0.9f + size * 0.6f * t * t;
                float sz = 1.6f + 2.4f * Hs(i, 7) * (1f - t * 0.5f);
                Color c = (i % 3 == 0) ? hi : (grand && i % 2 == 0 ? Color.FromArgb(255, 226, 120) : liquid);
                g.FillEllipse(res.Brush((int)(190 * a), c.R, c.G, c.B), px - sz / 2f, py - sz / 2f, sz, sz);
            }
            for (int i = 0; i < 2; ++i)                                                            // 십자 반짝이
            {
                float lt = Math.Max(0f, Math.Min(1f, (t - 0.05f * i) * 1.6f)), al = (float)Math.Sin(lt * Math.PI);
                if (al <= 0f) continue;
                float sx = x + size * (0.15f + 0.7f * Hs(i, 11)), sy = y + size * (0.08f + 0.7f * Hs(i, 13)), ln = 3f + 6f * al;
                Pen pn = res.Pen((int)(240 * al), 255, 250, 225, 1.4f);
                g.DrawLine(pn, sx - ln, sy, sx + ln, sy); g.DrawLine(pn, sx, sy - ln, sx, sy + ln);
                g.DrawLine(res.Pen((int)(150 * al), 255, 250, 225, 1f), sx - ln * 0.55f, sy - ln * 0.55f, sx + ln * 0.55f, sy + ln * 0.55f);
                g.DrawLine(res.Pen((int)(150 * al), 255, 250, 225, 1f), sx - ln * 0.55f, sy + ln * 0.55f, sx + ln * 0.55f, sy - ln * 0.55f);
            }
        }

        /// <summary>
        /// 순간이동 캡슐 칸: 물약 칸 옆에 놓이는 같은 모양의 칸. 보유 수량 배지가 있고, 없으면 흐리다. active(NPC/보스로 이동 중이라 지금 쓸 수 있음)이면
        /// 청록 테두리가 숨 쉬고 칸을 누르면 쓴다. 수량이 늘면 잠깐 커지고, 쓴 직후 빛이 번진다.
        /// </summary>
        private static void ConsumableCount(IGfx g, Resources res, float x, float y, float size, uint count)
        {
            string text = count.ToString("N0");
            if (g.MeasureString(text, res.Small).Width + 6f > size - 4f)
                text = count.ToString();
            Color fg = count == 0 ? Color.FromArgb(255, 150, 145) : count <= LowStock ? Color.FromArgb(255, 195, 110) : Color.FromArgb(255, 245, 222);
            Badge(g, res, x + size - 2f, y + size - 2f, text, fg);
        }

        public static void CapsuleSlot(IGfx g, Resources res, float x, float y, float size, uint count, bool active, float pop, float use, long now)
        {
            if (pop > 0f) { float d = pop * 4f; x -= d; y -= d * 1.5f; size += d * 2f; }
            bool has = count > 0;
            Color rim = has ? (active ? Color.FromArgb(120, 236, 232) : Color.FromArgb(104, 170, 190)) : Color.FromArgb(120, 112, 118, 130);
            using (GraphicsPath p = P.RoundPath(x, y, size, size, 8f))
            {
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(x, y, size, size + 1f), Color.FromArgb(240, 40, 62, 82), Color.FromArgb(240, 16, 24, 36), LinearGradientMode.Vertical))
                    g.FillPath(b, p);
                if (has)
                    using (GraphicsPath gp = P.EllipsePath(x + size / 2f, y + size / 2f, size * 0.5f, size * 0.5f))
                    using (PathGradientBrush pb = new PathGradientBrush(gp))
                    {
                        pb.CenterColor = Color.FromArgb(active ? 96 : 50, 90, 235, 230);
                        pb.SurroundColors = new Color[] { Color.FromArgb(0, 90, 235, 230) };
                        GfxState gs0 = g.Save();
                        g.SetClip(p, CombineMode.Intersect);
                        g.FillPath(pb, gp);
                        g.Restore(gs0);
                    }
            }
            CapsuleArt.Draw(g, res, x + size / 2f, y + size / 2f - 1f, size * 0.36f, now);
            if (!has)
                using (GraphicsPath dp = P.RoundPath(x, y, size, size, 8f)) g.FillPath(res.Brush(140, 14, 16, 22), dp);
            else if (!active)                                            // 지금은 쓸 수 없음(이동 중이 아님): 살짝 어둡게
                using (GraphicsPath dp = P.RoundPath(x, y, size, size, 8f)) g.FillPath(res.Brush(70, 8, 12, 20), dp);
            if (use > 0f)
                using (GraphicsPath up = P.RoundPath(x, y, size, size, 8f))
                {
                    g.FillPath(res.Brush((int)(110 * use * use), 120, 240, 235), up);
                    float gr = size * (0.5f + 0.6f * (1f - use));
                    g.DrawEllipse(res.Pen((int)(190 * use), 235, 255, 250, 2f), x + size / 2f - gr, y + size / 2f - gr, gr * 2f, gr * 2f);
                }
            SlotFrame(g, res, x, y, size, rim, false, pop);
            if (has && active)                                           // 쓸 수 있을 때: 테두리가 숨 쉰다
                using (GraphicsPath wp = P.RoundPath(x, y, size, size, 8f))
                    g.DrawPath(res.Pen((int)(90 + 120 * (0.5 + 0.5 * Math.Sin(now / 260.0))), 130, 245, 240, 2f), wp);
            
            ConsumableCount(g, res, x, y, size, count);
        }

        public static void PotionSlot(IGfx g, Resources res, float x, float y, float size, bool hp, bool grand, uint count, float cdFrac, bool auto, string key, float pop = 0f, long cdMs = 0, float use = 0f, long now = 0, float ready = -1f, float autoTag = 0f)
        {
            if (pop > 0f) { float d = pop * 4f; x -= d; y -= d * 1.5f; size += d * 2f; }          // 수량이 늘면 잠깐 커졌다 돌아온다
            bool has = count > 0;
            Color liquid = hp ? Color.FromArgb(232, 70, 80) : Color.FromArgb(86, 132, 244);
            Color rim = grand && has ? Color.FromArgb(255, 220, 90) : (has ? (hp ? Color.FromArgb(226, 118, 108) : Color.FromArgb(118, 168, 238)) : Color.FromArgb(120, 112, 118, 130));
            using (GraphicsPath p = P.RoundPath(x, y, size, size, 8f))
            {
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(x, y, size, size + 1f), Color.FromArgb(240, 56, 62, 80), Color.FromArgb(240, 20, 22, 32), LinearGradientMode.Vertical))
                    g.FillPath(b, p);
                if (grand && has)                                         // 고급 물약: 은은한 금빛 바탕
                    using (GraphicsPath gp = P.EllipsePath(x + size / 2f, y + size / 2f, size * 0.5f, size * 0.5f))
                    using (PathGradientBrush pb = new PathGradientBrush(gp))
                    {
                        pb.CenterColor = Color.FromArgb(90, 255, 214, 90);
                        pb.SurroundColors = new Color[] { Color.FromArgb(0, 255, 214, 90) };
                        GfxState gs0 = g.Save();
                        g.SetClip(p, CombineMode.Intersect);
                        g.FillPath(pb, gp);
                        g.Restore(gs0);
                    }
            }
            Bottle(g, res, x + size * 0.2f, y + size * 0.1f, size * 0.6f, size * 0.72f, liquid, grand, hp);
            using (GraphicsPath p2 = P.RoundPath(x, y, size, size, 8f))
            {
                GfxState st = g.Save();
                g.SetClip(p2, CombineMode.Intersect);
                if (!has) g.FillPath(res.Brush(140, 14, 16, 22), p2);     // 없으면 흐리게
                if (cdFrac > 0f)
                {
                    float f = Math.Max(0f, Math.Min(1f, cdFrac));
                    g.FillPie(res.Brush(135, 0, 0, 0), x - size * 0.2f, y - size * 0.2f, size * 1.4f, size * 1.4f, -90, 360 * f);
                }
                g.Restore(st);
            }
            if (use > 0f)                                                // 쓴 직후: 물약 색 빛이 칸에서 번진다
                using (GraphicsPath up = P.RoundPath(x, y, size, size, 8f))
                {
                    g.FillPath(res.Brush((int)(110 * use * use), liquid.R, liquid.G, liquid.B), up);
                    float gr = size * (0.5f + 0.6f * (1f - use));
                    g.DrawEllipse(res.Pen((int)(190 * use), 255, 245, 210, 2f), x + size / 2f - gr, y + size / 2f - gr, gr * 2f, gr * 2f);
                }
            SlotFrame(g, res, x, y, size, rim, false, pop);
            if (has && cdFrac <= 0f) PotionIdle(g, res, x, y, size, liquid, grand, now);          // 쓸 수 있을 때: 둘레 빛이 숨 쉬고 병 속에서 방울이 오른다
            if (auto && has) PotionAutoGlow(g, res, x, y, size, now);                               // 자동 사용 중: 테두리를 따라 빛이 돈다
            if (use > 0f) PotionBurst(g, res, x, y, size, liquid, grand, use, now);               // 쓴 직후: 번지는 빛 + 퍼지는 고리 + 솟는 물방울과 반짝이
            if (!has)                                                    // 다 떨어짐: 붉은 테두리가 깜빡인다
                using (GraphicsPath wp = P.RoundPath(x, y, size, size, 8f))
                    g.DrawPath(res.Pen((int)(120 + 110 * (0.5 + 0.5 * Math.Sin(now / 220.0))), 255, 80, 70, 2f), wp);
            else if (count <= LowStock)                                  // 얼마 안 남음: 주황 테두리가 천천히 숨 쉰다
                using (GraphicsPath wp = P.RoundPath(x, y, size, size, 8f))
                    g.DrawPath(res.Pen((int)(70 + 80 * (0.5 + 0.5 * Math.Sin(now / 380.0))), 255, 170, 60, 2f), wp);
            if (cdMs > 0)                                                // 남은 재사용 시간(초)
                res.OutlinedText(g, (Math.Ceiling(cdMs / 100.0) / 10.0).ToString("0.0"), res.Small, Color.FromArgb(255, 246, 220), x + size / 2f, y + size / 2f, res.Center);
            if (pop > 0f)
                using (GraphicsPath gp = P.RoundPath(x, y, size, size, 8f))
                    g.DrawPath(res.Pen((int)(200 * pop), 255, 244, 190, 2f), gp);
            
            if (grand && has)                                            // 고급: 왼쪽 아래 별
            {
                PointF[] star = new PointF[10];
                for (int i = 0; i < 10; ++i)
                {
                    double a = -Math.PI / 2 + i * Math.PI / 5;
                    float rr = (i % 2 == 0) ? 5f : 2.2f;
                    star[i] = new PointF(x + 9f + (float)Math.Cos(a) * rr, y + size - 9f + (float)Math.Sin(a) * rr);
                }
                using (Pen o = new Pen(Color.FromArgb(230, 90, 56, 0), 1.6f) { LineJoin = LineJoin.Round }) g.DrawPolygon(o, star);
                g.FillPolygon(res.Brush(255, 255, 220, 90), star);
            }
            if (ready >= 0f)                                             // 재사용 대기가 끝나 다시 쓸 수 있다: 빛이 비스듬히 훑고 테두리가 번쩍
                using (GraphicsPath rp = P.RoundPath(x, y, size, size, 8f))
                {
                    GfxState sr = g.Save();
                    g.SetClip(rp, CombineMode.Intersect);
                    float sw = size * 0.34f, sxx = x - sw + (size + sw * 2f) * ready;
                    PointF[] band = { new PointF(sxx, y + size), new PointF(sxx + sw, y + size), new PointF(sxx + sw + size * 0.35f, y), new PointF(sxx + size * 0.35f, y) };
                    g.FillPolygon(res.Brush((int)(150 * (1f - ready * 0.5f)), 255, 255, 235), band);
                    g.Restore(sr);
                    g.DrawPath(res.Pen((int)(230 * (1f - ready)), 255, 250, 200, 2.6f), rp);
                }
            if (autoTag > 0f)                                            // 자동으로 쓰였다: 칸 위에 AUTO 표식이 떠올랐다 사라진다
            {
                int ta = Resources.Clamp((int)(255 * autoTag));
                float tw = 38f, th = 14f, tx = x + size / 2f - tw / 2f, ty = y - th - 4f - 6f * (1f - autoTag);
                using (GraphicsPath tp = P.RoundPath(tx, ty, tw, th, 6f))
                {
                    g.FillPath(res.Brush(Resources.Clamp((int)(220 * autoTag)), 22, 70, 40), tp);
                    g.DrawPath(res.Pen(ta, 120, 240, 150, 1.2f), tp);
                }
                res.OutlinedText(g, "AUTO", res.Small, Color.FromArgb(ta, 190, 255, 205), tx + tw / 2f, ty + th / 2f, res.Center);
            }
            if (auto)                                                    // 자동 사용 표시
            {
                g.FillEllipse(res.Brush(245, 96, 226, 126), x + size - 10f, y + 3f, 7f, 7f);
                g.DrawEllipse(res.Pen(230, 10, 44, 22, 1f), x + size - 10f, y + 3f, 7f, 7f);
            }
            ConsumableCount(g, res, x, y, size, count);
            KeyCap(g, res, x - 1f, y - 2f, key, Color.FromArgb(201, 172, 117));
        }
    }
}
