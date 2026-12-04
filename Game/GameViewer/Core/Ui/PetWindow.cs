//***************************************************************************
// PetWindow.cs : 판다 창. 위는 고른 판다의 큰 초상/레벨/경험치 막대/능력 칸, 가운데는 5단계 도감 카드, 아래는 구매/장착/해제 단추와 안내.
// 값과 동작은 IUiPetSource 가 맡는다(서버가 알려 준 현황을 읽고 요청만 보낸다). 요청 뒤 서버 응답(ZcPetNotify)으로 목록이 바뀌면 그때 반영된다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;
using GameViewer.Core.Logic;

namespace GameViewer.Core.Ui
{
    public sealed class UiPetRow
    {
        public byte Tier;
        public string Name = "", Status = "", ActionLabel = "", Stats = "";
        public string AttackText = "-", IntervalText = "-", HpText = "-", DefText = "-";     // 능력 칸 글자
        public uint UnlockLevel;
        public bool Owned, Equipped, MaxLevel, CanAfford = true;
        public uint Level, Exp, ExpToNext;
        public bool HasPreview;                     // 서버가 알려 준 전투력 미리보기가 있다(없으면 줄을 그리지 않는다)
        public int EquipDelta, LevelDelta;          // 지금 장착하면 / 장착한 채 한 레벨 오르면 달라지는 전투력(지금 값과의 차이)
        public PetAction Action;
        public readonly List<string> Tip = new List<string>();
    }

    public sealed class UiPetInfo
    {
        public bool Known;
        public uint Gold, RedDiamond;
        public readonly List<UiPetRow> Rows = new List<UiPetRow>();
        public string Message = "";
    }

    public interface IUiPetSource
    {
        UiPetInfo Get();
        /// <summary>줄의 단추를 누른 것과 같다(구매/장착/해제).</summary>
        void Act(byte tier);
    }

    public sealed class FixedPetSource : IUiPetSource
    {
        public readonly UiPetInfo Info;
        public readonly List<byte> Acts = new List<byte>();
        public FixedPetSource(UiPetInfo info) { Info = info; }
        public UiPetInfo Get() { return Info; }
        public void Act(byte tier) { Acts.Add(tier); }
    }

    public sealed class PetWindow : UiWindow
    {
        public const string WindowId = "pet";

        public PetWindow(IUiPetSource source) : base(WindowId, "판다", UiWindowSize.TallW, UiWindowSize.TallH)
        {
            Accent = unchecked((int)0xFFD8BD89);
            float w = UiWindowSize.TallW - 2 * UiWindowSize.Pad, h = UiWindowSize.TallH - UiWindowSize.Top - UiWindowSize.Pad;
            Add(new PetView2(source, new UiRect(UiWindowSize.Pad, UiWindowSize.Top, w, h)));
        }
    }

    public sealed class PetView2 : UiWidget
    {
        public const float W = UiWindowSize.TallW - 2 * UiWindowSize.Pad, CardH = 188, CollY = 198, ThumbY = 222, ThumbH = 100, ThumbGap = 8, ButtonY = 344, HintY = 400;
        private const int Champagne = unchecked((int)0xFFD8BD89);
        private const int Slate = UiTheme.Surface;
        private static readonly UiTextStyle Hint = new UiTextStyle(11, UiTheme.TextDim, UiAlign.Left, false, true);
        private readonly IUiPetSource _src;
        private readonly UiButton _act;
        private int _sel = -1;                    // 고른 줄(-1 이면 장착한 판다, 없으면 첫 판다)

        public PetView2(IUiPetSource source, UiRect bounds)
        {
            _src = source; Bounds = bounds;
            _act = Add(new UiButton("", new UiRect(0, ButtonY, W, 38), delegate { DoAct(Selected); }) { Style = UiButtonStyle.Primary });
        }

        public UiButton ActionButton { get { return _act; } }
        public override bool HitSelf { get { return true; } }

        /// <summary>지금 고른 줄 번호. 고른 적이 없으면 장착한 판다(없으면 0).</summary>
        public int Selected
        {
            get
            {
                UiPetInfo b = _src.Get();
                if (_sel >= 0 && _sel < b.Rows.Count) return _sel;
                for (int i = 0; i < b.Rows.Count; ++i) if (b.Rows[i].Equipped) return i;
                return b.Rows.Count > 0 ? 0 : -1;
            }
            set { _sel = value; }
        }

        /// <summary>도감 카드 i 의 화면 위치(창 안쪽 원점 o 기준, n = 카드 수).</summary>
        public static UiRect ThumbRect(UiRect o, int i, int n)
        {
            float w = (W - (Math.Max(1, n) - 1) * ThumbGap) / Math.Max(1, n);
            return new UiRect(o.X + i * (w + ThumbGap), o.Y + ThumbY, w, ThumbH);
        }

        public override bool OnPointerDown(float ax, float ay, int button)
        {
            UiPetInfo b = _src.Get();
            if (!b.Known || button != 0) return true;
            UiRect o = AbsBounds;
            for (int i = 0; i < b.Rows.Count; ++i)
                if (ThumbRect(o, i, b.Rows.Count).Contains(ax, ay)) { _sel = i; return true; }       // 도감은 선택만 한다. 구매/장착/해제는 명시적인 단추로 실행한다.
            return true;
        }

        private void DoAct(int row)
        {
            UiPetInfo b = _src.Get();
            if (!b.Known || row < 0 || row >= b.Rows.Count) return;
            UiPetRow r = b.Rows[row];
            if (r.Action == PetAction.None || (r.Action == PetAction.Buy && !r.CanAfford)) return;      // 단추 상태와 같은 규칙
            _src.Act(r.Tier);
        }

        private static int Alpha(int argb, int a) { return (a << 24) | (argb & 0xFFFFFF); }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiPetInfo b = _src.Get();
            UiRect o = AbsBounds;
            if (!b.Known)
            {
                _act.Visible = false;
                c.Icon(UiIconKind.Pet, 1, new UiRect(o.CenterX - 40, o.Y + 30, 80, 80), 1);
                c.Text("서버에 접속한 상태에서만 판다를 사고 장착할 수 있습니다.", new UiRect(o.X + 20, o.Y + 126, W - 40, 40), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Center, false, true));
                return;
            }
            int sel = Selected;
            UiPetRow r = sel >= 0 ? b.Rows[sel] : null;
            if (r == null) { _act.Visible = false; return; }
            int accent = PetView.AccentOf(r.Tier);
            bool locked = !r.Owned;
            DrawCard(c, ctx, o, r, accent, locked);
            DrawCollection(c, ctx, o, b, sel);

            _act.Visible = true; _act.Text = r.ActionLabel;
            _act.Enabled = r.Action != PetAction.None && (r.Action != PetAction.Buy || r.CanAfford);
            _act.Style = r.Action == PetAction.Buy ? UiButtonStyle.Primary : UiButtonStyle.Normal;

            c.Text(locked ? "영웅이 레벨에 이르면 얻거나, 골드/레드 다이아로 살 수 있어요. 블루 다이아 판다는 결제 서버에서 삽니다." : "장착한 판다가 몬스터가 떨어뜨린 대나무를 먹고 경험치를 얻어요. 레벨이 오를수록 체력과 방어 보너스가 커지고, 몬스터를 함께 공격합니다.", new UiRect(o.X + 2, o.Y + HintY, W - 4, 44), Hint);
            UiRect bar = new UiRect(o.X, o.Bottom - 26, W, 24);
            c.Fill(bar, Slate, 5);
            c.Stroke(bar, Alpha(Champagne, 0x90), 1, 5);
            c.Icon(UiIconKind.Coin, 1, new UiRect(bar.X + 6, bar.Y + 4, 16, 16), 0);
            c.Text(b.Gold.ToString("N0", CultureInfo.InvariantCulture), new UiRect(bar.X + 28, bar.Y + 4, 82, 16), new UiTextStyle(12, UiTheme.Gold, UiAlign.Left, true));
            c.Icon(UiIconKind.Currency, 3, new UiRect(bar.X + 112, bar.Y + 3, 18, 18), 0);
            c.Text(b.RedDiamond.ToString("N0", CultureInfo.InvariantCulture), new UiRect(bar.X + 134, bar.Y + 4, 82, 16), new UiTextStyle(12, unchecked((int)0xFFFF9C94), UiAlign.Left, true));
            int owned = 0; for (int i = 0; i < b.Rows.Count; ++i) if (b.Rows[i].Owned) ++owned;
            c.Text(b.Message.Length > 0 ? b.Message : "보유 " + owned + " / " + b.Rows.Count, new UiRect(bar.X + 222, bar.Y + 4, bar.W - 230, 16), new UiTextStyle(11, b.Message.Length > 0 ? UiTheme.Bad : UiTheme.TextDim, UiAlign.Right));
        }

        /// <summary>전투력 변화 글자: ▲ +320 / ▼ -45 / 변화 없음 이면 "-".</summary>
        public static string DeltaText(int d) { return d > 0 ? "▲ +" + ((long)d).ToString("N0", CultureInfo.InvariantCulture) : d < 0 ? "▼ -" + (-(long)d).ToString("N0", CultureInfo.InvariantCulture) : "-"; }

        private void DrawCard(IUiCanvas c, UiContext ctx, UiRect o, UiPetRow r, int accent, bool locked)
        {
            UiRect card = new UiRect(o.X, o.Y, W, CardH);
            c.Gradient(card, Slate, unchecked((int)0xFF121B25), 8);
            c.Stroke(card, Alpha(Champagne, locked ? 0x90 : 0xE0), 1.4f, 8);
            // 초상: 장착 중이면 테두리가 천천히 숨 쉰다
            UiRect pr = new UiRect(card.X + 12, card.Y + 12, 112, 112);
            c.Fill(pr, unchecked((int)0xFF0C1016), 12);
            c.Icon(UiIconKind.Pet, r.Tier, pr.Inset(4, 4, 4, 4), locked ? 1 : 0);
            float pulse = r.Equipped ? 0.5f + 0.5f * (float)Math.Sin(ctx.NowMs / 600.0) : 0f;
            c.Stroke(pr, Alpha(accent, (int)(0xB0 + 0x4F * pulse)), r.Equipped ? 2.4f : 1.6f, 12);
            if (r.Equipped) c.Fill(new UiRect(pr.X + 6, pr.Bottom - 20, 44, 16), unchecked((int)0xE0D2A24A), 8);
            if (r.Equipped) c.Text("장착", new UiRect(pr.X + 6, pr.Bottom - 20, 44, 16), new UiTextStyle(10, unchecked((int)0xFF1A1408), UiAlign.Center, true));
            // 이름 / 단계 별 / 레벨
            float x = card.X + 136, w = card.W - 136 - 12;
            c.Text(r.Name, new UiRect(x, card.Y + 10, w, 22), new UiTextStyle(16, locked ? UiTheme.Disabled : UiTheme.TextTitle, UiAlign.Left, true));
            for (int i = 0; i < 5; ++i)
                c.Fill(new UiRect(x + i * 15, card.Y + 38, 11, 11), i < r.Tier ? accent : unchecked((int)0xFF2A323C), 5.5f);
            c.Text(locked ? r.Status : "Lv " + r.Level.ToString(CultureInfo.InvariantCulture) + (r.MaxLevel ? "  MAX" : ""), new UiRect(x, card.Y + 54, w, 20), new UiTextStyle(14, locked ? UiTheme.TextDim : UiTheme.Text, UiAlign.Left, true));
            // 경험치 막대
            UiRect bar = new UiRect(x, card.Y + 80, w, 14);
            c.Fill(bar, unchecked((int)0xFF080B10), 7);
            if (!locked)
            {
                float f = r.MaxLevel ? 1f : PetBookRules.Fill(r.Exp, r.ExpToNext);
                if (f > 0f)
                {
                    UiRect fill = new UiRect(bar.X, bar.Y, bar.W * f, bar.H);
                    c.Gradient(fill, Alpha(accent, 0xFF), Alpha(accent, 0xA0), 7);
                    if (fill.W > 6f)
                        c.Fill(new UiRect(fill.X + 3, fill.Y + 2, fill.W - 6, 3), unchecked((int)0x55FFFFFF), 1.5f);
                }
                c.Stroke(bar, unchecked((int)0x50FFFFFF), 1, 7);
                c.Text(r.MaxLevel ? "최대 레벨" : (f * 100f).ToString("0.0", CultureInfo.InvariantCulture) + "%", bar, new UiTextStyle(10, UiTheme.Text, UiAlign.Center, true));
                c.Text(r.MaxLevel ? "더 이상 경험치를 먹지 않습니다" : "다음 레벨까지 " + (r.ExpToNext - Math.Min(r.Exp, r.ExpToNext)).ToString("N0", CultureInfo.InvariantCulture), new UiRect(x, bar.Bottom + 3, w, 14), new UiTextStyle(10, UiTheme.TextDim));
            }
            else c.Stroke(bar, unchecked((int)0x30FFFFFF), 1, 7);
            // 전투력 변화 미리보기: 장착 중이면 다음 레벨, 갖고만 있으면 장착했을 때
            if (!locked && r.HasPreview && (r.Equipped ? !r.MaxLevel : r.Owned))
            {
                int d = r.Equipped ? r.LevelDelta : r.EquipDelta;
                UiRect line = new UiRect(x, card.Y + 111, w, 16);
                c.Fill(line, UiTheme.SurfaceInset, 4);
                c.Text(r.Equipped ? "다음 레벨 전투력" : "장착 시 전투력", new UiRect(line.X, line.Y, w - 70, 16), new UiTextStyle(10, UiTheme.TextDim));
                c.Text(DeltaText(d), new UiRect(line.X + w - 70, line.Y, 70, 16), new UiTextStyle(11, d > 0 ? UiTheme.Good : d < 0 ? UiTheme.Bad : UiTheme.TextDim, UiAlign.Right, true));
            }
            // 능력 칸 넷
            string[] label = { "공격", "간격", "체력", "방어" };
            string[] val = { r.AttackText, r.IntervalText, r.HpText, r.DefText };
            float cw = (card.W - 24 - 3 * 6) / 4f;
            for (int i = 0; i < 4; ++i)
            {
                UiRect chip = new UiRect(card.X + 12 + i * (cw + 6), card.Y + CardH - 44, cw, 34);
                c.Fill(chip, UiTheme.SurfaceInset, 6);
                c.Stroke(chip, Alpha(Champagne, 0x70), 1, 6);
                c.Text(label[i], new UiRect(chip.X, chip.Y + 3, chip.W, 12), new UiTextStyle(10, UiTheme.TextDim, UiAlign.Center));
                c.Text(val[i], new UiRect(chip.X, chip.Y + 15, chip.W, 16), new UiTextStyle(12, locked ? UiTheme.Disabled : Alpha(accent, 0xFF) | unchecked((int)0xFF000000), UiAlign.Center, true));
            }
        }

        private void DrawCollection(IUiCanvas c, UiContext ctx, UiRect o, UiPetInfo b, int sel)
        {
            c.Text("판다 도감", new UiRect(o.X + 2, o.Y + CollY, 120, 16), new UiTextStyle(12, UiTheme.Text, UiAlign.Left, true));
            for (int i = 0; i < b.Rows.Count; ++i)
            {
                UiPetRow s = b.Rows[i];
                UiRect t = ThumbRect(o, i, b.Rows.Count);
                int ac = PetView.AccentOf(s.Tier);
                bool isSel = i == sel, hover = t.Contains(ctx.PointerX, ctx.PointerY);
                c.Gradient(t, isSel ? UiTheme.SurfaceSelected : hover ? unchecked((int)0xFF354553) : Slate, UiTheme.SurfaceInset, 8);
                c.Stroke(t, isSel ? Champagne : s.Equipped ? UiTheme.Gold : Alpha(ac, s.Owned ? 0xB0 : 0x60), isSel ? 2f : 1.2f, 8);
                float iconSize = Math.Max(0f, Math.Min(t.W - 8, t.H - 26));
                if (iconSize > 0f) c.Icon(UiIconKind.Pet, s.Tier, new UiRect(t.CenterX - iconSize / 2, t.Y + 4, iconSize, iconSize), s.Owned ? 0 : 1);
                string line = s.Owned ? "Lv " + s.Level.ToString(CultureInfo.InvariantCulture) : (s.UnlockLevel > 0 ? "Lv " + s.UnlockLevel.ToString(CultureInfo.InvariantCulture) : "-");
                c.Text(line, new UiRect(t.X, t.Bottom - 20, t.W, 16), new UiTextStyle(11, s.Owned ? UiTheme.Text : UiTheme.TextDim, UiAlign.Center, s.Owned));
                if (s.Equipped) { c.Fill(new UiRect(t.Right - 14, t.Y + 3, 11, 11), UiTheme.Gold, 5.5f); c.Text("E", new UiRect(t.Right - 14, t.Y + 3, 11, 11), new UiTextStyle(8, unchecked((int)0xFF1A1408), UiAlign.Center, true)); }
            }
        }
    }
}
