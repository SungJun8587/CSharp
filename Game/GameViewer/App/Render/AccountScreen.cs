//***************************************************************************
// AccountScreen.cs : 계정 로그인 / 가입 / 캐릭터 목록 / 캐릭터 만들기 화면(서버의 RequireAccountAuth 와 짝).
// 그리기와 판정 영역만 맡는다. 글자 입력은 GameCanvas 가 올려 둔 TextBox 가 받고, 이 클래스는 그 상자가 놓일 자리(Layout)만 알려 준다.
// 상태(인증 중/캐릭터 선택, 목록, 안내 문구)는 ViewerSession 이 가진다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;

namespace GameViewer.App.Render
{
    public enum AccountView { Login, Register, List, Create }

    public sealed class AccountScreen
    {
        public const int BtnNone = 0, BtnSubmit = 1, BtnToggle = 2, BtnEye = 3, BtnAuto = 4, BtnEnter = 20, BtnNew = 21, BtnBack = 22, BtnCreate = 40, BtnCancel = 41, RowBase = 100, HeroBase = 200;

        private readonly Resources _res;
        public AccountView View = AccountView.Login;
        public int SelChar, SelHero;
        public int Hover = BtnNone;
        public int FocusField;                  // 글자 상자 중 키보드 초점이 있는 것(0 없음, 1 계정, 2 비밀번호, 3 캐릭터 이름). GameCanvas 가 매 틱 채운다
        public bool CapsLock;                   // Caps Lock 이 켜져 있는가(비밀번호 칸 경고)
        public bool AutoLogin = true;            // '자동 로그인' 칸이 켜져 있다(설정 ViewSettings.AutoLogin 과 같은 값을 화면이 받아 그린다)
        public bool ShowPass;                   // 비밀번호를 글자로 보이게 하는 중
        private long _now;
        private StringFormat _left;

        /// <summary>영웅 상세 칸을 그릴 때 쓰는 시작 화면(그림/능력치 그리기 공용). 없으면 상세 칸을 생략한다.</summary>
        public StartScreen Heroes;

        public AccountScreen(Resources res) { _res = res; _left = new StringFormat(); _left.LineAlignment = StringAlignment.Center; _left.Trimming = StringTrimming.EllipsisCharacter; _left.FormatFlags = StringFormatFlags.NoWrap; }

        /// <summary>화면의 모든 자리. 그리기/판정/입력 상자 위치가 같은 값을 쓴다.</summary>
        public struct Layout
        {
            public RectangleF Detail, Panel, NameBox, PassBox, CharNameBox, Primary, Secondary, Back, Message, NameField, PassField, CharField, Eye, AutoCheck;
            public RectangleF[] Rows, Heroes;
        }

        public static Layout Compute(int w, int h, AccountView view, int charCount, int heroCount)
        {
            Layout l = new Layout();
            float pw = Math.Min(view == AccountView.Create ? 760f : (view == AccountView.List ? 560f : 480f), w - 40f);
            float x = (w - pw) / 2f, pad = 28f, bw = pw - pad * 2f;
            float ph;
            switch (view)
            {
                case AccountView.List: ph = 84f + Math.Max(3, charCount) * 56f + 20f + 24f + 44f + 24f + 30f; break;
                case AccountView.Create: ph = 612f; break;
                default: ph = 404f; break;
            }
            float y = Math.Max(10f, (h - ph) / 2f);
            l.Panel = new RectangleF(x, y, pw, ph);
            l.Rows = new RectangleF[0]; l.Heroes = new RectangleF[0];
            if (view == AccountView.Login || view == AccountView.Register)
            {
                l.NameField = new RectangleF(x + pad, y + 112f, bw, 40f);
                l.PassField = new RectangleF(x + pad, y + 184f, bw, 40f);
                l.NameBox = new RectangleF(l.NameField.X + 44f, l.NameField.Y, l.NameField.Width - 44f - 12f, l.NameField.Height);      // 글자 상자는 칸 안쪽(왼쪽 아이콘, 오른쪽 여백)
                l.PassBox = new RectangleF(l.PassField.X + 44f, l.PassField.Y, l.PassField.Width - 44f - 44f, l.PassField.Height);      // 오른쪽에는 보기 단추
                l.Eye = new RectangleF(l.PassField.Right - 42f, l.PassField.Y, 42f, l.PassField.Height);
                l.AutoCheck = new RectangleF(x + pad, y + 232f, 160f, 24f);                // 자동 로그인 체크 칸(왼쪽 아래, 글자까지 누를 수 있다)
                l.Message = new RectangleF(x + pad, y + 260f, bw, 22f);
                l.Primary = new RectangleF(x + pad, y + 290f, bw, 46f);
                l.Secondary = new RectangleF(x + pad, y + 348f, bw, 26f);
            }
            else if (view == AccountView.List)
            {
                int rows = Math.Max(3, charCount);
                l.Rows = new RectangleF[charCount];
                for (int i = 0; i < charCount; ++i) l.Rows[i] = new RectangleF(x + pad, y + 84f + i * 56f, bw, 50f);
                float by = y + 84f + rows * 56f + 20f;
                l.Message = new RectangleF(x + pad, by, bw, 22f);
                float half = (bw - 10f) / 2f;
                l.Secondary = new RectangleF(x + pad, by + 28f, half, 38f);           // 새 캐릭터
                l.Primary = new RectangleF(x + pad + half + 10f, by + 28f, half, 38f);  // 접속
                l.Back = new RectangleF(x + pad, by + 74f, bw, 22f);                    // 뒤로(로그아웃): 글자만 있는 링크
            }
            else
            {
                int n = Math.Max(1, heroCount);
                float gap = 8f, cw = Math.Min(150f, (bw - gap * (n - 1)) / n), total = cw * n + gap * (n - 1);
                float hx = x + (pw - total) / 2f;
                l.Heroes = new RectangleF[heroCount];
                for (int i = 0; i < heroCount; ++i) l.Heroes[i] = new RectangleF(hx + i * (cw + gap), y + 96f, cw, 72f);
                l.Detail = new RectangleF(x + pad, y + 180f, bw, 276f);                  // 고른 영웅의 그림/능력치/스킬
                l.CharField = new RectangleF(x + pad, y + 486f, bw, 34f);
                l.CharNameBox = new RectangleF(l.CharField.X + 44f, l.CharField.Y, l.CharField.Width - 44f - 12f, l.CharField.Height);
                l.Message = new RectangleF(x + pad, y + 524f, bw, 22f);
                float half = (bw - 10f) / 2f;
                l.Secondary = new RectangleF(x + pad, y + 554f, half, 44f);             // 취소
                l.Primary = new RectangleF(x + pad + half + 10f, y + 554f, half, 44f);  // 만들기
            }
            return l;
        }

        /// <summary>마우스 위치의 단추/줄 번호(없으면 BtnNone). 로그인 중 같은 입력 막힘 상태에서도 번호는 돌려주므로 호출하는 쪽이 Busy 를 본다.</summary>
        public int HitTest(int w, int h, ViewerSession s, GameData data, int px, int py)
        {
            int heroes = data.HeroIds().Count;
            Layout l = Compute(w, h, View, s.Chars.Count, heroes);
            if (View == AccountView.Login || View == AccountView.Register)
            {
                if (View == AccountView.Login || View == AccountView.Register) { if (l.Eye.Contains(px, py)) return BtnEye; }
                if (l.AutoCheck.Contains(px, py)) return BtnAuto;
                if (l.Primary.Contains(px, py)) return BtnSubmit;
                if (l.Secondary.Contains(px, py)) return BtnToggle;
            }
            else if (View == AccountView.List)
            {
                for (int i = 0; i < l.Rows.Length; ++i) if (l.Rows[i].Contains(px, py)) return RowBase + i;
                if (l.Primary.Contains(px, py)) return BtnEnter;
                if (l.Secondary.Contains(px, py)) return BtnNew;
                if (l.Back.Contains(px, py)) return BtnBack;
            }
            else
            {
                for (int i = 0; i < l.Heroes.Length; ++i) if (l.Heroes[i].Contains(px, py)) return HeroBase + i;
                if (l.Primary.Contains(px, py)) return BtnCreate;
                if (l.Secondary.Contains(px, py)) return BtnCancel;
            }
            return BtnNone;
        }

        // ------------------------------------------------------------------ 그리기

        public void Draw(IGfx g, ViewerSession s, GameData data, int w, int h, long now)
        {
            _now = now;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.FillRectangle(_res.Brush(46, 4, 8, 12), 0, 0, w, h);                // 배경(숲)이 잘 보이게 가볍게만 덮는다. 창 자체는 어두운 유리 패널
            List<uint> heroIds = data.HeroIds();
            Layout l = Compute(w, h, View, s.Chars.Count, heroIds.Count);
            Color accent = Color.FromArgb(222, 188, 112);
            Ui.Frame(g, _res, l.Panel.X, l.Panel.Y, l.Panel.Width, l.Panel.Height, 14, accent);
            DrawCorners(g, l.Panel, accent);
            float cx = l.Panel.X + l.Panel.Width / 2f;

            string title = View == AccountView.Login ? "로그인" : View == AccountView.Register ? "계정 만들기" : View == AccountView.List ? "캐릭터 선택" : "새 캐릭터";
            _res.OutlinedText(g, title, _res.Big, accent, cx, l.Panel.Y + 30f, _res.Center);
            DrawHeader(g, l.Panel, accent);
            string sub = s.Config.Host + ":" + s.Config.Port;
            g.DrawString(sub, _res.Small, _res.Brush(Color.FromArgb(170, 180, 170)), new RectangleF(l.Panel.X, l.Panel.Y + 52f, l.Panel.Width, 16f), _res.Center);

            switch (View)
            {
                case AccountView.Login:
                case AccountView.Register: DrawLogin(g, s, l); break;
                case AccountView.List: DrawList(g, s, data, l, now); break;
                default: DrawCreate(g, s, data, heroIds, l); break;
            }
            DrawMessage(g, s, l);
        }

        /// <summary>패널 네 모서리의 금색 ㄱ자 장식.</summary>
        private void DrawCorners(IGfx g, RectangleF p, Color accent)
        {
            Pen pen = _res.Pen(Color.FromArgb(210, accent), 1.6f);
            float i = 8f, L = 18f;
            g.DrawLines(pen, new PointF[] { new PointF(p.X + i, p.Y + i + L), new PointF(p.X + i, p.Y + i), new PointF(p.X + i + L, p.Y + i) });
            g.DrawLines(pen, new PointF[] { new PointF(p.Right - i - L, p.Y + i), new PointF(p.Right - i, p.Y + i), new PointF(p.Right - i, p.Y + i + L) });
            g.DrawLines(pen, new PointF[] { new PointF(p.X + i, p.Bottom - i - L), new PointF(p.X + i, p.Bottom - i), new PointF(p.X + i + L, p.Bottom - i) });
            g.DrawLines(pen, new PointF[] { new PointF(p.Right - i - L, p.Bottom - i), new PointF(p.Right - i, p.Bottom - i), new PointF(p.Right - i, p.Bottom - i - L) });
        }

        /// <summary>입력 칸: 둥근 어두운 칸(글자 상자 배경색과 같은 색), 왼쪽 아이콘, 초점이 있으면 금빛 테두리와 번짐.</summary>
        private void DrawField(IGfx g, RectangleF f, int icon, bool focus)
        {
            using (GraphicsPath p = P.RoundPath(f.X, f.Y, f.Width, f.Height, 7f))
            {
                g.FillPath(_res.Brush(255, 18, 24, 22), p);
                if (focus) g.DrawPath(_res.Pen(55, 240, 200, 110, 5f), p);
                g.DrawPath(_res.Pen(focus ? 255 : 120, focus ? 240 : 120, focus ? 205 : 135, focus ? 120 : 130, focus ? 1.6f : 1f), p);
            }
            g.FillRectangle(_res.Brush(focus ? 70 : 40, 255, 255, 255), f.X + 36f, f.Y + 9f, 1f, f.Height - 18f);
            float cx = f.X + 18f, cy = f.Y + f.Height / 2f;
            Color ic = focus ? Color.FromArgb(240, 214, 130) : Color.FromArgb(150, 160, 152);
            SolidBrush ib = _res.Brush(ic); Pen ip = _res.Pen(ic, 2f);
            if (icon == 1)                                              // 사람
            {
                g.FillEllipse(ib, cx - 4.5f, cy - 9f, 9f, 9f);
                g.FillPie(ib, cx - 8f, cy + 1.5f, 16f, 16f, 180f, 180f);
            }
            else if (icon == 2)                                         // 자물쇠
            {
                g.DrawArc(ip, cx - 5f, cy - 10f, 10f, 12f, 180f, 180f);
                g.FillRectangle(ib, cx - 7f, cy - 1f, 14f, 10f);
                g.FillEllipse(_res.Brush(255, 18, 24, 22), cx - 1.6f, cy + 2f, 3.2f, 3.2f);
            }
            else                                                        // 이름표(마름모)
            {
                g.FillPolygon(ib, new PointF[] { new PointF(cx, cy - 9f), new PointF(cx + 8f, cy), new PointF(cx, cy + 9f), new PointF(cx - 8f, cy) });
                g.FillEllipse(_res.Brush(255, 18, 24, 22), cx - 2.5f, cy - 2.5f, 5f, 5f);
            }
        }

        /// <summary>비밀번호 보기 단추(눈 모양, 숨김 상태에서는 빗금).</summary>
        /// <summary>글자가 붙은 체크 칸. 칸 모양은 입력 칸과 같은 색으로 맞춘다.</summary>
        private void DrawCheck(IGfx g, RectangleF r, string text, bool on, bool hover)
        {
            float bs = 16f, bx = r.X + 2f, by = r.Y + (r.Height - bs) / 2f;
            Color edge = hover ? Color.FromArgb(255, 226, 140) : Color.FromArgb(150, 160, 152);
            g.FillRectangle(_res.Brush(Color.FromArgb(18, 24, 22)), bx, by, bs, bs);
            g.DrawRectangle(_res.Pen(edge, 1.4f), bx, by, bs, bs);
            if (on)
            {
                Pen tick = _res.Pen(Color.FromArgb(255, 226, 140), 2.2f);
                g.DrawLine(tick, bx + 3.5f, by + 8.5f, bx + 7f, by + 12f);
                g.DrawLine(tick, bx + 7f, by + 12f, bx + 13f, by + 4.5f);
            }
            g.DrawString(text, _res.Small, _res.Brush(hover ? Color.FromArgb(240, 236, 215) : Color.FromArgb(205, 212, 205)), bx + bs + 8f, r.Y + (r.Height - 15f) / 2f);
        }

        private void DrawEye(IGfx g, RectangleF r, bool shown, bool hover)
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            Color c = hover ? Color.FromArgb(255, 226, 140) : Color.FromArgb(160, 170, 162);
            Pen pen = _res.Pen(c, 1.8f);
            g.DrawArc(pen, cx - 9f, cy - 9f, 18f, 18f, 205f, 130f);
            g.DrawArc(pen, cx - 9f, cy - 9f, 18f, 18f, 25f, 130f);
            g.FillEllipse(_res.Brush(c), cx - 3f, cy - 3f, 6f, 6f);
            if (!shown) g.DrawLine(_res.Pen(c, 2f), cx - 8f, cy + 8f, cx + 8f, cy - 8f);
        }

        /// <summary>제목 양옆의 금빛 장식선과 마름모, 부제 아래 구분선, 위쪽 광택.</summary>
        private void DrawHeader(IGfx g, RectangleF p, Color accent)
        {
            float cx = p.X + p.Width / 2f;
            using (LinearGradientBrush gl = GfxBrush.Linear(new RectangleF(p.X + 3f, p.Y + 3f, p.Width - 6f, 70f), Color.FromArgb(46, 255, 236, 190), Color.FromArgb(0, 255, 236, 190), LinearGradientMode.Vertical))
                g.FillRectangle(gl, p.X + 3f, p.Y + 3f, p.Width - 6f, 70f);
            float ty = p.Y + 42f;
            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = cx + side * 96f, x1 = cx + side * Math.Min(p.Width / 2f - 30f, 230f);
                using (LinearGradientBrush ln = GfxBrush.Linear(new RectangleF(Math.Min(x0, x1), ty, Math.Abs(x1 - x0), 2f), side < 0 ? Color.FromArgb(0, accent) : Color.FromArgb(220, accent), side < 0 ? Color.FromArgb(220, accent) : Color.FromArgb(0, accent), LinearGradientMode.Horizontal))
                    g.FillRectangle(ln, Math.Min(x0, x1), ty, Math.Abs(x1 - x0), 2f);
                float dx = cx + side * 88f;
                g.FillPolygon(_res.Brush(Color.FromArgb(235, accent)), new PointF[] { new PointF(dx - 5f, ty + 1f), new PointF(dx, ty - 4f), new PointF(dx + 5f, ty + 1f), new PointF(dx, ty + 6f) });
            }
            using (LinearGradientBrush dv = GfxBrush.Linear(new RectangleF(p.X + 24f, p.Y + 72f, p.Width - 48f, 1f), Color.FromArgb(0, accent), Color.FromArgb(150, accent), LinearGradientMode.Horizontal))
                g.FillRectangle(dv, p.X + 24f, p.Y + 72f, (p.Width - 48f) / 2f, 1f);
            using (LinearGradientBrush dv2 = GfxBrush.Linear(new RectangleF(cx, p.Y + 72f, p.Width / 2f - 24f, 1f), Color.FromArgb(150, accent), Color.FromArgb(0, accent), LinearGradientMode.Horizontal))
                g.FillRectangle(dv2, cx, p.Y + 72f, p.Width / 2f - 24f, 1f);
        }

        private void Label(IGfx g, string text, float x, float y)
        {
            g.DrawString(text, _res.Small, _res.Brush(Color.FromArgb(205, 212, 205)), x, y);
        }

        private void DrawLogin(IGfx g, ViewerSession s, Layout l)
        {
            Label(g, "계정 이름", l.NameField.X + 2f, l.NameField.Y - 20f);
            Label(g, "비밀번호", l.PassField.X + 2f, l.PassField.Y - 20f);
            if (CapsLock && FocusField == 2)
                g.DrawString("Caps Lock 이 켜져 있습니다", _res.Small, _res.Brush(Color.FromArgb(255, 200, 110)), new RectangleF(l.PassField.X, l.PassField.Y - 21f, l.PassField.Width - 2f, 18f), RightLeft());
            DrawField(g, l.NameField, 1, FocusField == 1);
            DrawField(g, l.PassField, 2, FocusField == 2);
            DrawEye(g, l.Eye, ShowPass, Hover == BtnEye);
            DrawCheck(g, l.AutoCheck, "자동 로그인", AutoLogin, Hover == BtnAuto);
            bool reg = View == AccountView.Register, busy = s.AccountBusy;
            string label = busy ? (reg ? "가입하는 중" : "접속하는 중") : (reg ? "가입하고 시작" : "로그인");
            Button(g, l.Primary, label, !busy, Hover == BtnSubmit, true);
            if (busy)                                                                      // 글자 왼쪽에서 도는 표시
            {
                float tw = g.MeasureString(label, _res.Bold).Width, sx = l.Primary.X + l.Primary.Width / 2f - tw / 2f - 24f, sy = l.Primary.Y + l.Primary.Height / 2f - 8f;
                g.DrawArc(_res.Pen(70, 255, 255, 255, 2.4f), sx, sy, 16f, 16f, 0f, 360f);
                g.DrawArc(_res.Pen(235, 255, 226, 140, 2.4f), sx, sy, 16f, 16f, (_now / 3) % 360, 100f);
            }
            Rectangle2(g, l.Secondary, reg ? "이미 계정이 있습니다 - 로그인" : "처음이신가요? 계정 만들기", Hover == BtnToggle);
            if (reg) g.DrawString("계정 이름 4~16자(영문/숫자/_), 비밀번호 8자 이상", _res.Small, _res.Brush(Color.FromArgb(150, 160, 150)), new RectangleF(l.Panel.X, l.Panel.Y + 74f, l.Panel.Width, 16f), _res.Center);
            g.DrawString(reg ? "Tab 다음 칸     Enter 가입     Esc 로그인으로" : "Tab 다음 칸     Enter 로그인", _res.Small, _res.Brush(Color.FromArgb(150, 205, 215, 205)), new RectangleF(l.Panel.X, l.Panel.Bottom + 12f, l.Panel.Width, 16f), _res.Center);
        }

        private void DrawList(IGfx g, ViewerSession s, GameData data, Layout l, long now)
        {
            if (!s.CharsLoaded)
            {
                g.DrawString("불러오는 중...", _res.Normal, _res.Brush(Color.FromArgb(220, 226, 220)), new RectangleF(l.Panel.X, l.Panel.Y + 110f, l.Panel.Width, 22f), _res.Center);
            }
            for (int i = 0; i < l.Rows.Length && i < s.Chars.Count; ++i)
            {
                CharEntry c = s.Chars[i];
                RectangleF r = l.Rows[i];
                bool sel = i == SelChar, hov = Hover == RowBase + i;
                Color tint = Tints[(int)(c.HeroId % (uint)Tints.Length)];
                using (GraphicsPath rp = P.RoundPath(r.X, r.Y, r.Width, r.Height, 8f))
                {
                    using (LinearGradientBrush rb = GfxBrush.Linear(new RectangleF(r.X, r.Y, r.Width, r.Height + 1f), sel ? Color.FromArgb(215, 64 + tint.R / 8, 56 + tint.G / 8, 36 + tint.B / 10) : Color.FromArgb(hov ? 175 : 135, 38, 44, 54), Color.FromArgb(sel ? 215 : 135, 18, 20, 26), LinearGradientMode.Vertical))
                        g.FillPath(rb, rp);
                    if (sel) g.DrawPath(_res.Pen(65, 240, 205, 120, 5f), rp);
                    g.DrawPath(_res.Pen(sel ? 245 : 110, sel ? 240 : 130, sel ? 205 : 140, sel ? 120 : 150, sel ? 1.6f : 1f), rp);
                    GfxState st = g.Save();
                    g.SetClip(rp, CombineMode.Replace);
                    g.FillRectangle(_res.Brush(Color.FromArgb(sel ? 240 : 150, tint)), r.X, r.Y, 4f, r.Height);                 // 영웅 색 띠
                    g.Restore(st);
                }
                Badge(g, c.HeroId, data.HeroName(c.HeroId), r.X + 12f, r.Y + 7f, 36f);
                g.DrawString(c.Name, _res.Bold, _res.Brush(Color.White), new RectangleF(r.X + 58f, r.Y + 4f, r.Width - 150f, 24f), _left);
                g.DrawString(data.HeroName(c.HeroId), _res.Small, _res.Brush(Color.FromArgb(190, 200, 190)), new RectangleF(r.X + 58f, r.Y + 28f, r.Width - 150f, 18f), _left);
                string lv = "Lv." + c.Level;
                float lw = g.MeasureString(lv, _res.Bold).Width + 18f;
                RectangleF lr = new RectangleF(r.Right - lw - 12f, r.Y + r.Height / 2f - 12f, lw, 24f);
                using (GraphicsPath lp = P.RoundPath(lr.X, lr.Y, lr.Width, lr.Height, 12f))
                {
                    g.FillPath(_res.Brush(170, 58, 44, 16), lp);
                    g.DrawPath(_res.Pen(sel ? 230 : 150, 240, 200, 110, 1.2f), lp);
                }
                g.DrawString(lv, _res.Bold, _res.Brush(Color.FromArgb(255, 226, 130)), lr, _res.Center);
            }
            if (s.CharsLoaded && s.Chars.Count == 0)
                g.DrawString("캐릭터가 없습니다. 새 캐릭터를 만드세요", _res.Normal, _res.Brush(Color.FromArgb(200, 208, 200)), new RectangleF(l.Panel.X, l.Panel.Y + 110f, l.Panel.Width, 22f), _res.Center);
            bool canEnter = s.CharsLoaded && !s.AccountBusy && SelChar >= 0 && SelChar < s.Chars.Count;
            Button(g, l.Secondary, "새 캐릭터", s.CharsLoaded && !s.AccountBusy, Hover == BtnNew, false);
            Button(g, l.Primary, "게임 시작", canEnter, Hover == BtnEnter, true);
            Rectangle2(g, l.Back, "← 뒤로 (로그아웃)", Hover == BtnBack && !s.AccountBusy);
        }

        private void DrawCreate(IGfx g, ViewerSession s, GameData data, List<uint> heroIds, Layout l)
        {
            Label(g, "영웅을 고르세요", l.Panel.X + 28f, l.Panel.Y + 76f);
            for (int i = 0; i < l.Heroes.Length; ++i)
            {
                RectangleF r = l.Heroes[i];
                bool sel = i == SelHero, hov = Hover == HeroBase + i;
                Color tint = WorldRenderer.HeroColor(heroIds[i]);
                using (LinearGradientBrush cb = GfxBrush.Linear(new RectangleF(r.X, r.Y, r.Width, r.Height + 1f), sel ? Color.FromArgb(235, 40 + tint.R / 4, 36 + tint.G / 4, 34 + tint.B / 4) : Color.FromArgb(hov ? 205 : 170, 34, 40, 50), Color.FromArgb(sel ? 235 : 170, 14, 16, 22), LinearGradientMode.Vertical))
                    g.FillRectangle(cb, r.X, r.Y, r.Width, r.Height);
                if (sel)
                {
                    g.DrawRectangle(_res.Pen(70, tint.R, tint.G, tint.B, 5f), r.X - 1f, r.Y - 1f, r.Width + 2f, r.Height + 2f);          // 바깥 빛
                    g.FillRectangle(_res.Brush(Color.FromArgb(230, tint)), r.X, r.Bottom - 4f, r.Width, 4f);                           // 영웅 색 밑줄
                }
                g.DrawRectangle(_res.Pen(sel ? 255 : (hov ? 190 : 110), sel ? 240 : 150, sel ? 214 : 160, sel ? 150 : 150, sel ? 1.8f : 1f), r.X, r.Y, r.Width, r.Height);
                Badge(g, heroIds[i], data.HeroName(heroIds[i]), r.X + 12f, r.Y + r.Height / 2f - 20f, 40f);
                g.DrawString(data.HeroName(heroIds[i]), _res.Bold, _res.Brush(Color.White), new RectangleF(r.X + 60f, r.Y, r.Width - 64f, r.Height), _left);
            }
            if (Heroes != null && SelHero >= 0 && SelHero < heroIds.Count) Heroes.DrawHeroDetail(g, data, heroIds[SelHero], l.Detail, Environment.TickCount64);
            Label(g, "캐릭터 이름 (한글/영문/숫자 2~12자)", l.CharField.X + 2f, l.CharField.Y - 20f);
            DrawField(g, l.CharField, 3, FocusField == 3);
            Button(g, l.Secondary, "뒤로", !s.AccountBusy, Hover == BtnCancel, false);
            Button(g, l.Primary, "만들기", !s.AccountBusy && l.Heroes.Length > 0, Hover == BtnCreate, true);
        }

        private void DrawMessage(IGfx g, ViewerSession s, Layout l)
        {
            string m = s.AccountMessage;
            if (m == null && s.AccountBusy) m = "처리 중...";
            if (m == null) return;
            bool err = s.AccountMessageIsError;
            Color c = err ? Color.FromArgb(255, 160, 150) : Color.FromArgb(175, 238, 175);
            float tw = g.MeasureString(m, _res.Small).Width, cw = Math.Min(l.Message.Width, tw + 40f), cx = l.Message.X + (l.Message.Width - cw) / 2f;
            using (GraphicsPath p = P.RoundPath(cx, l.Message.Y, cw, l.Message.Height, 11f))
            {
                g.FillPath(_res.Brush(err ? Color.FromArgb(90, 120, 24, 20) : Color.FromArgb(80, 24, 90, 40)), p);
                g.DrawPath(_res.Pen(Color.FromArgb(140, c), 1f), p);
            }
            g.FillEllipse(_res.Brush(Color.FromArgb(230, c)), cx + 10f, l.Message.Y + l.Message.Height / 2f - 3f, 6f, 6f);
            g.DrawString(m, _res.Small, _res.Brush(c), new RectangleF(cx + 18f, l.Message.Y, cw - 22f, l.Message.Height), _res.Center);
        }

        private StringFormat _rightLeft;
        private StringFormat RightLeft()
        {
            if (_rightLeft == null) { _rightLeft = new StringFormat(); _rightLeft.Alignment = StringAlignment.Far; _rightLeft.LineAlignment = StringAlignment.Center; }
            return _rightLeft;
        }

        private static readonly Color[] Tints = {
            Color.FromArgb(220, 110, 90), Color.FromArgb(110, 190, 120), Color.FromArgb(110, 150, 230), Color.FromArgb(225, 190, 90), Color.FromArgb(180, 120, 220), Color.FromArgb(100, 200, 210)
        };

        /// <summary>영웅 표식: 영웅마다 정해진 색의 원 안에 이름 첫 글자.</summary>
        private void Badge(IGfx g, uint heroId, string name, float x, float y, float size)
        {
            Color c = Tints[(int)(heroId % (uint)Tints.Length)];
            g.FillEllipse(_res.Brush(Color.FromArgb(230, c)), x, y, size, size);
            g.DrawEllipse(_res.Pen(180, 255, 255, 255, 1.2f), x, y, size, size);
            string ch = string.IsNullOrEmpty(name) ? "?" : name.Substring(0, 1);
            _res.OutlinedText(g, ch, size >= 44f ? _res.Big : _res.Bold, Color.White, x + size / 2f, y + size / 2f, _res.Center);
        }

        private void Button(IGfx g, RectangleF r, string text, bool enabled, bool hover, bool primary)
        {
            int a = enabled ? 245 : 120;
            Color top = primary ? Color.FromArgb(a, 236, 196, 104) : Color.FromArgb(a, 82, 92, 110);
            Color bot = primary ? Color.FromArgb(a, 176, 128, 44) : Color.FromArgb(a, 42, 48, 60);
            if (enabled && hover) { top = primary ? Color.FromArgb(a, 255, 226, 140) : Color.FromArgb(a, 108, 120, 142); bot = primary ? Color.FromArgb(a, 206, 150, 56) : Color.FromArgb(a, 56, 64, 80); }
            using (GraphicsPath p = P.RoundPath(r.X, r.Y, r.Width, r.Height, 8f))
            {
                if (enabled && hover) g.DrawPath(_res.Pen(80, primary ? 255 : 200, primary ? 220 : 210, primary ? 130 : 240, 5f), p);
                using (LinearGradientBrush b = GfxBrush.Linear(new RectangleF(r.X, r.Y, r.Width, r.Height + 1f), top, bot, LinearGradientMode.Vertical))
                    g.FillPath(b, p);
                GfxState st = g.Save();
                g.SetClip(p, CombineMode.Replace);
                g.FillRectangle(_res.Brush(enabled ? 60 : 20, 255, 255, 255), r.X, r.Y, r.Width, r.Height * 0.48f);                       // 위쪽 광택
                g.FillRectangle(_res.Brush(enabled ? 46 : 20, 0, 0, 0), r.X, r.Bottom - 3f, r.Width, 3f);                                 // 아래쪽 어두운 가장자리
                if (enabled && primary)                                                                                                   // 가끔 지나가는 빛줄기
                {
                    float ph = (_now % 3400) / 3400f;
                    if (ph < 0.4f)
                    {
                        float sx = r.X + (ph / 0.4f) * (r.Width + 120f) - 70f;
                        using (LinearGradientBrush s1 = GfxBrush.Linear(new RectangleF(sx, r.Y, 30f, r.Height), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(95, 255, 255, 255), LinearGradientMode.Horizontal)) g.FillRectangle(s1, sx, r.Y, 30f, r.Height);
                        using (LinearGradientBrush s2 = GfxBrush.Linear(new RectangleF(sx + 30f, r.Y, 30f, r.Height), Color.FromArgb(95, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Horizontal)) g.FillRectangle(s2, sx + 30f, r.Y, 30f, r.Height);
                    }
                }
                g.Restore(st);
                g.DrawPath(_res.Pen(enabled ? 235 : 90, primary ? 255 : 200, primary ? 236 : 210, primary ? 180 : 230, 1.4f), p);
            }
            Color tc = enabled ? (primary ? Color.FromArgb(46, 28, 4) : Color.White) : Color.FromArgb(150, 150, 150);
            RectangleF tr = new RectangleF(r.X, r.Y + (r.Height - 20f) / 2f, r.Width, 22f);
            if (enabled && primary) g.DrawString(text, _res.Bold, _res.Brush(Color.FromArgb(120, 255, 240, 200)), new RectangleF(tr.X, tr.Y + 1f, tr.Width, tr.Height), _res.Center);       // 새긴 듯한 글자
            g.DrawString(text, _res.Bold, _res.Brush(tc), tr, _res.Center);
        }

        private void Rectangle2(IGfx g, RectangleF r, string text, bool hover)
        {
            g.DrawString(text, _res.Small, _res.Brush(hover ? Color.FromArgb(255, 232, 160) : Color.FromArgb(190, 200, 215)), r, _res.Center);
        }
    }
}
