//***************************************************************************
// RankIcon.cs : 계급 휘장. 닉네임 앞에 붙는 그림(기본 22 x 22)이다. Assets/rankicons 의 그림(방패 모양 금속 휘장)을 쓰고,
//   그림 파일이 없으면 아래 도형으로 직접 그린다(그림 파일 없이도 계급이 보인다). 모양은 대한민국 국군 계급장을 따른다(Core/Logic/RankShape):
//   0 훈련병: 계급장 없음 / 1~4 병: 가로 막대 1~4개 / 5~8 부사관: 무궁화 + 갈매기표 1~4개 / 9 준위: 금색 마름모
//   10~12 위관: 은색 마름모 1~3개 / 13~15 영관: 무궁화 1~3송이 / 16~19 장성: 별 1~4개
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core.Logic;

namespace GameViewer.App.Render
{
    public static class RankIcon
    {
        /// <summary>휘장이 차지하는 기본 가로 폭(글자 옆 여백 계산용). 작은 줄(파티 창, 남의 닉네임)은 Draw 의 size 로 줄인다.</summary>
        public const float Width = 22f;

        /// <summary>(cx, cy) 를 가운데로 size x size 크기의 휘장을 그린다. rank &lt; 0 이면 아무것도 그리지 않는다.</summary>
        public static void Draw(IGfx g, Resources res, int rank, float cx, float cy, float size = Width)
        {
            if (rank < 0) return;
            int kind, n; RankShape.Of(rank, out kind, out n);
            Bitmap art = RankIcons.Get(kind, n, true);          // 그림 파일이 있으면 그것을(줄여 그릴 때 번지지 않게 고품질 보간)
            if (art != null)
            {
                // 배경 그림(숲, 잔디)과 섞이지 않게 뒤에 어두운 그림자 판을 깐다.
                g.FillEllipse(res.Brush(70, 6, 6, 10), cx - size / 2f - 1.5f, cy - size / 2f - 1.5f, size + 3f, size + 3f);
                g.FillEllipse(res.Brush(95, 6, 6, 10), cx - size / 2f - 0.5f, cy - size / 2f - 0.5f, size + 1f, size + 1f);
                InterpolationMode old = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(art, new RectangleF(cx - size / 2f, cy - size / 2f - 0.5f, size, size));
                g.InterpolationMode = old;
                return;
            }
            // 바탕: 어두운 둥근 판 + 계급군 색 테두리. 병/위관/영관/장성은 은색, 부사관/준위는 금색 문양이다.
            Color tone = kind == RankShape.Enlisted ? Color.FromArgb(226, 232, 240) : kind == RankShape.Nco ? Color.FromArgb(255, 206, 84) : kind == RankShape.Warrant ? Color.FromArgb(255, 200, 70)
                : kind == RankShape.General ? Color.FromArgb(236, 240, 248) : kind == RankShape.Recruit ? Color.FromArgb(150, 150, 156) : Color.FromArgb(226, 232, 240);
            g.FillEllipse(res.Brush(190, 14, 14, 18), cx - 6.5f, cy - 6.5f, 13f, 13f);
            g.DrawEllipse(res.Pen(230, tone.R, tone.G, tone.B, 1.2f), cx - 6.5f, cy - 6.5f, 13f, 13f);
            Pen pen = res.Pen(255, tone.R, tone.G, tone.B, 1.6f);
            Brush fill = res.Brush(255, tone.R, tone.G, tone.B);
            switch (kind)
            {
                case RankShape.Recruit:                                     // 계급장 없음
                    break;
                case RankShape.Enlisted:                                    // 가로 막대(짝대기)
                    {
                        float step = 2.3f, top = cy - (n - 1) * step / 2f - 0.7f;
                        for (int i = 0; i < n; ++i) g.FillRectangle(fill, cx - 3.8f, top + i * step, 7.6f, 1.5f);
                    }
                    break;
                case RankShape.Nco:                                         // 무궁화(점) + 갈매기표
                    {
                        float step = 2.0f, top = cy - (n - 1) * step / 2f + 0.8f;
                        g.FillEllipse(fill, cx - 1.5f, top - 4.6f, 3f, 3f);
                        for (int i = 0; i < n; ++i)
                        {
                            float y = top + i * step;
                            g.DrawLines(pen, new PointF[] { new PointF(cx - 3.4f, y + 1.6f), new PointF(cx, y - 0.6f), new PointF(cx + 3.4f, y + 1.6f) });
                        }
                    }
                    break;
                case RankShape.Warrant:
                case RankShape.Junior:
                    {
                        float step = 4.0f, left = cx - (n - 1) * step / 2f, r = n >= 3 ? 1.7f : 2.4f;
                        for (int i = 0; i < n; ++i)
                        {
                            float x = left + i * step;
                            g.FillPolygon(fill, new PointF[] { new PointF(x - r, cy), new PointF(x, cy - r * 1.35f), new PointF(x + r, cy), new PointF(x, cy + r * 1.35f) });
                        }
                    }
                    break;
                case RankShape.Field:                                       // 무궁화(5 꽃잎)
                    {
                        float step = 3.9f, left = cx - (n - 1) * step / 2f, pr = n >= 3 ? 0.95f : 1.25f, d = n >= 3 ? 1.35f : 1.7f;
                        for (int i = 0; i < n; ++i)
                        {
                            float x = left + i * step;
                            for (int k = 0; k < 5; ++k)
                            {
                                double a = -Math.PI / 2 + k * Math.PI * 2 / 5;
                                g.FillEllipse(fill, x + (float)Math.Cos(a) * d - pr, cy + (float)Math.Sin(a) * d - pr, pr * 2, pr * 2);
                            }
                        }
                    }
                    break;
                default:                                                    // 장성: 별
                    {
                        float step = n >= 3 ? 3.0f : 3.8f, left = cx - (n - 1) * step / 2f;
                        for (int i = 0; i < n; ++i) MapMarks.Star(g, res, left + i * step, cy, n >= 3 ? 1.9f : 2.5f, tone, Color.FromArgb(200, 60, 20, 16));
                    }
                    break;
            }
        }
    }
}
