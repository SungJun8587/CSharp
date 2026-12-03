//***************************************************************************
// NpcDialogWindow.cs : NPC 대화창. 왼쪽에 NPC 초상(종류 색 테두리와 칭호), 오른쪽에 글이 한 글자씩 나타나며(Enter/Space 로 한 번에 보임)
// 이야기를 쪽 단위로 넘겨 읽고, 마지막 쪽에서 선물(판다)을 받을지 고른다.
// 상태는 클라이언트가 가진 정보로 정한다: 받을 수 있음(레벨이 되고 아직 없음) / 레벨 부족 / 이미 받음.
// 받는 일은 서버가 판정한다(거리/레벨/보유). 단추를 누르면 요청을 보내고, 결과(UiNpcTalk.GiftSeq 가 바뀜)가 오면 인사말이나 사유를 보여 준다.
//***************************************************************************
using System;
using System.Collections.Generic;
using Core.Ui;
using GameViewer.Core.Data;

namespace GameViewer.Core.Ui
{
    public enum NpcTalkState { Ready, TooLow, Done }

    /// <summary>지금 말을 거는 NPC 와 서버 연결(대화창이 열릴 때 채운다). 데모처럼 서버가 없으면 Gift 가 null 이거나 false 를 돌려준다.</summary>
    public sealed class UiNpcTalk
    {
        public NpcRow Npc;
        public bool QuickQuests;               // true 면 퀘스트 대화창에는 대화가 필요한 것(QuestQuick.NeedsDialog)만 보인다(나머지는 앱이 바로 받고 완료한다)
        public uint FocusQuest;                // 퀘스트 대화창이 열릴 때 먼저 보일 퀘스트(추적창에서 완료하러 온 경우). 창이 한 번 쓰고 비운다
        public Func<NpcTalkState> State = delegate { return NpcTalkState.Done; };
        public Func<string, string> Fill;      // 기본은 {level} 만 NPC 의 필요 레벨로 채운다. GameCanvas 가 계급 자리표시자까지 채우는 것으로 바꾼다 // 대사의 {level} {rank} 같은 자리표시자를 채운다
        public Action OpenShop;                                    // Shop NPC 의 [상점 열기]: 상점 창을 연다(데모를 포함해 항상 열 수 있다)
        public Func<bool> Gift;                                    // 선물 요청을 보낸다. 보내지 못하면(서버에 연결 안 됨) false
        public Func<int> GiftSeq = delegate { return 0; };         // 결과가 올 때마다 오르는 번호
        public Func<byte> GiftResult = delegate { return 0; };     // 마지막 결과 코드(0 = 성공)
        public Func<byte, string> ResultText = delegate (byte r) { return ""; };
    }

    /// <summary>NPC 초상 칸: 어두운 바탕 위에 상반신 그림, 종류 색 테두리, 아래에 칭호 띠.</summary>
    public sealed class UiNpcPortrait : UiWidget
    {
        public int Look;
        public int Accent = unchecked((int)0xFFFFD664);
        public string Title = "";
        public UiNpcPortrait(UiRect bounds) { Bounds = bounds; }
        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds, art = new UiRect(r.X, r.Y, r.W, r.H - 24);
            c.Gradient(r, UiTheme.WithAlpha(Accent, 120), unchecked((int)0xF0080A10), 8);
            c.PushClip(r);
            c.Icon(UiIconKind.Npc, (uint)Look, art, 1);
            c.PopClip();
            UiRect band = new UiRect(r.X + 2, r.Bottom - 26, r.W - 4, 24);
            c.Fill(band, unchecked((int)0xC0000000), 6);
            c.Text(Title, band, new UiTextStyle(12, Accent, UiAlign.Center, true));
            c.Stroke(r, unchecked((int)0xFF000000), 2.4f, 8);
            c.Stroke(r.Inflate(-1), Accent, 1.4f, 8);
        }
    }

    public sealed class NpcDialogWindow : UiWindow
    {
        private const float W = 540, H = 300, PortraitW = 128, TextX = 164;
        /// <summary>글이 나타나는 속도(글자당 ms). 0 이면 한 번에 보인다. 새 창의 기본은 DefaultCharMs(시험은 0 으로 둔다).</summary>
        public static int DefaultCharMs = 26;
        public int CharMs = DefaultCharMs;
        private long _t0 = -1;
        private bool _typed;                                         // 나타나는 중에 한 번 갱신된 뒤에만 '먼저 한 번에 보이기'가 된다
        private UiNpcPortrait _portrait;
        public const string WindowId = "npc";
        private readonly UiNpcTalk _t;
        private readonly UiLabel _text, _page;
        private readonly UiButton _next, _accept, _later, _close, _shop;
        private readonly List<string> _pages = new List<string>();
        private int _index;
        private bool _asking, _waiting, _finished, _shopMode;
        private int _seq0;

        public NpcDialogWindow(UiNpcTalk talk) : base(WindowId, talk.Npc != null ? talk.Npc.Name : "NPC", W, H)
        {
            _t = talk;
            NpcRow n0 = talk.Npc;
            _portrait = Add(new UiNpcPortrait(new UiRect(20, UiWindow.TitleH + 16, PortraitW, 170)) { Look = n0 != null ? n0.Look : 0, Accent = n0 != null ? n0.AccentArgb : unchecked((int)0xFFFFD664), Title = n0 != null ? n0.TitleShown : "" });
            _text = Add(new UiLabel("", new UiRect(TextX, UiWindow.TitleH + 20, W - TextX - 22, 150), new UiTextStyle(14, UiTheme.Text, UiAlign.Left, false, true)));
            _text.TextFn = Revealed;
            _page = Add(new UiLabel("", new UiRect(TextX, H - 70, 120, 16), new UiTextStyle(11, UiTheme.TextDim)));
            float by = H - 50;
            _next = Add(new UiButton("다음", new UiRect(W - 22 - 120, by, 120, 32), Next) { Style = UiButtonStyle.Primary });
            _accept = Add(new UiButton("맡는다", new UiRect(W - 22 - 252, by, 120, 32), Accept) { Style = UiButtonStyle.Primary });
            _later = Add(new UiButton("나중에", new UiRect(W - 22 - 120, by, 120, 32), Close));
            _close = Add(new UiButton("닫기", new UiRect(W - 22 - 120, by, 120, 32), Close));
            _shop = Add(new UiButton("상점 열기", new UiRect(W - 22 - 252, by, 120, 32), OpenShop) { Style = UiButtonStyle.Primary });
            Build();
        }

        public UiLabel TextLabel { get { return _text; } }
        public UiButton NextButton { get { return _next; } }
        public UiButton AcceptButton { get { return _accept; } }
        public UiButton LaterButton { get { return _later; } }
        public UiButton CloseButton { get { return _close; } }
        public UiButton ShopButton { get { return _shop; } }
        public int PageIndex { get { return _index; } }
        public int PageCount { get { return _pages.Count; } }

        private void Build()
        {
            NpcRow n = _t.Npc;
            _pages.Clear(); _index = 0; _asking = false; _waiting = false; _finished = false; _shopMode = n != null && n.IsShop;
            _accept.Text = n != null && n.IsGate ? "건너간다" : n != null && n.IsPromote ? "진급 신청" : "맡는다";
            if (n != null)
            {
                switch (_t.State())
                {
                    case NpcTalkState.Ready:
                        for (int i = 0; i < n.Intro.Length; ++i) if (n.Intro[i].Trim().Length > 0) _pages.Add(F(n.Intro[i].Trim()));
                        if (n.Ready.Length > 0) _pages.Add(F(n.Ready));
                        _asking = true;
                        break;
                    case NpcTalkState.TooLow: _pages.Add(F(n.TooLow)); break;
                    default:
                        // 선물 없는 NPC(Talk)는 이야기(Intro)를 쪽마다 들려주고, 받은 뒤 선물 NPC 는 Done 의 쪽('|')을 보여 준다
                        string[] src = !n.IsPetGift && !n.IsPromote && n.Intro.Length > 0 ? n.Intro : n.Done.Split('|');
                        for (int i = 0; i < src.Length; ++i) if (src[i].Trim().Length > 0) _pages.Add(F(src[i].Trim()));
                        break;
                }
            }
            if (_pages.Count == 0) { _pages.Add("…"); _asking = false; }
            Show();
        }

        private string F(string s) { return _t.Fill != null ? _t.Fill(s) : s.Replace("{level}", Math.Max(1u, _t.Npc != null ? _t.Npc.MinLevel : 1u).ToString()); }

        private bool OnLast { get { return _index >= _pages.Count - 1; } }

        private void Show()
        {
            _text.Text = _waiting ? "…" : _pages[_index];
            _t0 = -1; _typed = false;                                                  // 이 쪽의 글이 처음부터 나타난다
            _page.Text = _pages.Count > 1 && !_finished ? (_index + 1) + " / " + _pages.Count : "";
            bool ask = _asking && OnLast && !_waiting && !_finished;
            _next.Visible = !OnLast && !_finished;
            _accept.Visible = ask; _accept.Enabled = true;
            _later.Visible = ask;
            _shop.Visible = _shopMode && OnLast && !_finished;                          // 상인: 이야기 끝에서 [상점 열기] 와 [닫기]
            _close.Visible = !_next.Visible && !ask;
            _close.Enabled = !_waiting;
        }

        private void OpenShop()
        {
            if (_t.OpenShop != null) _t.OpenShop();
            Close();
        }

        /// <summary>지금까지 나타난 글. 전체 글은 TextLabel.Text 에 그대로 있다.</summary>
        private string Revealed()
        {
            string full = _text.Text;
            if (CharMs <= 0 || _waiting || _finished) return full;
            if (_t0 < 0) return "";                                                    // 첫 갱신 전
            long n = (Now - _t0) / Math.Max(1, CharMs);
            return n >= full.Length ? full : full.Substring(0, (int)n);
        }

        private long Now;
        private bool Typing { get { return _typed && CharMs > 0 && !_waiting && !_finished && (Now - _t0) / Math.Max(1, CharMs) < _text.Text.Length; } }
        private void CompleteTyping() { _t0 = Now - (long)_text.Text.Length * Math.Max(1, CharMs) - 1; }

        /// <summary>글이 다 나타났는지.</summary>
        public bool TypingDone { get { return !Typing; } }

        private void Next() { if (Typing) { CompleteTyping(); return; } if (!OnLast) { ++_index; Show(); } }

        private void Accept()
        {
            if (_waiting || _finished) return;
            if (_t.Npc != null && _t.Npc.IsGate) { if (_t.Gift != null) _t.Gift(); Close(); return; }       // 문지기: 승낙하면 바로 건넌다(서버가 판정할 일이 없다)
            _seq0 = _t.GiftSeq();
            if (_t.Gift == null || !_t.Gift()) { Finish("지금은 처리할 수 없습니다. 서버에 연결된 상태에서 다시 시도하세요."); return; }
            _waiting = true; Show();
        }

        private void Finish(string text)
        {
            _waiting = false; _finished = true; _pages.Clear(); _pages.Add(text); _index = 0; Show();
        }

        public override void OnUpdate(UiContext ctx)
        {
            Now = ctx.NowMs;
            if (_t0 < 0) { _t0 = Now; _typed = true; }
            if (_waiting && _t.GiftSeq() != _seq0)
            {
                byte r = _t.GiftResult();
                Finish(r == 0 ? (_t.Npc != null && _t.Npc.Thanks.Length > 0 ? F(_t.Npc.Thanks) : "고맙네!") : _t.ResultText(r));
            }
        }

        public override bool OnKeyDown(int vk)
        {
            if (vk == 13 || vk == 32)
            {
                if (Typing) { CompleteTyping(); return true; }                          // 글이 나타나는 중이면 먼저 전부 보여 준다
                if (_next.Visible) { Next(); return true; }
                if (_accept.Visible) { Accept(); return true; }
                if (_shop.Visible) { OpenShop(); return true; }
                if (_close.Visible && _close.Enabled) { Close(); return true; }
            }
            return false;
        }
    }
}
