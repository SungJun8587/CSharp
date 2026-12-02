//***************************************************************************
// DockIcons.cs : 오른쪽 위 창 열기 단추의 아이콘(영웅 방패 / 전투력 검 문장 / 가방 / 스킬북 / 판다 / 우편 / 상점 / 환경설정 톱니 / 관리 번개 문장).
//                모두 같은 규칙으로 그린다: 굵은 어두운 외곽선, 3톤 음영(밝은 윗면 - 중간 - 어두운 아랫면), 왼쪽 위 광택, 바닥 그림자.
//                정사각형 안에 0..1 비율로 그리므로 크기와 상관없이 같은 모양이다.
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using Core.Ui;

namespace GameViewer.App.Render
{
    internal sealed partial class DockIcons
    {
        private readonly IGfx _g;
        private RectangleF _s;

        public DockIcons(IGfx g) { _g = g; }

        /// <summary>이 종류/ID 를 여기서 그리는가(영웅과 판다는 ID 가 0 인 독 단추만).</summary>
        public static bool Handles(UiIconKind kind, uint id)
        {
            switch (kind)
            {
                case UiIconKind.Bag: case UiIconKind.Book: case UiIconKind.Mail: case UiIconKind.Shop: case UiIconKind.Gear: case UiIconKind.Cheat: case UiIconKind.Power: case UiIconKind.Npc: case UiIconKind.Equip: case UiIconKind.Quest: case UiIconKind.Calendar: case UiIconKind.Achieve: case UiIconKind.Mission: case UiIconKind.Growth: case UiIconKind.Enhance: return true;
                case UiIconKind.Hero: case UiIconKind.Pet: return id == 0;
            }
            return false;
        }

        /// <summary>grade: NPC 초상은 1 = 머리와 어깨를 확대한 상반신, 0 = 전신. 장비는 단계(1~6, 0 = 빈 칸 실루엣), id = 부위.</summary>
        public void Draw(UiIconKind kind, RectangleF r, int grade = 0, uint id = 0)
        {
            float side = Math.Min(r.Width, r.Height);
            _s = new RectangleF(r.X + (r.Width - side) / 2f, r.Y + (r.Height - side) / 2f, side, side);
            switch (kind)
            {
                case UiIconKind.Hero: Hero(); break;
                case UiIconKind.Bag: Bag(); break;
                case UiIconKind.Book: Book(); break;
                case UiIconKind.Pet: Panda(); break;
                case UiIconKind.Mail: Mail(); break;
                case UiIconKind.Shop: Shop(); break;
                case UiIconKind.Gear: Gear(); break;
                case UiIconKind.Cheat: Cheat(); break;
                case UiIconKind.Power: Power(); break;
                case UiIconKind.Quest: Quest(); break;
                case UiIconKind.Calendar: Calendar(); break;
                case UiIconKind.Achieve: Achieve(); break;
                case UiIconKind.Mission: Mission(); break;
                case UiIconKind.Growth: GrowthGift(); break;
                case UiIconKind.Enhance: Enhance(); break;
                case UiIconKind.Npc: NpcPortrait(r, grade, (int)id); break;
                case UiIconKind.Equip:
                    {
                        Bitmap art = EquipIcons.Get((int)id, grade);                  // 그림 파일이 있으면 그것을(장비/장신구 단계 1~6), 없거나 빈 칸(0)이면 코드로 그린다
                        if (art == null) { EquipItem((int)id, grade); break; }
                        System.Drawing.Drawing2D.InterpolationMode old = _g.InterpolationMode;
                        _g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        _g.DrawImage(art, _s);
                        _g.InterpolationMode = old;
                        break;
                    }
            }
        }

        // ------------------------------------------------------------------ 도우미

        private PointF P(float x, float y) { return new PointF(_s.X + _s.Width * x, _s.Y + _s.Height * y); }
        private RectangleF R(float x, float y, float w, float h) { return new RectangleF(_s.X + _s.Width * x, _s.Y + _s.Height * y, _s.Width * w, _s.Height * h); }
        private static Color C(int r, int g, int b, int a = 255) { return Color.FromArgb(a, r, g, b); }
        private float Ow { get { return Math.Max(1.3f, _s.Width * 0.05f); } }

        private static GraphicsPath Rr(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2f, Math.Min(r.Width, r.Height));
            if (d < 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private void Fill(GraphicsPath p, Color a, Color b, float angle)
        {
            RectangleF bb = p.GetBounds();
            using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(bb.X - 0.5f, bb.Y - 0.5f, Math.Max(1f, bb.Width) + 1f, Math.Max(1f, bb.Height) + 1f), a, b, angle)) _g.FillPath(br, p);
        }

        private void Fill(PointF[] pts, Color a, Color b, float angle)
        {
            using (GraphicsPath p = new GraphicsPath()) { p.AddPolygon(pts); Fill(p, a, b, angle); }
        }

        private void Line(GraphicsPath p, Color c, float w)
        {
            using (Pen pen = new Pen(c, w)) { pen.LineJoin = LineJoin.Round; _g.DrawPath(pen, p); }
        }

        private void Line(PointF[] pts, Color c, float w)
        {
            using (Pen pen = new Pen(c, w)) { pen.LineJoin = LineJoin.Round; _g.DrawPolygon(pen, pts); }
        }

        private void Seg(PointF a, PointF b, Color c, float w)
        {
            using (Pen pen = new Pen(c, w)) { pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; _g.DrawLine(pen, a.X, a.Y, b.X, b.Y); }
        }

        private void Oval(RectangleF r, Color c) { using (SolidBrush br = new SolidBrush(c)) _g.FillEllipse(br, r.X, r.Y, r.Width, r.Height); }

        private void Ring(RectangleF r, Color c, float w) { using (Pen pen = new Pen(c, w)) _g.DrawEllipse(pen, r.X, r.Y, r.Width, r.Height); }

        /// <summary>바닥 그림자: 겹친 납작한 타원 셋.</summary>
        private void Floor(float x, float y, float w, float h)
        {
            for (int i = 0; i < 3; ++i) Oval(R(x + w * 0.07f * i, y + h * 0.12f * i, w * (1f - 0.14f * i), h * (1f - 0.24f * i)), C(0, 0, 0, 40));
        }

        /// <summary>왼쪽 위의 부드러운 광택(겹친 두 타원).</summary>
        private void Gloss(float x, float y, float w, float h, int alpha)
        {
            Oval(R(x, y, w, h), C(255, 255, 255, alpha / 2));
            Oval(R(x + w * 0.12f, y + h * 0.12f, w * 0.76f, h * 0.7f), C(255, 255, 255, alpha));
        }

        private void Sparkle(float cx, float cy, float u, Color c)
        {
            PointF[] star = { P(cx, cy - u), P(cx + u * 0.22f, cy - u * 0.22f), P(cx + u, cy), P(cx + u * 0.22f, cy + u * 0.22f), P(cx, cy + u), P(cx - u * 0.22f, cy + u * 0.22f), P(cx - u, cy), P(cx - u * 0.22f, cy - u * 0.22f) };
            using (SolidBrush br = new SolidBrush(c)) _g.FillPolygon(br, star);
        }

        private PointF[] StarPts(float cx, float cy, float ro, float ri, int n, double rot)
        {
            PointF[] p = new PointF[n * 2];
            for (int i = 0; i < n * 2; ++i) { double a = rot + i * Math.PI / n; float rr = i % 2 == 0 ? ro : ri; p[i] = P(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr); }
            return p;
        }

        // ------------------------------------------------------------------ 영웅: 방패 문장

        private GraphicsPath Shield(float k)
        {
            Func<float, float, PointF> f = delegate (float x, float y) { return P(0.5f + (x - 0.5f) * k, 0.52f + (y - 0.52f) * k); };
            GraphicsPath p = new GraphicsPath();
            p.AddLine(f(0.14f, 0.13f), f(0.86f, 0.13f));
            p.AddBezier(f(0.86f, 0.13f), f(0.88f, 0.56f), f(0.73f, 0.80f), f(0.5f, 0.96f));
            p.AddBezier(f(0.5f, 0.96f), f(0.27f, 0.80f), f(0.12f, 0.56f), f(0.14f, 0.13f));
            p.CloseFigure();
            return p;
        }

        private void Hero()
        {
            Floor(0.16f, 0.9f, 0.68f, 0.1f);
            using (GraphicsPath outer = Shield(1f)) { Fill(outer, C(255, 238, 152), C(176, 112, 20), 90f); Line(outer, C(66, 38, 6), Ow); }
            using (GraphicsPath inner = Shield(0.8f))
            {
                Fill(inner, C(222, 66, 70), C(110, 14, 34), 90f);
                Line(inner, C(60, 8, 20, 220), Ow * 0.7f);
            }
            PointF[] lit = { P(0.5f, 0.22f), P(0.76f, 0.22f), P(0.74f, 0.5f), P(0.5f, 0.62f) };           // 오른쪽 절반을 살짝 밝게(면이 나뉜 방패)
            using (SolidBrush br = new SolidBrush(C(255, 150, 140, 46))) _g.FillPolygon(br, lit);
            // 검
            PointF[] blade = { P(0.5f, 0.15f), P(0.55f, 0.23f), P(0.55f, 0.6f), P(0.45f, 0.6f), P(0.45f, 0.23f) };
            Fill(blade, C(250, 252, 255), C(122, 136, 164), 0f); Line(blade, C(30, 36, 56), Ow * 0.7f);
            Seg(P(0.5f, 0.2f), P(0.5f, 0.58f), C(255, 255, 255, 190), Ow * 0.4f);
            using (GraphicsPath guard = Rr(R(0.34f, 0.59f, 0.32f, 0.07f), 0.03f * _s.Width)) { Fill(guard, C(255, 232, 120), C(196, 134, 26), 90f); Line(guard, C(80, 46, 6), Ow * 0.7f); }
            using (GraphicsPath grip = Rr(R(0.468f, 0.655f, 0.064f, 0.12f), 0.02f * _s.Width)) { Fill(grip, C(156, 96, 52), C(84, 48, 22), 0f); Line(grip, C(40, 20, 8), Ow * 0.6f); }
            Oval(R(0.455f, 0.765f, 0.09f, 0.07f), C(244, 196, 70)); Ring(R(0.455f, 0.765f, 0.09f, 0.07f), C(80, 46, 6), Ow * 0.6f);
            Sparkle(0.29f, 0.3f, 0.06f, C(255, 240, 200, 200)); Sparkle(0.71f, 0.31f, 0.045f, C(255, 240, 200, 160));
            Gloss(0.2f, 0.15f, 0.34f, 0.15f, 70);
        }

        // ------------------------------------------------------------------ 가방: 가죽 배낭

        private void Bag()
        {
            Floor(0.12f, 0.9f, 0.76f, 0.1f);
            float hw = Math.Max(2f, _s.Width * 0.09f);
            RectangleF har = R(0.3f, 0.03f, 0.4f, 0.5f);                                                // 손잡이
            using (Pen pen = new Pen(C(56, 30, 12), hw + Ow * 1.2f)) _g.DrawArc(pen, har.X, har.Y, har.Width, har.Height, 180, 180);
            using (Pen pen = new Pen(C(186, 122, 62), hw)) _g.DrawArc(pen, har.X, har.Y, har.Width, har.Height, 180, 180);
            using (Pen pen = new Pen(C(255, 222, 168, 170), Math.Max(1f, hw * 0.28f))) _g.DrawArc(pen, har.X, har.Y - hw * 0.2f, har.Width, har.Height, 200, 110);
            using (GraphicsPath body = new GraphicsPath())                                              // 몸통
            {
                body.AddLine(P(0.2f, 0.3f), P(0.8f, 0.3f));
                body.AddBezier(P(0.8f, 0.3f), P(0.98f, 0.46f), P(1f, 0.8f), P(0.86f, 0.93f));
                body.AddBezier(P(0.86f, 0.93f), P(0.68f, 0.99f), P(0.32f, 0.99f), P(0.14f, 0.93f));
                body.AddBezier(P(0.14f, 0.93f), P(0f, 0.8f), P(0.02f, 0.46f), P(0.2f, 0.3f));
                body.CloseFigure();
                Fill(body, C(226, 162, 90), C(100, 56, 22), 60f); Line(body, C(50, 26, 10), Ow);
            }
            Oval(R(0.1f, 0.5f, 0.12f, 0.3f), C(255, 236, 190, 70));                                      // 왼쪽 림 라이트
            using (GraphicsPath pocket = Rr(R(0.26f, 0.64f, 0.48f, 0.24f), 0.06f * _s.Width))           // 앞 주머니
            {
                Fill(pocket, C(196, 128, 62), C(120, 68, 28), 90f); Line(pocket, C(54, 28, 10), Ow * 0.8f);
                using (Pen pen = new Pen(C(255, 226, 160, 150), 1f)) { pen.DashStyle = DashStyle.Dot; _g.DrawLine(pen, P(0.3f, 0.68f).X, P(0.3f, 0.68f).Y, P(0.7f, 0.68f).X, P(0.7f, 0.68f).Y); }
            }
            using (GraphicsPath flap = new GraphicsPath())                                              // 덮개
            {
                flap.AddLine(P(0.2f, 0.3f), P(0.8f, 0.3f));
                flap.AddBezier(P(0.8f, 0.3f), P(0.9f, 0.4f), P(0.91f, 0.52f), P(0.86f, 0.58f));
                flap.AddBezier(P(0.86f, 0.58f), P(0.7f, 0.68f), P(0.58f, 0.7f), P(0.5f, 0.7f));
                flap.AddBezier(P(0.5f, 0.7f), P(0.42f, 0.7f), P(0.3f, 0.68f), P(0.14f, 0.58f));
                flap.AddBezier(P(0.14f, 0.58f), P(0.09f, 0.52f), P(0.1f, 0.4f), P(0.2f, 0.3f));
                flap.CloseFigure();
                Fill(flap, C(248, 196, 116), C(176, 110, 52), 90f); Line(flap, C(50, 26, 10), Ow);
            }
            using (Pen pen = new Pen(C(255, 236, 176, 190), 1f)) { pen.DashStyle = DashStyle.Dot; _g.DrawArc(pen, P(0.2f, 0.34f).X, P(0.2f, 0.34f).Y - _s.Height * 0.2f, _s.Width * 0.6f, _s.Height * 0.52f, 20, 140); }
            RectangleF bk = R(0.4f, 0.58f, 0.2f, 0.19f);                                                // 금 버클
            using (GraphicsPath bp = Rr(bk, bk.Width * 0.22f)) { Fill(bp, C(255, 246, 156), C(204, 142, 30), 60f); Line(bp, C(96, 58, 8), Ow * 0.8f); }
            Oval(R(0.468f, 0.63f, 0.064f, 0.064f), C(74, 42, 6)); Seg(P(0.5f, 0.675f), P(0.5f, 0.73f), C(74, 42, 6), Ow * 0.6f);
            Gloss(0.22f, 0.34f, 0.26f, 0.12f, 70);
        }

        // ------------------------------------------------------------------ 스킬북: 빛나는 마법서

        private void Book()
        {
            Floor(0.16f, 0.92f, 0.68f, 0.09f);
            PointF[] pages = { P(0.78f, 0.13f), P(0.9f, 0.17f), P(0.9f, 0.9f), P(0.78f, 0.88f) };         // 오른쪽에 보이는 책장 단면
            Fill(pages, C(255, 250, 232), C(206, 188, 148), 0f); Line(pages, C(70, 50, 30), Ow * 0.7f);
            for (int i = 1; i < 5; ++i) Seg(P(0.8f, 0.14f + 0.15f * i), P(0.89f, 0.18f + 0.15f * i), C(150, 124, 90, 160), 1f);
            using (GraphicsPath cover = Rr(R(0.12f, 0.08f, 0.7f, 0.82f), 0.07f * _s.Width))
            {
                Fill(cover, C(166, 112, 240), C(66, 30, 142), 60f); Line(cover, C(26, 10, 62), Ow);
            }
            using (GraphicsPath spine = Rr(R(0.12f, 0.08f, 0.13f, 0.82f), 0.06f * _s.Width))                 // 등
            {
                Fill(spine, C(104, 60, 190), C(40, 16, 96), 90f); Line(spine, C(26, 10, 62), Ow * 0.8f);
            }
            for (int i = 0; i < 3; ++i) Seg(P(0.125f, 0.24f + 0.2f * i), P(0.245f, 0.24f + 0.2f * i), C(255, 220, 120, 230), Ow * 0.7f);
            using (GraphicsPath frame = Rr(R(0.31f, 0.17f, 0.42f, 0.64f), 0.04f * _s.Width)) Line(frame, C(255, 214, 110, 210), Ow * 0.7f);
            PointF[] c1 = { P(0.74f, 0.07f), P(0.84f, 0.1f), P(0.84f, 0.2f), P(0.8f, 0.2f), P(0.74f, 0.12f) };      // 금 모서리 보호대(오른쪽 위/아래)
            Fill(c1, C(255, 238, 150), C(200, 140, 30), 45f); Line(c1, C(90, 54, 6), Ow * 0.6f);
            PointF[] c2 = { P(0.74f, 0.91f), P(0.84f, 0.88f), P(0.84f, 0.78f), P(0.8f, 0.78f), P(0.74f, 0.86f) };
            Fill(c2, C(255, 238, 150), C(200, 140, 30), 135f); Line(c2, C(90, 54, 6), Ow * 0.6f);
            float cx = 0.52f, cy = 0.47f;                                                                // 한가운데 별: 번지는 빛 + 8각 별
            for (int i = 0; i < 4; ++i) { float hr = 0.24f - 0.05f * i; Oval(R(cx - hr, cy - hr, hr * 2f, hr * 2f), C(255, 224, 120, 26 + 22 * i)); }
            PointF[] star = StarPts(cx, cy, 0.17f, 0.065f, 4, -Math.PI / 2);
            Fill(star, C(255, 255, 240), C(255, 196, 70), 90f); Line(star, C(150, 92, 10, 220), Ow * 0.6f);
            Oval(R(cx - 0.035f, cy - 0.035f, 0.07f, 0.07f), C(255, 255, 255));
            PointF[] rib = { P(0.6f, 0.89f), P(0.7f, 0.89f), P(0.7f, 0.99f), P(0.65f, 0.945f), P(0.6f, 0.99f) };   // 붉은 책갈피
            Fill(rib, C(246, 90, 90), C(160, 22, 34), 90f); Line(rib, C(70, 8, 16), Ow * 0.6f);
            Sparkle(0.9f, 0.06f, 0.07f, C(255, 245, 190, 230)); Sparkle(0.08f, 0.96f, 0.05f, C(255, 245, 190, 190));
            Gloss(0.16f, 0.11f, 0.3f, 0.12f, 60);
        }

        // ------------------------------------------------------------------ 판다: 동글동글한 얼굴

        private void Panda()
        {
            Oval(R(0.04f, 0.1f, 0.92f, 0.86f), C(130, 214, 150, 52));                                    // 은은한 초록 후광
            Oval(R(0.1f, 0.18f, 0.8f, 0.78f), C(130, 214, 150, 40));
            Floor(0.18f, 0.92f, 0.64f, 0.08f);
            RectangleF earL = R(0.1f, 0.12f, 0.27f, 0.27f), earR = R(0.63f, 0.12f, 0.27f, 0.27f);
            foreach (RectangleF e in new RectangleF[] { earL, earR })
            {
                Oval(e, C(34, 34, 42)); Ring(e, C(8, 8, 14), Ow);
                Oval(new RectangleF(e.X + e.Width * 0.22f, e.Y + e.Height * 0.22f, e.Width * 0.56f, e.Height * 0.56f), C(86, 86, 100));
            }
            using (GraphicsPath face = new GraphicsPath())
            {
                face.AddEllipse(R(0.09f, 0.2f, 0.82f, 0.72f));
                Fill(face, C(255, 255, 252), C(206, 214, 220), 90f); Line(face, C(40, 44, 54), Ow);
            }
            for (int side = 0; side < 2; ++side)                                                         // 눈 무늬(바깥으로 기울인 타원)
            {
                float sg = side == 0 ? -1f : 1f, cx = 0.5f + sg * 0.185f, cy = 0.55f;
                PointF[] patch = new PointF[16];
                for (int i = 0; i < 16; ++i)
                {
                    double a = i * Math.PI / 8; float ex = (float)Math.Cos(a) * 0.085f, ey = (float)Math.Sin(a) * 0.115f, rot = sg * 0.38f;
                    patch[i] = P(cx + ex * (float)Math.Cos(rot) - ey * (float)Math.Sin(rot), cy + ex * (float)Math.Sin(rot) + ey * (float)Math.Cos(rot));
                }
                Fill(patch, C(54, 54, 66), C(10, 10, 16), 90f);
                Oval(R(cx - 0.032f + sg * 0.004f, cy - 0.045f, 0.064f, 0.072f), C(255, 255, 255));
                Oval(R(cx - 0.018f + sg * 0.004f, cy - 0.028f, 0.04f, 0.048f), C(18, 20, 30));
                Oval(R(cx - 0.012f + sg * 0.004f, cy - 0.034f, 0.016f, 0.016f), C(255, 255, 255));
                Oval(R(0.5f + sg * 0.3f - 0.05f, 0.69f, 0.1f, 0.06f), C(255, 150, 160, 130));              // 볼터치
            }
            using (GraphicsPath nose = Rr(R(0.44f, 0.64f, 0.12f, 0.075f), 0.03f * _s.Width)) { Fill(nose, C(60, 56, 66), C(16, 14, 20), 90f); }
            Oval(R(0.46f, 0.645f, 0.04f, 0.02f), C(255, 255, 255, 150));
            using (Pen pen = new Pen(C(40, 34, 44), Math.Max(1f, _s.Width * 0.022f))) { pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; _g.DrawLine(pen, P(0.5f, 0.715f).X, P(0.5f, 0.715f).Y, P(0.5f, 0.75f).X, P(0.5f, 0.75f).Y); _g.DrawArc(pen, P(0.4f, 0.705f).X, P(0.4f, 0.705f).Y, _s.Width * 0.1f, _s.Height * 0.09f, 10, 150); _g.DrawArc(pen, P(0.5f, 0.705f).X, P(0.5f, 0.705f).Y, _s.Width * 0.1f, _s.Height * 0.09f, 20, 150); }
            PointF[] leaf = { P(0.74f, 0.1f), P(0.9f, 0.02f), P(0.97f, 0.1f), P(0.86f, 0.2f) };            // 머리 위 대나무 잎
            Fill(leaf, C(170, 232, 100), C(40, 130, 60), 45f); Line(leaf, C(20, 70, 30), Ow * 0.6f);
            Gloss(0.2f, 0.24f, 0.3f, 0.14f, 90);
        }

        // ------------------------------------------------------------------ 우편: 밀랍 도장 찍힌 편지

        private void Mail()
        {
            Floor(0.1f, 0.84f, 0.8f, 0.1f);
            using (GraphicsPath letter = Rr(R(0.2f, 0.12f, 0.6f, 0.4f), 0.03f * _s.Width))                // 봉투에서 빠져나온 편지지
            {
                Fill(letter, C(255, 255, 255), C(226, 232, 242), 90f); Line(letter, C(100, 110, 130), Ow * 0.7f);
            }
            for (int i = 0; i < 2; ++i) Seg(P(0.27f, 0.2f + 0.08f * i), P(0.73f, 0.2f + 0.08f * i), C(136, 152, 190, 180), 1f);
            using (GraphicsPath body = Rr(R(0.07f, 0.28f, 0.86f, 0.58f), 0.06f * _s.Width))
            {
                Fill(body, C(255, 250, 232), C(222, 198, 150), 90f); Line(body, C(80, 52, 24), Ow);
            }
            Seg(P(0.09f, 0.84f), P(0.42f, 0.55f), C(150, 118, 78, 170), 1.2f); Seg(P(0.91f, 0.84f), P(0.58f, 0.55f), C(150, 118, 78, 170), 1.2f);
            PointF[] flap = { P(0.08f, 0.31f), P(0.92f, 0.31f), P(0.5f, 0.66f) };                          // 덮개
            Fill(flap, C(255, 246, 220), C(226, 198, 150), 90f); Line(flap, C(80, 52, 24), Ow * 0.9f);
            float sx = 0.5f, sy = 0.63f, sr = 0.125f;                                                      // 밀랍 도장
            Oval(R(sx - sr, sy - sr + 0.02f, sr * 2f, sr * 2f), C(0, 0, 0, 80));
            using (GraphicsPath seal = new GraphicsPath())
            {
                seal.AddEllipse(R(sx - sr, sy - sr, sr * 2f, sr * 2f));
                Fill(seal, C(255, 120, 104), C(150, 18, 26), 60f); Line(seal, C(90, 8, 16), Ow * 0.8f);
            }
            Ring(R(sx - sr * 0.62f, sy - sr * 0.62f, sr * 1.24f, sr * 1.24f), C(255, 190, 170, 150), 1f);
            PointF[] st = StarPts(sx, sy, sr * 0.42f, sr * 0.18f, 5, -Math.PI / 2);
            using (SolidBrush br = new SolidBrush(C(255, 214, 190, 200))) _g.FillPolygon(br, st);
            Oval(R(sx - sr * 0.66f, sy - sr * 0.78f, sr * 0.6f, sr * 0.42f), C(255, 255, 255, 170));
            Gloss(0.12f, 0.33f, 0.26f, 0.1f, 60);
            Sparkle(0.9f, 0.14f, 0.06f, C(255, 245, 190, 220));
        }

        // ------------------------------------------------------------------ 퀘스트: 글줄이 적힌 두루마리와 금빛 느낌표 배지

        private void Roller(RectangleF r)
        {
            using (GraphicsPath p = Rr(r, r.Height * 0.5f)) { Fill(p, C(206, 150, 84), C(110, 66, 30), 90f); Line(p, C(60, 34, 14), Ow * 0.9f); }
            Oval(new RectangleF(r.X - r.Height * 0.12f, r.Y + r.Height * 0.08f, r.Height * 0.84f, r.Height * 0.84f), C(244, 206, 110));
            Oval(new RectangleF(r.Right - r.Height * 0.72f, r.Y + r.Height * 0.08f, r.Height * 0.84f, r.Height * 0.84f), C(244, 206, 110));
            Seg(new PointF(r.X + r.Height * 0.9f, r.Y + r.Height * 0.28f), new PointF(r.Right - r.Height * 0.9f, r.Y + r.Height * 0.28f), C(255, 232, 178, 150), 1f);
        }

        private void Quest()
        {
            Floor(0.1f, 0.88f, 0.8f, 0.09f);
            using (GraphicsPath sheet = Rr(R(0.2f, 0.17f, 0.6f, 0.66f), 0.02f * _s.Width)) { Fill(sheet, C(255, 247, 220), C(222, 190, 134), 90f); Line(sheet, C(92, 60, 28), Ow); }
            for (int i = 0; i < 4; ++i)                                                                 // 글줄(마지막 줄은 짧게)
            {
                float y = 0.34f + 0.11f * i, x2 = i == 3 ? 0.5f : 0.7f;
                Seg(P(0.29f, y), P(x2, y), C(130, 92, 56, 200), Math.Max(1.2f, _s.Width * 0.045f));
            }
            Roller(R(0.12f, 0.08f, 0.76f, 0.15f));
            Roller(R(0.12f, 0.77f, 0.76f, 0.15f));
            float bx = 0.74f, by = 0.3f, br = 0.2f;                                                     // 오른쪽 위 금빛 배지 + 느낌표
            Oval(R(bx - br, by - br + 0.03f, br * 2f, br * 2f), C(0, 0, 0, 90));
            using (GraphicsPath badge = new GraphicsPath())
            {
                badge.AddEllipse(R(bx - br, by - br, br * 2f, br * 2f));
                Fill(badge, C(255, 232, 130), C(214, 128, 24), 90f); Line(badge, C(110, 56, 10), Ow);
            }
            Ring(R(bx - br * 0.74f, by - br * 0.74f, br * 1.48f, br * 1.48f), C(255, 250, 210, 170), 1f);
            using (GraphicsPath bar = Rr(R(bx - 0.032f, by - br * 0.62f, 0.064f, br * 0.8f), 0.02f * _s.Width)) { Fill(bar, C(120, 56, 8), C(84, 34, 4), 90f); }
            Oval(R(bx - 0.04f, by + br * 0.34f, 0.08f, 0.08f), C(96, 42, 6));
            Oval(R(bx - br * 0.7f, by - br * 0.82f, br * 0.8f, br * 0.5f), C(255, 255, 255, 120));
            Sparkle(0.16f, 0.5f, 0.05f, C(255, 245, 190, 210));
        }

        // ------------------------------------------------------------------ 상점: 줄무늬 차양과 진열대

        private void Shop()
        {
            Floor(0.08f, 0.9f, 0.84f, 0.1f);
            using (GraphicsPath wall = Rr(R(0.13f, 0.38f, 0.74f, 0.53f), 0.02f * _s.Width)) { Fill(wall, C(246, 228, 192), C(188, 156, 108), 90f); Line(wall, C(70, 42, 20), Ow); }
            using (GraphicsPath win = Rr(R(0.2f, 0.48f, 0.6f, 0.3f), 0.03f * _s.Width))                    // 안쪽: 따뜻한 불빛
            {
                Fill(win, C(255, 214, 120), C(122, 62, 26), 90f); Line(win, C(60, 32, 12), Ow * 0.8f);
            }
            RectangleF pb = R(0.25f, 0.6f, 0.11f, 0.13f);                                                    // 붉은 물약
            Oval(pb, C(224, 60, 74)); Ring(pb, C(80, 14, 24), Ow * 0.6f);
            using (GraphicsPath neck = Rr(R(0.285f, 0.53f, 0.04f, 0.08f), 0.01f * _s.Width)) { Fill(neck, C(226, 238, 250), C(150, 170, 196), 0f); Line(neck, C(60, 70, 90), Ow * 0.5f); }
            Oval(R(0.275f, 0.625f, 0.035f, 0.03f), C(255, 255, 255, 190));
            for (int i = 0; i < 3; ++i)                                                                       // 금화 더미
            {
                RectangleF cn = R(0.55f + 0.05f * (i % 2), 0.7f - 0.045f * i, 0.17f, 0.065f);
                Oval(cn, C(244, 190, 52)); Ring(cn, C(120, 76, 8), Ow * 0.6f); Oval(R(0.57f + 0.05f * (i % 2), 0.703f - 0.045f * i, 0.07f, 0.02f), C(255, 246, 170, 220));
            }
            using (GraphicsPath counter = Rr(R(0.1f, 0.76f, 0.8f, 0.15f), 0.03f * _s.Width)) { Fill(counter, C(190, 126, 64), C(100, 56, 24), 90f); Line(counter, C(46, 24, 8), Ow); }
            Seg(P(0.14f, 0.79f), P(0.86f, 0.79f), C(255, 226, 168, 120), 1.2f);
            // 차양: 빨강/크림 줄무늬 + 물결 아랫단
            Color[] a = { C(236, 76, 76), C(255, 248, 234) }, b = { C(160, 30, 40), C(210, 194, 168) };
            float yt = 0.14f, yb = 0.4f, tl = 0.17f, tw = 0.66f, bl = 0.05f, bw = 0.9f; int n = 6;
            for (int i = 0; i < n; ++i)
            {
                float t0 = tl + tw * i / n, t1 = tl + tw * (i + 1) / n, b0 = bl + bw * i / n, b1 = bl + bw * (i + 1) / n;
                PointF[] q = { P(t0, yt), P(t1, yt), P(b1, yb), P(b0, yb) };
                Fill(q, a[i % 2], b[i % 2], 90f);
                RectangleF sc = R(b0, yb - 0.055f, Math.Max(0.01f, b1 - b0), 0.11f);
                using (LinearGradientBrush br = GfxBrush.Linear(new RectangleF(sc.X, sc.Y, Math.Max(1f, sc.Width), sc.Height + 1f), a[i % 2], b[i % 2], 90f)) _g.FillEllipse(br, sc.X, sc.Y, sc.Width, sc.Height);
                using (Pen pen = new Pen(C(70, 26, 28), Ow * 0.7f)) { _g.DrawArc(pen, sc.X, sc.Y, sc.Width, sc.Height, 0, 180); _g.DrawLine(pen, q[0].X, q[0].Y, q[3].X, q[3].Y); }
            }
            using (Pen pen = new Pen(C(70, 26, 28), Ow)) { PointF[] top = { P(tl, yt), P(tl + tw, yt), P(bl + bw, yb) }; _g.DrawLine(pen, top[0].X, top[0].Y, top[1].X, top[1].Y); _g.DrawLine(pen, top[1].X, top[1].Y, top[2].X, top[2].Y); _g.DrawLine(pen, P(tl, yt).X, P(tl, yt).Y, P(bl, yb).X, P(bl, yb).Y); }
            using (GraphicsPath bar = Rr(R(0.12f, 0.07f, 0.76f, 0.09f), 0.03f * _s.Width)) { Fill(bar, C(196, 134, 70), C(100, 58, 26), 90f); Line(bar, C(46, 26, 10), Ow * 0.9f); }
            Gloss(0.2f, 0.17f, 0.28f, 0.1f, 70);
        }

        // ------------------------------------------------------------------ 환경설정: 푸른 강철 톱니

        private void Gear()
        {
            Floor(0.12f, 0.9f, 0.76f, 0.09f);
            float cx = 0.5f, cy = 0.49f, ro = 0.46f, ri = 0.35f; const int teeth = 10;
            double step = 2 * Math.PI / teeth; double[] da = { -0.30, -0.18, 0.18, 0.30, 0.5 }; float[] rad = { ri, ro, ro, ri, ri };
            PointF[] gp = new PointF[teeth * da.Length];
            for (int t = 0; t < teeth; ++t) for (int k = 0; k < da.Length; ++k) { double a = -Math.PI / 2 + t * step + da[k] * step; gp[t * da.Length + k] = P(cx + (float)Math.Cos(a) * rad[k], cy + (float)Math.Sin(a) * rad[k]); }
            Fill(gp, C(232, 240, 252), C(74, 92, 128), 60f); Line(gp, C(20, 28, 46), Ow);
            RectangleF ringR = R(cx - ri * 0.86f, cy - ri * 0.86f, ri * 1.72f, ri * 1.72f);                  // 안쪽으로 파인 원판
            using (GraphicsPath rp = new GraphicsPath()) { rp.AddEllipse(ringR); Fill(rp, C(104, 122, 154), C(196, 212, 236), 60f); Line(rp, C(24, 34, 56, 220), Ow * 0.8f); }
            RectangleF hub = R(cx - 0.14f, cy - 0.14f, 0.28f, 0.28f);
            using (GraphicsPath hp = new GraphicsPath()) { hp.AddEllipse(hub); Fill(hp, C(238, 246, 255), C(120, 138, 170), 60f); Line(hp, C(24, 34, 56), Ow * 0.8f); }
            RectangleF hole = R(cx - 0.075f, cy - 0.075f, 0.15f, 0.15f);
            using (GraphicsPath hl = new GraphicsPath()) { hl.AddEllipse(hole); Fill(hl, C(6, 8, 14), C(52, 64, 90), 90f); }
            Ring(hole, C(255, 255, 255, 120), 1f);
            for (int i = 0; i < 4; ++i) { double a = i * Math.PI / 2 + Math.PI / 4; Oval(R(cx + (float)Math.Cos(a) * 0.235f - 0.02f, cy + (float)Math.Sin(a) * 0.235f - 0.02f, 0.04f, 0.04f), C(42, 54, 80)); }    // 볼트 넷
            Gloss(0.2f, 0.1f, 0.4f, 0.17f, 80);
        }

        // ------------------------------------------------------------------ 관리(치트): 번개 문장

        private void Cheat()
        {
            Floor(0.14f, 0.92f, 0.72f, 0.08f);
            float cx = 0.5f, cy = 0.5f;
            Func<float, PointF[]> hex = delegate (float r)
            {
                PointF[] h = new PointF[6];
                for (int i = 0; i < 6; ++i) { double a = -Math.PI / 2 + i * Math.PI / 3; h[i] = P(cx + (float)Math.Cos(a) * r, cy + (float)Math.Sin(a) * r); }
                return h;
            };
            PointF[] outer = hex(0.48f), inner = hex(0.38f);
            Fill(outer, C(255, 236, 150), C(172, 104, 16), 90f); Line(outer, C(66, 34, 4), Ow);
            Fill(inner, C(255, 128, 72), C(142, 18, 30), 90f); Line(inner, C(70, 6, 16, 230), Ow * 0.8f);
            using (SolidBrush br = new SolidBrush(C(255, 190, 120, 50))) _g.FillPolygon(br, new PointF[] { inner[5], inner[0], inner[1], P(cx, cy) });         // 위쪽 면을 밝게
            float rv = _s.Width * 0.02f;
            for (int i = 0; i < 6; ++i) Oval(new RectangleF(outer[i].X - rv, outer[i].Y - rv, rv * 2f, rv * 2f), C(120, 70, 8));        // 모서리 리벳
            PointF[] bolt = { P(0.58f, 0.13f), P(0.27f, 0.57f), P(0.47f, 0.57f), P(0.39f, 0.89f), P(0.75f, 0.4f), P(0.54f, 0.4f), P(0.68f, 0.13f) };
            PointF[] sh = new PointF[bolt.Length]; for (int i = 0; i < bolt.Length; ++i) sh[i] = new PointF(bolt[i].X + _s.Width * 0.02f, bolt[i].Y + _s.Height * 0.025f);
            using (SolidBrush br = new SolidBrush(C(60, 0, 10, 110))) _g.FillPolygon(br, sh);
            Fill(bolt, C(255, 255, 236), C(255, 196, 56), 90f); Line(bolt, C(120, 70, 6), Ow * 0.8f);
            Seg(P(0.57f, 0.2f), P(0.38f, 0.5f), C(255, 255, 255, 200), Ow * 0.4f);
            Sparkle(0.2f, 0.22f, 0.07f, C(255, 245, 190, 230)); Sparkle(0.82f, 0.74f, 0.06f, C(255, 245, 190, 200));
            Gloss(0.2f, 0.12f, 0.36f, 0.12f, 60);
        }

        // ------------------------------------------------------------------ 전투력: 햇살 문장 위의 교차한 검과 성장 화살표

        private void Power()
        {
            Floor(0.12f, 0.9f, 0.76f, 0.1f);
            float cx = 0.5f, cy = 0.5f; const int n = 10; const float ro = 0.495f, ri = 0.37f;
            PointF[] star = new PointF[n * 2];                                                              // 금빛 햇살(뾰족한 10각 별)
            for (int i = 0; i < n * 2; ++i) { double a = -Math.PI / 2 + i * Math.PI / n; float rr = i % 2 == 0 ? ro : ri; star[i] = P(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr); }
            Fill(star, C(255, 240, 160), C(178, 112, 18), 90f); Line(star, C(66, 38, 6), Ow);
            using (GraphicsPath disc = new GraphicsPath())                                                  // 남색 원판
            {
                disc.AddEllipse(R(cx - 0.315f, cy - 0.315f, 0.63f, 0.63f));
                Fill(disc, C(78, 106, 214), C(14, 22, 86), 90f); Line(disc, C(30, 20, 6, 235), Ow * 0.8f);
            }
            Ring(R(cx - 0.28f, cy - 0.28f, 0.56f, 0.56f), C(255, 226, 140, 110), 1f);                        // 금빛 안쪽 테
            using (SolidBrush br = new SolidBrush(C(150, 180, 255, 46))) _g.FillPolygon(br, new PointF[] { P(0.25f, 0.3f), P(0.5f, 0.17f), P(0.75f, 0.3f), P(0.5f, 0.5f) });     // 위쪽 면을 살짝 밝게
            Sword(-45f, false, cx, cy);
            Sword(45f, true, cx, cy);
            float bx = 0.8f, by = 0.8f, brd = 0.155f;                                                       // 성장 배지: 초록 원 + 흰 위쪽 화살표
            Oval(R(bx - brd, by - brd + 0.02f, brd * 2f, brd * 2f), C(0, 0, 0, 80));
            using (GraphicsPath bd = new GraphicsPath())
            {
                bd.AddEllipse(R(bx - brd, by - brd, brd * 2f, brd * 2f));
                Fill(bd, C(150, 238, 120), C(22, 120, 60), 90f); Line(bd, C(8, 50, 24), Ow * 0.9f);
            }
            PointF[] arrow = { P(bx, by - brd * 0.62f), P(bx + brd * 0.56f, by), P(bx + brd * 0.22f, by), P(bx + brd * 0.22f, by + brd * 0.6f), P(bx - brd * 0.22f, by + brd * 0.6f), P(bx - brd * 0.22f, by), P(bx - brd * 0.56f, by) };
            Fill(arrow, C(255, 255, 255), C(210, 240, 214), 90f); Line(arrow, C(10, 70, 34), Ow * 0.45f);
            Oval(R(bx - brd * 0.7f, by - brd * 0.85f, brd * 0.8f, brd * 0.5f), C(255, 255, 255, 110));
            Sparkle(0.2f, 0.2f, 0.07f, C(255, 245, 200, 230)); Sparkle(0.84f, 0.17f, 0.05f, C(255, 245, 200, 190));
        }

        /// <summary>한 자루: 칼날의 y0 높이가 (cx, cy) 교차점에 놓이도록 deg 도 돌려 그린다(진짜 X 가 되게). flip 이면 날의 명암이 반대다.</summary>
        private void Sword(float deg, bool flip, float cx, float cy)
        {
            const float y0 = -0.09f, tip = -0.36f, hw = 0.06f, gd = 0.08f;
            double a = deg * Math.PI / 180.0; float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            Func<float, float, PointF> T = delegate (float x, float y) { float yy = y - y0; return P(cx + x * ca - yy * sa, cy - 0.03f + x * sa + yy * ca); };
            PointF[] shadow = { T(0.02f, tip + 0.02f), T(hw + 0.02f, tip + 0.09f), T(hw + 0.02f, gd + 0.02f), T(-hw + 0.02f, gd + 0.02f), T(-hw + 0.02f, tip + 0.09f) };
            using (SolidBrush br = new SolidBrush(C(0, 0, 20, 90))) _g.FillPolygon(br, shadow);
            PointF[] blade = { T(0f, tip), T(hw, tip + 0.07f), T(hw, gd), T(-hw, gd), T(-hw, tip + 0.07f) };
            Fill(blade, C(252, 254, 255), C(118, 134, 168), flip ? 180f : 0f); Line(blade, C(26, 32, 54), Ow * 0.75f);
            Seg(T(0f, tip + 0.06f), T(0f, gd - 0.03f), C(255, 255, 255, 210), Ow * 0.38f);                    // 날 가운데 선
            PointF[] guard = { T(-0.125f, gd), T(0.125f, gd), T(0.125f, gd + 0.055f), T(-0.125f, gd + 0.055f) };
            Fill(guard, C(255, 236, 130), C(196, 134, 26), 90f); Line(guard, C(80, 46, 6), Ow * 0.75f);
            PointF[] grip = { T(-0.03f, gd + 0.055f), T(0.03f, gd + 0.055f), T(0.03f, gd + 0.12f), T(-0.03f, gd + 0.12f) };
            Fill(grip, C(176, 108, 58), C(84, 48, 22), 0f); Line(grip, C(40, 20, 8), Ow * 0.6f);
            PointF pc = T(0f, gd + 0.155f);
            RectangleF pr = new RectangleF(pc.X - _s.Width * 0.042f, pc.Y - _s.Height * 0.042f, _s.Width * 0.084f, _s.Height * 0.084f);
            Oval(pr, C(244, 196, 70)); Ring(pr, C(80, 46, 6), Ow * 0.6f);
        }
    }
}
