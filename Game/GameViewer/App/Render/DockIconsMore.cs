//***************************************************************************
// DockIconsMore.cs : 창 열기 단추 아이콘 중 달력(출석), 트로피(업적), 과녁과 화살(미션). DockIcons 와 같은 규칙(굵은 어두운 외곽선, 3톤 음영, 왼쪽 위 광택, 바닥 그림자)으로 0..1 비율에 그린다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    internal sealed partial class DockIcons
    {
        private GraphicsPath Disc(float cx, float cy, float r) { GraphicsPath p = new GraphicsPath(); p.AddEllipse(R(cx - r, cy - r, r * 2f, r * 2f)); return p; }

        // ------------------------------------------------------------------ 영웅 상반신(경험치바 왼쪽 초상): 직업(tpl)마다 투구/후드/모자/머리띠가 다르다

        /// <summary>영웅 상반신. tpl 1 전사(투구), 2 궁수(후드), 3 마법사(뾰족 모자), 4 창병(머리띠), 그 밖은 모험가(머리카락). 호출하는 쪽이 원으로 잘라 쓴다.</summary>
        public void HeroBust(RectangleF r, uint tpl)
        {
            float side = Math.Min(r.Width, r.Height);
            _s = new RectangleF(r.X + (r.Width - side) / 2f, r.Y + (r.Height - side) / 2f, side, side);
            Color cloth1, cloth2, hair;
            switch (tpl)
            {
                case 1: cloth1 = C(150, 160, 184); cloth2 = C(64, 72, 98); hair = C(92, 58, 34); break;
                case 2: cloth1 = C(96, 170, 96); cloth2 = C(34, 82, 52); hair = C(120, 78, 40); break;
                case 3: cloth1 = C(150, 104, 220); cloth2 = C(60, 34, 120); hair = C(224, 224, 236); break;
                case 4: cloth1 = C(226, 98, 84); cloth2 = C(112, 30, 34); hair = C(40, 34, 44); break;
                default: cloth1 = C(190, 150, 96); cloth2 = C(96, 66, 34); hair = C(96, 60, 30); break;
            }
            if (tpl == 2) { Oval(R(0.2f, 0.12f, 0.6f, 0.6f), C(46, 110, 66)); }                                        // 후드(머리 뒤)
            using (GraphicsPath body = Rr(R(0.1f, 0.68f, 0.8f, 0.5f), 0.2f * _s.Width)) { Fill(body, cloth1, cloth2, 90f); Line(body, C(24, 20, 30), Ow); }
            using (GraphicsPath neck = Rr(R(0.43f, 0.56f, 0.14f, 0.16f), 0.03f * _s.Width)) { Fill(neck, C(236, 196, 160), C(190, 146, 116), 90f); }
            if (tpl == 1) Seg(P(0.2f, 0.74f), P(0.8f, 0.74f), C(230, 236, 250, 200), Math.Max(1f, _s.Width * 0.04f));        // 어깨 갑옷 윗선
            if (tpl == 3) Seg(P(0.5f, 0.7f), P(0.5f, 1f), C(250, 220, 120), Math.Max(1.2f, _s.Width * 0.05f));                 // 로브 앞 장식
            if (tpl == 2) Seg(P(0.28f, 0.7f), P(0.72f, 0.98f), C(112, 70, 34), Math.Max(1.5f, _s.Width * 0.06f));               // 화살통 끈
            // 머리카락(뒤)
            if (tpl != 3) Oval(R(0.28f, 0.2f, 0.44f, 0.36f), hair);
            using (GraphicsPath head = new GraphicsPath())
            {
                head.AddEllipse(R(0.3f, 0.26f, 0.4f, 0.42f));
                Fill(head, C(255, 226, 190), C(214, 160, 124), 90f); Line(head, C(54, 34, 22), Ow * 0.9f);
            }
            Oval(R(0.385f, 0.45f, 0.07f, 0.085f), C(34, 26, 30)); Oval(R(0.545f, 0.45f, 0.07f, 0.085f), C(34, 26, 30));   // 눈
            Oval(R(0.405f, 0.46f, 0.025f, 0.03f), C(255, 255, 255)); Oval(R(0.565f, 0.46f, 0.025f, 0.03f), C(255, 255, 255));
            Seg(P(0.45f, 0.6f), P(0.55f, 0.6f), C(150, 80, 70), Math.Max(1f, _s.Width * 0.025f));                              // 입
            // 앞머리/투구/모자
            switch (tpl)
            {
                case 1:
                    using (GraphicsPath helm = new GraphicsPath())
                    {
                        { RectangleF q = R(0.26f, 0.16f, 0.48f, 0.5f); helm.AddPie(q.X, q.Y, q.Width, q.Height, 180, 180); }
                        Fill(helm, C(236, 240, 252), C(110, 120, 148), 90f); Line(helm, C(30, 34, 52), Ow);
                    }
                    Seg(P(0.5f, 0.17f), P(0.5f, 0.05f), C(232, 64, 64), Math.Max(2f, _s.Width * 0.09f));                           // 붉은 깃
                    break;
                case 2:
                    using (GraphicsPath cap = new GraphicsPath())
                    {
                        { RectangleF q = R(0.27f, 0.17f, 0.46f, 0.5f); cap.AddPie(q.X, q.Y, q.Width, q.Height, 180, 180); }
                        Fill(cap, C(112, 190, 112), C(40, 100, 60), 90f); Line(cap, C(16, 44, 26), Ow);
                    }
                    break;
                case 3:
                    PointF[] hat = { P(0.5f, 0.0f), P(0.76f, 0.34f), P(0.24f, 0.34f) };
                    Fill(hat, C(176, 128, 240), C(66, 36, 130), 90f); Line(hat, C(28, 14, 58), Ow);
                    using (GraphicsPath brim = Rr(R(0.18f, 0.32f, 0.64f, 0.07f), 0.03f * _s.Width)) { Fill(brim, C(150, 104, 220), C(60, 34, 120), 90f); Line(brim, C(28, 14, 58), Ow * 0.8f); }
                    Sparkle(0.5f, 0.2f, 0.05f, C(255, 240, 170, 230));
                    break;
                case 4:
                    using (GraphicsPath band = Rr(R(0.29f, 0.3f, 0.42f, 0.07f), 0.03f * _s.Width)) { Fill(band, C(240, 90, 80), C(150, 30, 36), 90f); Line(band, C(60, 10, 14), Ow * 0.7f); }
                    Seg(P(0.7f, 0.335f), P(0.82f, 0.44f), C(230, 80, 72), Math.Max(1.5f, _s.Width * 0.05f));
                    break;
                default:
                    using (GraphicsPath fringe = new GraphicsPath())
                    {
                        { RectangleF q = R(0.29f, 0.22f, 0.42f, 0.34f); fringe.AddPie(q.X, q.Y, q.Width, q.Height, 180, 180); }
                        Fill(fringe, hair, Col.Dark(hair, 0.4f), 90f); Line(fringe, C(30, 18, 10), Ow * 0.8f);
                    }
                    break;
            }
            Gloss(0.25f, 0.22f, 0.3f, 0.12f, 50);
        }

        // ------------------------------------------------------------------ 출석: 달력과 도장

        private void Calendar()
        {
            Floor(0.1f, 0.9f, 0.8f, 0.09f);
            float rad = 0.07f * _s.Width;
            using (GraphicsPath body = Rr(R(0.13f, 0.18f, 0.74f, 0.7f), rad)) { Fill(body, C(255, 252, 238), C(214, 196, 160), 90f); Line(body, C(70, 44, 20), Ow); }
            using (GraphicsPath head = Rr(R(0.13f, 0.18f, 0.74f, 0.23f), rad)) { Fill(head, C(246, 96, 84), C(164, 32, 40), 90f); Line(head, C(70, 20, 16), Ow); }
            Seg(P(0.19f, 0.215f), P(0.81f, 0.215f), C(255, 214, 200, 150), Math.Max(1f, _s.Width * 0.03f));                          // 머리띠 윗면 하이라이트
            for (int i = 0; i < 2; ++i)                                                                                              // 금속 고리 둘
            {
                float x = i == 0 ? 0.28f : 0.64f;
                using (GraphicsPath ring = Rr(R(x, 0.08f, 0.08f, 0.2f), 0.04f * _s.Width)) { Fill(ring, C(246, 248, 252), C(120, 130, 152), 0f); Line(ring, C(36, 40, 56), Ow * 0.8f); }
            }
            for (int r = 0; r < 3; ++r)                                                                                              // 날짜 칸
                for (int c = 0; c < 4; ++c)
                {
                    float x = 0.2f + c * 0.155f, y = 0.48f + r * 0.13f;
                    using (GraphicsPath cell = Rr(R(x, y, 0.115f, 0.095f), 0.02f * _s.Width)) { Fill(cell, C(232, 222, 198), C(196, 180, 146), 90f); }
                }
            // 도장: 초록 원판 + 흰 체크
            Oval(R(0.46f, 0.52f + 0.03f, 0.4f, 0.4f), C(0, 0, 0, 70));
            using (GraphicsPath stamp = Disc(0.66f, 0.68f, 0.2f)) { Fill(stamp, C(140, 232, 140), C(30, 134, 72), 90f); Line(stamp, C(14, 66, 34), Ow); }
            Ring(R(0.66f - 0.15f, 0.68f - 0.15f, 0.3f, 0.3f), C(230, 255, 220, 170), 1f);
            using (Pen pen = new Pen(C(255, 255, 255), Math.Max(2f, _s.Width * 0.075f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                PointF a = P(0.57f, 0.69f), b = P(0.64f, 0.76f), c2 = P(0.76f, 0.6f);
                _g.DrawLines(pen, new[] { a, b, c2 });
            }
            Gloss(0.17f, 0.2f, 0.4f, 0.1f, 60);
            Sparkle(0.88f, 0.16f, 0.07f, C(255, 244, 190, 220));
        }

        // ------------------------------------------------------------------ 업적: 금빛 트로피

        private void Achieve()
        {
            Floor(0.12f, 0.9f, 0.76f, 0.09f);
            float hw = Math.Max(2f, _s.Width * 0.07f);
            for (int side = 0; side < 2; ++side)                                                                                     // 손잡이
            {
                RectangleF h = side == 0 ? R(0.07f, 0.16f, 0.3f, 0.3f) : R(0.63f, 0.16f, 0.3f, 0.3f);
                float st = side == 0 ? 90f : 270f;
                using (Pen pen = new Pen(C(90, 52, 8), hw + Ow * 1.2f)) _g.DrawArc(pen, h.X, h.Y, h.Width, h.Height, st, 180f);
                using (Pen pen = new Pen(C(246, 190, 60), hw)) _g.DrawArc(pen, h.X, h.Y, h.Width, h.Height, st, 180f);
            }
            using (GraphicsPath cup = new GraphicsPath())                                                                            // 잔
            {
                cup.AddLine(P(0.22f, 0.12f), P(0.78f, 0.12f));
                cup.AddBezier(P(0.78f, 0.12f), P(0.8f, 0.44f), P(0.66f, 0.6f), P(0.5f, 0.64f));
                cup.AddBezier(P(0.5f, 0.64f), P(0.34f, 0.6f), P(0.2f, 0.44f), P(0.22f, 0.12f));
                cup.CloseFigure();
                Fill(cup, C(255, 238, 130), C(196, 118, 20), 0f); Line(cup, C(92, 52, 6), Ow);
            }
            using (GraphicsPath shade = new GraphicsPath())                                                                          // 오른쪽 그늘
            {
                shade.AddBezier(P(0.78f, 0.12f), P(0.8f, 0.44f), P(0.66f, 0.6f), P(0.5f, 0.64f));
                shade.AddBezier(P(0.5f, 0.64f), P(0.62f, 0.5f), P(0.68f, 0.3f), P(0.66f, 0.12f));
                shade.CloseFigure();
                using (SolidBrush br = new SolidBrush(C(150, 80, 8, 90))) _g.FillPath(br, shade);
            }
            using (GraphicsPath rim = Rr(R(0.2f, 0.08f, 0.6f, 0.08f), 0.04f * _s.Width)) { Fill(rim, C(255, 248, 190), C(214, 142, 30), 90f); Line(rim, C(92, 52, 6), Ow * 0.8f); }
            PointF[] star = StarPts(0.5f, 0.36f, 0.13f, 0.055f, 5, -Math.PI / 2);                                                    // 잔 위의 별
            Fill(star, C(255, 255, 240), C(255, 210, 90), 90f); Line(star, C(150, 84, 8), Ow * 0.6f);
            using (GraphicsPath stem = Rr(R(0.44f, 0.62f, 0.12f, 0.16f), 0.02f * _s.Width)) { Fill(stem, C(255, 224, 110), C(176, 104, 18), 0f); Line(stem, C(92, 52, 6), Ow * 0.8f); }
            using (GraphicsPath foot = Rr(R(0.3f, 0.76f, 0.4f, 0.09f), 0.03f * _s.Width)) { Fill(foot, C(255, 232, 120), C(196, 118, 22), 90f); Line(foot, C(92, 52, 6), Ow * 0.8f); }
            using (GraphicsPath plinth = Rr(R(0.22f, 0.84f, 0.56f, 0.1f), 0.03f * _s.Width)) { Fill(plinth, C(196, 84, 70), C(110, 28, 34), 90f); Line(plinth, C(52, 12, 16), Ow); }
            Seg(P(0.27f, 0.865f), P(0.73f, 0.865f), C(255, 200, 180, 110), 1f);
            Gloss(0.25f, 0.14f, 0.16f, 0.3f, 90);
            Sparkle(0.84f, 0.1f, 0.06f, C(255, 248, 200, 230)); Sparkle(0.14f, 0.62f, 0.045f, C(255, 240, 180, 190));
        }

        // ------------------------------------------------------------------ 미션: 과녁과 화살

        private void Mission()
        {
            Floor(0.1f, 0.9f, 0.8f, 0.09f);
            float cx = 0.46f, cy = 0.55f;
            Oval(R(cx - 0.4f, cy - 0.4f + 0.04f, 0.8f, 0.8f), C(0, 0, 0, 70));
            Color[] top = { C(90, 176, 255), C(255, 255, 255), C(66, 142, 240), C(255, 255, 255), C(255, 214, 80) };
            Color[] bot = { C(24, 84, 190), C(206, 214, 226), C(18, 66, 164), C(206, 214, 226), C(214, 134, 20) };
            float[] rr = { 0.38f, 0.30f, 0.22f, 0.14f, 0.07f };
            for (int i = 0; i < rr.Length; ++i)
                using (GraphicsPath d = Disc(cx, cy, rr[i])) { Fill(d, top[i], bot[i], 90f); Line(d, C(16, 38, 84, i == 0 ? 255 : 150), i == 0 ? Ow : Ow * 0.5f); }
            Gloss(cx - 0.3f, cy - 0.34f, 0.32f, 0.16f, 70);
            PointF tail = P(0.9f, 0.1f), tip = P(cx + 0.01f, cy - 0.01f);                                                            // 화살: 과녁 한가운데에 박힌다
            Seg(P(0.5f, 0.52f), tail, C(60, 34, 10), Math.Max(2.2f, _s.Width * 0.075f));
            Seg(P(0.5f, 0.52f), tail, C(222, 166, 92), Math.Max(1.4f, _s.Width * 0.04f));
            PointF[] fl1 = { P(0.9f, 0.1f), P(0.8f, 0.09f), P(0.74f, 0.2f), P(0.8f, 0.2f) }, fl2 = { P(0.9f, 0.1f), P(0.91f, 0.2f), P(0.8f, 0.26f), P(0.8f, 0.2f) };
            Fill(fl1, C(255, 120, 110), C(190, 40, 44), 0f); Line(fl1, C(90, 14, 20), Ow * 0.6f);
            Fill(fl2, C(255, 96, 90), C(150, 24, 32), 0f); Line(fl2, C(90, 14, 20), Ow * 0.6f);
            Sparkle(0.12f, 0.2f, 0.06f, C(255, 250, 210, 220));
        }

        // ------------------------------------------------------------------ 성장 이벤트: 리본 선물상자

        private void GrowthGift()
        {
            Floor(0.12f, 0.9f, 0.76f, 0.09f);
            float rad = 0.04f * _s.Width;
            using (GraphicsPath body = Rr(R(0.14f, 0.46f, 0.72f, 0.44f), rad)) { Fill(body, C(255, 112, 112), C(150, 22, 50), 90f); Line(body, C(70, 8, 24), Ow); }
            using (GraphicsPath shade = Rr(R(0.66f, 0.5f, 0.17f, 0.37f), rad)) { using (SolidBrush br = new SolidBrush(C(60, 0, 20, 70))) _g.FillPath(br, shade); }
            using (GraphicsPath rb = Rr(R(0.43f, 0.46f, 0.14f, 0.44f), 0.02f * _s.Width)) { Fill(rb, C(255, 240, 150), C(206, 136, 24), 0f); Line(rb, C(98, 56, 6), Ow * 0.7f); }
            using (GraphicsPath lid = Rr(R(0.08f, 0.33f, 0.84f, 0.17f), rad)) { Fill(lid, C(255, 134, 130), C(176, 34, 58), 90f); Line(lid, C(70, 8, 24), Ow); }
            using (GraphicsPath rl = Rr(R(0.43f, 0.33f, 0.14f, 0.17f), 0.02f * _s.Width)) { Fill(rl, C(255, 244, 164), C(214, 146, 30), 0f); Line(rl, C(98, 56, 6), Ow * 0.7f); }
            for (int side = 0; side < 2; ++side)                                                                                    // 매듭 양쪽 고리
            {
                RectangleF e = side == 0 ? R(0.2f, 0.1f, 0.3f, 0.26f) : R(0.5f, 0.1f, 0.3f, 0.26f);
                using (GraphicsPath loop = new GraphicsPath())
                {
                    loop.AddEllipse(e);
                    Fill(loop, C(255, 244, 164), C(206, 136, 24), side == 0 ? 45f : 135f); Line(loop, C(98, 56, 6), Ow * 0.8f);
                }
                Oval(side == 0 ? R(0.27f, 0.16f, 0.16f, 0.12f) : R(0.57f, 0.16f, 0.16f, 0.12f), C(150, 60, 12, 40));
            }
            using (GraphicsPath knot = new GraphicsPath()) { knot.AddEllipse(R(0.42f, 0.2f, 0.16f, 0.16f)); Fill(knot, C(255, 250, 190), C(214, 142, 26), 90f); Line(knot, C(98, 56, 6), Ow * 0.8f); }
            Gloss(0.17f, 0.5f, 0.2f, 0.2f, 60);
            Sparkle(0.88f, 0.14f, 0.07f, C(255, 255, 240, 240)); Sparkle(0.12f, 0.2f, 0.045f, C(255, 255, 230, 200)); Sparkle(0.9f, 0.62f, 0.035f, C(255, 255, 240, 180));
        }

        // ------------------------------------------------------------------ 강화: 모루 위에서 달군 쇳덩이와 올라가는 화살표

        private void Enhance()
        {
            Floor(0.1f, 0.9f, 0.8f, 0.09f);
            PointF[] anvil = { P(0.04f, 0.46f), P(0.3f, 0.4f), P(0.9f, 0.4f), P(0.9f, 0.56f), P(0.68f, 0.58f), P(0.7f, 0.68f), P(0.82f, 0.72f), P(0.86f, 0.88f), P(0.14f, 0.88f), P(0.18f, 0.72f), P(0.3f, 0.68f), P(0.32f, 0.58f), P(0.24f, 0.56f) };
            Fill(anvil, C(176, 188, 206), C(52, 60, 78), 90f); Line(anvil, C(16, 20, 32), Ow);
            PointF[] face = { P(0.3f, 0.4f), P(0.9f, 0.4f), P(0.9f, 0.46f), P(0.26f, 0.47f) };                                       // 윗면의 밝은 띠
            Fill(face, C(236, 242, 252), C(150, 164, 188), 0f);
            Seg(P(0.2f, 0.8f), P(0.8f, 0.8f), C(255, 120, 130, 150), 1f);
            using (GraphicsPath bar = Rr(R(0.34f, 0.3f, 0.5f, 0.12f), 0.03f * _s.Width))                                              // 달궈진 쇳덩이
            {
                Fill(bar, C(255, 244, 150), C(236, 94, 24), 90f); Line(bar, C(120, 36, 6), Ow * 0.8f);
            }
            Oval(R(0.3f, 0.2f, 0.58f, 0.3f), C(255, 160, 40, 36));
            PointF[] arrow = { P(0.58f, 0.02f), P(0.78f, 0.2f), P(0.66f, 0.2f), P(0.66f, 0.28f), P(0.5f, 0.28f), P(0.5f, 0.2f), P(0.38f, 0.2f) };
            Fill(arrow, C(190, 255, 150), C(36, 160, 70), 90f); Line(arrow, C(10, 70, 30), Ow * 0.9f);
            Seg(P(0.54f, 0.08f), P(0.46f, 0.18f), C(200, 255, 255, 255), Math.Max(1f, _s.Width * 0.03f));
            Sparkle(0.2f, 0.2f, 0.07f, C(255, 255, 220, 120)); Sparkle(0.9f, 0.16f, 0.05f, C(255, 255, 240, 190)); Sparkle(0.12f, 0.36f, 0.035f, C(255, 255, 200, 110));
            Gloss(0.08f, 0.42f, 0.2f, 0.08f, 80);
        }
    }
}
