//***************************************************************************
// GdiUiCanvas.cs : Core/Ui 의 IUiCanvas 를 IGfx(현재 GDI+) 로 그리는 어댑터. 프레임마다 Begin(g) 으로 IGfx 를 받아 쓴다.
// 글자 크기 계산은 Core 의 UiTextMetrics 와 같은 식을 쓴다(레이아웃이 그리는 쪽과 어긋나지 않게).
// 아이콘은 코드로 그린다: 아이템/스킬은 ID 로 색과 모양을 정하고, 재화는 Assets/currencyicons 가 있으면 그림을 쓴다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using GameViewer.Core.Ui;
using Core.Ui;

namespace GameViewer.App.Render
{
    public sealed class GdiUiCanvas : IUiCanvas, IDisposable
    {
        private IGfx _g;
        private readonly Stack<GfxState> _states = new Stack<GfxState>();
        private readonly Dictionary<long, Font> _fonts = new Dictionary<long, Font>();
        private readonly StringFormat _fmt = new StringFormat(StringFormat.GenericTypographic);
        private const string FontName = "Malgun Gothic";

        public GdiUiCanvas()
        {
            _fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            _fmt.Trimming = StringTrimming.EllipsisCharacter;
        }

        public void Begin(IGfx g)
        {
            _g = g;
            _states.Clear();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.Half;
        }

        public void End()
        {
            while (_states.Count > 0) _g.Restore(_states.Pop());      // 짝이 안 맞게 끝나도 다음 그리기에 변환/클리핑이 남지 않게
            _g = null;
        }

        public void Dispose()
        {
            foreach (Font f in _fonts.Values) f.Dispose();
            _fonts.Clear(); _fmt.Dispose();
            if (_bottleRes != null) { _bottleRes.Dispose(); _bottleRes = null; }
        }

        private static Color C(int argb) { return Color.FromArgb(argb); }
        private static RectangleF R(UiRect r) { return new RectangleF(r.X, r.Y, r.W, r.H); }

        private Font FontOf(float size, bool bold)
        {
            long key = ((long)Math.Round(size * 4)) << 1 | (bold ? 1L : 0L);
            Font f;
            if (!_fonts.TryGetValue(key, out f)) { f = new Font(FontName, Math.Max(5f, size) * 0.92f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); _fonts[key] = f; }
            return f;
        }

        private static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            if (rad <= 0.5f || r.Width < 2 * rad || r.Height < 2 * rad) { p.AddRectangle(r); return p; }
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ------------------------------------------------------------ 도형

        public void Fill(UiRect r, int argb, float radius = 0)
        {
            if (r.W <= 0 || r.H <= 0) return;
            using (SolidBrush b = new SolidBrush(C(argb)))
            {
                if (radius <= 0.5f) _g.FillRectangle(b, R(r));
                else using (GraphicsPath p = Round(R(r), radius)) _g.FillPath(b, p);
            }
        }

        public void Gradient(UiRect r, int topArgb, int bottomArgb, float radius = 0)
        {
            if (r.W <= 0 || r.H <= 0) return;
            RectangleF rf = R(r); rf.Inflate(0, 0.5f);
            using (LinearGradientBrush b = new LinearGradientBrush(rf, C(topArgb), C(bottomArgb), LinearGradientMode.Vertical))
            using (GraphicsPath p = Round(R(r), radius)) _g.FillPath(b, p);
        }

        public void Stroke(UiRect r, int argb, float width = 1, float radius = 0)
        {
            if (r.W <= 0 || r.H <= 0) return;
            RectangleF rf = R(r); rf.Inflate(-width / 2, -width / 2);
            using (Pen pen = new Pen(C(argb), width))
            using (GraphicsPath p = Round(rf, Math.Max(0, radius - width / 2))) _g.DrawPath(pen, p);
        }

        public void Panel(UiRect r, int accentArgb)
        {
            RectangleF rf = R(r);
            Color ac = C(accentArgb);
            // 그림자
            using (GraphicsPath sp = Round(new RectangleF(rf.X + 3, rf.Y + 5, rf.Width, rf.Height), 8))
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) _g.FillPath(sb, sp);
            using (GraphicsPath p = Round(rf, 8))
            {
                // 바탕: 어두운 청회색 세로 그라데이션
                using (LinearGradientBrush b = new LinearGradientBrush(rf, Color.FromArgb(248, 34, 40, 54), Color.FromArgb(250, 14, 17, 25), LinearGradientMode.Vertical)) _g.FillPath(b, p);
                // 위쪽 은은한 빛
                RectangleF top = new RectangleF(rf.X + 2, rf.Y + 2, rf.Width - 4, Math.Min(60, rf.Height * 0.3f));
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(top.X, top.Y - 0.5f, top.Width, top.Height + 1), Color.FromArgb(34, ac), Color.FromArgb(0, ac), LinearGradientMode.Vertical)) _g.FillRectangle(b, top);
                // 바깥 검은 테두리 + 금속 테두리
                using (Pen pen = new Pen(Color.FromArgb(255, 6, 8, 12), 3f)) _g.DrawPath(pen, p);
                using (Pen pen = new Pen(Color.FromArgb(235, Col.Dark(ac, 0.15f)), 2f)) _g.DrawPath(pen, p);
            }
            RectangleF m = rf; m.Inflate(-2.5f, -2.5f);
            using (GraphicsPath mp = Round(m, 6))
            using (Pen pen = new Pen(Color.FromArgb(215, ac), 1.2f)) _g.DrawPath(pen, mp);
            RectangleF inner = rf; inner.Inflate(-5, -5);
            using (Pen pen = new Pen(Color.FromArgb(46, 255, 255, 255), 1f)) _g.DrawRectangle(pen, inner.X, inner.Y, inner.Width, inner.Height);
            // 모서리 장식(작은 마름모)
            float d = 4.5f;
            PointF[] cs = { new PointF(rf.X + 6, rf.Y + 6), new PointF(rf.Right - 6, rf.Y + 6), new PointF(rf.X + 6, rf.Bottom - 6), new PointF(rf.Right - 6, rf.Bottom - 6) };
            using (SolidBrush gb = new SolidBrush(Color.FromArgb(255, Col.Light(ac, 0.35f))))
            using (Pen op = new Pen(Color.FromArgb(220, 20, 14, 6), 1f))
                foreach (PointF q in cs)
                {
                    PointF[] dm = { new PointF(q.X, q.Y - d), new PointF(q.X + d, q.Y), new PointF(q.X, q.Y + d), new PointF(q.X - d, q.Y) };
                    _g.FillPolygon(gb, dm); _g.DrawPolygon(op, dm);
                }
        }

        public void Line(float x1, float y1, float x2, float y2, int argb, float width = 1)
        {
            using (Pen pen = new Pen(C(argb), width)) _g.DrawLine(pen, x1, y1, x2, y2);
        }

        // ------------------------------------------------------------ 글자

        public void Measure(string s, UiTextStyle st, float maxWidth, out float width, out float height)
        {
            if (st.Wrap)
            {
                List<string> lines = UiTextMetrics.Wrap(s, st.Size, maxWidth);
                width = 0; foreach (string l in lines) width = Math.Max(width, UiTextMetrics.Width(l, st.Size));
                height = lines.Count * UiTextMetrics.LineHeight(st.Size);
            }
            else { width = UiTextMetrics.Width(s, st.Size); height = UiTextMetrics.LineHeight(st.Size); }
        }

        public void Text(string s, UiRect r, UiTextStyle st)
        {
            if (string.IsNullOrEmpty(s) || r.W <= 0 || r.H <= 0) return;
            Font f = FontOf(st.Size, st.Bold);
            _fmt.Alignment = st.Align == UiAlign.Left ? StringAlignment.Near : (st.Align == UiAlign.Center ? StringAlignment.Center : StringAlignment.Far);
            using (SolidBrush b = new SolidBrush(C(st.Argb)))
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(Math.Min(150, ((st.Argb >> 24) & 255)), 0, 0, 0)))
            {
                if (st.Wrap)
                {
                    float lh = UiTextMetrics.LineHeight(st.Size), y = r.Y;
                    foreach (string line in UiTextMetrics.Wrap(s, st.Size, r.W))
                    {
                        if (y + lh > r.Bottom + 0.5f) break;
                        RectangleF lr = new RectangleF(r.X, y, r.W, lh);
                        _g.DrawString(line, f, sh, new RectangleF(lr.X + 1, lr.Y + 1, lr.Width, lr.Height), _fmt);
                        _g.DrawString(line, f, b, lr, _fmt);
                        y += lh;
                    }
                }
                else
                {
                    float lh = UiTextMetrics.LineHeight(st.Size);
                    RectangleF lr = new RectangleF(r.X, r.Y + (r.H - lh) / 2, r.W, lh);
                    _g.DrawString(s, f, sh, new RectangleF(lr.X + 1, lr.Y + 1, lr.Width, lr.Height), _fmt);
                    _g.DrawString(s, f, b, lr, _fmt);
                }
            }
        }

        // ------------------------------------------------------------ 클리핑 / 확대

        public void PushClip(UiRect r)
        {
            _states.Push(_g.Save());
            _g.SetClip(new RectangleF(r.X, r.Y, Math.Max(0, r.W), Math.Max(0, r.H)), CombineMode.Intersect);
        }

        public void PopClip() { if (_states.Count > 0) _g.Restore(_states.Pop()); }

        public void PushScale(float scale, float cx, float cy)
        {
            _states.Push(_g.Save());
            _g.TranslateTransform(cx, cy); _g.ScaleTransform(scale, scale); _g.TranslateTransform(-cx, -cy);
        }

        public void PopScale() { if (_states.Count > 0) _g.Restore(_states.Pop()); }

        // ------------------------------------------------------------ 아이콘

        private static Color HueColor(uint id, float s, float v)
        {
            float h = (id * 137u % 360u);
            float c = v * s, x = c * (1 - Math.Abs((h / 60f) % 2 - 1)), m = v - c;
            float r, g, b;
            if (h < 60) { r = c; g = x; b = 0; } else if (h < 120) { r = x; g = c; b = 0; } else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; } else if (h < 300) { r = x; g = 0; b = c; } else { r = c; g = 0; b = x; }
            return Color.FromArgb(255, (int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
        }

        public void Icon(UiIconKind kind, uint id, UiRect r, int grade)
        {
            if (r.W < 2 || r.H < 2) return;
            RectangleF rf = R(r);
            if (kind == UiIconKind.ButtonFace) { ButtonArt.Draw(_g, rf, (int)id); return; }                                                                                             // 단추 바탕 그림
            if (kind == UiIconKind.Glyph) { GlyphArt.Draw(_g, rf, (int)id); return; }                                                                                                    // 글자 앞 작은 아이콘
            if (kind == UiIconKind.WindowFrame) { WindowFrameArt.Draw(_g, rf, (int)id); return; }                                                                                  // 창 공통 틀 그림
            if (kind == UiIconKind.DockFrame && id >= 20 && id <= 25)
            {
                Bitmap frame = DockArt.Get(kind, id);
                if (frame != null) { var oldMode = _g.InterpolationMode; try { _g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; _g.DrawImage(frame, rf); } finally { _g.InterpolationMode = oldMode; } }
                return; // UiDock already draws a fallback beneath the artwork.
            }
            if (kind == UiIconKind.DockFrame) { if (id == 1) DockFrameArt.DrawTrack(_g, rf); else DockFrameArt.Draw(_g, rf); return; }                           // 창 단추 판의 틀 그림
            if (id == DockArt.Id || id == DockArt.WorldMapId || id == DockArt.GuildId || id == DockArt.MenuId || (id == 0 && (kind == UiIconKind.Growth || kind == UiIconKind.Enhance)))                                                                                                         // 독 단추: 그림 파일이 있으면 그것을, 없으면 코드로 그린 아이콘을 쓴다
            {
                Bitmap art = DockArt.Get(kind, id);
                if (art != null)
                {
                    System.Drawing.Drawing2D.InterpolationMode old = _g.InterpolationMode;
                    _g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    _g.DrawImage(art, rf);
                    _g.InterpolationMode = old;
                    return;
                }
                id = 0;
            }
            if (DockIcons.Handles(kind, id)) { new DockIcons(_g).Draw(kind, rf, grade, id); return; }       // 독 단추 아이콘(영웅/가방/스킬/판다/우편/상점/설정/관리)
            switch (kind)
            {
                case UiIconKind.Item: DrawItem(rf, id); break;
                case UiIconKind.Skill: DrawSkill(rf, id); break;
                case UiIconKind.Currency: DrawCurrency(rf, id); break;
                case UiIconKind.Coin: DrawCurrency(rf, 1); break;
                case UiIconKind.Mail: DrawMail(rf, false); break;
                case UiIconKind.MailOpen: DrawMail(rf, true); break;
                case UiIconKind.Gift: DrawGift(rf); break;
                case UiIconKind.Bag: DrawBag(rf); break;
                case UiIconKind.Shop: DrawShop(rf); break;
                case UiIconKind.Gear: DrawGear(rf); break;
                case UiIconKind.Book: DrawBook(rf); break;
                case UiIconKind.Hero: DrawHero(rf, id); break;
                case UiIconKind.Pet: DrawPet(rf, id, grade); break;
                case UiIconKind.Rank: DrawRank(rf, (int)id); break;
            }
        }

        /// <summary>계급 휘장(id = 계급 번호): Assets/rankicons 의 64px 그림을 쓰고, 그림 파일이 없으면 번호가 적힌 둥근 판으로 대신한다.</summary>
        private void DrawRank(RectangleF r, int rank)
        {
            RectangleF s = Sq(r);
            int kind, n; GameViewer.Core.Logic.RankShape.Of(rank, out kind, out n);
            Bitmap art = RankIcons.Get(kind, n, false);
            if (art != null)
            {
                System.Drawing.Drawing2D.InterpolationMode old = _g.InterpolationMode;
                _g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                _g.DrawImage(art, s);
                _g.InterpolationMode = old;
                return;
            }
            using (SolidBrush b = new SolidBrush(Color.FromArgb(230, 20, 22, 28))) _g.FillEllipse(b, s.X + s.Width * 0.06f, s.Y + s.Height * 0.06f, s.Width * 0.88f, s.Height * 0.88f);
            using (Pen pn = new Pen(Color.FromArgb(255, 226, 232, 240), Math.Max(1.2f, s.Width * 0.05f))) _g.DrawEllipse(pn, s.X + s.Width * 0.06f, s.Y + s.Height * 0.06f, s.Width * 0.88f, s.Height * 0.88f);
            Text(rank.ToString(System.Globalization.CultureInfo.InvariantCulture), new UiRect(s.X, s.Y, s.Width, s.Height), new UiTextStyle(Math.Max(9f, s.Height * 0.42f), unchecked((int)0xFFFFE08A), UiAlign.Center, true));
        }

        /// <summary>
        /// 판다 얼굴 초상(id = 단계 1~5, grade 1 = 잠김/미보유). 단계마다 털 색과 무늬 색이 다르고 4단계는 리본, 5단계는 왕관을 쓴다.
        /// 둥근 얼굴 + 귀 + 눈 무늬 + 눈(하이라이트) + 코/입 + 볼터치, 뒤에는 단계 색의 은은한 빛.
        /// </summary>
        private void DrawPet(RectangleF r, uint tier, int grade)
        {
            if (tier < 1 || tier > 5) tier = 1;
            Bitmap art = PetIcons.Get(tier);                    // Assets/petticons 의 단계 카드 그림이 있으면 그것을, 없으면 아래의 생성 그림
            if (art != null) { DrawPetArt(r, art, grade); return; }
            Color[] fur = { Color.FromArgb(252, 252, 248), Color.FromArgb(242, 224, 192), Color.FromArgb(208, 228, 255), Color.FromArgb(255, 220, 234), Color.FromArgb(255, 238, 168) };
            Color[] patch = { Color.FromArgb(30, 30, 36), Color.FromArgb(104, 66, 38), Color.FromArgb(36, 58, 112), Color.FromArgb(120, 48, 82), Color.FromArgb(112, 80, 22) };
            Color[] glowC = { Color.FromArgb(127, 200, 160), Color.FromArgb(200, 154, 106), Color.FromArgb(106, 168, 240), Color.FromArgb(240, 140, 184), Color.FromArgb(242, 201, 76) };
            Color f = fur[tier - 1], p = patch[tier - 1], gc = glowC[tier - 1];
            float s = Math.Min(r.Width, r.Height);
            RectangleF a = new RectangleF(r.X + (r.Width - s) / 2f, r.Y + (r.Height - s) / 2f, s, s);
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(a.X, a.Y, a.Width, a.Height);
                using (PathGradientBrush pb = new PathGradientBrush(gp))
                {
                    pb.CenterColor = Color.FromArgb(grade == 1 ? 40 : 120, gc);
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, gc) };
                    _g.FillPath(pb, gp);
                }
            }
            // 귀
            float er = s * 0.17f;
            using (SolidBrush pb = new SolidBrush(p))
            {
                _g.FillEllipse(pb, a.X + s * 0.14f, a.Y + s * 0.14f, er * 2f, er * 2f);
                _g.FillEllipse(pb, a.X + s * 0.86f - er * 2f, a.Y + s * 0.14f, er * 2f, er * 2f);
            }
            using (SolidBrush ib = new SolidBrush(Color.FromArgb(120, 255, 190, 200)))
            {
                _g.FillEllipse(ib, a.X + s * 0.14f + er * 0.55f, a.Y + s * 0.14f + er * 0.55f, er * 0.9f, er * 0.9f);
                _g.FillEllipse(ib, a.X + s * 0.86f - er * 2f + er * 0.55f, a.Y + s * 0.14f + er * 0.55f, er * 0.9f, er * 0.9f);
            }
            // 얼굴
            RectangleF face = new RectangleF(a.X + s * 0.1f, a.Y + s * 0.2f, s * 0.8f, s * 0.7f);
            using (LinearGradientBrush fb = new LinearGradientBrush(new RectangleF(face.X, face.Y - 0.5f, face.Width, face.Height + 1f), Col.Light(f, 0.05f), Col.Dark(f, 0.14f), LinearGradientMode.Vertical)) _g.FillEllipse(fb, face);
            using (Pen pen = new Pen(Color.FromArgb(150, Col.Dark(f, 0.45f)), Math.Max(1f, s * 0.025f))) _g.DrawEllipse(pen, face);
            // 눈 무늬(바깥으로 기울인 타원)
            for (int side = 0; side < 2; ++side)
            {
                float cx = a.X + s * (side == 0 ? 0.34f : 0.66f), cy = a.Y + s * 0.52f;
                GfxState gs = _g.Save();
                _g.TranslateTransform(cx, cy); _g.RotateTransform(side == 0 ? -22f : 22f);
                using (SolidBrush pb = new SolidBrush(p)) _g.FillEllipse(pb, -s * 0.1f, -s * 0.135f, s * 0.2f, s * 0.27f);
                _g.Restore(gs);
                float ex = a.X + s * (side == 0 ? 0.345f : 0.655f);
                using (SolidBrush eb = new SolidBrush(Color.White)) _g.FillEllipse(eb, ex - s * 0.04f, cy - s * 0.045f, s * 0.08f, s * 0.09f);
                using (SolidBrush eb = new SolidBrush(Color.FromArgb(grade == 1 ? 90 : 255, 20, 20, 28))) _g.FillEllipse(eb, ex - s * 0.025f, cy - s * 0.03f, s * 0.05f, s * 0.06f);
            }
            // 코, 입, 볼터치
            using (SolidBrush nb = new SolidBrush(Color.FromArgb(235, 30, 28, 34))) _g.FillEllipse(nb, a.X + s * 0.455f, a.Y + s * 0.6f, s * 0.09f, s * 0.062f);
            using (Pen mp = new Pen(Color.FromArgb(200, 40, 34, 40), Math.Max(1f, s * 0.02f)))
            {
                _g.DrawLine(mp, a.X + s * 0.5f, a.Y + s * 0.662f, a.X + s * 0.5f, a.Y + s * 0.7f);
                _g.DrawArc(mp, a.X + s * 0.4f, a.Y + s * 0.66f, s * 0.1f, s * 0.07f, 0f, 160f);
                _g.DrawArc(mp, a.X + s * 0.5f, a.Y + s * 0.66f, s * 0.1f, s * 0.07f, 20f, 160f);
            }
            using (SolidBrush cb = new SolidBrush(Color.FromArgb(90, 255, 120, 140)))
            {
                _g.FillEllipse(cb, a.X + s * 0.2f, a.Y + s * 0.64f, s * 0.12f, s * 0.07f);
                _g.FillEllipse(cb, a.X + s * 0.68f, a.Y + s * 0.64f, s * 0.12f, s * 0.07f);
            }
            Gloss(face, 0.2f, 0.06f, 0.4f, 0.22f);
            if (tier == 4)
            {
                Color ribbon = Color.FromArgb(240, 120, 170);
                PointF c0 = new PointF(a.X + s * 0.62f, a.Y + s * 0.2f);
                using (SolidBrush rb = new SolidBrush(ribbon))
                {
                    _g.FillPolygon(rb, new PointF[] { c0, new PointF(c0.X + s * 0.17f, c0.Y - s * 0.09f), new PointF(c0.X + s * 0.17f, c0.Y + s * 0.09f) });
                    _g.FillPolygon(rb, new PointF[] { c0, new PointF(c0.X - s * 0.17f, c0.Y - s * 0.09f), new PointF(c0.X - s * 0.17f, c0.Y + s * 0.09f) });
                    _g.FillEllipse(rb, c0.X - s * 0.04f, c0.Y - s * 0.04f, s * 0.08f, s * 0.08f);
                }
            }
            else if (tier == 5)
            {
                Color gold = Color.FromArgb(246, 200, 70);
                PointF[] cr = { new PointF(a.X + s * 0.3f, a.Y + s * 0.2f), new PointF(a.X + s * 0.3f, a.Y + s * 0.02f), new PointF(a.X + s * 0.4f, a.Y + s * 0.12f), new PointF(a.X + s * 0.5f, a.Y - s * 0.02f), new PointF(a.X + s * 0.6f, a.Y + s * 0.12f), new PointF(a.X + s * 0.7f, a.Y + s * 0.02f), new PointF(a.X + s * 0.7f, a.Y + s * 0.2f) };
                using (LinearGradientBrush gb = new LinearGradientBrush(new RectangleF(a.X + s * 0.3f, a.Y - s * 0.02f, s * 0.4f, s * 0.24f), Col.Light(gold, 0.4f), Col.Dark(gold, 0.2f), LinearGradientMode.Vertical)) _g.FillPolygon(gb, cr);
                using (Pen cp = new Pen(Color.FromArgb(220, 120, 80, 10), Math.Max(1f, s * 0.02f))) _g.DrawPolygon(cp, cr);
                using (SolidBrush jb = new SolidBrush(Color.FromArgb(230, 230, 60, 70))) _g.FillEllipse(jb, a.X + s * 0.47f, a.Y + s * 0.11f, s * 0.06f, s * 0.06f);
            }
            if (grade == 1)
            {
                using (SolidBrush db = new SolidBrush(Color.FromArgb(150, 10, 12, 18))) _g.FillEllipse(db, a.X + s * 0.04f, a.Y + s * 0.08f, s * 0.92f, s * 0.86f);
                float lw = s * 0.26f, lh = s * 0.2f, lx = a.X + (s - lw) / 2f, ly = a.Y + s * 0.5f;
                using (Pen sp = new Pen(Color.FromArgb(235, 214, 214, 222), Math.Max(1.5f, s * 0.04f))) _g.DrawArc(sp, lx + lw * 0.2f, ly - lh * 0.75f, lw * 0.6f, lh * 1.1f, 180f, 180f);
                using (SolidBrush lb = new SolidBrush(Color.FromArgb(240, 214, 190, 90))) _g.FillRectangle(lb, lx, ly, lw, lh);
                using (SolidBrush kb = new SolidBrush(Color.FromArgb(220, 60, 46, 14))) _g.FillEllipse(kb, lx + lw * 0.42f, ly + lh * 0.25f, lw * 0.16f, lh * 0.3f);
            }
        }

        private static ImageAttributes _lockedPet;

        /// <summary>미보유(잠김) 판다 카드: 색을 빼고 어둡게 한 그림 위에 자물쇠.</summary>
        private void DrawPetArt(RectangleF r, Bitmap art, int grade)
        {
            float s = Math.Min(r.Width, r.Height);
            RectangleF a = new RectangleF(r.X + (r.Width - s) / 2f, r.Y + (r.Height - s) / 2f, s, s);
            InterpolationMode old = _g.InterpolationMode;
            _g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (grade == 1)
            {
                if (_lockedPet == null)
                {
                    const float dark = 0.5f, gray = 0.75f;                       // 밝기 50%, 채도 25%
                    float[] w = { 0.30f, 0.59f, 0.11f };
                    ColorMatrix m = new ColorMatrix();
                    for (int i = 0; i < 3; ++i)
                        for (int j = 0; j < 3; ++j) m[i, j] = dark * ((i == j ? 1f - gray : 0f) + gray * w[i]);
                    m[3, 3] = 1f; m[4, 4] = 1f;
                    ImageAttributes ia = new ImageAttributes();
                    GfxAttr.SetColorMatrix(ia, m);
                    _lockedPet = ia;
                }
                _g.DrawImage(art, a, new RectangleF(0, 0, art.Width, art.Height), GraphicsUnit.Pixel, _lockedPet);
                float lw = s * 0.28f, lh = s * 0.22f, lx = a.X + (s - lw) / 2f, ly = a.Y + s * 0.46f;
                using (SolidBrush sh = new SolidBrush(Color.FromArgb(120, 6, 8, 14))) _g.FillEllipse(sh, a.X + s * 0.28f, a.Y + s * 0.24f, s * 0.44f, s * 0.44f);
                using (Pen sp = new Pen(Color.FromArgb(240, 214, 214, 222), Math.Max(1.5f, s * 0.045f))) _g.DrawArc(sp, lx + lw * 0.2f, ly - lh * 0.8f, lw * 0.6f, lh * 1.2f, 180f, 180f);
                using (SolidBrush lb = new SolidBrush(Color.FromArgb(245, 222, 190, 90))) _g.FillRectangle(lb, lx, ly, lw, lh);
                using (SolidBrush kb = new SolidBrush(Color.FromArgb(225, 60, 46, 14))) _g.FillEllipse(kb, lx + lw * 0.42f, ly + lh * 0.25f, lw * 0.16f, lh * 0.3f);
            }
            else _g.DrawImage(art, a);
            _g.InterpolationMode = old;
        }

        private static PointF P(RectangleF r, float fx, float fy) { return new PointF(r.X + r.Width * fx, r.Y + r.Height * fy); }

        private void Poly(RectangleF r, Color a, Color b2, params float[] xy)
        {
            PointF[] pts = new PointF[xy.Length / 2];
            for (int i = 0; i < pts.Length; ++i) pts[i] = P(r, xy[i * 2], xy[i * 2 + 1]);
            RectangleF bb = new RectangleF(r.X, r.Y - 0.5f, r.Width, r.Height + 1);
            using (LinearGradientBrush br = new LinearGradientBrush(bb, a, b2, LinearGradientMode.Vertical)) _g.FillPolygon(br, pts);
            using (Pen pen = new Pen(Color.FromArgb(200, 14, 12, 18), 1.2f)) _g.DrawPolygon(pen, pts);
        }

        private void Gloss(RectangleF r, float fx, float fy, float fw, float fh)
        {
            using (SolidBrush hl = new SolidBrush(Color.FromArgb(90, 255, 255, 255)))
                _g.FillEllipse(hl, r.X + r.Width * fx, r.Y + r.Height * fy, r.Width * fw, r.Height * fh);
        }

        private void Orb(RectangleF r, Color baseC, float fx, float fy, float fw, float fh)
        {
            RectangleF o = new RectangleF(r.X + r.Width * fx, r.Y + r.Height * fy, r.Width * fw, r.Height * fh);
            using (LinearGradientBrush br = new LinearGradientBrush(new RectangleF(o.X, o.Y - 0.5f, o.Width, o.Height + 1), Col.Light(baseC, 0.45f), Col.Dark(baseC, 0.35f), LinearGradientMode.Vertical)) _g.FillEllipse(br, o);
            using (Pen pen = new Pen(Color.FromArgb(210, Col.Dark(baseC, 0.6f)), 1.2f)) _g.DrawEllipse(pen, o);
            Gloss(o, 0.18f, 0.1f, 0.42f, 0.3f);
        }

        private void DrawItem(RectangleF r, uint id)
        {
            RectangleF a = r; a.Inflate(-r.Width * 0.06f, -r.Height * 0.06f);       // 그리기 영역(1.0 = a 전체)
            Bitmap art = ItemIcons.Get(id);                                          // 그림 파일이 있는 아이템(강화석, 승급 조각)은 그 그림으로
            if (art != null)
            {
                System.Drawing.Drawing2D.InterpolationMode old = _g.InterpolationMode;
                _g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                float side = Math.Min(r.Width, r.Height);
                _g.DrawImage(art, new RectangleF(r.X + (r.Width - side) / 2f, r.Y + (r.Height - side) / 2f, side, side));
                _g.InterpolationMode = old;
                return;
            }
            Color red = Color.FromArgb(255, 220, 60, 70), blue = Color.FromArgb(255, 70, 120, 235), gold = Color.FromArgb(255, 235, 190, 70);
            Color steel = Color.FromArgb(255, 190, 200, 214), wood = Color.FromArgb(255, 150, 100, 55);
            switch (id)
            {
                case 1001: case 1003: case 1002: case 1005: DrawBottle(a, id); return;
                case 1004: DrawScroll(a); return;
                case 1201:
                    if (_bottleRes == null) _bottleRes = new Resources();
                    CapsuleArt.Draw(_g, _bottleRes, a.X + a.Width / 2f, a.Y + a.Height / 2f, Math.Min(a.Width, a.Height) * 0.44f, Environment.TickCount); return;
                case 1101: case 1102:
                    if (_bottleRes == null) _bottleRes = new Resources();
                    ExpPotionArt.Draw(_g, _bottleRes, id, a.X + a.Width / 2f, a.Y + a.Height / 2f, Math.Min(a.Width, a.Height) * 0.47f, Environment.TickCount); return;
                case 2001:
                    if (_bottleRes == null) _bottleRes = new Resources();
                    ItemArt.Sword(_g, _bottleRes, a.X + a.Width / 2f, a.Y + a.Height / 2f, Math.Min(a.Width, a.Height) * 0.46f, Environment.TickCount); return;
                case 2002: DrawBow(a, wood); return;
                case 2003: DrawRobe(a, Color.FromArgb(255, 110, 100, 220)); return;
                case 2004: DrawCrown(a, gold); return;
                case 3001: DrawTooth(a); return;
                case 3002: DrawOre(a); return;
                case 3003: DrawGem(a, Color.FromArgb(255, 80, 170, 255)); return;
                case 4001: DrawKey(a, gold); return;
                case 5001: case 5002:
                    if (_bottleRes == null) _bottleRes = new Resources();
                    BambooArt.Draw(_g, _bottleRes, id, a.X + a.Width / 2f, a.Y + a.Height / 2f, Math.Min(a.Width, a.Height) * 0.46f, Environment.TickCount); return;
            }
            DrawGeneric(a, id);
        }

        private Resources _bottleRes;

        /// <summary>물약 칸 그림. 화면 아래 물약 칸/바닥 아이템과 같은 병(BarArt.Bottle)을 써서 어디서나 똑같이 보인다. 체력은 붉은 액체+하트, 마나는 푸른 액체+별, 고급은 금색 마개.</summary>
        private void DrawBottle(RectangleF a, uint id)
        {
            bool hp = id == 1001 || id == 1003, grand = id == 1003 || id == 1005;
            if (_bottleRes == null) _bottleRes = new Resources();
            float h = Math.Min(a.Height * 0.96f, a.Width * 1.25f), w = h * 0.8f;
            Color liquid = hp ? Color.FromArgb(232, 70, 80) : Color.FromArgb(86, 132, 244);
            BarArt.Bottle(_g, _bottleRes, a.X + (a.Width - w) / 2f, a.Y + (a.Height - h) / 2f, w, h, liquid, grand, hp);
        }

        private void DrawScroll(RectangleF a)
        {
            float W = a.Width, H = a.Height, X = a.X, Y = a.Y;
            RectangleF sheet = new RectangleF(X + W * 0.2f, Y + H * 0.16f, W * 0.6f, H * 0.68f);
            // 바닥 그림자
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) _g.FillEllipse(sb, X + W * 0.16f, Y + H * 0.9f, W * 0.68f, H * 0.07f);
            // 양피지: 가로로 어두워지는 가장자리 + 세로 그라데이션 2겹, 오래된 얼룩
            using (LinearGradientBrush br = new LinearGradientBrush(new RectangleF(sheet.X, sheet.Y, sheet.Width, sheet.Height), Color.FromArgb(255, 252, 242, 208), Color.FromArgb(255, 208, 178, 120), LinearGradientMode.Vertical)) _g.FillRectangle(br, sheet);
            using (LinearGradientBrush sh = new LinearGradientBrush(new RectangleF(sheet.X, sheet.Y, sheet.Width, sheet.Height), Color.FromArgb(90, 120, 80, 30), Color.FromArgb(0, 120, 80, 30), LinearGradientMode.Horizontal)) _g.FillRectangle(sh, sheet.X, sheet.Y, sheet.Width * 0.22f, sheet.Height);
            using (LinearGradientBrush sh = new LinearGradientBrush(new RectangleF(sheet.Right - sheet.Width * 0.22f, sheet.Y, sheet.Width * 0.22f + 1f, sheet.Height), Color.FromArgb(0, 120, 80, 30), Color.FromArgb(90, 120, 80, 30), LinearGradientMode.Horizontal)) _g.FillRectangle(sh, sheet.Right - sheet.Width * 0.22f, sheet.Y, sheet.Width * 0.22f, sheet.Height);
            using (SolidBrush st = new SolidBrush(Color.FromArgb(40, 150, 100, 40)))
            {
                _g.FillEllipse(st, sheet.X + sheet.Width * 0.6f, sheet.Y + sheet.Height * 0.62f, sheet.Width * 0.3f, sheet.Height * 0.2f);
                _g.FillEllipse(st, sheet.X + sheet.Width * 0.06f, sheet.Y + sheet.Height * 0.14f, sheet.Width * 0.22f, sheet.Height * 0.14f);
            }
            using (Pen pen = new Pen(Color.FromArgb(230, 84, 56, 26), 1.3f)) _g.DrawRectangle(pen, sheet.X, sheet.Y, sheet.Width, sheet.Height);
            // 말린 부분 아래의 그림자
            using (LinearGradientBrush cs = new LinearGradientBrush(new RectangleF(sheet.X, sheet.Y, sheet.Width, sheet.Height * 0.12f + 1f), Color.FromArgb(120, 60, 36, 10), Color.FromArgb(0, 60, 36, 10), LinearGradientMode.Vertical)) _g.FillRectangle(cs, sheet.X + 1f, sheet.Y + 1f, sheet.Width - 1f, sheet.Height * 0.12f);
            using (LinearGradientBrush cs = new LinearGradientBrush(new RectangleF(sheet.X, sheet.Bottom - sheet.Height * 0.12f, sheet.Width, sheet.Height * 0.12f + 1f), Color.FromArgb(0, 60, 36, 10), Color.FromArgb(120, 60, 36, 10), LinearGradientMode.Vertical)) _g.FillRectangle(cs, sheet.X + 1f, sheet.Bottom - sheet.Height * 0.12f, sheet.Width - 1f, sheet.Height * 0.12f);

            // 귀환 마법진: 번지는 청록 빛 + 이중 고리 + 육망성 + 중심 점
            float cx = X + W * 0.5f, cy = Y + H * 0.47f, r = W * 0.19f;
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(cx - r * 1.5f, cy - r * 1.5f, r * 3f, r * 3f);
                using (PathGradientBrush pb = new PathGradientBrush(gp))
                {
                    pb.CenterColor = Color.FromArgb(150, 90, 235, 205);
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, 90, 235, 205) };
                    _g.FillPath(pb, gp);
                }
            }
            Color ink = Color.FromArgb(255, 20, 120, 112), glow = Color.FromArgb(255, 150, 255, 226);
            using (Pen pen = new Pen(Color.FromArgb(230, 10, 70, 70), 2.6f)) { _g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2); }
            using (Pen pen = new Pen(ink, 1.5f)) { _g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2); _g.DrawEllipse(pen, cx - r * 0.74f, cy - r * 0.74f, r * 1.48f, r * 1.48f); }
            PointF[] t1 = new PointF[3], t2 = new PointF[3];
            for (int i = 0; i < 3; ++i)
            {
                double a1 = -Math.PI / 2 + i * 2 * Math.PI / 3, a2 = Math.PI / 2 + i * 2 * Math.PI / 3;
                t1[i] = new PointF(cx + (float)Math.Cos(a1) * r * 0.74f, cy + (float)Math.Sin(a1) * r * 0.74f);
                t2[i] = new PointF(cx + (float)Math.Cos(a2) * r * 0.74f, cy + (float)Math.Sin(a2) * r * 0.74f);
            }
            using (Pen pen = new Pen(ink, 1.3f) { LineJoin = LineJoin.Round }) { _g.DrawPolygon(pen, t1); _g.DrawPolygon(pen, t2); }
            for (int i = 0; i < 8; ++i)         // 바깥 고리의 룬 눈금
            {
                double an = i * Math.PI / 4;
                using (Pen pen = new Pen(ink, 1.2f)) _g.DrawLine(pen, cx + (float)Math.Cos(an) * r * 1.0f, cy + (float)Math.Sin(an) * r * 1.0f, cx + (float)Math.Cos(an) * r * 1.22f, cy + (float)Math.Sin(an) * r * 1.22f);
            }
            using (SolidBrush gb = new SolidBrush(glow)) _g.FillEllipse(gb, cx - r * 0.2f, cy - r * 0.2f, r * 0.4f, r * 0.4f);
            using (Pen pen = new Pen(Color.FromArgb(230, 10, 80, 76), 1f)) _g.DrawEllipse(pen, cx - r * 0.2f, cy - r * 0.2f, r * 0.4f, r * 0.4f);
            // 글줄(희미하게)
            using (Pen pen = new Pen(Color.FromArgb(120, 130, 84, 40), 1.1f))
            {
                _g.DrawLine(pen, sheet.X + sheet.Width * 0.22f, sheet.Y + sheet.Height * 0.2f, sheet.Right - sheet.Width * 0.22f, sheet.Y + sheet.Height * 0.2f);
                _g.DrawLine(pen, sheet.X + sheet.Width * 0.3f, sheet.Y + sheet.Height * 0.27f, sheet.Right - sheet.Width * 0.3f, sheet.Y + sheet.Height * 0.27f);
                _g.DrawLine(pen, sheet.X + sheet.Width * 0.28f, sheet.Y + sheet.Height * 0.8f, sheet.Right - sheet.Width * 0.28f, sheet.Y + sheet.Height * 0.8f);
            }
            // 붉은 리본과 밀랍 인장(아래쪽)
            float sx = cx, sy = Y + H * 0.73f, sr = W * 0.075f;
            using (SolidBrush rb = new SolidBrush(Color.FromArgb(255, 176, 36, 44)))
            {
                _g.FillPolygon(rb, new PointF[] { new PointF(sx - sr * 0.3f, sy), new PointF(sx - sr * 1.6f, sy + sr * 2.4f), new PointF(sx - sr * 0.8f, sy + sr * 2.0f), new PointF(sx - sr * 0.2f, sy + sr * 2.6f) });
                _g.FillPolygon(rb, new PointF[] { new PointF(sx + sr * 0.3f, sy), new PointF(sx + sr * 1.6f, sy + sr * 2.4f), new PointF(sx + sr * 0.8f, sy + sr * 2.0f), new PointF(sx + sr * 0.2f, sy + sr * 2.6f) });
            }
            using (LinearGradientBrush wb = new LinearGradientBrush(new RectangleF(sx - sr, sy - sr, sr * 2, sr * 2 + 1f), Color.FromArgb(255, 236, 84, 80), Color.FromArgb(255, 130, 20, 32), LinearGradientMode.Vertical)) _g.FillEllipse(wb, sx - sr, sy - sr, sr * 2, sr * 2);
            using (Pen pen = new Pen(Color.FromArgb(235, 70, 8, 16), 1.2f)) _g.DrawEllipse(pen, sx - sr, sy - sr, sr * 2, sr * 2);
            using (Pen pen = new Pen(Color.FromArgb(200, 255, 190, 170), 1f)) _g.DrawEllipse(pen, sx - sr * 0.55f, sy - sr * 0.55f, sr * 1.1f, sr * 1.1f);
            using (SolidBrush hb = new SolidBrush(Color.FromArgb(130, 255, 255, 255))) _g.FillEllipse(hb, sx - sr * 0.6f, sy - sr * 0.75f, sr * 0.7f, sr * 0.5f);

            // 위/아래 나무 축과 금색 마개
            for (int k = 0; k < 2; ++k)
            {
                float ry = k == 0 ? Y + H * 0.07f : Y + H * 0.82f, rh = H * 0.11f;
                RectangleF rod = new RectangleF(X + W * 0.14f, ry, W * 0.72f, rh);
                using (LinearGradientBrush rb = new LinearGradientBrush(new RectangleF(rod.X, rod.Y, rod.Width, rod.Height + 1f), Color.FromArgb(255, 206, 140, 84), Color.FromArgb(255, 98, 58, 30), LinearGradientMode.Vertical)) _g.FillRectangle(rb, rod);
                using (Pen pen = new Pen(Color.FromArgb(235, 40, 22, 8), 1.2f)) _g.DrawRectangle(pen, rod.X, rod.Y, rod.Width, rod.Height);
                using (Pen pen = new Pen(Color.FromArgb(120, 255, 230, 180), 1f)) _g.DrawLine(pen, rod.X + 2f, rod.Y + rod.Height * 0.28f, rod.Right - 2f, rod.Y + rod.Height * 0.28f);
                for (int c = 0; c < 2; ++c)
                {
                    float ex = c == 0 ? rod.X - W * 0.04f : rod.Right - W * 0.04f;
                    RectangleF cap = new RectangleF(ex, ry - H * 0.015f, W * 0.08f, rh + H * 0.03f);
                    using (LinearGradientBrush gb = new LinearGradientBrush(new RectangleF(cap.X, cap.Y, cap.Width, cap.Height + 1f), Color.FromArgb(255, 255, 236, 140), Color.FromArgb(255, 170, 112, 28), LinearGradientMode.Vertical)) _g.FillEllipse(gb, cap);
                    using (Pen pen = new Pen(Color.FromArgb(235, 70, 44, 8), 1.1f)) _g.DrawEllipse(pen, cap);
                }
            }
            // 반짝임
            using (Pen pen = new Pen(Color.FromArgb(240, 220, 255, 240), 1.4f))
            {
                float qx = X + W * 0.84f, qy = Y + H * 0.34f, u = W * 0.07f;
                _g.DrawLine(pen, qx - u, qy, qx + u, qy); _g.DrawLine(pen, qx, qy - u, qx, qy + u);
                float q2x = X + W * 0.15f, q2y = Y + H * 0.6f, u2 = W * 0.045f;
                _g.DrawLine(pen, q2x - u2, q2y, q2x + u2, q2y); _g.DrawLine(pen, q2x, q2y - u2, q2x, q2y + u2);
            }
        }

        private void DrawSword(RectangleF a, Color steel)
        {
            Poly(a, Col.Light(steel, 0.4f), Col.Dark(steel, 0.25f), 0.78f, 0.04f, 0.9f, 0.16f, 0.36f, 0.68f, 0.26f, 0.58f);        // 칼날
            Poly(a, Color.FromArgb(255, 235, 190, 70), Color.FromArgb(255, 160, 110, 30), 0.2f, 0.6f, 0.4f, 0.8f, 0.34f, 0.88f, 0.12f, 0.68f);   // 가드
            Poly(a, Color.FromArgb(255, 130, 80, 45), Color.FromArgb(255, 80, 48, 25), 0.2f, 0.82f, 0.28f, 0.74f, 0.4f, 0.86f, 0.32f, 0.94f);    // 손잡이
            using (Pen pen = new Pen(Color.FromArgb(150, 255, 255, 255), 1.2f)) _g.DrawLine(pen, a.X + a.Width * 0.76f, a.Y + a.Height * 0.12f, a.X + a.Width * 0.38f, a.Y + a.Height * 0.62f);
        }

        private void DrawBow(RectangleF a, Color wood)
        {
            using (Pen pen = new Pen(Color.FromArgb(255, Col.Light(wood, 0.1f)), Math.Max(2.5f, a.Width * 0.09f))) _g.DrawArc(pen, a.X + a.Width * 0.02f, a.Y + a.Height * 0.04f, a.Width * 0.7f, a.Height * 0.92f, -80, 160);
            using (Pen pen = new Pen(Color.FromArgb(240, 235, 235, 220), 1.2f)) _g.DrawLine(pen, a.X + a.Width * 0.40f, a.Y + a.Height * 0.07f, a.X + a.Width * 0.40f, a.Y + a.Height * 0.93f);
            using (Pen pen = new Pen(Color.FromArgb(255, 200, 200, 210), 1.6f)) _g.DrawLine(pen, a.X + a.Width * 0.40f, a.Y + a.Height * 0.5f, a.X + a.Width * 0.96f, a.Y + a.Height * 0.5f);
            Poly(a, Color.FromArgb(255, 230, 235, 245), Color.FromArgb(255, 150, 160, 175), 0.98f, 0.5f, 0.86f, 0.42f, 0.86f, 0.58f);
            Poly(a, Color.FromArgb(255, 230, 90, 80), Color.FromArgb(255, 160, 50, 50), 0.40f, 0.5f, 0.5f, 0.42f, 0.5f, 0.58f);
        }

        private void DrawRobe(RectangleF a, Color c0)
        {
            Poly(a, Col.Light(c0, 0.3f), Col.Dark(c0, 0.4f), 0.34f, 0.08f, 0.66f, 0.08f, 0.92f, 0.34f, 0.8f, 0.5f, 0.76f, 0.94f, 0.24f, 0.94f, 0.2f, 0.5f, 0.08f, 0.34f);
            using (Pen pen = new Pen(Color.FromArgb(230, 240, 210, 100), 1.6f)) { _g.DrawLine(pen, a.X + a.Width * 0.5f, a.Y + a.Height * 0.16f, a.X + a.Width * 0.5f, a.Y + a.Height * 0.94f); _g.DrawLine(pen, a.X + a.Width * 0.36f, a.Y + a.Height * 0.08f, a.X + a.Width * 0.5f, a.Y + a.Height * 0.22f); _g.DrawLine(pen, a.X + a.Width * 0.64f, a.Y + a.Height * 0.08f, a.X + a.Width * 0.5f, a.Y + a.Height * 0.22f); }
            Orb(a, Color.FromArgb(255, 120, 220, 255), 0.42f, 0.4f, 0.16f, 0.16f);
        }

        private void DrawCrown(RectangleF a, Color gold)
        {
            Poly(a, Col.Light(gold, 0.35f), Col.Dark(gold, 0.3f), 0.08f, 0.82f, 0.08f, 0.3f, 0.3f, 0.52f, 0.5f, 0.16f, 0.7f, 0.52f, 0.92f, 0.3f, 0.92f, 0.82f);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 190, 130, 40))) _g.FillRectangle(b, a.X + a.Width * 0.08f, a.Y + a.Height * 0.7f, a.Width * 0.84f, a.Height * 0.12f);
            Orb(a, Color.FromArgb(255, 235, 60, 80), 0.42f, 0.5f, 0.16f, 0.16f);
            Orb(a, Color.FromArgb(255, 80, 170, 255), 0.18f, 0.55f, 0.1f, 0.1f);
            Orb(a, Color.FromArgb(255, 80, 220, 140), 0.72f, 0.55f, 0.1f, 0.1f);
        }

        private void DrawTooth(RectangleF a)
        {
            Poly(a, Color.FromArgb(255, 250, 245, 225), Color.FromArgb(255, 190, 175, 140), 0.3f, 0.12f, 0.7f, 0.12f, 0.78f, 0.45f, 0.58f, 0.92f, 0.5f, 0.92f, 0.42f, 0.92f, 0.22f, 0.45f);
            Gloss(a, 0.3f, 0.16f, 0.14f, 0.3f);
        }

        private void DrawOre(RectangleF a)
        {
            Poly(a, Color.FromArgb(255, 150, 156, 170), Color.FromArgb(255, 70, 76, 90), 0.1f, 0.7f, 0.22f, 0.34f, 0.5f, 0.2f, 0.8f, 0.4f, 0.92f, 0.72f, 0.62f, 0.9f, 0.3f, 0.9f);
            Poly(a, Color.FromArgb(255, 235, 170, 90), Color.FromArgb(255, 170, 100, 40), 0.46f, 0.46f, 0.62f, 0.5f, 0.58f, 0.64f, 0.44f, 0.6f);
            Poly(a, Color.FromArgb(255, 235, 170, 90), Color.FromArgb(255, 170, 100, 40), 0.22f, 0.68f, 0.32f, 0.62f, 0.34f, 0.76f);
        }

        private void DrawGem(RectangleF a, Color c0)
        {
            Poly(a, Col.Light(c0, 0.55f), Col.Dark(c0, 0.3f), 0.26f, 0.12f, 0.74f, 0.12f, 0.94f, 0.4f, 0.5f, 0.94f, 0.06f, 0.4f);
            using (Pen pen = new Pen(Color.FromArgb(150, 255, 255, 255), 1.1f))
            {
                _g.DrawLine(pen, a.X + a.Width * 0.06f, a.Y + a.Height * 0.4f, a.X + a.Width * 0.94f, a.Y + a.Height * 0.4f);
                _g.DrawLine(pen, a.X + a.Width * 0.26f, a.Y + a.Height * 0.12f, a.X + a.Width * 0.38f, a.Y + a.Height * 0.4f);
                _g.DrawLine(pen, a.X + a.Width * 0.74f, a.Y + a.Height * 0.12f, a.X + a.Width * 0.62f, a.Y + a.Height * 0.4f);
                _g.DrawLine(pen, a.X + a.Width * 0.38f, a.Y + a.Height * 0.4f, a.X + a.Width * 0.5f, a.Y + a.Height * 0.94f);
                _g.DrawLine(pen, a.X + a.Width * 0.62f, a.Y + a.Height * 0.4f, a.X + a.Width * 0.5f, a.Y + a.Height * 0.94f);
            }
        }

        private void DrawKey(RectangleF a, Color gold)
        {
            RectangleF ring = new RectangleF(a.X + a.Width * 0.08f, a.Y + a.Height * 0.08f, a.Width * 0.4f, a.Height * 0.4f);
            using (Pen pen = new Pen(Color.FromArgb(255, Col.Light(gold, 0.1f)), Math.Max(2.5f, a.Width * 0.1f))) _g.DrawEllipse(pen, ring);
            using (Pen pen = new Pen(Color.FromArgb(255, gold), Math.Max(2.5f, a.Width * 0.1f)))
            {
                _g.DrawLine(pen, a.X + a.Width * 0.4f, a.Y + a.Height * 0.4f, a.X + a.Width * 0.9f, a.Y + a.Height * 0.9f);
                _g.DrawLine(pen, a.X + a.Width * 0.7f, a.Y + a.Height * 0.7f, a.X + a.Width * 0.58f, a.Y + a.Height * 0.82f);
                _g.DrawLine(pen, a.X + a.Width * 0.82f, a.Y + a.Height * 0.82f, a.X + a.Width * 0.7f, a.Y + a.Height * 0.94f);
            }
        }

        // 모르는 아이템: 종류(천 단위)별 색 + 둥근 보석 모양
        private void DrawGeneric(RectangleF a, uint id)
        {
            Color baseC = HueColor(id, 0.55f, 0.85f);
            RectangleF b = a; b.Inflate(-a.Width * 0.08f, -a.Height * 0.08f);
            using (GraphicsPath p = Round(b, b.Width * 0.22f))
            {
                using (LinearGradientBrush br = new LinearGradientBrush(b, Col.Light(baseC, 0.35f), Col.Dark(baseC, 0.35f), LinearGradientMode.ForwardDiagonal)) _g.FillPath(br, p);
                using (Pen pen = new Pen(Color.FromArgb(170, 20, 20, 30), 1.2f)) _g.DrawPath(pen, p);
            }
            Gloss(b, 0.12f, 0.08f, 0.5f, 0.3f);
        }

        private void DrawSkill(RectangleF r, uint id)
        {
            Bitmap art = SkillIcons.Get(id);                    // 스킬 그림 파일이 있으면 그것을, 없으면 아래의 생성 그림
            if (art != null) { _g.DrawImage(art, r); return; }
            Color baseC = HueColor(id + 3, 0.65f, 0.9f);
            RectangleF b = r; b.Inflate(-1, -1);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(b);
                using (LinearGradientBrush br = new LinearGradientBrush(b, Col.Light(baseC, 0.35f), Col.Dark(baseC, 0.55f), LinearGradientMode.Vertical)) _g.FillPath(br, p);
            }
            RectangleF ringR = b; ringR.Inflate(-b.Width * 0.08f, -b.Height * 0.08f);
            using (Pen pen = new Pen(Color.FromArgb(120, 255, 255, 255), 1.2f)) _g.DrawEllipse(pen, ringR);
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, R0 = r.Width * 0.3f, R1 = R0 * 0.45f;
            int pts = 4 + (int)(id % 3) * 2;                       // 스킬마다 4/6/8 꼭짓점 별
            PointF[] star = new PointF[pts * 2];
            for (int i = 0; i < star.Length; ++i) { double a = -Math.PI / 2 + i * Math.PI / pts; float rr = i % 2 == 0 ? R0 : R1; star[i] = new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr); }
            using (SolidBrush w = new SolidBrush(Color.FromArgb(235, 255, 250, 225))) _g.FillPolygon(w, star);
            using (Pen pen = new Pen(Color.FromArgb(150, 40, 30, 20), 1f)) _g.DrawPolygon(pen, star);
            Gloss(b, 0.14f, 0.06f, 0.5f, 0.26f);
            using (Pen pen = new Pen(Color.FromArgb(220, 16, 14, 22), 1.4f)) _g.DrawEllipse(pen, b);
        }

        private void DrawCurrency(RectangleF r, uint id)
        {
            Bitmap bmp = CurrencyIcons.Get(id);
            if (bmp != null) { _g.DrawImage(bmp, r); return; }
            RectangleF b = r; b.Inflate(-r.Width * 0.1f, -r.Height * 0.1f);
            if (id == 2 || id == 3)       // 블루/레드 다이아
            {
                PointF[] d = { new PointF(b.X + b.Width * 0.2f, b.Y), new PointF(b.Right - b.Width * 0.2f, b.Y), new PointF(b.Right, b.Y + b.Height * 0.38f), new PointF(b.X + b.Width / 2, b.Bottom), new PointF(b.X, b.Y + b.Height * 0.38f) };
                using (LinearGradientBrush br = new LinearGradientBrush(b, id == 3 ? Color.FromArgb(255, 255, 170, 160) : Color.FromArgb(255, 150, 215, 255), id == 3 ? Color.FromArgb(255, 204, 30, 50) : Color.FromArgb(255, 40, 110, 220), LinearGradientMode.Vertical)) _g.FillPolygon(br, d);
                using (Pen pen = new Pen(id == 3 ? Color.FromArgb(200, 110, 10, 30) : Color.FromArgb(200, 20, 50, 110), 1.2f)) _g.DrawPolygon(pen, d);
                using (Pen pen = new Pen(Color.FromArgb(120, 255, 255, 255), 1f)) _g.DrawLine(pen, b.X, b.Y + b.Height * 0.38f, b.Right, b.Y + b.Height * 0.38f);
            }
            else
            {
                using (LinearGradientBrush br = new LinearGradientBrush(b, Color.FromArgb(255, 255, 230, 120), Color.FromArgb(255, 200, 140, 30), LinearGradientMode.ForwardDiagonal)) _g.FillEllipse(br, b);
                using (Pen pen = new Pen(Color.FromArgb(220, 120, 80, 10), 1.3f)) _g.DrawEllipse(pen, b);
                RectangleF inner = b; inner.Inflate(-b.Width * 0.22f, -b.Height * 0.22f);
                using (Pen pen = new Pen(Color.FromArgb(150, 140, 90, 10), 1f)) _g.DrawEllipse(pen, inner);
            }
        }

        // ------------------------------------------------------------ 독 단추 아이콘(가방/스킬북/우편/상점/설정). 정사각형 안에 0..1 비율로 그린다.

        private void Ln(Pen pen, PointF a, PointF b) { _g.DrawLine(pen, a.X, a.Y, b.X, b.Y); }

        private static RectangleF Sq(RectangleF r)
        {
            float s = Math.Min(r.Width, r.Height);
            return new RectangleF(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2, s, s);
        }

        private static RectangleF Rc(RectangleF s, float fx, float fy, float fw, float fh) { return new RectangleF(s.X + s.Width * fx, s.Y + s.Height * fy, s.Width * fw, s.Height * fh); }

        private static Color Cl(int r, int g, int b, int a = 255) { return Color.FromArgb(a, r, g, b); }

        private void FillGrad(GraphicsPath p, RectangleF bb, Color a, Color b, LinearGradientMode m)
        {
            using (LinearGradientBrush br = new LinearGradientBrush(new RectangleF(bb.X, bb.Y - 0.5f, bb.Width, bb.Height + 1), a, b, m)) _g.FillPath(br, p);
        }

        private void FillPoly(PointF[] pts, Color a, Color b, LinearGradientMode m)
        {
            float x0 = pts[0].X, y0 = pts[0].Y, x1 = x0, y1 = y0;
            for (int i = 1; i < pts.Length; ++i) { x0 = Math.Min(x0, pts[i].X); y0 = Math.Min(y0, pts[i].Y); x1 = Math.Max(x1, pts[i].X); y1 = Math.Max(y1, pts[i].Y); }
            using (LinearGradientBrush br = new LinearGradientBrush(new RectangleF(x0, y0 - 0.5f, Math.Max(1f, x1 - x0), Math.Max(1f, y1 - y0) + 1), a, b, m)) _g.FillPolygon(br, pts);
        }

        private void Edge(GraphicsPath p, Color c, float w)
        {
            using (Pen pen = new Pen(c, w)) { pen.LineJoin = LineJoin.Round; _g.DrawPath(pen, p); }
        }

        private void EdgePoly(PointF[] pts, Color c, float w)
        {
            using (Pen pen = new Pen(c, w)) { pen.LineJoin = LineJoin.Round; _g.DrawPolygon(pen, pts); }
        }

        private void SoftShadow(RectangleF s, float fx, float fy, float fw, float fh)
        {
            for (int i = 0; i < 3; ++i)
                using (SolidBrush br = new SolidBrush(Color.FromArgb(38, 0, 0, 0)))
                    _g.FillEllipse(br, s.X + s.Width * (fx + fw * 0.08f * i), s.Y + s.Height * (fy + fh * 0.1f * i), s.Width * fw * (1f - 0.16f * i), s.Height * fh * (1f - 0.2f * i));
        }

        private void Spark(float cx, float cy, float u, Color c)
        {
            using (Pen pen = new Pen(c, 1.3f)) { _g.DrawLine(pen, cx - u, cy, cx + u, cy); _g.DrawLine(pen, cx, cy - u, cx, cy + u); }
        }

        private void DrawBag(RectangleF r)
        {
            RectangleF s = Sq(r);
            SoftShadow(s, 0.10f, 0.88f, 0.80f, 0.11f);
            // 손잡이(가죽 끈): 어두운 바깥선 위에 밝은 가죽색, 그 위에 하이라이트
            float hw = Math.Max(2f, s.Width * 0.10f);
            RectangleF har = Rc(s, 0.29f, 0.04f, 0.42f, 0.52f);
            using (Pen pen = new Pen(Cl(54, 30, 12), hw + 2.4f)) _g.DrawArc(pen, har.X, har.Y, har.Width, har.Height, 180, 180);
            using (Pen pen = new Pen(Cl(176, 116, 58), hw)) _g.DrawArc(pen, har.X, har.Y, har.Width, har.Height, 180, 180);
            using (Pen pen = new Pen(Cl(255, 218, 160, 170), Math.Max(1f, hw * 0.28f))) _g.DrawArc(pen, har.X, har.Y - hw * 0.2f, har.Width, har.Height, 200, 110);
            // 몸통: 아래로 불룩한 가죽 주머니
            using (GraphicsPath body = new GraphicsPath())
            {
                body.AddLine(P(s, .20f, .30f), P(s, .80f, .30f));
                body.AddBezier(P(s, .80f, .30f), P(s, .97f, .46f), P(s, .99f, .78f), P(s, .86f, .92f));
                body.AddBezier(P(s, .86f, .92f), P(s, .68f, .98f), P(s, .32f, .98f), P(s, .14f, .92f));
                body.AddBezier(P(s, .14f, .92f), P(s, .01f, .78f), P(s, .03f, .46f), P(s, .20f, .30f));
                body.CloseFigure();
                FillGrad(body, s, Cl(218, 156, 84), Cl(112, 66, 28), LinearGradientMode.ForwardDiagonal);
                Edge(body, Cl(48, 26, 10), 1.5f);
            }
            using (SolidBrush br = new SolidBrush(Color.FromArgb(70, 255, 236, 190))) _g.FillEllipse(br, s.X + s.Width * 0.14f, s.Y + s.Height * 0.60f, s.Width * 0.11f, s.Height * 0.22f);
            // 덮개
            using (GraphicsPath flap = new GraphicsPath())
            {
                flap.AddLine(P(s, .20f, .30f), P(s, .80f, .30f));
                flap.AddBezier(P(s, .80f, .30f), P(s, .88f, .40f), P(s, .90f, .50f), P(s, .88f, .56f));
                flap.AddBezier(P(s, .88f, .56f), P(s, .72f, .70f), P(s, .58f, .72f), P(s, .50f, .72f));
                flap.AddBezier(P(s, .50f, .72f), P(s, .42f, .72f), P(s, .28f, .70f), P(s, .12f, .56f));
                flap.AddBezier(P(s, .12f, .56f), P(s, .10f, .50f), P(s, .12f, .40f), P(s, .20f, .30f));
                flap.CloseFigure();
                FillGrad(flap, s, Cl(240, 186, 108), Cl(172, 108, 52), LinearGradientMode.Vertical);
                Edge(flap, Cl(48, 26, 10), 1.4f);
            }
            using (GraphicsPath st = new GraphicsPath())                    // 박음질
            {
                st.AddBezier(P(s, .83f, .53f), P(s, .70f, .64f), P(s, .58f, .66f), P(s, .50f, .66f));
                st.AddBezier(P(s, .50f, .66f), P(s, .42f, .66f), P(s, .30f, .64f), P(s, .17f, .53f));
                using (Pen pen = new Pen(Cl(255, 232, 178, 190), 1f)) { pen.DashStyle = DashStyle.Dot; _g.DrawPath(pen, st); }
            }
            // 금 버클
            RectangleF bk = Rc(s, .41f, .60f, .18f, .20f);
            using (GraphicsPath bp = Round(bk, bk.Width * 0.22f))
            {
                FillGrad(bp, bk, Cl(255, 244, 150), Cl(200, 140, 30), LinearGradientMode.ForwardDiagonal);
                Edge(bp, Cl(92, 56, 8), 1.2f);
            }
            using (SolidBrush br = new SolidBrush(Cl(70, 40, 6))) _g.FillEllipse(br, bk.X + bk.Width * 0.38f, bk.Y + bk.Height * 0.30f, bk.Width * 0.24f, bk.Height * 0.26f);
            using (SolidBrush br = new SolidBrush(Cl(70, 40, 6))) _g.FillRectangle(br, bk.X + bk.Width * 0.46f, bk.Y + bk.Height * 0.5f, bk.Width * 0.08f, bk.Height * 0.28f);
        }

        /// <summary>영웅 아이콘: 방패 문장 위에 영웅 ID 색으로 물들인 상반신 실루엣.</summary>
        private void DrawHero(RectangleF r, uint id)
        {
            RectangleF s = Sq(r);
            Color tint = HueColor(id, 0.55f, 0.80f);
            Color dark = Color.FromArgb(255, tint.R / 3, tint.G / 3, tint.B / 3);
            SoftShadow(s, 0.12f, 0.92f, 0.76f, 0.08f);
            PointF[] shield = { P(s, .10f, .08f), P(s, .90f, .08f), P(s, .90f, .55f), P(s, .50f, .96f), P(s, .10f, .55f) };
            FillPoly(shield, Cl(246, 214, 110), Cl(150, 104, 36), LinearGradientMode.Vertical);
            EdgePoly(shield, Cl(70, 44, 12), 1.5f);
            PointF[] inner = { P(s, .18f, .15f), P(s, .82f, .15f), P(s, .82f, .52f), P(s, .50f, .86f), P(s, .18f, .52f) };
            FillPoly(inner, tint, dark, LinearGradientMode.Vertical);
            // 어깨와 머리
            using (GraphicsPath sh = Round(Rc(s, .27f, .56f, .46f, .26f), s.Width * 0.12f))
            {
                FillGrad(sh, s, Cl(250, 246, 232), Cl(190, 184, 168), LinearGradientMode.Vertical);
                Edge(sh, Cl(50, 40, 30), 1.1f);
            }
            RectangleF head = Rc(s, .39f, .24f, .22f, .22f);
            using (GraphicsPath hd = new GraphicsPath())
            {
                hd.AddEllipse(head);
                FillGrad(hd, head, Cl(255, 250, 238), Cl(200, 192, 176), LinearGradientMode.Vertical);
                Edge(hd, Cl(50, 40, 30), 1.1f);
            }
        }

        private void DrawBook(RectangleF r)
        {
            RectangleF s = Sq(r);
            SoftShadow(s, 0.06f, 0.88f, 0.88f, 0.11f);
            // 표지
            using (GraphicsPath cv = Round(Rc(s, .03f, .40f, .94f, .50f), s.Width * 0.09f))
            {
                FillGrad(cv, s, Cl(158, 104, 238), Cl(70, 36, 146), LinearGradientMode.Vertical);
                Edge(cv, Cl(30, 14, 68), 1.5f);
            }
            using (Pen pen = new Pen(Cl(255, 214, 120, 150), 1f)) _g.DrawLine(pen, s.X + s.Width * 0.10f, s.Y + s.Height * 0.88f, s.X + s.Width * 0.90f, s.Y + s.Height * 0.88f);
            // 펼친 두 쪽
            PointF[] lp = { P(s, .10f, .44f), P(s, .48f, .51f), P(s, .48f, .83f), P(s, .10f, .77f) };
            PointF[] rp = { P(s, .90f, .44f), P(s, .52f, .51f), P(s, .52f, .83f), P(s, .90f, .77f) };
            FillPoly(lp, Cl(255, 251, 236), Cl(222, 202, 162), LinearGradientMode.Horizontal);
            FillPoly(rp, Cl(222, 202, 162), Cl(255, 251, 236), LinearGradientMode.Horizontal);
            EdgePoly(lp, Cl(86, 60, 36), 1.1f);
            EdgePoly(rp, Cl(86, 60, 36), 1.1f);
            using (Pen pen = new Pen(Cl(150, 118, 84, 150), 1f))
                for (int k = 0; k < 3; ++k)
                {
                    float dy = 0.085f * k;
                    Ln(pen, P(s, .16f, .51f + dy), P(s, .42f, .56f + dy));
                    Ln(pen, P(s, .58f, .56f + dy), P(s, .84f, .51f + dy));
                }
            using (Pen pen = new Pen(Cl(58, 36, 100), 1.3f)) Ln(pen, P(s, .5f, .50f), P(s, .5f, .84f));
            // 책 위로 떠오르는 별빛
            float cx = s.X + s.Width * 0.5f, cy = s.Y + s.Height * 0.21f;
            for (int i = 0; i < 4; ++i)
            {
                float hr = s.Width * (0.30f - 0.065f * i);
                using (SolidBrush br = new SolidBrush(Cl(255, 226, 120, 22 + i * 20))) _g.FillEllipse(br, cx - hr, cy - hr, hr * 2, hr * 2);
            }
            float R0 = s.Width * 0.21f, R1 = s.Width * 0.065f;
            PointF[] star = new PointF[8];
            for (int i = 0; i < 8; ++i) { double a = -Math.PI / 2 + i * Math.PI / 4; float rr = i % 2 == 0 ? R0 : R1; star[i] = new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr); }
            FillPoly(star, Cl(255, 255, 236), Cl(255, 206, 80), LinearGradientMode.Vertical);
            EdgePoly(star, Cl(176, 112, 16, 200), 1f);
            Spark(s.X + s.Width * 0.18f, s.Y + s.Height * 0.16f, s.Width * 0.05f, Cl(255, 240, 180, 230));
            Spark(s.X + s.Width * 0.84f, s.Y + s.Height * 0.10f, s.Width * 0.04f, Cl(255, 240, 180, 200));
        }

        private void DrawMail(RectangleF r, bool open)
        {
            RectangleF s = Sq(r);
            SoftShadow(s, 0.08f, 0.84f, 0.84f, 0.12f);
            Color p1 = open ? Cl(236, 236, 230) : Cl(255, 252, 238), p2 = open ? Cl(190, 186, 176) : Cl(226, 206, 164), edge = Cl(84, 56, 28);
            if (!open)
            {
                RectangleF b = Rc(s, .05f, .24f, .90f, .60f);
                using (GraphicsPath bp = Round(b, s.Width * 0.07f))
                {
                    FillGrad(bp, b, p1, p2, LinearGradientMode.Vertical);
                    Edge(bp, edge, 1.5f);
                }
                using (Pen pen = new Pen(Cl(150, 118, 78, 150), 1f)) { Ln(pen, P(s, .07f, .82f), P(s, .40f, .52f)); Ln(pen, P(s, .93f, .82f), P(s, .60f, .52f)); }
                PointF[] fl = { P(s, .06f, .27f), P(s, .94f, .27f), P(s, .5f, .63f) };
                FillPoly(fl, Cl(255, 248, 224), Cl(234, 214, 172), LinearGradientMode.Vertical);
                EdgePoly(fl, edge, 1.4f);
                // 밀랍 도장
                float sx = s.X + s.Width * 0.5f, sy = s.Y + s.Height * 0.60f, sr = s.Width * 0.115f;
                using (SolidBrush br = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) _g.FillEllipse(br, sx - sr, sy - sr + 1.2f, sr * 2, sr * 2);
                RectangleF sb = new RectangleF(sx - sr, sy - sr, sr * 2, sr * 2);
                using (LinearGradientBrush br = new LinearGradientBrush(sb, Cl(255, 128, 104), Cl(160, 24, 28), LinearGradientMode.ForwardDiagonal)) _g.FillEllipse(br, sb);
                using (Pen pen = new Pen(Cl(96, 14, 18), 1.1f)) _g.DrawEllipse(pen, sb);
                using (Pen pen = new Pen(Cl(255, 200, 180, 130), 1f)) _g.DrawEllipse(pen, sx - sr * 0.55f, sy - sr * 0.55f, sr * 1.1f, sr * 1.1f);
                using (SolidBrush br = new SolidBrush(Color.FromArgb(170, 255, 255, 255))) _g.FillEllipse(br, sx - sr * 0.62f, sy - sr * 0.72f, sr * 0.55f, sr * 0.38f);
            }
            else
            {
                PointF[] back = { P(s, .06f, .34f), P(s, .5f, .04f), P(s, .94f, .34f) };           // 위로 젖혀진 덮개
                FillPoly(back, Cl(206, 202, 190), Cl(166, 160, 146), LinearGradientMode.Vertical);
                EdgePoly(back, edge, 1.3f);
                RectangleF pp = Rc(s, .18f, .16f, .64f, .56f);                                     // 꺼내다 만 편지지
                using (GraphicsPath pg = Round(pp, 2f)) { FillGrad(pg, pp, Cl(255, 255, 255), Cl(232, 236, 244), LinearGradientMode.Vertical); Edge(pg, Cl(110, 120, 140), 1f); }
                using (Pen pen = new Pen(Cl(140, 156, 190, 190), 1f)) for (int k = 0; k < 3; ++k) Ln(pen, P(s, .26f, .26f + .09f * k), P(s, .74f, .26f + .09f * k));
                PointF[] front = { P(s, .05f, .36f), P(s, .5f, .62f), P(s, .95f, .36f), P(s, .95f, .82f), P(s, .05f, .82f) };
                FillPoly(front, p1, p2, LinearGradientMode.Vertical);
                EdgePoly(front, edge, 1.5f);
            }
        }

        private void DrawShop(RectangleF r)
        {
            RectangleF s = Sq(r);
            SoftShadow(s, 0.08f, 0.88f, 0.84f, 0.11f);
            // 건물
            RectangleF b = Rc(s, .12f, .40f, .76f, .50f);
            using (GraphicsPath bp = new GraphicsPath())
            {
                bp.AddRectangle(b);
                FillGrad(bp, b, Cl(246, 232, 200), Cl(196, 168, 120), LinearGradientMode.Vertical);
                Edge(bp, Cl(72, 44, 22), 1.4f);
            }
            RectangleF win = Rc(s, .19f, .56f, .27f, .22f);                                       // 쇼윈도
            using (GraphicsPath wp = Round(win, 1.5f)) { FillGrad(wp, win, Cl(190, 230, 255), Cl(86, 150, 214), LinearGradientMode.Vertical); Edge(wp, Cl(72, 44, 22), 1.2f); }
            using (Pen pen = new Pen(Cl(255, 255, 255, 190), 1.2f)) _g.DrawLine(pen, win.X + win.Width * 0.2f, win.Bottom - 2, win.X + win.Width * 0.5f, win.Y + 2);
            RectangleF dr = Rc(s, .56f, .54f, .24f, .36f);                                       // 문
            using (GraphicsPath dp = Round(dr, 1.5f)) { FillGrad(dp, dr, Cl(172, 112, 62), Cl(104, 62, 30), LinearGradientMode.Vertical); Edge(dp, Cl(50, 28, 12), 1.2f); }
            using (SolidBrush br = new SolidBrush(Cl(255, 224, 110))) _g.FillEllipse(br, dr.X + dr.Width * 0.68f, dr.Y + dr.Height * 0.52f, dr.Width * 0.14f, dr.Width * 0.14f);
            // 차양: 빨강/흰 줄무늬에 물결 모양 아랫단
            Color[] stripe = { Cl(226, 66, 66), Cl(250, 244, 232) };
            Color[] stripeDark = { Cl(158, 30, 36), Cl(206, 196, 176) };
            float yt = 0.17f, yb = 0.40f, tl = 0.10f, tw = 0.80f, bl = 0.03f, bw = 0.94f;
            int n = 5;
            for (int i = 0; i < n; ++i)
            {
                float t0 = tl + tw * i / n, t1 = tl + tw * (i + 1) / n, b0 = bl + bw * i / n, b1 = bl + bw * (i + 1) / n;
                PointF[] q = { P(s, t0, yt), P(s, t1, yt), P(s, b1, yb), P(s, b0, yb) };
                FillPoly(q, stripe[i % 2], stripeDark[i % 2], LinearGradientMode.Vertical);
                RectangleF sc = Rc(s, b0, yb - 0.06f, b1 - b0, 0.12f);
                using (LinearGradientBrush br = new LinearGradientBrush(new RectangleF(sc.X, sc.Y, Math.Max(1f, sc.Width), sc.Height), stripe[i % 2], stripeDark[i % 2], LinearGradientMode.Vertical)) _g.FillEllipse(br, sc);
                using (Pen pen = new Pen(Cl(70, 28, 26), 1f)) { _g.DrawArc(pen, sc.X, sc.Y, sc.Width, sc.Height, 0, 180); Ln(pen, q[0], q[3]); }
            }
            PointF[] top = { P(s, tl, yt), P(s, tl + tw, yt), P(s, bl + bw, yb), P(s, bl, yb) };
            using (Pen pen = new Pen(Cl(70, 28, 26), 1.3f)) { pen.LineJoin = LineJoin.Round; Ln(pen, top[0], top[1]); Ln(pen, top[1], top[2]); Ln(pen, top[3], top[0]); }
            RectangleF bar = Rc(s, .06f, .10f, .88f, .08f);                                       // 지붕 막대
            using (GraphicsPath rp = Round(bar, 2f)) { FillGrad(rp, bar, Cl(150, 100, 56), Cl(88, 54, 26), LinearGradientMode.Vertical); Edge(rp, Cl(46, 26, 10), 1.2f); }
        }

        private void DrawGear(RectangleF r)
        {
            RectangleF s = Sq(r);
            SoftShadow(s, 0.12f, 0.90f, 0.76f, 0.09f);
            float cx = s.X + s.Width / 2, cy = s.Y + s.Height * 0.49f, ro = s.Width * 0.47f, ri = ro * 0.78f;
            const int teeth = 8;
            double step = 2 * Math.PI / teeth;
            double[] da = { -0.30, -0.17, 0.17, 0.30, 0.5 };
            float[] rad = { ri, ro, ro, ri, ri };
            List<PointF> pts = new List<PointF>();
            for (int t = 0; t < teeth; ++t)
                for (int k = 0; k < da.Length; ++k)
                {
                    double a = -Math.PI / 2 + t * step + da[k] * step;
                    pts.Add(new PointF(cx + (float)Math.Cos(a) * rad[k], cy + (float)Math.Sin(a) * rad[k]));
                }
            PointF[] gp = pts.ToArray();
            RectangleF bb = new RectangleF(cx - ro, cy - ro, ro * 2, ro * 2);
            using (LinearGradientBrush br = new LinearGradientBrush(bb, Cl(226, 234, 246), Cl(88, 100, 124), LinearGradientMode.ForwardDiagonal)) _g.FillPolygon(br, gp);
            EdgePoly(gp, Cl(26, 34, 50), 1.4f);
            float fr = ri * 0.80f;                                                                  // 안쪽 원판(살짝 파인 느낌)
            RectangleF face = new RectangleF(cx - fr, cy - fr, fr * 2, fr * 2);
            using (LinearGradientBrush br = new LinearGradientBrush(face, Cl(112, 126, 150), Cl(190, 204, 224), LinearGradientMode.ForwardDiagonal)) _g.FillEllipse(br, face);
            using (Pen pen = new Pen(Cl(40, 50, 70, 200), 1.1f)) _g.DrawEllipse(pen, face);
            float hr = ri * 0.38f;                                                                  // 가운데 구멍
            using (Pen pen = new Pen(Cl(255, 255, 255, 120), 1.4f)) _g.DrawEllipse(pen, cx - hr - 0.8f, cy - hr + 0.8f, hr * 2 + 1.6f, hr * 2 + 1.6f);
            RectangleF hole = new RectangleF(cx - hr, cy - hr, hr * 2, hr * 2);
            using (LinearGradientBrush br = new LinearGradientBrush(hole, Cl(8, 10, 16), Cl(44, 54, 74), LinearGradientMode.Vertical)) _g.FillEllipse(br, hole);
            using (Pen pen = new Pen(Cl(20, 26, 38), 1.1f)) _g.DrawEllipse(pen, hole);
            using (SolidBrush br = new SolidBrush(Color.FromArgb(96, 255, 255, 255))) _g.FillEllipse(br, cx - ro * 0.72f, cy - ro * 0.86f, ro * 0.9f, ro * 0.42f);
        }

        /// <summary>선물 상자: 붉은 몸통 + 뚜껑 + 금빛 리본과 매듭 + 반짝임. 좌우 명암과 윗면 하이라이트로 입체감을 준다.</summary>
        private void DrawGift(RectangleF r)
        {
            RectangleF s = Sq(r);
            SoftShadow(s, 0.12f, 0.88f, 0.76f, 0.09f);
            RectangleF body = Rc(s, .13f, .46f, .74f, .42f), lid = Rc(s, .08f, .31f, .84f, .19f);
            using (GraphicsPath bp = Round(body, s.Width * 0.05f)) { FillGrad(bp, body, Cl(236, 84, 96), Cl(150, 24, 44), LinearGradientMode.Vertical); Edge(bp, Cl(88, 12, 28), 1.3f); }
            using (SolidBrush br = new SolidBrush(Color.FromArgb(46, 0, 0, 0))) _g.FillRectangle(br, Rc(s, .64f, .50f, .22f, .37f));        // 오른쪽 그늘
            using (SolidBrush br = new SolidBrush(Color.FromArgb(54, 255, 255, 255))) _g.FillRectangle(br, Rc(s, .15f, .50f, .06f, .36f));   // 왼쪽 빛
            RectangleF rb = Rc(s, .43f, .46f, .14f, .42f);                                                                                   // 세로 리본(몸통)
            using (LinearGradientBrush br = new LinearGradientBrush(rb, Cl(255, 236, 140), Cl(214, 156, 40), LinearGradientMode.Horizontal)) _g.FillRectangle(br, rb);
            using (Pen pen = new Pen(Cl(150, 96, 20, 190), 1f)) { _g.DrawLine(pen, rb.X, rb.Y, rb.X, rb.Bottom); _g.DrawLine(pen, rb.Right, rb.Y, rb.Right, rb.Bottom); }
            using (GraphicsPath lp = Round(lid, s.Width * 0.05f)) { FillGrad(lp, lid, Cl(255, 118, 124), Cl(190, 40, 58), LinearGradientMode.Vertical); Edge(lp, Cl(88, 12, 28), 1.3f); }
            RectangleF lr = Rc(s, .43f, .31f, .14f, .19f);                                                                                   // 세로 리본(뚜껑)
            using (LinearGradientBrush br = new LinearGradientBrush(lr, Cl(255, 240, 150), Cl(220, 164, 44), LinearGradientMode.Horizontal)) _g.FillRectangle(br, lr);
            using (Pen pen = new Pen(Cl(150, 96, 20, 190), 1f)) { _g.DrawLine(pen, lr.X, lr.Y, lr.X, lr.Bottom); _g.DrawLine(pen, lr.Right, lr.Y, lr.Right, lr.Bottom); }
            using (SolidBrush br = new SolidBrush(Color.FromArgb(90, 255, 255, 255))) _g.FillRectangle(br, Rc(s, .12f, .33f, .76f, .035f));    // 뚜껑 윗선 하이라이트
            float cx = s.X + s.Width * 0.5f, cy = s.Y + s.Height * 0.31f;
            for (int k = 0; k < 2; ++k)                                                                                                       // 리본 고리 두 개
            {
                float sg = k == 0 ? -1f : 1f;
                var st = _g.Save();
                _g.TranslateTransform(cx + sg * s.Width * 0.15f, cy - s.Height * 0.07f);
                _g.RotateTransform(sg * 24f);
                RectangleF e = new RectangleF(-s.Width * 0.17f, -s.Height * 0.095f, s.Width * 0.34f, s.Height * 0.19f);
                using (GraphicsPath ep = new GraphicsPath())
                {
                    ep.AddEllipse(e);
                    FillGrad(ep, e, Cl(255, 232, 130), Cl(214, 150, 34), LinearGradientMode.Vertical); Edge(ep, Cl(130, 80, 14), 1.2f);
                }
                RectangleF ie = new RectangleF(e.X + e.Width * 0.24f, e.Y + e.Height * 0.26f, e.Width * 0.52f, e.Height * 0.48f);
                using (SolidBrush br = new SolidBrush(Color.FromArgb(120, 150, 90, 14))) _g.FillEllipse(br, ie);
                _g.Restore(st);
            }
            RectangleF kn = new RectangleF(cx - s.Width * 0.075f, cy - s.Height * 0.075f, s.Width * 0.15f, s.Height * 0.15f);                 // 매듭
            using (GraphicsPath kp = Round(kn, s.Width * 0.04f)) { FillGrad(kp, kn, Cl(255, 244, 170), Cl(218, 156, 36), LinearGradientMode.ForwardDiagonal); Edge(kp, Cl(130, 80, 14), 1.2f); }
            float sx = s.X + s.Width * 0.84f, sy = s.Y + s.Height * 0.14f, sz = s.Width * 0.09f;                                              // 반짝임
            using (Pen pen = new Pen(Color.FromArgb(230, 255, 255, 255), Math.Max(1f, s.Width * 0.025f))) { _g.DrawLine(pen, sx - sz, sy, sx + sz, sy); _g.DrawLine(pen, sx, sy - sz, sx, sy + sz); }
        }
    }
}
