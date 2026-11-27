//***************************************************************************
// EquipArt.cs : 장비 아이콘(무기 / 갑옷 / 투구 / 신발 / 장갑)과 장신구 아이콘(id 5~10 = 반지 / 목걸이 / 귀걸이 / 부적 / 징표 / 발찌). id = 부위(0~4), grade = 단계(1~6, 0 = 빈 칸의 흐린 실루엣).
//               유럽 중세 기사 장비 모양: 긴 칼(홈 파인 칼날 + 십자 날밑 + 가죽 손잡이 + 둥근 자루머리), 어깨 갑옷이 달린 흉갑과 허리 띠,
//               사슬 목가리개 + 얼굴 가리개 투구, 쇠 정강이 판과 박차가 달린 장화, 마디 손가락과 나팔 팔 보호대의 판금 장갑.
//               단계마다 금속 색이 다르다(일반 회색, 고급 초록, 희귀 파랑, 영웅 보라, 전설 주황, 신화 붉은 금). 5단계부터 뒤에 빛무리가 깔린다.
//               DockIcons 와 같은 규칙(굵은 어두운 외곽선, 위에서 아래로 밝음 - 어두움, 왼쪽 위 광택)으로 정사각형 안에 0..1 비율로 그린다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    internal sealed partial class DockIcons
    {
        private static readonly int[][] TierLight = { null, new[] { 232, 236, 238 }, new[] { 190, 246, 170 }, new[] { 170, 214, 255 }, new[] { 222, 190, 255 }, new[] { 255, 220, 150 }, new[] { 255, 190, 170 } };
        private static readonly int[][] TierDark = { null, new[] { 108, 118, 128 }, new[] { 52, 130, 62 }, new[] { 40, 86, 190 }, new[] { 108, 58, 190 }, new[] { 200, 100, 22 }, new[] { 170, 32, 44 } };

        /// <summary>한 장비 아이콘을 그리는 동안 쓰는 색 묶음.</summary>
        private struct EquipPal
        {
            public Color Hi, Lo, Line, GoldHi, GoldLo, LeatherHi, LeatherLo, Gem;
            public int Tier;
        }

        private void EquipItem(int slot, int tier)
        {
            if (tier < 0 || tier > 6) tier = 0;
            Floor(0.14f, 0.9f, 0.72f, 0.1f);
            EquipPal k = new EquipPal();
            k.Tier = tier;
            if (tier == 0)
            {
                k.Hi = C(150, 160, 175, 70); k.Lo = C(90, 100, 115, 60); k.Line = C(150, 160, 175, 120);
                k.GoldHi = k.Hi; k.GoldLo = k.Lo; k.LeatherHi = k.Hi; k.LeatherLo = k.Lo; k.Gem = C(150, 160, 175, 90);
            }
            else
            {
                k.Hi = C(TierLight[tier][0], TierLight[tier][1], TierLight[tier][2]); k.Lo = C(TierDark[tier][0], TierDark[tier][1], TierDark[tier][2]); k.Line = C(20, 24, 36);
                k.GoldHi = C(250, 226, 150); k.GoldLo = C(170, 112, 28); k.LeatherHi = C(176, 116, 70); k.LeatherLo = C(84, 50, 26);
                k.Gem = tier >= 5 ? C(255, 90, 90) : tier >= 3 ? C(90, 200, 255) : C(250, 240, 180);
            }
            if (tier >= 5) { Oval(R(0.08f, 0.08f, 0.84f, 0.84f), C(k.Lo.R, k.Lo.G, k.Lo.B, 46)); Oval(R(0.2f, 0.2f, 0.6f, 0.6f), C(k.Hi.R, k.Hi.G, k.Hi.B, 40)); }
            switch (slot)
            {
                case 0: Sword(k); break;
                case 1: Cuirass(k); break;
                case 2: Helm(k); break;
                case 3: Sabaton(k); break;
                case 4: Gauntlet(k); break;
                default: Jewel(k, slot - 5); break;
            }
            if (tier >= 4) Sparkle(0.84f, 0.14f, 0.07f, C(255, 248, 210, 230));
            if (tier == 6) Sparkle(0.14f, 0.8f, 0.05f, C(255, 230, 200, 200));
        }

        // ------------------------------------------------------------------ 장신구

        /// <summary>장신구 종류(0 반지, 1 목걸이, 2 귀걸이, 3 부적, 4 징표, 5 발찌)의 아이콘: 금속 테두리에 단계 색 보석.</summary>
        private void Jewel(EquipPal k, int kind)
        {
            switch (kind)
            {
                case 0:                                                                                      // 반지: 금 띠 + 위의 보석
                    Ring(R(0.2f, 0.4f, 0.6f, 0.46f), k.Line, Ow * 3.4f);
                    Ring(R(0.2f, 0.4f, 0.6f, 0.46f), k.GoldHi, Ow * 2.1f);
                    Gem(k, 0.5f, 0.3f, 0.15f, 0.17f);
                    break;
                case 1:                                                                                      // 목걸이: 늘어진 사슬 + 펜던트
                {
                    PointF[] chain = new PointF[13];
                    for (int i = 0; i < chain.Length; ++i) { float t = i / 12f, u = 2f * t - 1f; chain[i] = P(0.14f + 0.72f * t, 0.12f + 0.46f * (1f - u * u)); }
                    for (int i = 0; i + 1 < chain.Length; ++i) Seg(chain[i], chain[i + 1], k.Line, Ow * 2.6f);              // 열린 선이라 조각을 잇는다
                    for (int i = 0; i + 1 < chain.Length; ++i) Seg(chain[i], chain[i + 1], k.GoldHi, Ow * 1.5f);
                    Seg(P(0.5f, 0.58f), P(0.5f, 0.64f), k.GoldLo, Ow * 1.6f);
                    Gem(k, 0.5f, 0.76f, 0.15f, 0.19f);
                    break;
                }
                case 2:                                                                                      // 귀걸이: 고리 + 매달린 보석
                    Ring(R(0.4f, 0.08f, 0.2f, 0.22f), k.Line, Ow * 3f);
                    Ring(R(0.4f, 0.08f, 0.2f, 0.22f), k.GoldHi, Ow * 1.8f);
                    Seg(P(0.5f, 0.3f), P(0.5f, 0.42f), k.GoldLo, Ow * 1.6f);
                    Gem(k, 0.5f, 0.66f, 0.17f, 0.24f);
                    break;
                case 3:                                                                                      // 부적: 아래가 뾰족한 종이 + 붉은 줄 + 가운데 보석
                {
                    PointF[] body = { P(0.3f, 0.08f), P(0.7f, 0.08f), P(0.7f, 0.8f), P(0.5f, 0.94f), P(0.3f, 0.8f) };
                    Piece(k, body, k.Tier == 0 ? k.Hi : C(246, 232, 196), k.Tier == 0 ? k.Lo : C(196, 168, 112), 90f);
                    Seg(P(0.3f, 0.2f), P(0.7f, 0.2f), k.Tier == 0 ? k.Lo : C(176, 40, 40), Ow * 1.4f);
                    Seg(P(0.3f, 0.7f), P(0.7f, 0.7f), k.Tier == 0 ? k.Lo : C(176, 40, 40), Ow * 1.4f);
                    Gem(k, 0.5f, 0.45f, 0.1f, 0.12f);
                    break;
                }
                case 4:                                                                                      // 징표: 리본 + 둥근 메달
                    Piece(k, new[] { P(0.3f, 0.06f), P(0.5f, 0.06f), P(0.56f, 0.46f), P(0.4f, 0.4f) }, k.LeatherHi, k.LeatherLo, 90f);
                    Piece(k, new[] { P(0.5f, 0.06f), P(0.7f, 0.06f), P(0.6f, 0.4f), P(0.44f, 0.46f) }, k.LeatherHi, k.LeatherLo, 90f);
                    Oval(R(0.22f, 0.36f, 0.56f, 0.56f), k.GoldLo);
                    Oval(R(0.24f, 0.38f, 0.52f, 0.52f), k.GoldHi);
                    Gem(k, 0.5f, 0.64f, 0.14f, 0.16f);
                    break;
                default:                                                                                     // 발찌: 넓은 고리 + 구슬 셋
                    Ring(R(0.12f, 0.28f, 0.76f, 0.5f), k.Line, Ow * 3f);
                    Ring(R(0.12f, 0.28f, 0.76f, 0.5f), k.GoldHi, Ow * 1.8f);
                    for (int i = 0; i < 3; ++i) { float bx = 0.3f + i * 0.2f; Oval(R(bx - 0.06f, 0.7f - 0.05f * (i == 1 ? 0f : 1f), 0.12f, 0.12f), k.Hi); Ring(R(bx - 0.06f, 0.7f - 0.05f * (i == 1 ? 0f : 1f), 0.12f, 0.12f), k.Line, Ow * 0.5f); }
                    Gem(k, 0.5f, 0.34f, 0.09f, 0.1f);
                    break;
            }
        }

        /// <summary>마름모 보석(가운데 x,y, 반폭 rx, 반높이 ry): 단계 색 면 + 윗면 광택 + 윤곽.</summary>
        private void Gem(EquipPal k, float x, float y, float rx, float ry)
        {
            PointF[] g = { P(x, y - ry), P(x + rx, y), P(x, y + ry), P(x - rx, y) };
            Piece(k, g, k.Tier == 0 ? k.Hi : Color.FromArgb(Math.Min(255, k.Gem.R + 40), Math.Min(255, k.Gem.G + 40), Math.Min(255, k.Gem.B + 40)), k.Tier == 0 ? k.Lo : k.Hi, 90f);
            Tint(new[] { P(x, y - ry), P(x + rx * 0.5f, y - ry * 0.1f), P(x, y), P(x - rx, y) }, Lt(k, 90));
        }

        // ------------------------------------------------------------------ 도우미

        private void Piece(EquipPal k, PointF[] pts, Color a, Color b, float angle = 90f, float w = 1f)
        {
            Fill(pts, a, b, angle); Line(pts, k.Line, Ow * w);
        }

        /// <summary>그라데이션 없는 반투명 면(능선, 사면, 눈 틈).</summary>
        private void Tint(PointF[] pts, Color c) { using (SolidBrush br = new SolidBrush(c)) _g.FillPolygon(br, pts); }

        private static int Fade(EquipPal k, int a) { return k.Tier == 0 ? Math.Max(1, a / 3) : a; }
        private static Color Dk(EquipPal k, int a) { return C(0, 0, 0, k.Tier == 0 ? Math.Max(1, a / 2) : a); }
        private static Color Lt(EquipPal k, int a) { return C(255, 255, 255, Fade(k, a)); }

        private void Rivet(EquipPal k, float x, float y, float r = 0.018f)
        {
            Oval(R(x - r, y - r, r * 2f, r * 2f), k.Tier == 0 ? k.Lo : k.GoldLo);
            Oval(R(x - r * 0.6f, y - r * 0.7f, r, r * 0.8f), Lt(k, 150));
        }

        /// <summary>베지어 조각들을 이어 붙인 다각형 점(조각마다 10 점). 각 조각은 x0,y0,x1,y1,x2,y2,x3,y3.</summary>
        private PointF[] Curve(params float[][] segs)
        {
            System.Collections.Generic.List<PointF> pts = new System.Collections.Generic.List<PointF>();
            foreach (float[] s in segs)
            {
                for (int i = (pts.Count == 0 ? 0 : 1); i <= 10; ++i)
                {
                    float t = i / 10f, u = 1f - t;
                    float a = u * u * u, b = 3f * u * u * t, c = 3f * u * t * t, d = t * t * t;
                    pts.Add(P(a * s[0] + b * s[2] + c * s[4] + d * s[6], a * s[1] + b * s[3] + c * s[5] + d * s[7]));
                }
            }
            return pts.ToArray();
        }

        private PointF[] Mirror(PointF[] src)
        {
            PointF[] o = new PointF[src.Length];
            for (int i = 0; i < src.Length; ++i) o[i] = new PointF(_s.X + _s.Width - (src[i].X - _s.X), src[i].Y);
            return o;
        }

        // ------------------------------------------------------------------ 무기: 긴 칼

        private void Sword(EquipPal k)
        {
            double ang = 40.0 * Math.PI / 180.0; float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
            Func<float, float, PointF> T = delegate (float x, float y) { return P(0.5f + x * ca - y * sa, 0.5f + x * sa + y * ca); };
            float tip = -0.46f, hw = 0.07f, gd = 0.10f;
            Piece(k, new[] { T(0, tip), T(hw * 0.95f, tip + 0.11f), T(hw, gd), T(-hw, gd), T(-hw * 0.95f, tip + 0.11f) }, k.Hi, k.Lo, 0f);
            Tint(new[] { T(0, tip), T(hw * 0.95f, tip + 0.11f), T(hw, gd), T(0, gd) }, C(0, 0, 0, k.Tier == 0 ? 25 : 55));                 // 오른쪽 사면은 어둡게
            Tint(new[] { T(0, tip), T(-hw * 0.95f, tip + 0.11f), T(-hw, gd), T(0, gd) }, C(255, 255, 255, k.Tier == 0 ? 25 : 70));         // 왼쪽 사면은 밝게
            Seg(T(0, tip + 0.14f), T(0, gd - 0.03f), Dk(k, 110), Ow * 0.32f);                                                           // 피 홈
            Seg(T(-hw * 0.8f, tip + 0.16f), T(-hw * 0.8f, gd - 0.04f), Lt(k, 150), Ow * 0.28f);
            Piece(k, new[] { T(-0.19f, gd + 0.03f), T(-0.15f, gd - 0.015f), T(0.15f, gd - 0.015f), T(0.19f, gd + 0.03f), T(0.15f, gd + 0.065f), T(0.05f, gd + 0.045f), T(-0.05f, gd + 0.045f), T(-0.15f, gd + 0.065f) }, k.GoldHi, k.GoldLo, 90f, 0.9f);   // 십자 날밑
            for (int sx = -1; sx <= 1; sx += 2)
            {
                PointF e = T(sx * 0.19f, gd + 0.03f);
                RectangleF r = new RectangleF(e.X - _s.Width * 0.028f, e.Y - _s.Height * 0.028f, _s.Width * 0.056f, _s.Height * 0.056f);
                Oval(r, k.GoldHi); Ring(r, k.Line, Ow * 0.5f);
            }
            PointF m = T(0, gd + 0.02f);
            RectangleF mr = new RectangleF(m.X - _s.Width * 0.026f, m.Y - _s.Height * 0.026f, _s.Width * 0.052f, _s.Height * 0.052f);
            Oval(mr, k.Gem); Ring(mr, k.Line, Ow * 0.45f);
            Piece(k, new[] { T(-0.032f, gd + 0.06f), T(0.032f, gd + 0.06f), T(0.028f, gd + 0.25f), T(-0.028f, gd + 0.25f) }, k.LeatherHi, k.LeatherLo, 0f, 0.8f);   // 가죽 손잡이
            for (int i = 0; i < 4; ++i) { float y = gd + 0.09f + i * 0.045f; Seg(T(-0.03f, y), T(0.03f, y + 0.02f), Dk(k, 120), Ow * 0.35f); }
            PointF pc = T(0, gd + 0.30f);
            RectangleF pr = new RectangleF(pc.X - _s.Width * 0.05f, pc.Y - _s.Height * 0.05f, _s.Width * 0.1f, _s.Height * 0.1f);
            Oval(pr, k.GoldHi); Ring(pr, k.Line, Ow * 0.7f);
            Oval(new RectangleF(pc.X - _s.Width * 0.028f, pc.Y - _s.Height * 0.03f, _s.Width * 0.03f, _s.Height * 0.03f), Lt(k, 190));
        }

        // ------------------------------------------------------------------ 갑옷: 어깨 갑옷이 달린 흉갑

        private void Cuirass(EquipPal k)
        {
            for (int i = 0; i < 3; ++i)                                                                                    // 허리 갑옷 띠(아래부터)
            {
                float y0 = 0.64f + i * 0.075f, w0 = 0.34f + i * 0.03f;
                Piece(k, new[] { P(0.5f - w0, y0), P(0.5f + w0, y0), P(0.5f + w0 + 0.015f, y0 + 0.085f), P(0.5f - w0 - 0.015f, y0 + 0.085f) }, k.Hi, k.Lo, 90f, 0.85f);
                Seg(P(0.5f - w0 + 0.02f, y0 + 0.012f), P(0.5f + w0 - 0.02f, y0 + 0.012f), Lt(k, 110), Ow * 0.3f);
            }
            PointF[] chest = Curve(
                new[] { 0.38f, 0.16f, 0.30f, 0.18f, 0.24f, 0.26f, 0.25f, 0.40f }, new[] { 0.25f, 0.40f, 0.26f, 0.52f, 0.32f, 0.58f, 0.33f, 0.66f },
                new[] { 0.33f, 0.66f, 0.45f, 0.69f, 0.55f, 0.69f, 0.67f, 0.66f }, new[] { 0.67f, 0.66f, 0.68f, 0.58f, 0.74f, 0.52f, 0.75f, 0.40f },
                new[] { 0.75f, 0.40f, 0.76f, 0.26f, 0.70f, 0.18f, 0.62f, 0.16f }, new[] { 0.62f, 0.16f, 0.58f, 0.23f, 0.42f, 0.23f, 0.38f, 0.16f });
            Piece(k, chest, k.Hi, k.Lo);
            Seg(P(0.5f, 0.25f), P(0.5f, 0.64f), Lt(k, 170), Ow * 0.5f); Seg(P(0.52f, 0.25f), P(0.52f, 0.64f), Dk(k, 70), Ow * 0.35f);   // 가슴 능선
            Seg(P(0.5f, 0.40f), P(0.37f, 0.52f), Dk(k, 80), Ow * 0.4f); Seg(P(0.5f, 0.40f), P(0.63f, 0.52f), Dk(k, 80), Ow * 0.4f);
            Seg(P(0.37f, 0.52f), P(0.34f, 0.62f), Dk(k, 60), Ow * 0.3f); Seg(P(0.63f, 0.52f), P(0.66f, 0.62f), Dk(k, 60), Ow * 0.3f);
            Seg(P(0.38f, 0.17f), P(0.46f, 0.235f), k.GoldHi, Ow * 0.8f); Seg(P(0.62f, 0.17f), P(0.54f, 0.235f), k.GoldHi, Ow * 0.8f);   // 목깃 금테
            Piece(k, new[] { P(0.32f, 0.61f), P(0.68f, 0.61f), P(0.69f, 0.675f), P(0.31f, 0.675f) }, k.GoldHi, k.GoldLo, 90f, 0.8f);     // 허리띠
            Oval(R(0.45f, 0.6f, 0.1f, 0.09f), k.Tier == 0 ? k.Lo : k.GoldLo); Oval(R(0.465f, 0.615f, 0.07f, 0.06f), k.Gem); Ring(R(0.45f, 0.6f, 0.1f, 0.09f), k.Line, Ow * 0.5f);
            PointF[] sp = Curve(
                new[] { 0.07f, 0.38f, 0.06f, 0.20f, 0.20f, 0.11f, 0.33f, 0.18f }, new[] { 0.33f, 0.18f, 0.37f, 0.27f, 0.33f, 0.38f, 0.25f, 0.43f },
                new[] { 0.25f, 0.43f, 0.16f, 0.45f, 0.07f, 0.44f, 0.07f, 0.38f });
            for (int mir = 0; mir < 2; ++mir)                                                                              // 어깨 갑옷
            {
                bool m = mir == 1;
                Piece(k, m ? Mirror(sp) : sp, k.Hi, k.Lo, m ? 120f : 60f);
                Seg(P(m ? 0.91f : 0.09f, 0.36f), P(m ? 0.74f : 0.26f, 0.41f), k.GoldHi, Ow * 0.8f);
                Seg(P(m ? 0.82f : 0.18f, 0.15f), P(m ? 0.73f : 0.27f, 0.24f), Lt(k, 150), Ow * 0.4f);
                Rivet(k, m ? 0.86f : 0.14f, 0.31f); Rivet(k, m ? 0.78f : 0.22f, 0.36f);
            }
        }

        // ------------------------------------------------------------------ 투구: 얼굴 가리개 + 사슬 목가리개

        private void Helm(EquipPal k)
        {
            Color mh = k.Tier == 0 ? k.Hi : C(200, 206, 214), ml = k.Tier == 0 ? k.Lo : C(92, 100, 116);
            Piece(k, new[] { P(0.2f, 0.66f), P(0.8f, 0.66f), P(0.86f, 0.84f), P(0.5f, 0.92f), P(0.14f, 0.84f) }, mh, ml, 90f, 0.85f);   // 사슬 목가리개
            for (int i = 0; i < 6; ++i) Seg(P(0.25f + i * 0.1f, 0.72f), P(0.25f + i * 0.1f, 0.86f), Dk(k, 55), Ow * 0.25f);
            PointF[] dome = Curve(
                new[] { 0.5f, 0.07f, 0.72f, 0.09f, 0.85f, 0.28f, 0.83f, 0.50f }, new[] { 0.83f, 0.50f, 0.82f, 0.62f, 0.80f, 0.70f, 0.74f, 0.74f },
                new[] { 0.74f, 0.74f, 0.64f, 0.80f, 0.36f, 0.80f, 0.26f, 0.74f }, new[] { 0.26f, 0.74f, 0.20f, 0.70f, 0.18f, 0.62f, 0.17f, 0.50f },
                new[] { 0.17f, 0.50f, 0.15f, 0.28f, 0.28f, 0.09f, 0.5f, 0.07f });
            Piece(k, dome, k.Hi, k.Lo, 0f);
            Tint(new[] { P(0.5f, 0.08f), P(0.56f, 0.09f), P(0.58f, 0.62f), P(0.42f, 0.62f), P(0.44f, 0.09f) }, C(255, 255, 255, k.Tier == 0 ? 20 : 45));   // 중앙 능선
            Seg(P(0.5f, 0.1f), P(0.5f, 0.5f), Lt(k, 150), Ow * 0.35f);
            Piece(k, new[] { P(0.18f, 0.33f), P(0.82f, 0.33f), P(0.83f, 0.40f), P(0.17f, 0.40f) }, k.GoldHi, k.GoldLo, 90f, 0.8f);         // 이마 금띠
            Oval(R(0.46f, 0.315f, 0.08f, 0.1f), k.Gem); Ring(R(0.46f, 0.315f, 0.08f, 0.1f), k.Line, Ow * 0.5f);
            Color vh = k.Tier == 0 ? k.Hi : k.Lo, vl = k.Tier == 0 ? k.Lo : k.Hi;
            Piece(k, new[] { P(0.27f, 0.43f), P(0.73f, 0.43f), P(0.72f, 0.64f), P(0.64f, 0.74f), P(0.5f, 0.78f), P(0.36f, 0.74f), P(0.28f, 0.64f) }, vh, vl, 90f, 0.9f);   // 얼굴 가리개
            Tint(new[] { P(0.31f, 0.50f), P(0.69f, 0.50f), P(0.67f, 0.57f), P(0.33f, 0.57f) }, C(8, 10, 18, k.Tier == 0 ? 90 : 245));      // 눈 틈
            Seg(P(0.5f, 0.58f), P(0.5f, 0.74f), Dk(k, 110), Ow * 0.4f);
            foreach (float x in new[] { 0.36f, 0.41f, 0.59f, 0.64f }) Seg(P(x, 0.62f), P(x, 0.68f), Dk(k, 170), Ow * 0.3f);                // 숨구멍
            for (int i = 0; i < 6; ++i) Rivet(k, 0.24f + i * 0.104f, 0.715f, 0.012f);
            Seg(P(0.27f, 0.43f), P(0.73f, 0.43f), Lt(k, 120), Ow * 0.3f);
            if (k.Tier >= 3)                                                                                                // 깃털 장식
            {
                PointF[] pl = Curve(new[] { 0.46f, 0.1f, 0.4f, 0.0f, 0.58f, -0.02f, 0.7f, 0.03f }, new[] { 0.7f, 0.03f, 0.66f, 0.1f, 0.56f, 0.12f, 0.54f, 0.1f });
                for (int i = 0; i < pl.Length; ++i) pl[i].Y = Math.Max(_s.Y + _s.Height * 0.02f, pl[i].Y);
                Piece(k, pl, C(255, 140, 130), C(170, 28, 40), 0f, 0.7f);
                Seg(P(0.5f, 0.08f), P(0.66f, 0.05f), C(255, 255, 255, 170), Ow * 0.3f);
            }
            else Oval(R(0.46f, 0.04f, 0.08f, 0.08f), k.Tier == 0 ? k.Hi : k.GoldHi);
        }

        // ------------------------------------------------------------------ 신발: 정강이 판과 박차가 달린 장화

        private void Sabaton(EquipPal k)
        {
            Piece(k, new[] { P(0.29f, 0.10f), P(0.61f, 0.10f), P(0.63f, 0.54f), P(0.27f, 0.54f) }, k.LeatherHi, k.LeatherLo, 0f, 0.9f);   // 가죽 장화 목
            Piece(k, new[] { P(0.35f, 0.22f), P(0.57f, 0.22f), P(0.58f, 0.52f), P(0.33f, 0.52f) }, k.Hi, k.Lo, 0f, 0.8f);               // 정강이 판
            Seg(P(0.455f, 0.24f), P(0.455f, 0.5f), Lt(k, 150), Ow * 0.4f);
            foreach (float y in new[] { 0.30f, 0.42f })                                                                    // 가죽 끈과 버클
            {
                Seg(P(0.28f, y), P(0.62f, y), k.Tier == 0 ? k.Lo : C(60, 34, 18), Ow);
                Piece(k, new[] { P(0.55f, y - 0.035f), P(0.61f, y - 0.035f), P(0.61f, y + 0.035f), P(0.55f, y + 0.035f) }, k.GoldHi, k.GoldLo, 90f, 0.5f);
            }
            Piece(k, new[] { P(0.25f, 0.08f), P(0.65f, 0.08f), P(0.67f, 0.17f), P(0.23f, 0.17f) }, k.GoldHi, k.GoldLo, 90f, 0.8f);       // 윗단 금테
            for (int i = 0; i < 3; ++i) Rivet(k, 0.31f + i * 0.14f, 0.125f, 0.013f);
            PointF[] foot = Curve(
                new[] { 0.27f, 0.52f, 0.62f, 0.52f, 0.62f, 0.52f, 0.64f, 0.58f }, new[] { 0.64f, 0.58f, 0.74f, 0.60f, 0.84f, 0.64f, 0.94f, 0.74f },
                new[] { 0.94f, 0.74f, 0.95f, 0.80f, 0.92f, 0.83f, 0.88f, 0.83f }, new[] { 0.88f, 0.83f, 0.60f, 0.84f, 0.40f, 0.84f, 0.20f, 0.83f },
                new[] { 0.20f, 0.83f, 0.18f, 0.70f, 0.20f, 0.58f, 0.27f, 0.52f });
            Piece(k, foot, k.Hi, k.Lo);                                                                                     // 뾰족한 철제 신발코
            Seg(P(0.69f, 0.585f), P(0.70f, 0.83f), Dk(k, 100), Ow * 0.35f); Seg(P(0.77f, 0.61f), P(0.79f, 0.83f), Dk(k, 100), Ow * 0.35f); Seg(P(0.85f, 0.66f), P(0.86f, 0.83f), Dk(k, 100), Ow * 0.35f);
            Seg(P(0.30f, 0.58f), P(0.62f, 0.58f), Lt(k, 130), Ow * 0.3f);
            Tint(new[] { P(0.18f, 0.83f), P(0.9f, 0.83f), P(0.9f, 0.89f), P(0.18f, 0.89f) }, C(30, 24, 22, k.Tier == 0 ? 90 : 255));   // 밑창
            Tint(new[] { P(0.18f, 0.76f), P(0.34f, 0.76f), P(0.34f, 0.9f), P(0.18f, 0.9f) }, C(50, 34, 22, k.Tier == 0 ? 90 : 255));   // 굽
            Seg(P(0.16f, 0.66f), P(0.08f, 0.72f), k.GoldHi, Ow * 0.8f);                                                    // 박차
            Oval(R(0.04f, 0.7f, 0.07f, 0.07f), k.GoldHi); Ring(R(0.04f, 0.7f, 0.07f, 0.07f), k.Line, Ow * 0.4f);
            Oval(R(0.45f, 0.55f, 0.07f, 0.07f), k.Gem); Ring(R(0.45f, 0.55f, 0.07f, 0.07f), k.Line, Ow * 0.4f);
        }

        // ------------------------------------------------------------------ 장갑: 마디 손가락 판금 장갑

        private void Gauntlet(EquipPal k)
        {
            Piece(k, new[] { P(0.68f, 0.62f), P(0.80f, 0.52f), P(0.90f, 0.44f), P(0.95f, 0.51f), P(0.88f, 0.62f), P(0.74f, 0.74f) }, k.Hi, k.Lo, 45f, 0.85f);   // 엄지
            Seg(P(0.80f, 0.56f), P(0.88f, 0.50f), Dk(k, 100), Ow * 0.35f);
            float[][] fx = { new[] { 0.31f, 0.27f }, new[] { 0.42f, 0.17f }, new[] { 0.53f, 0.13f }, new[] { 0.64f, 0.19f } };
            foreach (float[] f in fx)                                                                                      // 손가락 네 개
            {
                float x = f[0], top = f[1];
                Piece(k, new[] { P(x - 0.045f, 0.5f), P(x - 0.05f, top + 0.03f), P(x, top - 0.005f), P(x + 0.05f, top + 0.03f), P(x + 0.045f, 0.5f) }, k.Hi, k.Lo, 0f, 0.75f);
                for (int j = 1; j <= 2; ++j) { float yy = top + (0.5f - top) * j / 3f; Seg(P(x - 0.045f, yy), P(x + 0.045f, yy), Dk(k, 110), Ow * 0.38f); }
                Seg(P(x - 0.02f, top + 0.03f), P(x - 0.02f, 0.48f), Lt(k, 120), Ow * 0.25f);
            }
            PointF[] back = Curve(
                new[] { 0.28f, 0.72f, 0.26f, 0.62f, 0.26f, 0.52f, 0.28f, 0.46f }, new[] { 0.28f, 0.46f, 0.45f, 0.43f, 0.55f, 0.43f, 0.72f, 0.46f },
                new[] { 0.72f, 0.46f, 0.74f, 0.52f, 0.74f, 0.62f, 0.72f, 0.72f }, new[] { 0.72f, 0.72f, 0.55f, 0.75f, 0.45f, 0.75f, 0.28f, 0.72f });
            Piece(k, back, k.Hi, k.Lo);                                                                                     // 손등 판
            Seg(P(0.3f, 0.5f), P(0.7f, 0.5f), Dk(k, 90), Ow * 0.35f);
            for (int i = 0; i < 4; ++i) Rivet(k, 0.34f + i * 0.1f, 0.485f, 0.014f);
            Oval(R(0.44f, 0.57f, 0.12f, 0.11f), k.Gem); Ring(R(0.44f, 0.57f, 0.12f, 0.11f), k.Line, Ow * 0.5f);
            Piece(k, new[] { P(0.3f, 0.72f), P(0.7f, 0.72f), P(0.82f, 0.93f), P(0.18f, 0.93f) }, k.Hi, k.Lo);               // 나팔 팔 보호대
            Piece(k, new[] { P(0.2f, 0.86f), P(0.8f, 0.86f), P(0.82f, 0.93f), P(0.18f, 0.93f) }, k.GoldHi, k.GoldLo, 90f, 0.8f);
            Seg(P(0.5f, 0.74f), P(0.5f, 0.86f), Lt(k, 130), Ow * 0.4f);
            for (int i = 0; i < 5; ++i) Rivet(k, 0.26f + i * 0.12f, 0.895f, 0.013f);
        }
    }
}
