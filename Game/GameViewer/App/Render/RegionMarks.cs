//***************************************************************************
// RegionMarks.cs : 미니맵과 월드맵이 같이 쓰는 지역 표시(MapRegion): 금테 메달 아이콘(대나무 등), 이름 글자. 펜/브러시는 Resources 의 캐시를 쓴다(움직이는 점선만 펜을 새로 만든다). 그리는 스레드에서만 부른다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using Game.MapCore;

namespace GameViewer.App.Render
{
    public static class RegionMarks
    {
        private static readonly PointF[] Leaf = new PointF[4];

        /// <summary>지역의 대표색(아이콘 종류별). 영역 빛, 테두리, 리본 테두리가 쓴다.</summary>
        public static Color TintOf(MapRegion r)
        {
            return r != null && r.Icon == "bamboo" ? Color.FromArgb(132, 214, 104) : Color.FromArgb(196, 206, 150);
        }

        /// <summary>지역 아이콘: 금테를 두른 둥근 메달 안에 대나무. size = 메달 지름의 약 0.8 배(화면 픽셀). 모르는 종류는 그리지 않는다.</summary>
        public static void Icon(IGfx g, Resources res, string icon, float cx, float cy, float size)
        {
            if (icon != "bamboo" || size < 8f) return;
            float s = size, R = s * 0.64f;
            g.FillEllipse(res.Brush(70, 0, 0, 0), cx - R * 0.95f, cy - R * 0.72f + R * 0.16f, R * 1.9f, R * 1.9f);                                    // 바닥 그림자
            g.FillEllipse(res.Brush(46, 150, 240, 120), cx - R * 1.3f, cy - R * 1.3f, R * 2.6f, R * 2.6f);                                             // 번지는 초록 빛
            using (LinearGradientBrush rim = GfxBrush.Linear(new RectangleF(cx - R, cy - R, R * 2f, R * 2f + 1f), Color.FromArgb(255, 255, 238, 150), Color.FromArgb(255, 150, 96, 22), LinearGradientMode.Vertical))
                g.FillEllipse(rim, cx - R, cy - R, R * 2f, R * 2f);                                                                                    // 금테
            g.DrawEllipse(res.Pen(235, 56, 32, 6, Math.Max(1f, s * 0.05f)), cx - R, cy - R, R * 2f, R * 2f);
            float ri = R * 0.80f;
            using (LinearGradientBrush face = GfxBrush.Linear(new RectangleF(cx - ri, cy - ri, ri * 2f, ri * 2f + 1f), Color.FromArgb(255, 64, 128, 70), Color.FromArgb(255, 12, 44, 26), LinearGradientMode.Vertical))
                g.FillEllipse(face, cx - ri, cy - ri, ri * 2f, ri * 2f);                                                                                // 안쪽 판(위는 밝은 초록)
            g.DrawEllipse(res.Pen(150, 8, 24, 12, Math.Max(1f, s * 0.04f)), cx - ri, cy - ri, ri * 2f, ri * 2f);
            g.FillEllipse(res.Brush(60, 255, 255, 230), cx - ri * 0.62f, cy - ri * 0.92f, ri * 1.24f, ri * 0.7f);                                       // 위쪽 유리 광택
            float bot = cy + ri * 0.66f, bh = ri * 1.42f, w = Math.Max(1.8f, s * 0.15f);
            float[] dx = { -0.46f, 0.02f, 0.48f }, hh = { 0.78f, 1.0f, 0.66f };
            for (int i = 0; i < 3; ++i)
            {
                float x = cx + dx[i] * ri, y0 = bot - bh * hh[i];
                g.DrawLine(res.Pen(240, 14, 38, 20, w + Math.Max(1.4f, s * 0.07f)), x, bot, x, y0);                                                         // 윤곽
                g.DrawLine(res.Pen(255, 126, 196, 82, w), x, bot, x, y0);                                                                              // 줄기
                g.DrawLine(res.Pen(205, 216, 248, 170, Math.Max(0.8f, w * 0.30f)), x - w * 0.22f, bot, x - w * 0.22f, y0);                              // 하이라이트
                for (int n = 1; n <= 3; ++n)                                                                                                           // 마디
                {
                    float ny = bot - (bot - y0) * n / 4f;
                    g.DrawLine(res.Pen(235, 44, 92, 36, Math.Max(0.9f, w * 0.34f)), x - w * 0.6f, ny, x + w * 0.6f, ny);
                }
                float ly = y0 + (bot - y0) * 0.1f, ll = ri * 0.46f, lw = ri * 0.13f;                                                                    // 윗부분 잎 한 쌍
                for (int sd = -1; sd <= 1; sd += 2)
                {
                    Leaf[0] = new PointF(x, ly); Leaf[1] = new PointF(x + sd * ll * 0.5f, ly - lw); Leaf[2] = new PointF(x + sd * ll, ly - lw * 2f); Leaf[3] = new PointF(x + sd * ll * 0.45f, ly + lw * 0.3f);
                    g.FillPolygon(res.Brush(250, 108, 188, 80), Leaf);
                }
            }
            g.FillEllipse(res.Brush(200, 255, 255, 240), cx + R * 0.58f, cy - R * 0.86f, Math.Max(1.6f, s * 0.1f), Math.Max(1.6f, s * 0.1f));        // 금테의 반짝임 점
        }

        /// <summary>지역 이름 글자(판 없이 윤곽 글자만). (cx, topY)는 글자 위쪽 가운데. 글자 가로 폭 + 여백을 돌려준다.</summary>
        public static float Label(IGfx g, Resources res, string text, float cx, float topY, Font font, Color tint)
        {
            float tw = g.MeasureString(text, font).Width;
            res.OutlinedText(g, text, font, Color.FromArgb(255, 244, 252, 226), cx, topY + 1f, res.Center);
            return tw + 4f;
        }
    }
}
