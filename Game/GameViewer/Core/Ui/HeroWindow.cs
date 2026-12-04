//***************************************************************************
// HeroWindow.cs : 영웅 정보 창. 내가 고른 영웅의 이름/레벨/경험치/전투력, 체력/MP, 능력치, 보유 스킬, 전투 기록을 한 화면에 보여 준다.
// 값은 IUiHeroSource 가 주며(서버가 알려 준 값), 창은 그리는 순간마다 읽으므로 레벨 업/체력 변화가 바로 보인다. 읽기 전용이라 창이 서버에 요청하는 것은 없다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;
using GameViewer.Core.Logic;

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
        public string Nickname = "";                // 내 캐릭터 이름(닉네임). 비면 영웅 이름을 대신 보인다
        public string RankName = "";                // 계급 이름(계급 표가 없거나 서버가 아직 알려 주지 않았으면 빈 글)
        public int Rank;                            // 계급 번호(아이콘 모양). RankName 이 비어 있으면 뜻이 없다
        public string NextRankName = "";            // 다음 계급 이름(최고 계급이면 빈 글)
        public uint RankMerit, NextRankMerit;       // 지금 계급의 필요 공적치, 다음 계급의 필요 공적치(막대의 시작과 끝)
        public uint Merit;                          // 공적치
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

    /// <summary>
    /// 영웅 창: 위쪽 탭으로 일반(영웅 정보) / 장비(부위 슬롯과 입은 장비 이름) / 전투력(전투력 창의 내용)을 바꿔 보여 준다. 값은 모두 서버가 알려 준 것이고 보기 전용이다.
    /// 독의 '전투력' 단추와 화면의 전투력 칩은 이 창의 전투력 탭을 연다(ShowTab).
    /// </summary>
    public sealed class HeroWindow : UiWindow
    {
        public const string WindowId = "hero";
        public const int TabGeneral = 0, TabEquip = 1, TabPower = 2;
        private static readonly string[] TabNames = { "일반", "장비", "전투력" };
        private const float SlotW = 76, SlotH = 80, SlotGapX = 16, SlotPitchY = 92;
        private readonly IUiEquipSource _equip;
        private readonly UiTabBar _tabs;
        private readonly UiWidget _general, _power;
        private readonly HeroEquipView _equipView;
        private readonly UiEquipSlot[] _slots = new UiEquipSlot[EquipNames.Slots + 1];       // 5 부위 + 장신구
        private int _selSlot;

        public HeroWindow(IUiHeroSource source, IUiEquipSource equip = null, IUiPowerSource power = null) : base(WindowId, "영웅 정보", UiWindowSize.TallW, UiWindowSize.HeroH)
        {
            Accent = unchecked((int)0xFFD8BA82);
            _equip = equip ?? new FixedEquipSource(new UiEquipInfo());
            float w = UiWindowSize.TallW - 2 * UiWindowSize.Pad, y = UiWindowSize.Top + UiWindowSize.TabH, h = UiWindowSize.HeroH - y - UiWindowSize.Pad;
            _tabs = Add(new UiTabBar(TabNames, new UiRect(UiWindowSize.Pad, UiWindowSize.Top, w, 28), delegate (int i) { ShowTab(i); }));
            UiRect body = new UiRect(UiWindowSize.Pad, y, w, h);
            _general = Add(new HeroInfoView(source, body));
            _power = Add(new PowerView(power ?? new FixedPowerSource(new UiPowerInfo()), body));
            _equipView = Add(new HeroEquipView(_equip, body, delegate { return _selSlot; }));
            for (int i = 0; i < _slots.Length; ++i)
            {
                int slot = i;
                _slots[i] = new UiEquipSlot(i, SlotRect(i, body), delegate { return _equip.Get(); });
                _slots[i].Click = delegate { SelectSlot(slot); };
                Add(_slots[i]);
            }
            SelectSlot(0);
            ShowTab(TabGeneral);
        }

        /// <summary>
        /// 부위 슬롯의 자리(body 기준 절대 좌표). 캐릭터 시트 모양: 투구 위, 무기 - 갑옷 - 장갑 가운데 줄, 신발 아래.
        /// 슬롯 위젯과 장비 탭 바탕(연결선)이 같은 자리를 쓰도록 한곳에서 정한다.
        /// </summary>
        public static UiRect SlotRect(int slot, UiRect body)
        {
            float x0 = body.X + (body.W - (3 * SlotW + 2 * SlotGapX)) / 2f, y0 = body.Y + 10;
            switch (slot)
            {
                case 0: return new UiRect(x0, y0 + SlotPitchY, SlotW, SlotH);                                   // 무기
                case 1: return new UiRect(x0 + SlotW + SlotGapX, y0 + SlotPitchY, SlotW, SlotH);               // 갑옷
                case 2: return new UiRect(x0 + SlotW + SlotGapX, y0, SlotW, SlotH);                            // 투구
                case 3: return new UiRect(x0 + SlotW + SlotGapX, y0 + 2 * SlotPitchY, SlotW, SlotH);           // 신발
                case 4: return new UiRect(x0 + 2 * (SlotW + SlotGapX), y0 + SlotPitchY, SlotW, SlotH);        // 장갑
                default: return new UiRect(x0 + 2 * (SlotW + SlotGapX), y0 + 2 * SlotPitchY, SlotW, SlotH);    // 장신구(장갑 아래 오른쪽 구석)
            }
        }

        /// <summary>탭을 바꾼다(0 일반, 1 장비, 2 전투력).</summary>
        public void ShowTab(int i)
        {
            if (i < 0 || i >= TabNames.Length) i = 0;
            _tabs.Selected = i;
            _general.Visible = i == TabGeneral;
            _equipView.Visible = i == TabEquip;
            for (int k = 0; k < _slots.Length; ++k) _slots[k].Visible = i == TabEquip;
            _power.Visible = i == TabPower;
        }

        /// <summary>장비 탭에서 능력치를 보여 줄 부위를 고른다(슬롯을 누르면 호출).</summary>
        public void SelectSlot(int slot)
        {
            _selSlot = slot >= 0 && slot <= EquipNames.Slots ? slot : 0;
            for (int k = 0; k < _slots.Length; ++k) _slots[k].Selected = k == _selSlot;
        }

        public int SelectedSlot { get { return _selSlot; } }
        public int Tab { get { return _tabs.Selected; } }
        public UiTabBar Tabs { get { return _tabs; } }
        /// <summary>부위 슬롯(0 무기, 1 갑옷, 2 투구, 3 신발, 4 장갑, 5 장신구).</summary>
        public UiEquipSlot EquipSlotAt(int i) { return _slots[i]; }
    }

    /// <summary>
    /// 영웅 창 장비 탭의 바탕: 고른 부위의 장비 정보(이름, 능력치, 다음 단계)와 입은 장비 전체의 합, 입은/갖고 있는 개수. 슬롯 칸은 창이 따로 얹고,
    /// 어느 부위를 보여 줄지는 selected 가 정한다.
    /// </summary>
    public sealed class HeroEquipView : UiWidget
    {
        private readonly IUiEquipSource _src;
        private readonly Func<int> _selected;
        public HeroEquipView(IUiEquipSource src, UiRect bounds, Func<int> selected = null) { _src = src; Bounds = bounds; _selected = selected ?? (() => 0); }
        public override bool HitSelf { get { return true; } }
        public override bool OnPointerDown(float ax, float ay, int button) { return true; }

        /// <summary>고른 부위의 상세를 글줄로 만든다: [0] 이름, [1] 능력치, [2] 다음 단계(또는 안내). 그릴 때와 시험이 같은 글을 쓴다.</summary>
        public static string[] DetailLines(UiEquipInfo i, int slot)
        {
            if (slot < 0 || slot > EquipNames.Slots) slot = 0;
            if (slot == EquipNames.AccessorySlot) return AccessoryLines(i);
            if (!i.Known) return new[] { EquipNames.SlotName(slot), "장비 정보를 받는 중입니다.", "" };
            int tier = i.Worn[slot];
            string owned = "";
            for (int t = 1; t <= EquipNames.Tiers; ++t) if ((i.Owned[slot] & (1 << t)) != 0) owned += (owned.Length == 0 ? "" : ", ") + EquipNames.TierName(t);
            if (tier < 1) return new[] { EquipNames.SlotName(slot) + " - 비어 있음", "입은 장비가 없습니다.", owned.Length == 0 ? "" : "갖고 있는 단계: " + owned };
            string stat = i.Table.Has(slot, tier) ? i.Table.Get(slot, tier).Line() : "능력치 표가 없습니다.";
            string next = tier >= EquipNames.Tiers ? "가장 높은 단계입니다." : i.Table.Has(slot, tier + 1) ? "다음 단계 " + EquipNames.ItemName(slot, tier + 1) + ": " + i.Table.Get(slot, tier + 1).Line() : "";
            return new[] { EquipNames.ItemName(slot, tier), stat, next };
        }

        /// <summary>장신구 칸의 상세: [0] 이름, [1] 효과, [2] 다음 단계(또는 안내).</summary>
        private static string[] AccessoryLines(UiEquipInfo i)
        {
            if (!i.AccKnown) return new[] { "장신구", "장신구 정보를 받는 중입니다.", "" };
            int k = i.AccKind, t = i.AccTier;
            if (t < 1)
            {
                string own = "";
                for (int kk = 0; kk < AccessoryNames.Kinds; ++kk) for (int tt = 1; tt <= EquipNames.Tiers; ++tt) if ((i.AccOwned[kk] & (1 << tt)) != 0) own += (own.Length == 0 ? "" : ", ") + AccessoryNames.ItemName(kk, tt);
                return new[] { "장신구 - 비어 있음", "낀 장신구가 없습니다. 가방의 장비 탭에서 장착하세요.", own.Length == 0 ? "" : "갖고 있는 장신구: " + own };
            }
            string stat = i.AccTable.Has(k, t) ? i.AccTable.Get(k, t).Line() : "효과 표가 없습니다.";
            string next = t >= EquipNames.Tiers ? "가장 높은 단계입니다." : i.AccTable.Has(k, t + 1) ? "다음 단계 " + AccessoryNames.ItemName(k, t + 1) + ": " + i.AccTable.Get(k, t + 1).Line() : "";
            return new[] { AccessoryNames.ItemName(k, t), stat, next };
        }

        private struct StatRow { public string Label; public uint Cur, Next, Max; }

        /// <summary>장신구가 올려 주는 항목 줄(능력치 4가지 + 처치 경험치/공적치, 이동 속도). 칸이 좁아 앞의 두 줄만 쓴다.</summary>
        private static List<StatRow> AccessoryRows(UiEquipInfo i, int tier)
        {
            List<StatRow> rows = new List<StatRow>();
            int k = i.AccKind;
            GameViewer.Core.Logic.AccessoryBonus cur = i.AccTable.Get(k, tier), max = i.AccTable.Get(k, EquipNames.Tiers);
            GameViewer.Core.Logic.AccessoryBonus next = tier < EquipNames.Tiers && i.AccTable.Has(k, tier + 1) ? i.AccTable.Get(k, tier + 1) : cur;
            if (max.Attack != 0) rows.Add(new StatRow { Label = "공격력", Cur = cur.Attack, Next = next.Attack, Max = max.Attack });
            if (max.Defense != 0) rows.Add(new StatRow { Label = "방어력", Cur = cur.Defense, Next = next.Defense, Max = max.Defense });
            if (max.Hp != 0) rows.Add(new StatRow { Label = "체력", Cur = cur.Hp, Next = next.Hp, Max = max.Hp });
            if (max.Mp != 0) rows.Add(new StatRow { Label = "MP", Cur = cur.Mp, Next = next.Mp, Max = max.Mp });
            if (max.Exp != 0) rows.Add(new StatRow { Label = "경험치", Cur = cur.Exp, Next = next.Exp, Max = max.Exp });
            if (max.Merit != 0) rows.Add(new StatRow { Label = "공적치", Cur = cur.Merit, Next = next.Merit, Max = max.Merit });
            if (max.Speed != 0) rows.Add(new StatRow { Label = "이동", Cur = cur.Speed, Next = next.Speed, Max = max.Speed });
            if (rows.Count > 2) rows.RemoveRange(2, rows.Count - 2);
            return rows;
        }

        /// <summary>고른 부위의 능력치 줄: 이 부위가 올려 주는 항목(6단계에서 0 이 아닌 것)마다 지금 값, 다음 단계 값, 6단계 값.</summary>
        private static List<StatRow> StatRows(UiEquipInfo i, int slot, int tier)
        {
            if (slot == EquipNames.AccessorySlot) return AccessoryRows(i, tier);
            List<StatRow> rows = new List<StatRow>();
            EquipBonus cur = i.Table.Get(slot, tier), max = i.Table.Get(slot, EquipNames.Tiers);
            EquipBonus next = tier < EquipNames.Tiers && i.Table.Has(slot, tier + 1) ? i.Table.Get(slot, tier + 1) : cur;
            if (max.Attack != 0) rows.Add(new StatRow { Label = "공격력", Cur = cur.Attack, Next = next.Attack, Max = max.Attack });
            if (max.Defense != 0) rows.Add(new StatRow { Label = "방어력", Cur = cur.Defense, Next = next.Defense, Max = max.Defense });
            if (max.Hp != 0) rows.Add(new StatRow { Label = "체력", Cur = cur.Hp, Next = next.Hp, Max = max.Hp });
            if (max.Mp != 0) rows.Add(new StatRow { Label = "MP", Cur = cur.Mp, Next = next.Mp, Max = max.Mp });
            return rows;
        }

        /// <summary>천분율 차이를 "+5%p" 로 쓴다.</summary>
        private static string Delta(uint permille) { return "+" + (permille / 10.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%p"; }

        // 캐릭터 시트 바탕: 슬롯 뒤의 은은한 판과 갑옷 칸에서 뻗는 연결선(슬롯 위젯은 이 위에 얹힌다)
        private void DrawSheet(IUiCanvas c, UiRect o, UiEquipInfo i, int sel)
        {
            UiRect armor = HeroWindow.SlotRect(1, o);
            UiRect sheet = new UiRect(o.X + 10, o.Y + 6, o.W - 20, 2 * 92 + 80 + 8);
            c.Gradient(sheet, unchecked((int)0xB0303A4C), unchecked((int)0xB0101923), 10);
            c.Stroke(sheet, unchecked((int)0x60BDA16E), 1, 10);
            for (int k = 0; k <= EquipNames.Slots; ++k)
            {
                if (k == 1) continue;
                UiRect r = HeroWindow.SlotRect(k, o);
                int wt = (k == EquipNames.AccessorySlot ? i.AccKnown : i.Known) ? EquipNames.WornTier(i, k) : 0;
                bool on = wt != 0;
                int col = on ? UiTheme.WithAlpha(EquipNames.Color(wt), k == sel ? 200 : 110) : unchecked((int)0x30FFFFFF);
                c.Line(armor.CenterX, armor.CenterY, r.CenterX, r.CenterY, col, k == sel ? 2.4f : 1.6f);
            }
            UiRect core = armor.Inflate(10);
            c.Fill(core, unchecked((int)0x30000000), 14);
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect o = AbsBounds;
            c.Gradient(o, unchecked((int)0xE526303D), unchecked((int)0xE5101923), 6);
            c.Stroke(o, unchecked((int)0x70BDA16E), 1, 6);
            UiEquipInfo i = _src.Get();
            int slot = _selected();
            if (slot < 0 || slot > EquipNames.Slots) slot = 0;
            int tier = (slot == EquipNames.AccessorySlot ? i.AccKnown : i.Known) ? EquipNames.WornTier(i, slot) : 0;
            DrawSheet(c, o, i, slot);

            // 하단부터 잡는다: 맨 아래 개수 줄, 그 위 합계 칸 네 개와 머리말, 남는 자리가 상세 카드
            float footY = o.Bottom - 22, chipH = 42, chipY = footY - 6 - chipH, headY = chipY - 18;
            UiRect card = new UiRect(o.X + 10, o.Y + 10 + 2 * 92 + 80 + 12, o.W - 20, headY - 8 - (o.Y + 10 + 2 * 92 + 80 + 12));
            DrawDetail(c, card, i, slot, tier);

            if (i.Known)
            {
                EquipBonus total = i.Table.Total(i.Worn) + i.AccBonus();                 // 입은 장비 + 낀 장신구
                c.Text("장비 합계", new UiRect(o.X + 14, headY, o.W - 28, 16), new UiTextStyle(12, total.IsZero ? UiTheme.TextDim : UiTheme.Gold, UiAlign.Left, true));
                string[] labels = { "공격력", "방어력", "체력", "MP" };
                uint[] vals = { total.Attack, total.Defense, total.Hp, total.Mp };
                float gap = 6, cw = (o.W - 20 - 3 * gap) / 4f;
                for (int k = 0; k < 4; ++k)
                {
                    UiRect chip = new UiRect(o.X + 10 + k * (cw + gap), chipY, cw, chipH);
                    c.Gradient(chip, unchecked((int)0xE526303D), unchecked((int)0xE5101923), 6);
                    c.Stroke(chip, vals[k] != 0 ? unchecked((int)0x60D2A24A) : unchecked((int)0x28FFFFFF), 1, 6);
                    c.Text(labels[k], new UiRect(chip.X + 4, chip.Y + 4, chip.W - 8, 14), new UiTextStyle(10, UiTheme.TextDim, UiAlign.Center));
                    c.Text(vals[k] == 0 ? "-" : EquipBonus.Percent(vals[k]), new UiRect(chip.X + 2, chip.Y + 19, chip.W - 4, 20), new UiTextStyle(13, vals[k] == 0 ? UiTheme.Disabled : UiTheme.Gold, UiAlign.Center, vals[k] != 0));
                }
            }
            c.Text(i.Known ? "입은 장비 " + i.WornCount() + " / " + EquipNames.Slots + "칸    장신구 " + (i.AccTier > 0 ? AccessoryNames.ItemName(i.AccKind, i.AccTier) : "없음") + "    갖고 있는 장비 " + i.OwnedCount() + "개" : "장비 정보를 받는 중입니다.", new UiRect(o.X + 10, footY, o.W - 20, 18), new UiTextStyle(11, UiTheme.TextDim, UiAlign.Center));
        }

        // 고른 부위의 상세 카드: 아이콘, 이름, 단계 표시줄(갖고 있는 단계), 능력치 막대(지금 값과 다음 단계 값), 다음 단계 안내
        private static void DrawDetail(IUiCanvas c, UiRect card, UiEquipInfo i, int slot, int tier)
        {
            string[] d = DetailLines(i, slot);
            int tc = EquipNames.Color(tier);
            c.Gradient(card, unchecked((int)0xE526303D), unchecked((int)0xE5101923), 8);
            c.Stroke(card, tier >= 1 ? UiTheme.WithAlpha(tc, 120) : unchecked((int)0x30FFFFFF), 1.2f, 8);
            if (tier >= 1) c.Fill(new UiRect(card.X + 1, card.Y + 10, 3, card.H - 20), tc, 2);

            UiRect icon = new UiRect(card.X + 12, card.Y + 10, 44, 44);
            c.Gradient(icon, unchecked((int)0xFF2A3140), unchecked((int)0xFF11151D), 7);
            if (tier >= 1) c.Gradient(icon.Inflate(-2), UiTheme.WithAlpha(tc, 70), UiTheme.WithAlpha(tc, 8), 6);
            if (slot == EquipNames.AccessorySlot ? i.AccKnown : i.Known) c.Icon(UiIconKind.Equip, (uint)(slot == EquipNames.AccessorySlot ? EquipNames.AccessorySlot + (tier >= 1 ? i.AccKind : 0) : slot), icon.Inflate(-4), tier);
            c.Stroke(icon, tier >= 1 ? tc : unchecked((int)0x70BDA16E), 1.4f, 7);

            float tx = card.X + 64, tw = card.W - 64 - 10;
            c.Text(d[0], new UiRect(tx, card.Y + 8, tw - 64, 22), new UiTextStyle(15, tier >= 1 ? tc : UiTheme.TextDim, UiAlign.Left, true));
            if (i.Known && tier >= 1)
                c.Text(tier + " / " + EquipNames.Tiers + " 단계", new UiRect(card.Right - 74, card.Y + 10, 64, 18), new UiTextStyle(11, UiTheme.TextDim, UiAlign.Right));

            if (slot == EquipNames.AccessorySlot ? i.AccKnown : i.Known)
            {
                // 단계 표시줄: 6칸. 갖고 있는 단계는 그 단계 색으로 채우고(입은 단계가 가장 진하다), 입은 단계에는 흰 테두리를 두른다.
                for (int t = 1; t <= EquipNames.Tiers; ++t)
                {
                    UiRect pip = new UiRect(tx + (t - 1) * 19, card.Y + 34, 16, 8);
                    bool own = ((slot == EquipNames.AccessorySlot ? i.AccOwned[i.AccKind] : i.Owned[slot]) & (1 << t)) != 0 || t == tier;
                    c.Fill(pip, own ? (t == tier ? EquipNames.Color(t) : UiTheme.WithAlpha(EquipNames.Color(t), 150)) : unchecked((int)0x30FFFFFF), 3);
                    if (t == tier) c.Stroke(pip.Inflate(1.5f), unchecked((int)0xFFFFFFFF), 1.2f, 4);
                }
                c.Text("보유 단계 / 흰 테두리 = 착용", new UiRect(tx + 6 * 19 + 4, card.Y + 30, 150, 14), new UiTextStyle(10, UiTheme.TextDim));
            }

            if (!(slot == EquipNames.AccessorySlot ? i.AccKnown : i.Known) || tier < 1)
            {
                c.Text(d[1], new UiRect(card.X + 14, card.Y + 62, card.W - 28, 20), new UiTextStyle(13, UiTheme.TextDim));
                if (d[2].Length > 0) c.Text(d[2], new UiRect(card.X + 14, card.Y + 84, card.W - 28, 18), new UiTextStyle(11, UiTheme.TextDim));
                return;
            }

            float ry = card.Y + 52;
            List<StatRow> rows = StatRows(i, slot, tier);
            if (rows.Count == 0) c.Text(d[1], new UiRect(card.X + 14, ry, card.W - 28, 20), new UiTextStyle(13, UiTheme.Text));
            foreach (StatRow s in rows)
            {
                c.Text(s.Label, new UiRect(card.X + 14, ry, 48, 20), new UiTextStyle(12, UiTheme.TextDim));
                UiRect bar = new UiRect(card.X + 64, ry + 7, card.W - 64 - 14 - 54 - 56, 7);
                c.Fill(bar, unchecked((int)0x70BDA16E), 3);
                float full = s.Max == 0 ? 0 : 1f, nextFrac = s.Max == 0 ? 0 : Math.Min(1f, (float)s.Next / s.Max), curFrac = s.Max == 0 ? 0 : Math.Min(1f, (float)s.Cur / s.Max);
                if (s.Next > s.Cur) c.Fill(new UiRect(bar.X, bar.Y, bar.W * nextFrac * full, bar.H), UiTheme.WithAlpha(tc, 70), 3);       // 다음 단계가 닿을 곳
                if (curFrac > 0f) c.Fill(new UiRect(bar.X, bar.Y, bar.W * curFrac, bar.H), tc, 3);
                c.Text(EquipBonus.Percent(s.Cur), new UiRect(bar.Right + 8, ry, 52, 20), new UiTextStyle(13, UiTheme.Text, UiAlign.Left, true));
                if (s.Next > s.Cur) c.Text(Delta(s.Next - s.Cur), new UiRect(card.Right - 64, ry, 54, 20), new UiTextStyle(11, UiTheme.Good, UiAlign.Right));
                ry += 22;
            }
            if (d[2].Length > 0) c.Text(d[2], new UiRect(card.X + 14, card.Bottom - 22, card.W - 28, 18), new UiTextStyle(11, UiTheme.TextDim));
        }
    }

    /// <summary>영웅 정보 창의 내용. 한 위젯이 구역(머리말, 체력/MP, 능력치, 스킬, 기록)을 직접 그린다.</summary>
    public sealed class HeroInfoView : UiWidget
    {
        public const int MaxShownSkills = 8;
        private readonly IUiHeroSource _src;
        private static readonly UiTextStyle Dim11 = new UiTextStyle(11, UiTheme.TextDim);
        private static readonly UiTextStyle Dim12 = new UiTextStyle(12, UiTheme.TextDim);
        private static readonly UiTextStyle Val13 = new UiTextStyle(13, UiTheme.Text, UiAlign.Right, true);
        private static readonly UiTextStyle Name18 = new UiTextStyle(18, UiTheme.TextTitle, UiAlign.Left, true);
        private static readonly UiTextStyle Lv14 = new UiTextStyle(14, UiTheme.Gold, UiAlign.Left, true);
        private static readonly UiTextStyle Nick17 = new UiTextStyle(17, UiTheme.TextTitle, UiAlign.Left, true);
        private static readonly UiTextStyle RankName17 = new UiTextStyle(17, UiTheme.TextTitle, UiAlign.Left, true);
        private static readonly UiTextStyle MeritValue = new UiTextStyle(20, UiTheme.Gold, UiAlign.Right, true);
        private static readonly UiTextStyle SmallBar = new UiTextStyle(10, unchecked((int)0xFFFFFFFF), UiAlign.Center, true);
        private static readonly UiTextStyle CpLabel = new UiTextStyle(11, UiTheme.TextDim, UiAlign.Right);
        private static readonly UiTextStyle CpValue = new UiTextStyle(26, UiTheme.Gold, UiAlign.Right, true);
        private static readonly UiTextStyle BarText = new UiTextStyle(11, unchecked((int)0xFFFFFFFF), UiAlign.Center, true);
        private static readonly UiTextStyle Section = new UiTextStyle(12, UiTheme.Accent, UiAlign.Left, true);
        private static readonly UiTextStyle SkillName = new UiTextStyle(12, UiTheme.Text);
        private static readonly UiTextStyle SlotChip = new UiTextStyle(11, UiTheme.Gold, UiAlign.Right, true);

        // 구역 배치(뷰 안쪽 좌표): 폭은 뷰 폭을 따르고, 뷰가 BaseH 보다 높으면 남는 높이를 구역 사이 간격에 나눠 준다
        private const float BaseH = 502;
        private const int ZHeader = 0, ZCpBox = 1, ZExpBar = 2, ZRankBox = 3, ZHpBar = 4, ZMpBar = 5, ZStats = 6, ZSkills = 7, ZRecord = 8;

        private static UiRect Z(UiRect o, int z)
        {
            float W = o.W, g = (float)Math.Floor(Math.Max(0f, o.H - BaseH) / 6f), half = (W - 8f) / 2f;
            switch (z)
            {
                case ZHeader: return new UiRect(o.X, o.Y, W, 86);
                case ZCpBox: return new UiRect(o.X + W - 156, o.Y + 6, 150, 50);
                case ZExpBar: return new UiRect(o.X + 10, o.Y + 62, W - 20, 16);
                case ZRankBox: return new UiRect(o.X, o.Y + 94 + g, W, 60);          // 계급 휘장 + 계급 이름 + 공적치 + 다음 계급까지 막대
                case ZHpBar: return new UiRect(o.X, o.Y + 160 + 2 * g, half, 22);
                case ZMpBar: return new UiRect(o.X + half + 8f, o.Y + 160 + 2 * g, half, 22);
                case ZStats: return new UiRect(o.X, o.Y + 190 + 3 * g, W, 114);
                case ZSkills: return new UiRect(o.X, o.Y + 312 + 4 * g, W, 148);
                default: return new UiRect(o.X, o.Y + 468 + 5 * g, W, 34);
            }
        }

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
            DrawRank(c, o, h);
            DrawVitals(c, o, h);
            DrawStats(c, o, h);
            DrawSkills(c, o, h);
            DrawRecord(c, o, h);
        }

        private static UiRect At(UiRect o, UiRect r) { return new UiRect(o.X + r.X, o.Y + r.Y, r.W, r.H); }

        private static void Box(IUiCanvas c, UiRect r)
        {
            c.Gradient(r, unchecked((int)0xE526303D), unchecked((int)0xE5101923), 6);
            c.Stroke(r, unchecked((int)0x70BDA16E), 1, 6);
        }

        private void DrawHeader(IUiCanvas c, UiRect o, UiHeroInfo h)
        {
            UiRect r = Z(o, ZHeader);
            Box(c, r);
            UiRect icon = new UiRect(r.X + 10, r.Y + 6, 56, 52);
            c.Fill(icon, UiTheme.SlotBg, 6);
            c.Stroke(icon, UiTheme.Accent, 1.5f, 6);
            c.Icon(UiIconKind.Hero, h.HeroId, icon.Inset(4, 4, 4, 4), 0);
            bool hasNick = h.Nickname.Length > 0;
            c.Text(hasNick ? h.Nickname : h.Name, new UiRect(r.X + 76, r.Y + 6, 158, 26), Nick17);          // 닉네임(없으면 영웅 이름)
            c.Text("Lv " + h.Level.ToString(CultureInfo.InvariantCulture) + (h.MaxLevel ? " (최대)" : ""), new UiRect(r.X + 76, r.Y + 36, 72, 20), Lv14);
            if (hasNick) c.Text(h.Name, new UiRect(r.X + 150, r.Y + 38, 84, 18), Dim12);                        // 영웅 종류(전사 ...)

            UiRect cp = Z(o, ZCpBox);
            string cps = CombatPowerText(h.CombatPower);
            c.Gradient(cp, unchecked((int)0xB0202934), unchecked((int)0xE50B131C), 7);
            c.Stroke(cp, unchecked((int)0x90C9AD78), 1, 7);
            c.Text("전투력", new UiRect(cp.X + 6, cp.Y, cp.W - 12, 16), CpLabel);
            // 숫자 폭에 맞춰 축소하고, 아이콘은 남는 공간이 있을 때만 표시한다.
            int cpSize = 26;
            while (cpSize > 12 && UiTextMetrics.Width(cps, cpSize) > cp.W - 12) --cpSize;
            float tw = UiTextMetrics.Width(cps, cpSize);
            if (UiSkin.GlyphOn && tw + 38 <= cp.W)
                UiSkin.Glyph(c, cp.Right - 6 - tw - 30, cp.Y + 18, 24, UiGlyph.CombatPower);
            c.Text(cps, new UiRect(cp.X + 6, cp.Y + 14, cp.W - 12, 36), new UiTextStyle(cpSize, UiTheme.Gold, UiAlign.Right, true));

            // 경험치 막대
            UiRect eb = Z(o, ZExpBar);
            float ratio = h.MaxLevel ? 1f : h.ExpToNext > 0 ? Math.Min(1f, h.Exp / (float)h.ExpToNext) : 0f;
            string text = h.MaxLevel ? "MAX" : h.ExpToNext > 0 ? Num(h.Exp) + " / " + Num(h.ExpToNext) + "   (" + (ratio * 100f).ToString("0.0", CultureInfo.InvariantCulture) + "%)" : "-";
            Bar(c, eb, ratio, unchecked((int)0xFFF0C860), unchecked((int)0xFFA8802C), text);
        }

        /// <summary>계급 칸: 휘장(아이콘) / 계급 이름 / 공적치 / 다음 계급까지의 막대. 계급 표가 없거나 아직 못 받았으면 안내만 보인다.</summary>
        private void DrawRank(IUiCanvas c, UiRect o, UiHeroInfo h)
        {
            UiRect r = Z(o, ZRankBox);
            Box(c, r);
            if (h.RankName.Length == 0)
            {
                c.Text("계급 정보를 받는 중입니다.", r, Dim12);
                return;
            }
            UiRect ic = new UiRect(r.X + 8, r.Y + 8, 44, 44);
            c.Fill(ic, UiTheme.SlotBg, 8);
            c.Stroke(ic, unchecked((int)0xFFD8BA82), 1.5f, 8);
            c.Icon(UiIconKind.Rank, (uint)Math.Max(0, h.Rank), ic.Inset(3, 3, 3, 3), 0);
            c.Text("계급", new UiRect(r.X + 62, r.Y + 6, 50, 14), Dim11);
            c.Text(h.RankName, new UiRect(r.X + 62, r.Y + 19, 120, 24), RankName17);
            c.Text("공적치", new UiRect(r.Right - 128, r.Y + 6, 118, 14), CpLabel);
            string ms = Num(h.Merit);
            if (UiSkin.GlyphOn) UiSkin.Glyph(c, r.Right - 10 - UiTextMetrics.Width(ms, 20) - 28, r.Y + 20, 22, UiGlyph.Merit);
            c.Text(ms, new UiRect(r.Right - 128, r.Y + 17, 118, 26), MeritValue);
            UiRect bar = new UiRect(r.X + 62, r.Bottom - 17, r.W - 62 - 10, 12);
            if (h.NextRankName.Length == 0) Bar(c, bar, 1f, unchecked((int)0xFFF0C860), unchecked((int)0xFFA8802C), "최고 계급", SmallBar);
            else
            {
                long span = (long)h.NextRankMerit - h.RankMerit, got = (long)h.Merit - h.RankMerit;
                float ratio = span > 0 ? Math.Min(1f, Math.Max(0f, got / (float)span)) : 1f;
                Bar(c, bar, ratio, unchecked((int)0xFF6EAAFF), unchecked((int)0xFF2F5FB0), "다음 " + h.NextRankName + "   " + Num(h.Merit) + " / " + Num(h.NextRankMerit), SmallBar);
            }
        }

        private void DrawVitals(IUiCanvas c, UiRect o, UiHeroInfo h)
        {
            UiRect hb = Z(o, ZHpBar), mb = Z(o, ZMpBar);
            Bar(c, hb, h.MaxHp > 0 ? Math.Min(1f, Math.Max(0f, h.Hp / (float)h.MaxHp)) : 0f, unchecked((int)0xFFE8645A), unchecked((int)0xFF9E2F2A), "체력  " + Num(h.Hp) + " / " + Num(h.MaxHp));
            if (h.MaxMp > 0)
                Bar(c, mb, Math.Min(1f, Math.Max(0f, h.Mp / (float)h.MaxMp)), unchecked((int)0xFF5AA0F0), unchecked((int)0xFF2A5AA8), "MP  " + Num(h.Mp) + " / " + Num(h.MaxMp));
            else
                Bar(c, mb, 0f, unchecked((int)0xFF5AA0F0), unchecked((int)0xFF2A5AA8), "MP 없음");
        }

        private static void Bar(IUiCanvas c, UiRect r, float ratio, int top, int bottom, string text) { Bar(c, r, ratio, top, bottom, text, BarText); }

        private static void Bar(IUiCanvas c, UiRect r, float ratio, int top, int bottom, string text, UiTextStyle style)
        {
            c.Fill(r, unchecked((int)0xB0000000), 4);
            if (ratio > 0f)
            {
                UiRect f = new UiRect(r.X + 1, r.Y + 1, (r.W - 2) * Math.Min(1f, ratio), r.H - 2);
                c.Gradient(f, top, bottom, 3);
                c.Gradient(new UiRect(f.X, f.Y, f.W, f.H / 2), unchecked((int)0x70BDA16E), 0, 3);       // 윗면 광택
            }
            c.Stroke(r, unchecked((int)0x90BDA16E), 1.2f, 4);
            c.Text(text, r, style);
        }

        private void DrawStats(IUiCanvas c, UiRect o, UiHeroInfo h)
        {
            UiRect r = Z(o, ZStats);
            Box(c, r);
            if (UiSkin.GlyphOn)
            {
                string st = "능력치" + (h.StatsFromServer ? "" : "  (서버 값 대기 중)");
                float tw = UiTextMetrics.Width(st, 13) + 16, mid = r.X + r.W / 2f;
                c.Text(st, new UiRect(mid - tw / 2, r.Y + 4, tw, 20), new UiTextStyle(13, UiTheme.TextTitle, UiAlign.Center, true));
                c.Line(r.X + 30, r.Y + 14, mid - tw / 2 - 4, r.Y + 14, unchecked((int)0x70D2A24A), 1.2f); c.Line(mid + tw / 2 + 4, r.Y + 14, r.Right - 30, r.Y + 14, unchecked((int)0x70D2A24A), 1.2f);
            }
            else c.Text("능력치" + (h.StatsFromServer ? "" : "  (서버 값 대기 중)"), new UiRect(r.X + 10, r.Y + 5, r.W - 20, 18), Section);
            int[] gl = { UiGlyph.Attack, UiGlyph.Dps, UiGlyph.Defense, UiGlyph.MoveSpeed, UiGlyph.AttackSpeed, UiGlyph.HpRegen, UiGlyph.Range, UiGlyph.MpRegen };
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
                float colw = (r.W - 30f) / 2f;
                Row(c, new UiRect(r.X + 10, y, colw, 19), left[i * 2], left[i * 2 + 1], gl[i * 2]);
                Row(c, new UiRect(r.X + 20 + colw, y, colw, 19), right[i * 2], right[i * 2 + 1], gl[i * 2 + 1]);
            }
        }

        private static void Row(IUiCanvas c, UiRect r, string label, string value, int glyph = -1)
        {
            if (glyph >= 0 && UiSkin.GlyphOn) { UiSkin.Glyph(c, r.X + 1, r.Y + 1, 17, glyph); c.Text(label, new UiRect(r.X + 22, r.Y, r.W - 22, r.H), Dim12); }
            else c.Text(label, r, Dim12);
            int size = 13;
            float available = Math.Max(20f, r.W - (glyph >= 0 && UiSkin.GlyphOn ? 22 : 0) - UiTextMetrics.Width(label, 12) - 8);
            while (size > 9 && UiTextMetrics.Width(value, size) > available) --size;
            c.Text(value, r, new UiTextStyle(size, UiTheme.Text, UiAlign.Right, true));
            c.Line(r.X, r.Bottom + 0.5f, r.Right, r.Bottom + 0.5f, unchecked((int)0x14FFFFFF), 1);
        }

        /// <summary>스킬 칸 번호(0~7)의 화면 영역. 2열 4행.</summary>
        private static UiRect SkillCell(UiRect o, int i)
        {
            UiRect r = Z(o, ZSkills);
            float cw = (r.W - 30f) / 2f;
            return new UiRect(r.X + 10 + (i % 2) * (cw + 10f), r.Y + 28 + (i / 2) * 29, cw, 27);
        }

        private void DrawSkills(IUiCanvas c, UiRect o, UiHeroInfo h)
        {
            UiRect r = Z(o, ZSkills);
            Box(c, r);
            c.Text("보유 스킬  (" + h.Skills.Count.ToString(CultureInfo.InvariantCulture) + ")", new UiRect(r.X + 10, r.Y + 5, r.W - 20, 18), UiSkin.GlyphOn ? new UiTextStyle(13, UiTheme.TextTitle, UiAlign.Left, true) : Section);
            int n = Math.Min(MaxShownSkills, h.Skills.Count);
            for (int i = 0; i < n; ++i)
            {
                UiHeroSkill s = h.Skills[i];
                UiRect cell = SkillCell(o, i);
                c.Fill(cell, (i / 2) % 2 == 0 ? UiTheme.Row : UiTheme.RowAlt, 4);
                UiRect ic = new UiRect(cell.X + 3, cell.Y + 2, 23, 23);
                c.Icon(UiIconKind.Skill, s.Id, ic, 0);
                c.Stroke(ic, unchecked((int)0x90BDA16E), 1, 4);
                if (s.Slot != 0) c.Fill(new UiRect(cell.Right - 26, cell.Y + 4, 22, cell.H - 8), unchecked((int)0x704F422D), 4);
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
            UiRect r = Z(o, ZRecord);
            Box(c, r);
            float cw = (r.W - 20) / 4f;
            string[] k = { "처치", "사망", "준 피해", "받은 피해" };
            long[] v = { h.Kills, h.Deaths, h.DamageDealt, h.DamageTaken };
            for (int i = 0; i < 4; ++i)
            {
                UiRect cell = new UiRect(r.X + 10 + i * cw, r.Y + 2, cw - 4, 30);
                if (UiSkin.GlyphOn)
                {
                    int[] rg = { UiGlyph.Kills, UiGlyph.Deaths, UiGlyph.DamageDealt, UiGlyph.DamageTaken };
                    float lw = UiTextMetrics.Width(k[i], 10) + 2, gx = cell.X + (cell.W - (14 + 3 + lw)) / 2f;
                    UiSkin.Glyph(c, gx, cell.Y, 14, rg[i]);
                    c.Text(k[i], new UiRect(gx + 17, cell.Y, lw + 4, 14), new UiTextStyle(10, UiTheme.TextDim, UiAlign.Left));
                    if (i > 0) c.Line(cell.X - 2, cell.Y + 2, cell.X - 2, cell.Bottom - 2, unchecked((int)0x30FFFFFF), 1);
                }
                else c.Text(k[i], new UiRect(cell.X, cell.Y, cell.W, 14), new UiTextStyle(10, UiTheme.TextDim, UiAlign.Center));
                c.Text(Num(v[i]), new UiRect(cell.X, cell.Y + 12, cell.W, 18), new UiTextStyle(13, UiTheme.Text, UiAlign.Center, true));
            }
        }

        // ------------------------------------------------------------------ 툴팁: 전투력 설명, 스킬 정보

        public override object TooltipKey(float ax, float ay)
        {
            UiRect o = AbsBounds;
            if (Z(o, ZCpBox).Contains(ax, ay)) return "cp";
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
                    .Add("버프/디버프는 들어 있지 않습니다.", UiTheme.TextDim, 11, true)
                    .Add("화면 위쪽의 전투력 알약을 누르면 전투력 창에서 출처와 강해지는 길을 볼 수 있습니다.", UiTheme.TextDim, 11, true);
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
