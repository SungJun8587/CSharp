//***************************************************************************
// HeroWindow.cs : 영웅 정보 창. 내가 고른 영웅의 이름/레벨/경험치/전투력, 체력/MP, 능력치, 보유 스킬, 전투 기록을 한 화면에 보여 준다.
// 값은 IUiHeroSource 가 주며(서버가 알려 준 값), 창은 그리는 순간마다 읽으므로 레벨 업/체력 변화가 바로 보인다. 읽기 전용이라 창이 서버에 요청하는 것은 없다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    /// <summary>영웅 정보 창의 스킬 한 줄. Slot 은 장착 칸(1~8), 0 이면 가지고만 있고 끼우지 않았다.</summary>
    public sealed class UiHeroSkill
    {
        public uint Id;
        public string Name = "";
        public byte Slot;
        public readonly List<string> Tip = new List<string>();      // 툴팁 줄(MP, 재사용 대기, 사거리 등)
    }

    /// <summary>영웅 정보 창이 그리는 값 한 벌. 능력치는 레벨 배율이 적용된 기본값이며 버프는 들어 있지 않다.</summary>
    public sealed class UiHeroInfo
    {
        public uint HeroId;
        public string Name = "";
        public uint Level = 1;
        public bool MaxLevel;
        public uint Exp, ExpToNext;                 // ExpToNext 0 이면 경험치 표가 없는 서버(막대를 비운다)
        public uint CombatPower;                    // 0 이면 아직 서버가 알려 주지 않았다
        public int Hp, MaxHp, Mp, MaxMp;
        public int Attack, Defense, HpRegen, MpRegen;
        public uint AttackIntervalMs;
        public float AttackRange, Speed;
        public bool StatsFromServer;                // false 면 서버가 능력치를 알려 주기 전이라 데이터 표의 기본값을 보이고 있다
        public readonly List<UiHeroSkill> Skills = new List<UiHeroSkill>();
        public long Kills, Deaths, DamageDealt, DamageTaken;
    }

    public interface IUiHeroSource
    {
        UiHeroInfo Get();
    }

    /// <summary>고정된 값을 돌려주는 원본(시험/서버 연동 전 기본값).</summary>
    public sealed class FixedHeroInfo : IUiHeroSource
    {
        public readonly UiHeroInfo Info;
        public FixedHeroInfo(UiHeroInfo info) { Info = info; }
        public UiHeroInfo Get() { return Info; }
    }

    public sealed class HeroWindow : UiWindow
    {
        public const string WindowId = "hero";

        public HeroWindow(IUiHeroSource source) : base(WindowId, "영웅 정보", UiWindowSize.TallW, UiWindowSize.TallH)
        {
            Accent = unchecked((int)0xFFD2A24A);
            Add(new HeroInfoView(source, new UiRect(UiWindowSize.Pad, UiWindowSize.Top, UiWindowSize.TallW - 2 * UiWindowSize.Pad, UiWindowSize.TallH - UiWindowSize.Top - UiWindowSize.Pad)));
        }
    }

    /// <summary>영웅 정보 창의 내용. 한 위젯이 구역(머리말, 체력/MP, 능력치, 스킬, 기록)을 직접 그린다.</summary>
    public sealed class HeroInfoView : UiWidget
    {
        public const int MaxShownSkills = 8;
        private const float W = 328;      // UiWindowSize.TallW - 2 * Pad
        private readonly IUiHeroSource _src;
        private static readonly UiTextStyle Dim11 = new UiTextStyle(11, UiTheme.TextDim);
        private static readonly UiTextStyle Dim12 = new UiTextStyle(12, UiTheme.TextDim);
        private static readonly UiTextStyle Val13 = new UiTextStyle(13, UiTheme.Text, UiAlign.Right, true);
        private static readonly UiTextStyle Name18 = new UiTextStyle(18, UiTheme.TextTitle, UiAlign.Left, true);
        private static readonly UiTextStyle Lv14 = new UiTextStyle(14, UiTheme.Gold, UiAlign.Left, true);
        private static readonly UiTextStyle CpLabel = new UiTextStyle(11, UiTheme.TextDim, UiAlign.Right);
        private static readonly UiTextStyle CpValue = new UiTextStyle(26, UiTheme.Gold, UiAlign.Right, true);
        private static readonly UiTextStyle BarText = new UiTextStyle(11, unchecked((int)0xFFFFFFFF), UiAlign.Center, true);
        private static readonly UiTextStyle Section = new UiTextStyle(12, UiTheme.Accent, UiAlign.Left, true);
        private static readonly UiTextStyle SkillName = new UiTextStyle(12, UiTheme.Text);
        private static readonly UiTextStyle SlotChip = new UiTextStyle(11, UiTheme.Gold, UiAlign.Right, true);

        // 구역 배치(뷰 안쪽 좌표)
        private static readonly UiRect Header = new UiRect(0, 0, W, 86);
        private static readonly UiRect CpBox = new UiRect(172, 6, 150, 50);
        private static readonly UiRect ExpBar = new UiRect(10, 62, W - 20, 16);
        private static readonly UiRect HpBar = new UiRect(0, 94, 160, 22);
        private static readonly UiRect MpBar = new UiRect(168, 94, 160, 22);
        private static readonly UiRect Stats = new UiRect(0, 124, W, 114);
        private static readonly UiRect Skills = new UiRect(0, 246, W, 148);
        private static readonly UiRect Record = new UiRect(0, 402, W, 34);

        public HeroInfoView(IUiHeroSource source, UiRect bounds) { _src = source; Bounds = bounds; }

        public override bool HitSelf { get { return true; } }
        public override bool OnPointerDown(float ax, float ay, int button) { return true; }

        /// <summary>숫자를 천 단위 쉼표로 쓴다. 문화권과 무관하게 같은 글자가 나온다.</summary>
        public static string Num(long v) { return v.ToString("N0", CultureInfo.InvariantCulture); }

        /// <summary>초당 공격 횟수. 간격이 0 이면 "-".</summary>
        public static string AttackSpeedText(uint intervalMs) { return intervalMs == 0 ? "-" : (1000.0 / intervalMs).ToString("0.##", CultureInfo.InvariantCulture) + "회/초"; }

        /// <summary>초당 공격력(공격력 × 1000 / 간격). 전투력의 공격 항목과 같은 값이다.</summary>
        public static string DpsText(int attack, uint intervalMs) { return intervalMs == 0 ? "-" : (attack * 1000.0 / intervalMs).ToString("0.#", CultureInfo.InvariantCulture); }

        public static string CombatPowerText(uint cp) { return cp == 0 ? "-" : Num(cp); }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiHeroInfo h = _src.Get();
            UiRect o = AbsBounds;
            DrawHeader(c, o, h);
            DrawVitals(c, o, h);
            DrawStats(c, o, h);
            DrawSkills(c, o, h);
            DrawRecord(c, o, h);
        }

        private static UiRect At(UiRect o, UiRect r) { return new UiRect(o.X + r.X, o.Y + r.Y, r.W, r.H); }

        private static void Box(IUiCanvas c, UiRect r)
        {
            c.Gradient(r, unchecked((int)0x70222A36), unchecked((int)0x70121820), 6);
            c.Stroke(r, unchecked((int)0x40FFFFFF), 1, 6);
        }

        private void DrawHeader(IUiCanvas c, UiRect o, UiHeroInfo h)
        {
            UiRect r = At(o, Header);
            Box(c, r);
            UiRect icon = new UiRect(r.X + 10, r.Y + 6, 56, 52);
            c.Fill(icon, UiTheme.SlotBg, 6);
            c.Stroke(icon, UiTheme.Accent, 1.5f, 6);
            c.Icon(UiIconKind.Hero, h.HeroId, icon.Inset(4, 4, 4, 4), 0);
            c.Text(h.Name, new UiRect(r.X + 76, r.Y + 8, 94, 26), Name18);
            c.Text("Lv " + h.Level.ToString(CultureInfo.InvariantCulture) + (h.MaxLevel ? " (최대)" : ""), new UiRect(r.X + 76, r.Y + 36, 94, 20), Lv14);

            UiRect cp = At(o, CpBox);
            c.Text("전투력", new UiRect(cp.X, cp.Y, cp.W, 16), CpLabel);
            c.Text(CombatPowerText(h.CombatPower), new UiRect(cp.X, cp.Y + 14, cp.W, 36), CpValue);

            // 경험치 막대
            UiRect eb = At(o, ExpBar);
            float ratio = h.MaxLevel ? 1f : h.ExpToNext > 0 ? Math.Min(1f, h.Exp / (float)h.ExpToNext) : 0f;
            string text = h.MaxLevel ? "MAX" : h.ExpToNext > 0 ? Num(h.Exp) + " / " + Num(h.ExpToNext) + "   (" + (ratio * 100f).ToString("0.0", CultureInfo.InvariantCulture) + "%)" : "-";
            Bar(c, eb, ratio, unchecked((int)0xFFF0C860), unchecked((int)0xFFA8802C), text);
        }

        private void DrawVitals(IUiCanvas c, UiRect o, UiHeroInfo h)
        {
            UiRect hb = At(o, HpBar), mb = At(o, MpBar);
            Bar(c, hb, h.MaxHp > 0 ? Math.Min(1f, Math.Max(0f, h.Hp / (float)h.MaxHp)) : 0f, unchecked((int)0xFFE8645A), unchecked((int)0xFF9E2F2A), "체력  " + Num(h.Hp) + " / " + Num(h.MaxHp));
            if (h.MaxMp > 0)
                Bar(c, mb, Math.Min(1f, Math.Max(0f, h.Mp / (float)h.MaxMp)), unchecked((int)0xFF5AA0F0), unchecked((int)0xFF2A5AA8), "MP  " + Num(h.Mp) + " / " + Num(h.MaxMp));
            else
                Bar(c, mb, 0f, unchecked((int)0xFF5AA0F0), unchecked((int)0xFF2A5AA8), "MP 없음");
        }

        private static void Bar(IUiCanvas c, UiRect r, float ratio, int top, int bottom, string text)
        {
            c.Fill(r, unchecked((int)0xB0000000), 4);
            if (ratio > 0f)
            {
                UiRect f = new UiRect(r.X + 1, r.Y + 1, Math.Max(2f, (r.W - 2) * ratio), r.H - 2);
                c.Gradient(f, top, bottom, 3);
                c.Gradient(new UiRect(f.X, f.Y, f.W, f.H / 2), unchecked((int)0x40FFFFFF), 0, 3);       // 윗면 광택
            }
            c.Stroke(r, unchecked((int)0x90000000), 1.2f, 4);
            c.Text(text, r, BarText);
        }

        private void DrawStats(IUiCanvas c, UiRect o, UiHeroInfo h)
        {
            UiRect r = At(o, Stats);
            Box(c, r);
            c.Text("능력치" + (h.StatsFromServer ? "" : "  (서버 값 대기 중)"), new UiRect(r.X + 10, r.Y + 5, r.W - 20, 18), Section);
            string[] left =
            {
                "공격력", Num(h.Attack),
                "방어력", Num(h.Defense),
                "공격 속도", AttackSpeedText(h.AttackIntervalMs),
                "사거리", h.AttackRange.ToString("0.#", CultureInfo.InvariantCulture),
            };
            string[] right =
            {
                "초당 공격력", DpsText(h.Attack, h.AttackIntervalMs),
                "이동 속도", h.Speed.ToString("0.#", CultureInfo.InvariantCulture),
                "체력 회복", "+" + Num(h.HpRegen) + "/초",
                "MP 회복", "+" + Num(h.MpRegen) + "/초",
            };
            for (int i = 0; i < 4; ++i)
            {
                float y = r.Y + 28 + i * 21;
                Row(c, new UiRect(r.X + 10, y, 144, 19), left[i * 2], left[i * 2 + 1]);
                Row(c, new UiRect(r.X + 174, y, 144, 19), right[i * 2], right[i * 2 + 1]);
            }
        }

        private static void Row(IUiCanvas c, UiRect r, string label, string value)
        {
            c.Text(label, r, Dim12);
            c.Text(value, r, Val13);
            c.Line(r.X, r.Bottom + 0.5f, r.Right, r.Bottom + 0.5f, unchecked((int)0x14FFFFFF), 1);
        }

        /// <summary>스킬 칸 번호(0~7)의 화면 영역. 2열 4행.</summary>
        private static UiRect SkillCell(UiRect o, int i)
        {
            UiRect r = At(o, Skills);
            return new UiRect(r.X + 10 + (i % 2) * 158, r.Y + 28 + (i / 2) * 29, 150, 27);
        }

        private void DrawSkills(IUiCanvas c, UiRect o, UiHeroInfo h)
        {
            UiRect r = At(o, Skills);
            Box(c, r);
            c.Text("보유 스킬  (" + h.Skills.Count.ToString(CultureInfo.InvariantCulture) + ")", new UiRect(r.X + 10, r.Y + 5, r.W - 20, 18), Section);
            int n = Math.Min(MaxShownSkills, h.Skills.Count);
            for (int i = 0; i < n; ++i)
            {
                UiHeroSkill s = h.Skills[i];
                UiRect cell = SkillCell(o, i);
                c.Fill(cell, (i / 2) % 2 == 0 ? UiTheme.Row : UiTheme.RowAlt, 4);
                UiRect ic = new UiRect(cell.X + 3, cell.Y + 2, 23, 23);
                c.Icon(UiIconKind.Skill, s.Id, ic, 0);
                c.Text(s.Name, new UiRect(cell.X + 31, cell.Y, cell.W - 58, cell.H), SkillName);
                c.Text(s.Slot != 0 ? s.Slot.ToString(CultureInfo.InvariantCulture) : "-", new UiRect(cell.Right - 28, cell.Y, 22, cell.H), s.Slot != 0 ? SlotChip : new UiTextStyle(11, UiTheme.Disabled, UiAlign.Right));
            }
            if (h.Skills.Count > MaxShownSkills)
                c.Text("외 " + (h.Skills.Count - MaxShownSkills).ToString(CultureInfo.InvariantCulture) + "개", new UiRect(r.Right - 90, r.Y + 5, 80, 18), Dim11.With(UiTheme.TextDim));
            if (h.Skills.Count == 0)
                c.Text("보유한 스킬이 없습니다.", new UiRect(r.X + 10, r.Y + 34, r.W - 20, 20), Dim12);
        }

        private void DrawRecord(IUiCanvas c, UiRect o, UiHeroInfo h)
        {
            UiRect r = At(o, Record);
            Box(c, r);
            float cw = (r.W - 20) / 4f;
            string[] k = { "처치", "사망", "준 피해", "받은 피해" };
            long[] v = { h.Kills, h.Deaths, h.DamageDealt, h.DamageTaken };
            for (int i = 0; i < 4; ++i)
            {
                UiRect cell = new UiRect(r.X + 10 + i * cw, r.Y + 2, cw - 4, 30);
                c.Text(k[i], new UiRect(cell.X, cell.Y, cell.W, 14), new UiTextStyle(10, UiTheme.TextDim, UiAlign.Center));
                c.Text(Num(v[i]), new UiRect(cell.X, cell.Y + 12, cell.W, 18), new UiTextStyle(13, UiTheme.Text, UiAlign.Center, true));
            }
        }

        // ------------------------------------------------------------------ 툴팁: 전투력 설명, 스킬 정보

        public override object TooltipKey(float ax, float ay)
        {
            UiRect o = AbsBounds;
            if (At(o, CpBox).Contains(ax, ay)) return "cp";
            UiHeroInfo h = _src.Get();
            int n = Math.Min(MaxShownSkills, h.Skills.Count);
            for (int i = 0; i < n; ++i)
                if (SkillCell(o, i).Contains(ax, ay)) return h.Skills[i].Id;
            return null;
        }

        public override UiTooltip BuildTooltip(object key)
        {
            if (key is string)
                return new UiTooltip().Add("전투력", UiTheme.TextTitle, 13)
                    .Add("공격(초당 공격력), 방어, 체력, MP, 회복, 보유 스킬을 가중치로 합산한 값입니다.", UiTheme.Text, 12, true)
                    .Add("버프/디버프는 들어 있지 않습니다.", UiTheme.TextDim, 11, true);
            if (!(key is uint)) return null;
            uint id = (uint)key;
            UiHeroInfo h = _src.Get();
            for (int i = 0; i < h.Skills.Count; ++i)
            {
                UiHeroSkill s = h.Skills[i];
                if (s.Id != id) continue;
                UiTooltip t = new UiTooltip().Add(s.Name, UiTheme.TextTitle, 13);
                t.Add(s.Slot != 0 ? "장착 칸 " + s.Slot.ToString(CultureInfo.InvariantCulture) : "장착하지 않음", UiTheme.TextDim, 11);
                for (int k = 0; k < s.Tip.Count; ++k) t.Add(s.Tip[k], UiTheme.Text, 12);
                return t;
            }
            return null;
        }
    }
}
