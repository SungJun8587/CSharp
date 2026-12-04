//***************************************************************************
// UiTracker.cs : 화면 가장자리(기본 왼쪽)에 늘 떠 있는 추적창(예: 진행 중인 퀘스트의 목표). 창이 아니라 관리자가 직접 그리고 입력을 받는다(UiDock 과 같다).
// 내용은 앱이 줄(UiTrackerLine) 목록으로 채운다: 줄마다 글/색/굵기/크기와 누르면 앱에 알려 줄 꼬리표(Tag)가 있다. 글을 폭에 맞게 나누는 일도 앱이 한다.
// 머리줄을 누르면 접고 펴며, 줄을 누르면 LineClick(Tag) 을 부른다. 창 위로는 클릭이 가지 않고, 모달 대화상자가 떠 있으면 눌리지 않는다.
// 줄이 없으면 아무것도 그리지 않고 클릭도 받지 않는다. MaxBottom 을 넘는 줄은 그리지 않고 끝에 "…" 를 보인다.
//***************************************************************************
using System;
using System.Collections.Generic;

namespace Core.Ui
{
    public sealed class UiTrackerLine
    {
        public string Text = "";
        public int Argb = UiTheme.Text;
        public bool Bold;
        public float Size = 12;
        public float Indent;               // 왼쪽 들여쓰기(px)
        public uint Tag;                   // 0 이 아니면 누를 수 있다(LineClick 에 넘긴다)
        public float Gap;                  // 줄 위의 여백(px). 묶음 사이를 띄우는 데 쓴다
        public float Bar = -1;             // 0..1 이면 글 대신 얇은 진행 막대를 그린다(Argb 가 채움 색). 음수면 글 줄
        public string Status = "";
        public const float StatusW = 82;
        public string Prefix = "";          // 글 앞에 작은 글씨로 붙는 분류 표시(예: [본편]). PrefixArgb 색
        public int PrefixArgb;
        public int Accent;                 // 0 이 아니면 줄 왼쪽에 이 색의 세로 띠를 그린다(묶음의 머리를 알리는 표식)
    }

    public sealed class UiTracker
    {
        public const float PanelW = 400, HeaderH = 38, Pad = 11, Margin = 12;
        public const float BodyInset = 10f;
        public bool Visible = true;
        public bool AtLeft = true;                      // true 면 화면 왼쪽, false 면 오른쪽
        public bool Collapsed;
        public float Top = 62;                          // 화면 위에서의 거리
        public float MaxBottom = float.MaxValue;        // 이 y 아래로는 그리지 않는다(미니맵 같은 것을 피한다)
        public string Title = "";
        public UiIconKind HeaderIcon;
        public uint HeaderIconId;
        public int Count;                               // 머리줄에 보이는 개수(0 이면 숨김)
        public int Badge;                               // 0 보다 크면 머리줄 오른쪽에 초록 알약으로 보인다(완료할 수 있는 수)
        public readonly List<UiTrackerLine> Lines = new List<UiTrackerLine>();
        public Action<uint> LineClick;
        public Action CollapsedChanged;                 // 접거나 폈을 때(앱이 기억해 두는 데 쓴다)

        public int HoverLine = -2;                      // -2 아무것도 아님, -1 머리줄, 0.. 줄 번호
        internal int Down = -2;

        public bool Active { get { return Visible && Lines.Count > 0; } }

        private static float LineH(UiTrackerLine l) { return (l.Bar >= 0 ? BarH : (float)Math.Ceiling(l.Size * 1.25f)) + l.Gap; }
        private const float BarH = 5;

        /// <summary>패널 영역과 그려질 줄 수(MaxBottom 안에 드는 만큼). 접혀 있으면 머리줄만이다.</summary>
        public UiRect PanelRect(float screenWidth, out int shown, out bool truncated)
        {
            shown = 0; truncated = false;
            float h = HeaderH;
            if (!Collapsed)
            {
                float limit = MaxBottom - Top - Pad - LineH(new UiTrackerLine());
                for (int i = 0; i < Lines.Count; ++i)
                {
                    float lh = LineH(Lines[i]);
                    if (h + lh > limit) { truncated = true; break; }
                    h += lh; ++shown;
                }
                float extra = Pad + (truncated ? LineH(new UiTrackerLine()) : 0);
                if (Top + h + extra <= MaxBottom) h += extra;
                else truncated = false;
            }
            return new UiRect(AtLeft ? Margin : screenWidth - Margin - PanelW, Top, PanelW, h);
        }

        /// <summary>점 (x, y) 의 대상: -2 없음, -1 머리줄, 0.. 줄 번호(누를 수 없는 줄도 번호를 돌려준다).</summary>
        public int HitAt(float x, float y, float screenWidth)
        {
            if (!Active) return -2;
            int shown; bool trunc;
            UiRect r = PanelRect(screenWidth, out shown, out trunc);
            if (!r.Contains(x, y)) return -2;
            if (y < r.Y + HeaderH) return -1;
            float cy = r.Y + HeaderH;
            for (int i = 0; i < shown; ++i)
            {
                float lh = LineH(Lines[i]);
                if (y < cy + lh) return i;
                cy += lh;
            }
            return -2;
        }

        /// <summary>패널 안(머리줄, 줄, 여백 모두)인가. 클릭이 게임으로 새지 않게 하는 판정.</summary>
        public bool Contains(float x, float y, float screenWidth)
        {
            if (!Active) return false;
            int shown; bool trunc;
            return PanelRect(screenWidth, out shown, out trunc).Contains(x, y);
        }

        internal void Click(int hit)
        {
            if (hit == -1) { Collapsed = !Collapsed; if (CollapsedChanged != null) CollapsedChanged(); }
            else if (hit >= 0 && hit < Lines.Count && Lines[hit].Tag != 0 && LineClick != null) LineClick(Lines[hit].Tag);
        }

        /// <summary>마우스가 올라간 곳이 누를 수 있는 곳인가(손 모양 커서).</summary>
        public bool HoverClickable { get { return HoverLine == -1 || (HoverLine >= 0 && HoverLine < Lines.Count && Lines[HoverLine].Tag != 0); } }

        internal void Draw(IUiCanvas c, float screenWidth)
        {
            if (!Active) return;
            int shown; bool trunc;
            UiRect r = PanelRect(screenWidth, out shown, out trunc);
            c.Fill(r.Offset(0, 2f), unchecked((int)0x50000000), 9);
            c.Gradient(r, unchecked((int)0xE51C2631), unchecked((int)0xD9101720), 8);
            c.Stroke(r, unchecked((int)0xD9B99A64), 1.4f, 8);
            c.Stroke(r.Inset(1.2f, 1.2f, 1.2f, 1.2f), unchecked((int)0x507D6545), 1f, 7);

            // 머리줄
            UiRect head = new UiRect(r.X, r.Y, r.W, HeaderH);
            if (HoverLine == -1) c.Fill(head.Inset(2, 2, 2, 2), UiTheme.Hover, 6);
            float iconSpace = HeaderIcon == UiIconKind.None ? 0 : 38;
            if (iconSpace > 0) c.Icon(HeaderIcon, HeaderIconId, new UiRect(r.X + Pad, r.Y + 5, 28, 28), 0);
            c.Text(Title + (Count > 0 ? " (" + Count + ")" : ""), new UiRect(r.X + Pad + iconSpace, r.Y, r.W - Pad - iconSpace - (Badge > 0 ? 68 : 26), HeaderH), new UiTextStyle(20, UiTheme.TextTitle, UiAlign.Left, true));
            if (Badge > 0)
            {
                UiRect pill = new UiRect(r.Right - 30 - 32, r.Y + 6, 28, HeaderH - 12);
                c.Fill(pill, UiTheme.Good, pill.H / 2);
                c.Text(Badge.ToString(), pill, new UiTextStyle(15, unchecked((int)0xFF10201A), UiAlign.Center, true));
            }
            c.Text(Collapsed ? "▸" : "▾", new UiRect(r.Right - 30, r.Y, 22, HeaderH), new UiTextStyle(17, UiTheme.TextDim, UiAlign.Center));
            if (Collapsed) return;
            c.Fill(new UiRect(r.X + Pad, r.Y + HeaderH - 1, r.W - 2 * Pad, 1), unchecked((int)0x60B99A64));

            const float bodyInset = BodyInset; // Keep quest text clear of the frame.
            float y = r.Y + HeaderH;
            for (int i = 0; i < shown; ++i)
            {
                UiTrackerLine l = Lines[i];
                float lh = LineH(l);
                if (l.Tag != 0 && i == HoverLine) c.Fill(new UiRect(r.X + 3, y + l.Gap, r.W - 6, lh - l.Gap), UiTheme.Hover, 4);
                if (l.Bar >= 0)
                {
                    UiRect b = new UiRect(r.X + Pad + bodyInset + l.Indent, y + l.Gap + 1, r.W - 2 * Pad - bodyInset - l.Indent, 3);
                    c.Fill(b, unchecked((int)0x50202B38), 2.5f);
                    if (l.Bar > 0) c.Fill(new UiRect(b.X, b.Y, b.W * Math.Min(1f, l.Bar), b.H), l.Argb, 2.5f);
                }
                else
                {
                    float px = 0;
                    if (l.Prefix.Length > 0)
                    {
                        float pw, ph; UiTextStyle ps = new UiTextStyle(l.Size - 1, l.PrefixArgb, UiAlign.Left, true);
                        c.Measure(l.Prefix, ps, 1000, out pw, out ph);
                        c.Text(l.Prefix, new UiRect(r.X + Pad + bodyInset + l.Indent, y + l.Gap, pw + 2, lh - l.Gap), ps);
                        px = pw + 5;
                    }
                    float statusW = l.Status.Length > 0 ? UiTrackerLine.StatusW : 0;
                    if (statusW > 0)
                        c.Text(l.Status, new UiRect(r.Right - Pad - statusW, y + l.Gap, statusW, lh - l.Gap), new UiTextStyle(17, l.Argb, UiAlign.Right, true));
                    c.Text(l.Text, new UiRect(r.X + Pad + bodyInset + l.Indent + px, y + l.Gap, r.W - 2 * Pad - bodyInset - l.Indent - px - statusW, lh - l.Gap), new UiTextStyle(l.Size, l.Argb, UiAlign.Left, l.Bold));
                }
                y += lh;
            }
            if (trunc) c.Text("…", new UiRect(r.X + Pad, y, r.W - 2 * Pad, LineH(new UiTrackerLine())), new UiTextStyle(15, UiTheme.TextDim));
        }
    }
}
