//***************************************************************************
// ViewerSession.Account.cs : 계정 로그인 -> 캐릭터 선택 흐름(서버의 RequireAccountAuth 와 짝).
//   접속 -> Authenticating(로그인/가입 화면) -> CharSelect(캐릭터 목록/만들기) -> LoggingIn -> Entering -> InZone
// 화면(App)은 이 클래스의 상태와 메서드만 쓴다: Authenticate / SelectChar / CreateChar / ReturnToCharSelect.
// 토큰을 기억해 두므로 연결이 끊겨 자동 재접속할 때는 로그인 화면 없이 토큰으로 다시 인증하고,
// 마지막에 고른 캐릭터로 바로 로그인한다(캐릭터 선택에서 끊겼으면 목록으로 돌아간다).
//***************************************************************************
using System;
using System.Collections.Generic;
using GameViewer.Core.Protocol;

namespace GameViewer.Core
{
    public sealed partial class ViewerSession
    {
        /// <summary>캐릭터 목록(CharSelect 에서 쓴다).</summary>
        public readonly List<CharEntry> Chars = new List<CharEntry>();
        public bool CharsLoaded { get; private set; }
        /// <summary>요청을 보내고 응답을 기다리는 중(이 동안 화면은 입력을 막는다).</summary>
        public bool AccountBusy { get; private set; }
        /// <summary>화면에 보일 마지막 안내/오류 문구(없으면 null).</summary>
        public string AccountMessage { get; private set; }
        public bool AccountMessageIsError { get; private set; }
        public ulong AccountId { get; private set; }
        /// <summary>방금 만든 캐릭터(화면이 목록에서 골라 보여 준다). 한 번 읽으면 비운다.</summary>
        public ulong NewCharId { get; private set; }

        /// <summary>계정 화면을 그려야 하는 상태인가(로그인 화면 또는 캐릭터 선택).</summary>
        public bool AccountUi { get { return State == SessionState.Authenticating || State == SessionState.CharSelect; } }
        public bool AccountMode { get { return Config.UseAccount; } }
        public bool HasToken { get { return _token.Length > 0; } }

        private string _token = "";
        private ulong _selectedChar;            // 마지막으로 고른 캐릭터(재접속하면 이것으로 바로 로그인)
        private string _pendingName = "", _pendingPw = "";
        private bool _registering;
        private bool _autoLoginTried;

        /// <summary>비밀번호 로그인으로 새 토큰을 받았다(토큰, 남은 초). 자동 로그인 저장용: 화면 쪽이 파일에 적는다.</summary>
        public Action<string, uint> TokenIssued;
        /// <summary>캐릭터로 로그인을 시작했다(0 이면 고른 캐릭터가 거절되어 비웠다). 자동 로그인이 마지막 캐릭터를 기억하는 데 쓴다.</summary>
        public Action<ulong> CharChosen;
        /// <summary>서버가 토큰을 받아 주지 않는다(깨졌거나 만료). 저장된 자동 로그인을 버릴 때 쓴다.</summary>
        public Action LoginForgotten;

        /// <summary>
        /// 저장해 둔 로그인(토큰과 마지막 캐릭터)으로 시작한다. 접속이 끝나면 토큰으로 인증하고, 캐릭터가 있으면 그 캐릭터로 바로 들어간다.
        /// Start 전에 부른다. 이미 로그인 정보가 있으면(존 바꾸기/재접속) 건드리지 않는다.
        /// </summary>
        public void SeedLogin(string token, ulong charId)
        {
            if (string.IsNullOrEmpty(token) || _token.Length > 0 || State != SessionState.Idle) return;
            _token = token; _selectedChar = charId;
        }

        private void SetAccountMessage(string text, bool error) { AccountMessage = text; AccountMessageIsError = error; }

        /// <summary>접속이 끝난 직후: 토큰이 있으면 토큰으로, 없으면 명령행 계정으로 로그인하고, 그것도 없으면 로그인 화면을 기다린다.</summary>
        private void BeginAccount(long now)
        {
            State = SessionState.Authenticating; AccountBusy = false; _registering = false;
            if (_token.Length > 0)
            {
                StatusText = "로그인 확인 중..."; AccountBusy = true;
                Net.Send(AccountBuild.TokenLogin(_token));
                return;
            }
            StatusText = "계정 로그인";
            if (!_autoLoginTried && Config.AccountName.Length > 0 && Config.AccountPassword.Length > 0)
            {
                _autoLoginTried = true;                     // 틀린 비밀번호로 자동 재접속이 되풀이되지 않게 한 번만
                Authenticate(Config.AccountName, Config.AccountPassword, false, now);
            }
        }

        /// <summary>로그인 또는 가입(가입이 성공하면 이어서 로그인한다). 보낼 수 없으면 false 이고 AccountMessage 에 이유가 있다.</summary>
        public bool Authenticate(string name, string password, bool register, long now)
        {
            if (State != SessionState.Authenticating || AccountBusy) return false;
            name = (name ?? "").Trim();
            string err = AccountText.CheckCredentials(name, password, register);
            if (err != null) { SetAccountMessage(err, true); return false; }
            _pendingName = name; _pendingPw = password; _registering = register;
            AccountBusy = true; SetAccountMessage(register ? "계정을 만드는 중..." : "로그인 중...", false);
            if (!Net.Send(register ? AccountBuild.Register(name, password) : AccountBuild.Login(name, password)))
            {
                AccountBusy = false; SetAccountMessage("서버에 보내지 못했습니다", true);
                return false;
            }
            return true;
        }

        /// <summary>목록의 캐릭터로 게임에 들어간다.</summary>
        public bool SelectChar(CharEntry c, long now)
        {
            if (State != SessionState.CharSelect || AccountBusy) return false;
            return LoginChar(c.CharId, c.HeroId, now);
        }

        private bool LoginChar(ulong charId, uint heroId, long now)
        {
            _selectedChar = charId;
            CharChosen?.Invoke(charId);
            for (int i = 0; i < Chars.Count; ++i) if (Chars[i].CharId == charId && !string.IsNullOrEmpty(Chars[i].Name)) { World.SelfName = Chars[i].Name; break; }
            Config.CharId = charId; Config.HeroId = heroId;         // 영웅은 캐릭터에 묶여 있다(서버도 요청 영웅을 무시한다)
            World.SelfId = charId;
            State = SessionState.LoggingIn; StatusText = "로그인 중...";
            SetAccountMessage(null, false);
            return Net.Send(Build.GwLoginReq(charId));
        }

        public bool CreateChar(uint heroId, string name, long now)
        {
            if (State != SessionState.CharSelect || AccountBusy) return false;
            name = (name ?? "").Trim();
            string err = AccountText.CheckCharName(name);
            if (err != null) { SetAccountMessage(err, true); return false; }
            AccountBusy = true; SetAccountMessage("캐릭터를 만드는 중...", false);
            if (!Net.Send(AccountBuild.CharCreate(heroId, name))) { AccountBusy = false; SetAccountMessage("서버에 보내지 못했습니다", true); return false; }
            return true;
        }

        /// <summary>안내/오류 문구를 지운다(화면을 바꿀 때).</summary>
        public void ClearAccountMessage() { if (!AccountBusy) SetAccountMessage(null, false); }

        /// <summary>이전 세션의 로그인(토큰/고른 캐릭터)을 이어받는다. 존을 바꾸려고 세션을 새로 만들 때 다시 로그인하지 않게 한다.</summary>
        public void AdoptLogin(ViewerSession prev)
        {
            if (prev == null || prev == this) return;
            _token = prev._token; AccountId = prev.AccountId; _selectedChar = prev._selectedChar; World.SelfName = prev.World.SelfName; _autoLoginTried = prev._autoLoginTried;
        }

        /// <summary>--user/--password 자동 로그인을 이 세션에서는 하지 않는다(로그아웃 뒤에 곧바로 다시 로그인되지 않게).</summary>
        public void SuppressAutoLogin() { _autoLoginTried = true; }

        public ulong TakeNewChar() { ulong id = NewCharId; NewCharId = 0; return id; }

        /// <summary>게임 중 캐릭터를 바꾸려고: 연결을 새로 맺고(토큰으로 다시 인증) 캐릭터 목록으로 돌아간다.</summary>
        public void ReturnToCharSelect(long now)
        {
            if (!Config.UseAccount || SendOverride != null) return;
            Leave();
            _selectedChar = 0; _wasInZone = false; World.Clear();
            ReconnectNow(now);
        }

        private void LoginRejected(GatewayResult reason)
        {
            _selectedChar = 0; AccountBusy = false;
            CharChosen?.Invoke(0);
            State = SessionState.CharSelect; StatusText = "캐릭터 선택";
            if (!CharsLoaded) { AccountBusy = true; Net.Send(AccountBuild.CharList()); }          // 저장된/기억한 캐릭터로 바로 들어가다 거절되면 목록이 아직 없다: 받아 와서 고르게 한다
            string why;
            switch (reason)
            {
                case GatewayResult.AlreadyLoggedIn: why = "이미 접속 중인 캐릭터입니다"; break;
                case GatewayResult.InvalidCharId: why = "캐릭터를 찾을 수 없습니다"; break;
                case GatewayResult.NotLoggedIn: why = "계정 로그인이 필요합니다"; break;
                default: why = reason.ToString(); break;
            }
            SetAccountMessage("접속하지 못했습니다: " + why, true);
        }

        private void DispatchAccount(Frame f, long now)
        {
            switch (f.Type)
            {
                case AccountPacketType.AuthRes: OnAuthRes(GwAuthRes.Parse(f.Data), now); break;
                case AccountPacketType.CharListRes: OnCharList(GwCharListRes.Parse(f.Data)); break;
                case AccountPacketType.CharCreateRes: OnCharCreate(GwCharCreateRes.Parse(f.Data)); break;
            }
        }

        private void OnAuthRes(GwAuthRes r, long now)
        {
            AccountBusy = false;
            if (_registering)
            {
                _registering = false;
                if (r.Result != AccountResult.Ok) { SetAccountMessage(AccountText.Describe(r.Result), true); return; }
                AccountBusy = true; SetAccountMessage("계정을 만들었습니다. 로그인하는 중...", false);      // 가입은 로그인 상태를 바꾸지 않으므로 이어서 로그인한다
                Net.Send(AccountBuild.Login(_pendingName, _pendingPw));
                return;
            }
            if (r.Result != AccountResult.Ok)
            {
                _pendingPw = "";
                if (r.Result == AccountResult.InvalidToken || r.Result == AccountResult.TokenExpired) { _token = ""; _selectedChar = 0; LoginForgotten?.Invoke(); }
                if (State != SessionState.Authenticating && State != SessionState.CharSelect) return;       // 화면이 없는 때 온 뜻밖의 응답
                SetAccountMessage(AccountText.Describe(r.Result), true);
                if (State == SessionState.CharSelect && _token.Length == 0) State = SessionState.Authenticating;
                return;
            }
            if (r.Token.Length > 0) { _token = r.Token; TokenIssued?.Invoke(r.Token, r.ExpiresInSec); }        // 토큰 로그인의 응답에는 새 토큰이 없다(만료 전까지 같은 토큰을 다시 쓴다)
            AccountId = r.AccountId; _pendingPw = "";
            SetAccountMessage(null, false);
            if (_selectedChar != 0) { LoginChar(_selectedChar, Config.HeroId, now); return; }        // 재접속/존 바꾸기: 고른 캐릭터로 바로 들어간다
            State = SessionState.CharSelect; StatusText = "캐릭터 선택"; CharsLoaded = false; AccountBusy = true;
            Net.Send(AccountBuild.CharList());
        }

        private void OnCharList(GwCharListRes r)
        {
            AccountBusy = false;
            if (r.Result != AccountResult.Ok) { SetAccountMessage(AccountText.Describe(r.Result), true); return; }
            Chars.Clear(); Chars.AddRange(r.Chars); CharsLoaded = true;
            SetAccountMessage(null, false);
        }

        private void OnCharCreate(GwCharCreateRes r)
        {
            AccountBusy = false;
            if (r.Result != AccountResult.Ok) { SetAccountMessage(AccountText.Describe(r.Result), true); return; }
            Chars.Add(r.Char); NewCharId = r.Char.CharId;
            SetAccountMessage("'" + r.Char.Name + "' 캐릭터를 만들었습니다", false);
        }
    }
}
