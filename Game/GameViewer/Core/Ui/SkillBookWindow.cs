//***************************************************************************
// SkillBookWindow.cs : 스킬 창. 장착 칸 8개(1~6 레벨로 지급되는 고정 칸, 7~8 상점 스킬 칸)와 이 영웅의 스킬 목록, 고른 스킬의 구매/장착/해제 단추.
// 값과 동작은 IUiSkillBookSource 가 맡는다(서버가 알려 준 현황을 읽고, 요청만 보낸다). 창은 요청을 보낸 뒤 서버 응답으로 목록이 바뀔 때까지 기다린다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;
using GameViewer.Core.Logic;

namespace GameViewer.Core.Ui
{
    /// <summary>장착 칸 하나. SkillId 0 이면 비었다. LockLevel 이 0 보다 크면 그 레벨이 되어야 열린다(DesignatedId 는 열리면 들어올 스킬).</summary>
    public struct UiSkillSlot
    {
        public uint SkillId, LockLevel, DesignatedId;
    }

    public sealed class UiSkillRow
    {
        public uint Id;
        public string Name = "";
        public string Info = "";                  // MP, 재사용, 사거리
        public bool Owned;
        public byte Slot;                         // 장착 칸(0 이면 장착하지 않음)
        public SkillBookAction Action;
        public string ActionLabel = "";           // 단추 글자(구매 가격, 장착 중 해제 등)
        public bool CanAfford = true;             // 구매일 때 재화가 되는가
        public string Status = "";                // 목록 줄 오른쪽 글자
        public readonly List<string> Tip = new List<string>();
    }

    public sealed class UiSkillBookInfo
    {
        public bool Known;                        // 서버가 스킬 현황을 알려 줬는가(접속 전에는 false)
        public string HeroName = "";
        public uint Gold;
        public readonly UiSkillSlot[] Slots = new UiSkillSlot[8];
        public readonly List<UiSkillRow> Skills = new List<UiSkillRow>();
        public string Message = "";               // 최근 구매/장착 실패 사유(잠깐만 보인다)
    }

    public interface IUiSkillBookSource
    {
        UiSkillBookInfo Get();
        /// <summary>스킬의 단추를 누른 것과 같다. target 은 창에서 고른 상점 칸(0 이면 첫 빈 칸).</summary>
        void Act(uint skillId, int target);
    }

    public sealed class FixedSkillBookSource : IUiSkillBookSource
    {
        public readonly UiSkillBookInfo Info;
        public readonly List<KeyValuePair<uint, int>> Acts = new List<KeyValuePair<uint, int>>();
        public FixedSkillBookSource(UiSkillBookInfo info) { Info = info; }
        public UiSkillBookInfo Get() { return Info; }
        public void Act(uint skillId, int target) { Acts.Add(new KeyValuePair<uint, int>(skillId, target)); }
    }

    public sealed class SkillBookWindow : UiWindow
    {
        public const string WindowId = "skillbook";

        public SkillBookWindow(IUiSkillBookSource source) : base(WindowId, "스킬", UiWindowSize.TallW, UiWindowSize.TallH)
        {
            Accent = UiTheme.SelectionGold;
            float w = UiWindowSize.TallW - 2 * UiWindowSize.Pad, h = UiWindowSize.TallH - UiWindowSize.Top - UiWindowSize.Pad;
            Add(new SkillBookView(source, new UiRect(UiWindowSize.Pad, UiWindowSize.Top, w, h)));
        }
    }

    public sealed class SkillBookView : UiWidget
    {
        private const float W = UiWindowSize.TallW - 2 * UiWindowSize.Pad, SlotSize = 36, ListY = 80, ListH = 312, RowH = 46, DetailY = 400, DetailH = 86;
        private static readonly UiTextStyle Dim11 = new UiTextStyle(12, UiTheme.TextDim);
        private static readonly UiTextStyle Name12 = new UiTextStyle(14, UiTheme.Text, UiAlign.Left, true);
        private static readonly UiTextStyle Info10 = new UiTextStyle(12, UiTheme.TextDim);
        private static readonly UiTextStyle Hint = new UiTextStyle(11, UiTheme.TextDim, UiAlign.Left, false, true);
        private readonly IUiSkillBookSource _src;
        private readonly UiScrollList _list;
        private readonly UiButton _act;
        private int _target;                      // 고른 상점 칸(7·8), 0 이면 첫 빈 칸

        public SkillBookView(IUiSkillBookSource source, UiRect bounds)
        {
            _src = source; Bounds = bounds;
            _list = Add(new UiScrollList(new UiRect(0, ListY, W, ListH), RowH, delegate { return _src.Get().Skills.Count; }));
            _list.DrawRow = DrawRow;
            _list.Activate = delegate (int i) { DoAct(i); };
            _list.RowTooltip = delegate (int i)
            {
                UiSkillBookInfo b = _src.Get();
                if (i < 0 || i >= b.Skills.Count) return null;
                UiSkillRow r = b.Skills[i];
                UiTooltip t = new UiTooltip().Add(r.Name, UiTheme.TextTitle, 13);
                for (int k = 0; k < r.Tip.Count; ++k) t.Add(r.Tip[k], UiTheme.Text, 12);
                return t;
            };
            _act = Add(new UiButton("", new UiRect(W - 126, DetailY + 10, 116, 32), delegate { DoAct(_list.Selected); }) { Style = UiButtonStyle.Primary });
        }

        public UiScrollList List { get { return _list; } }
        public UiButton ActionButton { get { return _act; } }
        public int Target { get { return _target; } }

        public override bool HitSelf { get { return true; } }
        public override bool OnPointerDown(float ax, float ay, int button)
        {
            UiRect o = AbsBounds;
            UiSkillBookInfo b = _src.Get();
            if (!b.Known) return true;
            for (int i = 6; i < 8; ++i)
                if (b.Slots[i].LockLevel == 0 && SlotRect(o, i).Contains(ax, ay)) { _target = _target == i + 1 ? 0 : i + 1; return true; }
            return true;
        }

        private static UiRect SlotRect(UiRect o, int i)
        {
            float gap = (W - 8 * SlotSize) / 7f;
            return new UiRect(o.X + i * (SlotSize + gap), o.Y + 2, SlotSize, SlotSize);
        }

        private void DoAct(int row)
        {
            UiSkillBookInfo b = _src.Get();
            if (!b.Known || row < 0 || row >= b.Skills.Count) return;
            UiSkillRow r = b.Skills[row];
            if (r.Action == SkillBookAction.None || (r.Action == SkillBookAction.Buy && !r.CanAfford)) return;       // 단추 상태와 같은 규칙(더블클릭도 막는다)
            _src.Act(r.Id, _target);
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiSkillBookInfo b = _src.Get();
            UiRect o = AbsBounds;
            _list.Visible = b.Known;
            if (!b.Known)
            {
                _act.Visible = false;
                c.Text("서버에 접속한 상태에서만 스킬을 사고 장착할 수 있습니다.", new UiRect(o.X + 4, o.Y + 20, W - 8, 40), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true));
                return;
            }
            if (_target != 0 && b.Slots[_target - 1].LockLevel != 0) _target = 0;       // 고른 칸이 다시 잠기면 고름을 푼다

            int equipped = 0;
            for (int i = 0; i < 8; ++i)
            {
                if (b.Slots[i].SkillId != 0) ++equipped;
                DrawSlot(c, o, b, i);
            }
            c.Text("장착 " + equipped + "/8  ·  1~6 고정 / 7~8 상점", new UiRect(o.X, o.Y + 40, W, 16), new UiTextStyle(11, UiTheme.Gold, UiAlign.Left, true));
            c.Text("7·8 칸을 선택하면 해당 칸에 장착합니다. 고정 칸은 레벨에 따라 개방됩니다.", new UiRect(o.X, o.Y + 56, W, 22), Hint);

            // 상세
            UiRect d = new UiRect(o.X, o.Y + DetailY, W, DetailH);
            c.Gradient(d, unchecked((int)0xF52A3744), unchecked((int)0xF5111B26), 6);
            c.Stroke(d, UiTheme.BorderMetal, 1, 6);
            int sel = _list.Selected;
            UiSkillRow r = sel >= 0 && sel < b.Skills.Count ? b.Skills[sel] : null;
            if (r == null)
            {
                _act.Visible = false;
                c.Text("목록에서 스킬을 고르세요.  더블클릭하면 구매/장착합니다.", new UiRect(d.X + 10, d.Y + 10, d.W - 20, 32), Hint);
            }
            else
            {
                _act.Visible = true;
                _act.Text = r.ActionLabel;
                _act.Enabled = r.Action != SkillBookAction.None && (r.Action != SkillBookAction.Buy || r.CanAfford);
                _act.Style = r.Action == SkillBookAction.Buy ? UiButtonStyle.Primary : UiButtonStyle.Normal;
                c.Text(r.Name, new UiRect(d.X + 10, d.Y + 8, d.W - 144, 20), new UiTextStyle(15, UiTheme.TextTitle, UiAlign.Left, true));
                c.Text(r.Status, new UiRect(d.X + 10, d.Y + 30, d.W - 144, 16), new UiTextStyle(11, StatusColor(r)));
                c.Text(r.Info, new UiRect(d.X + 10, d.Y + 46, d.W - 20, 16), Info10);
            }
            c.Text("골드 " + b.Gold.ToString("N0", CultureInfo.InvariantCulture), new UiRect(d.X + 10, d.Bottom - 22, 130, 16), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, true));
            if (b.Message.Length > 0) c.Text(b.Message, new UiRect(d.X + 140, d.Bottom - 22, d.W - 150, 16), new UiTextStyle(11, UiTheme.Bad, UiAlign.Right));
        }

        private void DrawSlot(IUiCanvas c, UiRect o, UiSkillBookInfo b, int i)
        {
            UiRect r = SlotRect(o, i);
            UiSkillSlot s = b.Slots[i];
            bool shop = i >= 6, sel = shop && _target == i + 1;
            c.Gradient(r, unchecked((int)0xFF344351), UiTheme.SurfaceInset, 5);
            if (s.SkillId != 0) c.Icon(UiIconKind.Skill, s.SkillId, r.Inset(3, 3, 3, 3), 0);
            if (s.LockLevel > 0)
            {
                if (s.DesignatedId != 0) c.Icon(UiIconKind.Skill, s.DesignatedId, r.Inset(3, 3, 3, 3), 0);
                c.Fill(r, unchecked((int)0xAA080A10), 5);
                c.Text("Lv " + s.LockLevel.ToString(CultureInfo.InvariantCulture), r, new UiTextStyle(10, UiTheme.Gold, UiAlign.Center, true));
            }
            else if (s.SkillId == 0 && shop) c.Text("+", r, new UiTextStyle(18, UiTheme.Gold, UiAlign.Center, true));
            c.Stroke(r, sel ? unchecked((int)0xFFFFDFA4) : s.SkillId != 0 ? UiTheme.Gold : unchecked((int)0xFF464E5A), sel ? 2.2f : 1.2f, 5);
            UiRect key = new UiRect(r.X + 2, r.Y + 2, 12, 12);
            c.Fill(key, unchecked((int)0xEE101923), 2);
            c.Text((i + 1).ToString(CultureInfo.InvariantCulture), key, new UiTextStyle(9, UiTheme.Text, UiAlign.Center, true));
        }

        private static int StatusColor(UiSkillRow s)
        {
            if (s.Slot != 0) return UiTheme.Gold;
            if (s.Action == SkillBookAction.Buy && !s.CanAfford) return UiTheme.Bad;
            if (s.Owned || s.Action == SkillBookAction.Buy) return UiTheme.SuccessSoft;
            return UiTheme.TextDim;
        }

        private void DrawRow(IUiCanvas c, int i, UiRect r, bool selected, bool hover)
        {
            UiSkillBookInfo b = _src.Get();
            if (i < 0 || i >= b.Skills.Count) return;
            UiSkillRow s = b.Skills[i];
            if (selected) c.Stroke(r.Inset(1, 1, 2, 1), UiTheme.SelectionGold, 1.2f, 4);
            else if (hover) c.Stroke(r.Inset(1, 1, 2, 1), unchecked((int)0xFF77694F), 1, 4);
            if (s.Slot != 0) c.Fill(new UiRect(r.X, r.Y + 4, 3, r.H - 8), UiTheme.Gold, 1.5f);
            UiRect icon = new UiRect(r.X + 7, r.Y + (r.H - 34) / 2, 34, 34);
            c.Fill(icon, unchecked((int)0xFF111B26), 4);
            c.Icon(UiIconKind.Skill, s.Id, icon.Inset(2, 2, 2, 2), 0);
            if (!s.Owned && s.Action != SkillBookAction.Buy) c.Fill(icon, unchecked((int)0x66080C12), 4);
            c.Stroke(icon, s.Slot != 0 ? UiTheme.Gold : unchecked((int)0xFF74664E), 1, 4);
            int nameColor = s.Owned ? UiTheme.Text : UiTheme.Disabled;
            c.Text(s.Name, new UiRect(r.X + 46, r.Y + 5, r.W - 46 - 96, 18), Name12.With(nameColor));
            c.Text(s.Info, new UiRect(r.X + 46, r.Y + 25, r.W - 46 - 14, 16), Info10);
            c.Text(s.Status, new UiRect(r.Right - 100, r.Y + 5, 92, 18), new UiTextStyle(11, StatusColor(s), UiAlign.Right, s.Slot != 0));
        }
    }
}
