//***************************************************************************
// GameCanvas.Account.cs : 계정 로그인 / 캐릭터 선택 화면의 입력과 글자 상자(TextBox) 관리.
// 그리기와 자리는 AccountScreen, 상태는 ViewerSession 이 맡고, 여기서는 마우스/키를 그쪽 동작으로 이어 준다.
// 글자 입력(한글 IME 포함)은 채팅 입력처럼 캔버스 위에 올린 TextBox 가 받는다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using GameViewer.App.Render;
using GameViewer.Core;
using GameViewer.Core.Audio;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;

namespace GameViewer.App
{
    public sealed partial class GameCanvas
    {
        private AccountScreen _acct;
        private readonly TextBox _acctName = new TextBox(), _acctPass = new TextBox(), _charName = new TextBox();
        private AccountView _acctShown = (AccountView)(-1);         // 글자 상자를 마지막으로 맞춘 화면
        private bool _acctPrefilled;

        // ------------------------------------------------------------------ 자동 로그인(토큰과 마지막 캐릭터를 login.json 에 기억한다. 비밀번호는 저장하지 않는다)

        private SavedLogin _savedLogin;                 // 파일에 적어 둔 값(없으면 null)
        private string LoginKey { get { return SavedLogin.ServerKey(_cfg.Host, _cfg.Port); } }

        /// <summary>시작할 때 저장된 로그인을 읽어 둔다. 설정에서 끄면 파일도 버린다.</summary>
        private void LoadSavedLogin()
        {
            if (!_view.Settings.AutoLogin) { SavedLogin.Delete(_loginPath); _savedLogin = null; return; }
            _savedLogin = SavedLogin.Load(_loginPath);
        }

        /// <summary>새 세션에 저장된 로그인을 이어 준다(이 서버용이고 만료 전일 때만). 로그아웃 직후, 명령행 계정, 이미 로그인 중인 세션에는 쓰지 않는다.</summary>
        private void SeedSavedLogin(ViewerSession s)
        {
            if (!_cfg.UseAccount || _cfg.AccountName.Length > 0 || _logoutRequested || !_view.Settings.AutoLogin || _savedLogin == null) return;
            if (!_savedLogin.UsableFor(LoginKey, SavedLogin.UnixNow())) { ForgetSavedLogin(); return; }
            s.SeedLogin(_savedLogin.Token, _savedLogin.CharId);
        }

        private void HookLoginPersistence(ViewerSession s)
        {
            s.TokenIssued = OnTokenIssued; s.CharChosen = OnCharChosen; s.LoginForgotten = ForgetSavedLogin;
        }

        private void OnTokenIssued(string token, uint expiresInSec)
        {
            if (!_view.Settings.AutoLogin) return;
            _savedLogin = new SavedLogin { Server = LoginKey, Token = token, CharId = 0, ExpiresAtUnix = expiresInSec > 0 ? SavedLogin.UnixNow() + expiresInSec : 0 };
            _savedLogin.Save(_loginPath);
        }

        private void OnCharChosen(ulong charId)
        {
            if (_savedLogin == null || !_view.Settings.AutoLogin || _savedLogin.CharId == charId) return;
            _savedLogin.CharId = charId;
            _savedLogin.Save(_loginPath);
        }

        private void ForgetSavedLogin()
        {
            _savedLogin = null;
            SavedLogin.Delete(_loginPath);
        }

        private void ToggleAutoLogin()
        {
            _view.Settings.AutoLogin = !_view.Settings.AutoLogin;
            if (!_view.Settings.AutoLogin) ForgetSavedLogin();
            _view.Settings.Save(_settingsPath);
        }

        private void SetupAccountUi()
        {
            _acct = new AccountScreen(_renderer.Res);
            _acct.Heroes = _start;                  // 캐릭터 만들기의 영웅 상세(그림/능력치/스킬)를 시작 화면과 같은 그리기로 보여 준다
            TextBox[] boxes = { _acctName, _acctPass, _charName };
            foreach (TextBox t in boxes)
            {
                t.Visible = false; t.BorderStyle = BorderStyle.None;                      // 칸 테두리/아이콘은 AccountScreen 이 그린다(상자는 그 안쪽에 놓인다)
                t.BackColor = Color.FromArgb(18, 24, 22); t.ForeColor = Color.FromArgb(236, 240, 236);          // AccountScreen.DrawField 의 칸 색과 같아야 한다
                t.Font = new Font(_renderer.Res.FontFamily, 12f);
                t.KeyDown += AccountBoxKeyDown;
                Controls.Add(t);
            }
            _acctName.MaxLength = AccountLimits.NameBytes - 1; _acctName.ImeMode = ImeMode.Disable;
            _acctPass.MaxLength = AccountLimits.PasswordMax; _acctPass.ImeMode = ImeMode.Disable; _acctPass.UseSystemPasswordChar = true;
            _charName.MaxLength = AccountLimits.CharNameMax;
            _acctName.PlaceholderText = "계정 이름"; _acctPass.PlaceholderText = "비밀번호"; _charName.PlaceholderText = "캐릭터 이름";
        }

        // ------------------------------------------------------------------ 매 틱: 화면 종류와 글자 상자를 상태에 맞춘다

        private void SyncAccountUi()
        {
            ViewerSession s = _session;
            if (s == null || _demoMode || !s.AccountUi)
            {
                HideAccountBoxes();
                _acctShown = (AccountView)(-1);
                if (_acctPass.Text.Length > 0) _acctPass.Text = "";             // 비밀번호는 화면을 떠나면 지운다
                if (_acct.ShowPass) { _acct.ShowPass = false; _acctPass.UseSystemPasswordChar = true; }
                return;
            }
            if (s.State == SessionState.Authenticating)
            {
                if (_acct.View != AccountView.Login && _acct.View != AccountView.Register) _acct.View = AccountView.Login;
            }
            else
            {
                if (_acct.View != AccountView.List && _acct.View != AccountView.Create) { _acct.View = AccountView.List; _acct.SelChar = 0; }
                ulong made = s.TakeNewChar();
                if (made != 0)
                {
                    for (int i = 0; i < s.Chars.Count; ++i) if (s.Chars[i].CharId == made) _acct.SelChar = i;
                    _acct.View = AccountView.List; _charName.Text = "";
                }
                if (s.CharsLoaded && s.Chars.Count == 0 && _acct.View == AccountView.List) EnterCreate();
                if (_acct.SelChar >= s.Chars.Count) _acct.SelChar = Math.Max(0, s.Chars.Count - 1);
            }

            AccountScreen.Layout l = AccountScreen.Compute(ClientSize.Width, ClientSize.Height, _acct.View, s.Chars.Count, _data.HeroIds().Count);
            bool login = _acct.View == AccountView.Login || _acct.View == AccountView.Register;
            PlaceBox(_acctName, l.NameBox, login, s.AccountBusy);
            PlaceBox(_acctPass, l.PassBox, login, s.AccountBusy);
            PlaceBox(_charName, l.CharNameBox, _acct.View == AccountView.Create, s.AccountBusy);
            _acct.FocusField = _acctName.Focused ? 1 : _acctPass.Focused ? 2 : _charName.Focused ? 3 : 0;
            _acct.CapsLock = Control.IsKeyLocked(Keys.CapsLock);
            _acct.AutoLogin = _view.Settings.AutoLogin;
            if (_acctShown != _acct.View)
            {
                _acctShown = _acct.View;
                if (login)
                {
                    if (!_acctPrefilled) { _acctPrefilled = true; _acctName.Text = _cfg.AccountName ?? ""; }
                    (_acctName.Text.Length > 0 ? _acctPass : _acctName).Focus();
                }
                else if (_acct.View == AccountView.Create) _charName.Focus();
                else Focus();
            }
        }

        private static void PlaceBox(TextBox t, RectangleF r, bool visible, bool busy)
        {
            if (visible)
            {
                // 칸(r) 안에서 세로 가운데로: 테두리 없는 한 줄 글자 상자의 높이는 글꼴이 정한다
                int top = (int)(r.Y + Math.Max(0f, (r.Height - t.Height) / 2f));
                if (t.Left != (int)r.X || t.Top != top || t.Width != (int)r.Width) t.SetBounds((int)r.X, top, (int)r.Width, t.Height);
            }
            t.ReadOnly = busy;
            if (t.Visible != visible) t.Visible = visible;
        }

        private void HideAccountBoxes()
        {
            bool had = _acctName.Visible || _acctPass.Visible || _charName.Visible;
            _acctName.Visible = false; _acctPass.Visible = false; _charName.Visible = false;
            if (had && !IsDisposed) Focus();
        }

        // ------------------------------------------------------------------ 동작

        private void EnterCreate()
        {
            List<uint> ids = _data.HeroIds();
            _acct.View = AccountView.Create;
            _acct.SelHero = Math.Max(0, ids.IndexOf(_cfg.HeroId));          // 시작 화면에서 고른 영웅을 처음 선택으로
            _session.ClearAccountMessage();
        }

        private void SubmitLogin()
        {
            _session.Authenticate(_acctName.Text, _acctPass.Text, _acct.View == AccountView.Register, Now);
        }

        private void SubmitCreate()
        {
            List<uint> ids = _data.HeroIds();
            if (ids.Count == 0) return;
            _session.CreateChar(ids[Math.Max(0, Math.Min(ids.Count - 1, _acct.SelHero))], _charName.Text, Now);
        }

        private void EnterGame()
        {
            if (_acct.SelChar < 0 || _acct.SelChar >= _session.Chars.Count) return;
            _session.SelectChar(_session.Chars[_acct.SelChar], Now);
        }

        private void ToggleRegister()
        {
            _acct.View = _acct.View == AccountView.Register ? AccountView.Login : AccountView.Register;
            _session.ClearAccountMessage();
        }

        /// <summary>뒤로: 로그아웃하고 로그인 화면으로. 연결과 토큰을 버리고 새 세션으로 다시 접속한다(자동 로그인은 하지 않는다).</summary>
        private void Logout()
        {
            _logoutRequested = true;
            ForgetSavedLogin();                     // 로그아웃: 다음 실행에도 자동으로 들어가지 않는다
            try { StartSession(); } finally { _logoutRequested = false; }
            _acct.View = AccountView.Login; _acct.SelChar = 0; _acct.ShowPass = false;
            _acctPass.UseSystemPasswordChar = true; _acctPass.Text = ""; _charName.Text = "";
        }

        private void CancelCreate()
        {
            if (_session.Chars.Count == 0) { Logout(); return; }             // 캐릭터가 하나도 없으면 돌아갈 목록이 없다: 로그인 화면으로
            _acct.View = AccountView.List; _session.ClearAccountMessage();
        }

        /// <summary>Enter: 지금 화면의 기본 동작.</summary>
        private void AccountActivate()
        {
            switch (_acct.View)
            {
                case AccountView.Login: case AccountView.Register: SubmitLogin(); break;
                case AccountView.Create: SubmitCreate(); break;
                default: EnterGame(); break;
            }
        }

        // ------------------------------------------------------------------ 입력

        private void AccountBoxKeyDown(object sender, KeyEventArgs e)
        {
            if (_session == null || !_session.AccountUi) return;
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; if (!_session.AccountBusy) AccountActivate(); }
            else if (e.KeyCode == Keys.Tab)
            {
                e.SuppressKeyPress = true; e.Handled = true;
                if (sender == _acctName) _acctPass.Focus(); else if (sender == _acctPass) _acctName.Focus();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true; e.Handled = true;
                if (_acct.View == AccountView.Register) ToggleRegister(); else if (_acct.View == AccountView.Create) CancelCreate();
            }
        }

        /// <summary>글자 상자가 아닌 캔버스가 키를 받을 때(목록/영웅 고르기).</summary>
        private void AccountKey(KeyEventArgs e)
        {
            if (_session.AccountBusy) return;
            Keys k = e.KeyCode;
            if (_acct.View == AccountView.List)
            {
                int n = _session.Chars.Count;
                if (n > 0 && (k == Keys.Up || k == Keys.Left)) _acct.SelChar = (_acct.SelChar + n - 1) % n;
                else if (n > 0 && (k == Keys.Down || k == Keys.Right)) _acct.SelChar = (_acct.SelChar + 1) % n;
                else if (k >= Keys.D1 && k <= Keys.D9 && k - Keys.D1 < n) _acct.SelChar = k - Keys.D1;
                else if (k == Keys.Enter || k == Keys.Return || k == Keys.Space) EnterGame();
                else if (k == Keys.N) EnterCreate();
                else if (k == Keys.Escape) Logout();
            }
            else if (_acct.View == AccountView.Create)
            {
                int n = _data.HeroIds().Count;
                if (n > 0 && k == Keys.Left) _acct.SelHero = (_acct.SelHero + n - 1) % n;
                else if (n > 0 && k == Keys.Right) _acct.SelHero = (_acct.SelHero + 1) % n;
                else if (k == Keys.Enter || k == Keys.Return) SubmitCreate();
                else if (k == Keys.Escape) CancelCreate();
            }
            else if (k == Keys.Enter || k == Keys.Return) SubmitLogin();
            else if (k == Keys.Escape && _acct.View == AccountView.Register) ToggleRegister();
        }

        private void AccountMouseMove(MouseEventArgs e)
        {
            _acct.Hover = _acct.HitTest(_view.Width, _view.Height, _session, _data, e.X, e.Y);
            Cursor = _acct.Hover != AccountScreen.BtnNone ? Cursors.Hand : Cursors.Default;
        }

        private void AccountMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _session.AccountBusy) return;
            int id = _acct.HitTest(_view.Width, _view.Height, _session, _data, e.X, e.Y);
            if (id == AccountScreen.BtnNone) return;
            if (_sfx.Enabled) _sfx.Play(SfxKind.UiTick, 0.6f);
            if (id >= AccountScreen.HeroBase) { _acct.SelHero = id - AccountScreen.HeroBase; return; }
            if (id >= AccountScreen.RowBase)
            {
                _acct.SelChar = id - AccountScreen.RowBase;
                if (e.Clicks >= 2) EnterGame();
                return;
            }
            switch (id)
            {
                case AccountScreen.BtnSubmit: SubmitLogin(); break;
                case AccountScreen.BtnToggle: ToggleRegister(); break;
                case AccountScreen.BtnAuto: ToggleAutoLogin(); break;
                case AccountScreen.BtnEye: _acct.ShowPass = !_acct.ShowPass; _acctPass.UseSystemPasswordChar = !_acct.ShowPass; _acctPass.Focus(); break;
                case AccountScreen.BtnEnter: EnterGame(); break;
                case AccountScreen.BtnNew: EnterCreate(); break;
                case AccountScreen.BtnBack: Logout(); break;
                case AccountScreen.BtnCreate: SubmitCreate(); break;
                case AccountScreen.BtnCancel: CancelCreate(); break;
            }
        }
    }
}
