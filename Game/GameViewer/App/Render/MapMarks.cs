//***************************************************************************
// MapMarks.cs : 미니맵과 월드맵 창이 같이 쓰는 작은 표식(점, 마름모, 별). 펜/브러시는 Resources 의 캐시를 쓰므로 마커마다 GDI 객체를 새로 만들지 않는다.
// 한 스레드(그리는 스레드)에서만 부른다.
//***************************************************************************
using System;
using System.Drawing;

namespace GameViewer.App.Render
{
    public static class MapMarks
    {
        private static readonly PointF[] Diamond4 = new PointF[4], Star10 = new PointF[10];

        /// <summary>외곽선 + 안쪽 색 + 왼쪽 위 하이라이트가 있는 동그란 점.</summary>
        public static void Dot(IGfx g, Resources res, float cx, float cy, float r, Color fill, Color outline)
        {
            g.FillEllipse(res.Brush(outline), cx - r - 1f, cy - r - 1f, (r + 1f) * 2, (r + 1f) * 2);
            g.FillEllipse(res.Brush(fill), cx - r, cy - r, r * 2, r * 2);
            g.FillEllipse(res.Brush(110, 255, 255, 255), cx - r * 0.55f, cy - r * 0.6f, r * 0.8f, r * 0.7f);
        }

        public static void Diamond(IGfx g, Resources res, float cx, float cy, float r, Color fill, Color outline)
        {
            PointF[] p = Diamond4;
            p[0] = new PointF(cx, cy - r); p[1] = new PointF(cx + r, cy); p[2] = new PointF(cx, cy + r); p[3] = new PointF(cx - r, cy);
            g.DrawPolygon(res.Pen(outline, 1.6f), p);
            g.FillPolygon(res.Brush(fill), p);
        }

        public static void Star(IGfx g, Resources res, float cx, float cy, float r, Color fill, Color outline)
        {
            PointF[] p = Star10;
            for (int i = 0; i < 10; ++i)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5;
                float rr = (i % 2 == 0) ? r : r * 0.45f;
                p[i] = new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr);
            }
            g.DrawPolygon(res.Pen(outline, 2.2f), p);
            g.FillPolygon(res.Brush(fill), p);
        }
    }
}
