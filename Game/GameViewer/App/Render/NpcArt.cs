//***************************************************************************
// NpcArt.cs : NPC 그림(DockIcons 의 일부). 같은 그림을 월드의 NPC(전신)와 대화창의 초상(상반신 확대)이 쓴다.
//             모습은 NpcRow.Look 이 정한다: 0 죽림 노인(대나무 삿갓, 흰 수염, 지팡이), 1 상인(두건, 큰 보따리, 금화), 2 교관(제모, 견장, 훈장), 3 약초꾼(밀짚모자, 약초 바구니).
//             정사각형 안에 0..1 비율로 그린다. bob 은 숨 쉬듯 머리가 오르내리는 높이(0 이면 가만히).
//***************************************************************************
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameViewer.App.Render
{
    internal sealed partial class DockIcons
    {
        public const int NpcLooks = 7;

        private static readonly Color NpcOl = Color.FromArgb(255, 40, 28, 22);
        private float NpcOw { get { return Math.Max(0.8f, _s.Width * 0.021f); } }

        private void NPoly(PointF[] pts, Color a, Color b, bool outline = true) { Fill(pts, a, b, 90f); if (outline) Line(pts, NpcOl, NpcOw); }

        private void NOval(float x, float y, float w, float h, Color a, Color b, bool outline = true)
        {
            using (GraphicsPath p = new GraphicsPath()) { p.AddEllipse(R(x, y, w, h)); Fill(p, a, b, 90f); if (outline) Line(p, NpcOl, NpcOw); }
        }

        private void NBox(float x, float y, float w, float h, Color a, Color b, float rad = 0.02f, bool outline = true)
        {
            using (GraphicsPath p = Rr(R(x, y, w, h), rad * _s.Width)) { Fill(p, a, b, 90f); if (outline) Line(p, NpcOl, NpcOw); }
        }

        private void NDot(float x, float y, float r, Color c) { Oval(R(x - r, y - r, r * 2f, r * 2f), c); }
        private void NSeg(float ax, float ay, float bx, float by, Color c, float w) { Seg(P(ax, ay), P(bx, by), c, w); }

        /// <summary>대화창 초상: grade 1 이면 머리와 어깨를 확대해 칸에 꽉 차게, 0 이면 전신.</summary>
        private void NpcPortrait(RectangleF r, int grade, int look)
        {
            Bitmap face = NpcSprites.Get(look, true);
            if (grade == 1 && face != null)                                                   // 이미지 초상: 칸의 위쪽 가운데에 정사각형으로
            {
                float fs = Math.Min(r.Width, r.Height);
                InterpolationMode im0 = _g.InterpolationMode; _g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                _g.DrawImage(face, new RectangleF(r.X + (r.Width - fs) / 2f, r.Y, fs, fs));
                _g.InterpolationMode = im0;
                return;
            }
            if (grade != 1) { Npc(look, 0f); return; }
            float side = Math.Min(r.Width, r.Height), big = side * 1.85f;
            RectangleF keep = _s;
            _s = new RectangleF(r.X + r.Width / 2f - big / 2f, r.Y + r.Height * 0.04f - big * 0.04f, big, big);          // 머리 중심이 칸의 위쪽 가운데에 오도록
            GfxState st = _g.Save();
            _g.SetClip(r, CombineMode.Intersect);
            Npc(look, 0f);
            _g.Restore(st);
            _s = keep;
        }

        public void DrawNpc(int look, RectangleF square, float bob)
        {
            _s = square;
            Npc(look, bob);
        }

        private void Npc(int look, float bob)
        {
            Bitmap sp = NpcSprites.Get(look, false);
            if (sp != null)                                                                   // 이미지 그림: 발밑 기준으로 1.2 배(코드 그림과 키를 맞춘다)
            {
                float big = _s.Height * 1.2f, feet = _s.Y + _s.Height * (0.92f + bob);
                InterpolationMode im0 = _g.InterpolationMode; _g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                _g.DrawImage(sp, new RectangleF(_s.X + _s.Width / 2f - big / 2f, feet - big * 0.92f, big, big));
                _g.InterpolationMode = im0;
                return;
            }
            float hy = 0.31f + bob;
            Color skA = C(246, 214, 176), skB = C(222, 176, 134);
            Floor(0.17f, 0.89f, 0.66f, 0.11f);
            if (look == 0) NpcElder(hy, skA, skB);
            else if (look == 1) NpcMerchant(hy, skA, skB);
            else if (look == 2) NpcOfficer(hy);
            else NpcHerbalist(hy, skA, skB);
        }

        // ---- 죽림 노인
        private void NpcElder(float hy, Color skA, Color skB)
        {
            float w = _s.Width;
            NSeg(0.80f, 0.93f, 0.79f, 0.20f, C(96, 66, 38), w * 0.035f);
            NOval(0.74f, 0.12f, 0.13f, 0.11f, C(150, 196, 96), C(76, 130, 60));
            NPoly(new PointF[] { P(0.31f, 0.47f), P(0.69f, 0.47f), P(0.79f, 0.92f), P(0.21f, 0.92f) }, C(142, 190, 120), C(60, 98, 64));
            NPoly(new PointF[] { P(0.43f, 0.47f), P(0.57f, 0.47f), P(0.5f, 0.70f) }, C(236, 232, 210), C(200, 194, 168));
            NBox(0.30f, 0.66f, 0.40f, 0.06f, C(214, 168, 80), C(150, 104, 40), 0.015f);
            NPoly(new PointF[] { P(0.31f, 0.50f), P(0.20f, 0.64f), P(0.22f, 0.76f), P(0.34f, 0.68f) }, C(150, 198, 126), C(84, 126, 80));
            NPoly(new PointF[] { P(0.69f, 0.50f), P(0.78f, 0.60f), P(0.77f, 0.70f), P(0.66f, 0.66f) }, C(150, 198, 126), C(84, 126, 80));
            NDot(0.79f, 0.64f, 0.028f, C(236, 196, 156));
            NOval(0.35f, hy - 0.14f, 0.30f, 0.28f, skA, skB);
            NPoly(new PointF[] { P(0.37f, hy + 0.04f), P(0.63f, hy + 0.04f), P(0.58f, hy + 0.27f), P(0.5f, hy + 0.37f), P(0.42f, hy + 0.27f) }, C(255, 255, 252), C(196, 200, 204));
            NSeg(0.43f, hy + 0.06f, 0.57f, hy + 0.06f, C(235, 238, 240), w * 0.03f);
            NSeg(0.425f, hy - 0.04f, 0.47f, hy - 0.05f, C(230, 232, 236), w * 0.02f); NSeg(0.53f, hy - 0.05f, 0.575f, hy - 0.04f, C(230, 232, 236), w * 0.02f);
            NDot(0.45f, hy - 0.005f, 0.014f, NpcOl); NDot(0.55f, hy - 0.005f, 0.014f, NpcOl);
            NDot(0.455f, hy - 0.012f, 0.005f, C(255, 255, 255)); NDot(0.555f, hy - 0.012f, 0.005f, C(255, 255, 255));
            PointF[] hat = { P(0.17f, hy - 0.08f), P(0.83f, hy - 0.08f), P(0.5f, hy - 0.30f) };
            NPoly(hat, C(240, 206, 126), C(176, 130, 58));
            NPoly(new PointF[] { hat[2], hat[1], P(0.56f, hy - 0.08f) }, C(255, 230, 160, 120), C(255, 230, 160, 0), false);
            float[] ks = { 0.30f, 0.42f, 0.58f, 0.70f };
            for (int i = 0; i < ks.Length; ++i) NSeg(0.5f, hy - 0.29f, ks[i], hy - 0.085f, C(120, 84, 36, 150), 1f);
            NSeg(0.17f, hy - 0.08f, 0.83f, hy - 0.08f, C(110, 76, 30), w * 0.03f);
        }

        // ---- 잡화 상인
        private void NpcMerchant(float hy, Color skA, Color skB)
        {
            float w = _s.Width;
            NBox(0.10f, 0.40f, 0.80f, 0.46f, C(176, 124, 70), C(100, 64, 34), 0.10f);
            NBox(0.18f, 0.32f, 0.64f, 0.13f, C(220, 90, 70), C(150, 46, 40), 0.06f);
            NSeg(0.36f, 0.33f, 0.36f, 0.44f, C(255, 200, 120, 160), 1.2f); NSeg(0.64f, 0.33f, 0.64f, 0.44f, C(255, 200, 120, 160), 1.2f);
            NPoly(new PointF[] { P(0.31f, 0.47f), P(0.69f, 0.47f), P(0.73f, 0.91f), P(0.27f, 0.91f) }, C(252, 240, 206), C(214, 196, 154));
            NPoly(new PointF[] { P(0.31f, 0.47f), P(0.46f, 0.47f), P(0.45f, 0.91f), P(0.27f, 0.91f) }, C(236, 120, 78), C(160, 60, 44));
            NPoly(new PointF[] { P(0.69f, 0.47f), P(0.54f, 0.47f), P(0.55f, 0.91f), P(0.73f, 0.91f) }, C(236, 120, 78), C(160, 60, 44));
            NBox(0.28f, 0.70f, 0.44f, 0.06f, C(120, 80, 44), C(70, 44, 24), 0.015f);
            NDot(0.5f, 0.73f, 0.03f, C(255, 214, 90)); Ring(R(0.47f, 0.70f, 0.06f, 0.06f), C(120, 70, 10), 1f);
            NOval(0.62f, 0.74f, 0.12f, 0.12f, C(240, 200, 90), C(170, 120, 30));
            NPoly(new PointF[] { P(0.31f, 0.50f), P(0.21f, 0.62f), P(0.25f, 0.73f), P(0.35f, 0.66f) }, C(252, 240, 206), C(214, 196, 154));
            NPoly(new PointF[] { P(0.69f, 0.50f), P(0.80f, 0.50f), P(0.84f, 0.42f), P(0.75f, 0.40f), P(0.70f, 0.52f) }, C(252, 240, 206), C(214, 196, 154));
            NOval(0.78f, 0.30f, 0.10f, 0.10f, C(255, 236, 130), C(220, 150, 30)); Sparkle(0.90f, 0.28f, 0.05f, C(255, 245, 200, 230));
            NOval(0.34f, hy - 0.14f, 0.32f, 0.29f, skA, skB);
            NDot(0.42f, hy + 0.05f, 0.028f, C(255, 150, 140, 110)); NDot(0.58f, hy + 0.05f, 0.028f, C(255, 150, 140, 110));
            NDot(0.45f, hy - 0.005f, 0.016f, NpcOl); NDot(0.55f, hy - 0.005f, 0.016f, NpcOl);
            NDot(0.455f, hy - 0.013f, 0.006f, C(255, 255, 255)); NDot(0.555f, hy - 0.013f, 0.006f, C(255, 255, 255));
            NPoly(new PointF[] { P(0.42f, hy + 0.065f), P(0.5f, hy + 0.045f), P(0.58f, hy + 0.065f), P(0.5f, hy + 0.08f) }, C(120, 78, 44), C(80, 50, 28), false);
            NSeg(0.47f, hy + 0.09f, 0.5f, hy + 0.105f, C(120, 40, 30), 1.2f); NSeg(0.5f, hy + 0.105f, 0.53f, hy + 0.09f, C(120, 40, 30), 1.2f);
            NPoly(new PointF[] { P(0.33f, hy - 0.06f), P(0.67f, hy - 0.06f), P(0.64f, hy - 0.17f), P(0.5f, hy - 0.2f), P(0.36f, hy - 0.17f) }, C(224, 84, 62), C(148, 38, 34));
            NPoly(new PointF[] { P(0.62f, hy - 0.12f), P(0.78f, hy - 0.04f), P(0.74f, hy + 0.01f), P(0.60f, hy - 0.06f) }, C(224, 84, 62), C(148, 38, 34));
            NSeg(0.35f, hy - 0.085f, 0.65f, hy - 0.085f, C(255, 214, 120, 190), 1.5f);
        }

        // ---- 훈련교관
        private void NpcOfficer(float hy)
        {
            float w = _s.Width;
            NPoly(new PointF[] { P(0.29f, 0.47f), P(0.71f, 0.47f), P(0.75f, 0.92f), P(0.25f, 0.92f) }, C(120, 146, 94), C(58, 76, 50));
            NPoly(new PointF[] { P(0.43f, 0.47f), P(0.57f, 0.47f), P(0.5f, 0.60f) }, C(236, 232, 214), C(200, 196, 176));
            NPoly(new PointF[] { P(0.5f, 0.52f), P(0.46f, 0.60f), P(0.5f, 0.74f), P(0.54f, 0.60f) }, C(150, 40, 40), C(100, 20, 24));
            NDot(0.57f, 0.62f, 0.014f, C(255, 220, 110)); NDot(0.57f, 0.70f, 0.014f, C(255, 220, 110)); NDot(0.57f, 0.78f, 0.014f, C(255, 220, 110));
            NBox(0.26f, 0.80f, 0.48f, 0.06f, C(40, 38, 36), C(18, 18, 18), 0.012f); NBox(0.46f, 0.79f, 0.08f, 0.08f, C(255, 226, 120), C(190, 130, 30), 0.012f);
            NPoly(new PointF[] { P(0.29f, 0.47f), P(0.43f, 0.47f), P(0.44f, 0.52f), P(0.28f, 0.52f) }, C(255, 226, 120), C(190, 130, 30));
            NPoly(new PointF[] { P(0.71f, 0.47f), P(0.57f, 0.47f), P(0.56f, 0.52f), P(0.72f, 0.52f) }, C(255, 226, 120), C(190, 130, 30));
            NPoly(new PointF[] { P(0.29f, 0.50f), P(0.19f, 0.64f), P(0.21f, 0.80f), P(0.31f, 0.74f) }, C(120, 146, 94), C(66, 88, 56));
            NPoly(new PointF[] { P(0.71f, 0.50f), P(0.81f, 0.64f), P(0.79f, 0.80f), P(0.69f, 0.74f) }, C(120, 146, 94), C(66, 88, 56));
            NBox(0.19f, 0.60f, 0.07f, 0.06f, C(210, 50, 50), C(140, 20, 20), 0.01f);
            NDot(0.20f, 0.81f, 0.028f, C(250, 250, 250)); NDot(0.80f, 0.81f, 0.028f, C(250, 250, 250));
            Color[] med = { C(255, 214, 90), C(110, 170, 255), C(230, 90, 90) };
            for (int i = 0; i < 3; ++i)
            {
                float x = 0.36f + 0.055f * i; Color m = med[i], md = C((int)(m.R * 0.7f), (int)(m.G * 0.7f), (int)(m.B * 0.7f));
                NPoly(new PointF[] { P(x - 0.015f, 0.54f), P(x + 0.015f, 0.54f), P(x + 0.012f, 0.58f), P(x - 0.012f, 0.58f) }, m, md, false);
                NDot(x, 0.60f, 0.016f, m);
            }
            NOval(0.345f, hy - 0.14f, 0.31f, 0.29f, C(232, 190, 148), C(198, 146, 104));
            NSeg(0.415f, hy - 0.04f, 0.48f, hy - 0.02f, NpcOl, w * 0.028f); NSeg(0.585f, hy - 0.04f, 0.52f, hy - 0.02f, NpcOl, w * 0.028f);
            NDot(0.45f, hy + 0.005f, 0.014f, NpcOl); NDot(0.55f, hy + 0.005f, 0.014f, NpcOl);
            NSeg(0.46f, hy + 0.09f, 0.54f, hy + 0.09f, C(120, 60, 50), w * 0.018f);
            NPoly(new PointF[] { P(0.30f, hy - 0.08f), P(0.70f, hy - 0.08f), P(0.66f, hy - 0.20f), P(0.34f, hy - 0.20f) }, C(108, 130, 84), C(60, 80, 50));
            NPoly(new PointF[] { P(0.26f, hy - 0.075f), P(0.74f, hy - 0.075f), P(0.72f, hy - 0.10f), P(0.28f, hy - 0.10f) }, C(36, 34, 32), C(14, 14, 14));
            NBox(0.30f, hy - 0.115f, 0.40f, 0.03f, C(255, 226, 120), C(190, 130, 30), 0.006f, false);
            Fill(new PointF[] { P(0.5f, hy - 0.185f), P(0.512f, hy - 0.152f), P(0.545f, hy - 0.152f), P(0.52f, hy - 0.13f), P(0.53f, hy - 0.098f), P(0.5f, hy - 0.117f), P(0.47f, hy - 0.098f), P(0.48f, hy - 0.13f), P(0.455f, hy - 0.152f), P(0.488f, hy - 0.152f) }, C(255, 240, 150), C(220, 160, 40), 90f);
        }

        // ---- 약초꾼
        private void NpcHerbalist(float hy, Color skA, Color skB)
        {
            float w = _s.Width;
            NPoly(new PointF[] { P(0.31f, 0.47f), P(0.69f, 0.47f), P(0.76f, 0.92f), P(0.24f, 0.92f) }, C(176, 130, 92), C(100, 68, 46));
            NPoly(new PointF[] { P(0.36f, 0.52f), P(0.64f, 0.52f), P(0.68f, 0.91f), P(0.32f, 0.91f) }, C(124, 176, 106), C(64, 112, 66));
            NBox(0.30f, 0.69f, 0.40f, 0.05f, C(220, 180, 100), C(150, 110, 50), 0.012f);
            NPoly(new PointF[] { P(0.31f, 0.50f), P(0.20f, 0.62f), P(0.24f, 0.74f), P(0.34f, 0.66f) }, C(186, 140, 100), C(110, 76, 50));
            NDot(0.23f, 0.74f, 0.028f, C(236, 196, 156));
            NPoly(new PointF[] { P(0.69f, 0.50f), P(0.80f, 0.58f), P(0.78f, 0.72f), P(0.68f, 0.64f) }, C(186, 140, 100), C(110, 76, 50));
            NBox(0.66f, 0.62f, 0.26f, 0.20f, C(224, 176, 96), C(140, 96, 40), 0.03f);
            for (int k = 0; k < 4; ++k) NSeg(0.69f + 0.055f * k, 0.64f, 0.69f + 0.055f * k, 0.80f, C(120, 80, 30, 150), 1f);
            float[] lx = { 0.70f, 0.78f, 0.86f }, ly = { 0.60f, 0.56f, 0.60f };
            Color[] l1 = { C(130, 200, 90), C(160, 220, 110), C(110, 184, 80) }, l2 = { C(60, 130, 50), C(70, 140, 56), C(54, 120, 46) };
            for (int i = 0; i < 3; ++i)
                NPoly(new PointF[] { P(lx[i], ly[i] + 0.06f), P(lx[i] - 0.045f, ly[i] - 0.01f), P(lx[i], ly[i] - 0.06f), P(lx[i] + 0.045f, ly[i] - 0.01f) }, l1[i], l2[i]);
            NDot(0.76f, 0.63f, 0.016f, C(224, 60, 70)); NDot(0.84f, 0.64f, 0.016f, C(224, 60, 70));
            NOval(0.35f, hy - 0.14f, 0.30f, 0.28f, skA, skB);
            NPoly(new PointF[] { P(0.38f, hy + 0.06f), P(0.62f, hy + 0.06f), P(0.58f, hy + 0.17f), P(0.5f, hy + 0.21f), P(0.42f, hy + 0.17f) }, C(226, 226, 222), C(160, 162, 164));
            NSeg(0.43f, hy - 0.04f, 0.47f, hy - 0.035f, C(180, 182, 186), w * 0.02f); NSeg(0.53f, hy - 0.035f, 0.57f, hy - 0.04f, C(180, 182, 186), w * 0.02f);
            NSeg(0.43f, hy, 0.45f, hy - 0.01f, NpcOl, 1.4f); NSeg(0.45f, hy - 0.01f, 0.47f, hy, NpcOl, 1.4f);
            NSeg(0.53f, hy, 0.55f, hy - 0.01f, NpcOl, 1.4f); NSeg(0.55f, hy - 0.01f, 0.57f, hy, NpcOl, 1.4f);
            NDot(0.42f, hy + 0.045f, 0.024f, C(255, 150, 140, 100)); NDot(0.58f, hy + 0.045f, 0.024f, C(255, 150, 140, 100));
            NOval(0.14f, hy - 0.215f, 0.72f, 0.12f, C(244, 214, 130), C(176, 134, 64));
            NPoly(new PointF[] { P(0.34f, hy - 0.16f), P(0.40f, hy - 0.27f), P(0.5f, hy - 0.30f), P(0.60f, hy - 0.27f), P(0.66f, hy - 0.16f) }, C(250, 224, 146), C(190, 146, 70));
            NBox(0.34f, hy - 0.19f, 0.32f, 0.03f, C(120, 170, 90), C(70, 120, 60), 0.006f);
            for (int k = 0; k < 5; ++k) NSeg(0.2f + 0.13f * k, hy - 0.17f, 0.24f + 0.13f * k, hy - 0.135f, C(130, 90, 40, 120), 1f);
        }
    }
}
