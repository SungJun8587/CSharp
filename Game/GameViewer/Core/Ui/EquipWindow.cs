//***************************************************************************
// EquipWindow.cs : 장비 화면 부품. 장비 현황(UiEquipInfo)과 그 원본(IUiEquipSource, 서버가 알려 준 ZcEquipNotify), 부위/단계 이름과 색(EquipNames),
// 부위 슬롯 한 칸(UiEquipSlot: 입은 장비의 아이콘으로 채워지고 빈 칸은 흐린 실루엣), 갖고 있는 장비 가방(UiEquipBag)이 들어 있다.
// 영웅 정보 창(HeroWindow)의 장비 칸과 관리 창의 장비 탭이 이 부품을 같이 쓴다. 장비는 따로 창을 두지 않고 영웅 창에 붙어 있다.
//***************************************************************************
using System;
using System.Collections.Generic;
using Core.Ui;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Ui
{
    /// <summary>장비 현황: 부위별로 입은 단계(0 = 비어 있음)와 갖고 있는 단계(비트 1 &lt;&lt; 단계).</summary>
    public sealed class UiEquipInfo
    {
        public bool Known;
        public GameViewer.Core.Logic.EquipBonusTable Table = GameViewer.Core.Logic.EquipBonusTable.CreateDefault();      // 장비가 주는 능력치(Equip 표)
        public readonly byte[] Worn = new byte[EquipNames.Slots];
        public readonly byte[] Owned = new byte[EquipNames.Slots];
        // 장신구(한 칸에 한 종류/단계만 낀다). 영웅 창 장비 탭이 6번째 슬롯으로 보여 주고 장비 합계에 더한다.
        public bool AccKnown;
        public int AccKind, AccTier;                                   // 낀 종류(0 반지..5 발찌)와 단계(0 = 안 낌)
        public readonly byte[] AccOwned = new byte[AccessoryNames.Kinds];       // 종류별 갖고 있는 단계(비트 1 << 단계)
        public GameViewer.Core.Logic.AccessoryTable AccTable = new GameViewer.Core.Logic.AccessoryTable();
        /// <summary>낀 장신구가 주는 능력치(공격/방어/체력/MP, 장비 합계에 더해진다). 안 꼈거나 표에 없으면 0.</summary>
        public GameViewer.Core.Logic.EquipBonus AccBonus()
        {
            GameViewer.Core.Logic.EquipBonus e = new GameViewer.Core.Logic.EquipBonus();
            if (!AccKnown || AccTier < 1 || !AccTable.Has(AccKind, AccTier)) return e;
            GameViewer.Core.Logic.AccessoryBonus b = AccTable.Get(AccKind, AccTier);
            e.Attack = b.Attack; e.Defense = b.Defense; e.Hp = b.Hp; e.Mp = b.Mp;
            return e;
        }
        public int WornCount() { int n = 0; for (int i = 0; i < Worn.Length; ++i) if (Worn[i] != 0) ++n; return n; }
        public int OwnedCount() { int n = 0; for (int i = 0; i < Owned.Length; ++i) for (int t = 1; t <= EquipNames.Tiers; ++t) if ((Owned[i] & (1 << t)) != 0) ++n; return n; }
    }

    public interface IUiEquipSource { UiEquipInfo Get(); }

    public sealed class FixedEquipSource : IUiEquipSource
    {
        public readonly UiEquipInfo Info;
        public FixedEquipSource(UiEquipInfo info) { Info = info; }
        public UiEquipInfo Get() { return Info; }
    }

    /// <summary>뷰어 세션이 서버에게 받은 장비 현황을 읽는다.</summary>
    public sealed class ServerEquipSource : IUiEquipSource
    {
        private readonly Func<ViewerSession> _session;
        private readonly UiEquipInfo _info = new UiEquipInfo();
        public ServerEquipSource(Func<ViewerSession> session) { _session = session; }

        public UiEquipInfo Get()
        {
            ViewerSession s = _session();
            if (s != null && s.Data != null) { _info.Table = s.Data.Equips; _info.AccTable = s.Data.Accessories; }
            if (s == null || s.State != SessionState.InZone || !s.World.EquipKnown) { _info.Known = false; Array.Clear(_info.Worn, 0, _info.Worn.Length); Array.Clear(_info.Owned, 0, _info.Owned.Length); return _info; }
            _info.Known = true;
            _info.AccKnown = s.World.AccessoryKnown; _info.AccKind = s.World.MyAccKind; _info.AccTier = s.World.MyAccTier;
            Array.Copy(s.World.MyAccOwned, _info.AccOwned, AccessoryNames.Kinds);
            Array.Copy(s.World.MyEquip, _info.Worn, EquipNames.Slots);
            Array.Copy(s.World.MyEquipOwned, _info.Owned, EquipNames.Slots);
            return _info;
        }
    }

    /// <summary>부위 이름과 단계 이름(Equip.json 의 "단계 이름 + 부위" 이름과 같다)과 단계 색.</summary>
    public static class EquipNames
    {
        public const int Slots = ZcEquipNotify.Slots;
        public const int Tiers = 6;
        public static readonly string[] Slot = { "무기", "갑옷", "투구", "신발", "장갑" };
        public static readonly string[] Tier = { "일반", "고급", "희귀", "영웅", "전설", "신화" };
        private static readonly int[] Colors =
        {
            unchecked((int)0xFF68727E), unchecked((int)0xFFC9D0D0), unchecked((int)0xFF6FD66F), unchecked((int)0xFF4FA3FF), unchecked((int)0xFFB86CFF), unchecked((int)0xFFFF9B3C), unchecked((int)0xFFFF6A5A),
        };

        /// <summary>장신구를 장비 부위처럼 다루는 번호(= Slots). 이 번호 이상은 장신구 종류(slot - Slots)다: 아이콘 id, 가방 칸, 영웅 창 6번째 슬롯이 같은 규칙을 쓴다.</summary>
        public const int AccessorySlot = Slots;
        public static string SlotName(int slot) { return slot >= 0 && slot < Slots ? Slot[slot] : slot >= Slots && slot < Slots + AccessoryNames.Kinds ? AccessoryNames.KindName(slot - Slots) : "?"; }
        public static string TierName(int tier) { return tier >= 1 && tier <= Tiers ? Tier[tier - 1] : "없음"; }
        public static string ItemName(int slot, int tier) { return tier >= 1 && tier <= Tiers ? Tier[tier - 1] + " " + SlotName(slot) : SlotName(slot); }
        /// <summary>그 부위/장신구 칸의 입은(낀) 단계. 장신구는 그 종류를 끼고 있을 때만.</summary>
        public static int WornTier(UiEquipInfo i, int slot) { return slot < Slots ? i.Worn[slot] : (i.AccKnown && i.AccKind == slot - Slots ? i.AccTier : 0); }
        /// <summary>단계 색(0 = 빈 칸의 회색).</summary>
        public static int Color(int tier) { return Colors[tier >= 0 && tier <= Tiers ? tier : 0]; }
    }

    /// <summary>부위 슬롯 한 칸: 입은 장비가 있으면 그 아이콘과 단계 색 테두리, 없으면 흐린 실루엣과 부위 이름.</summary>
    public sealed class UiEquipSlot : UiWidget
    {
        public int Slot;
        public bool Selected;
        public Action Click;
        private readonly Func<UiEquipInfo> _info;

        public UiEquipSlot(int slot, UiRect bounds, Func<UiEquipInfo> info) { Slot = slot; Bounds = bounds; _info = info; }
        public override bool HitSelf { get { return Click != null; } }
        public override bool OnPointerDown(float ax, float ay, int button) { return button == 0 && Click != null; }
        public override void OnPointerUp(float ax, float ay, int button) { if (button == 0 && Click != null && AbsBounds.Contains(ax, ay)) Click(); }

        /// <summary>지금 이 슬롯에 입은 단계(알려 주지 않았으면 0).</summary>
        public int Tier { get { UiEquipInfo i = _info == null ? null : _info(); return i != null && (Slot >= EquipNames.AccessorySlot ? i.AccKnown : i.Known) ? EquipNames.WornTier(i, Slot) : 0; } }
        /// <summary>아이콘 id: 장비는 부위, 장신구 슬롯은 EquipNames.Slots + 낀 종류(안 꼈으면 반지 실루엣).</summary>
        private uint IconId { get { UiEquipInfo i = _info == null ? null : _info(); return Slot >= EquipNames.AccessorySlot ? (uint)(EquipNames.AccessorySlot + (i != null && i.AccTier > 0 ? i.AccKind : 0)) : (uint)Slot; } }
        private string Caption(int tier)
        {
            UiEquipInfo i = _info == null ? null : _info();
            if (Slot >= EquipNames.AccessorySlot) return tier >= 1 && i != null ? AccessoryNames.KindName(i.AccKind) : "장신구";
            return tier >= 1 ? EquipNames.TierName(tier) : EquipNames.SlotName(Slot);
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds;
            int tier = Tier;
            int edge = EquipNames.Color(tier);
            bool hover = IsHover(ctx) && Click != null;
            if (tier >= 5) c.Stroke(r.Inflate(3), UiTheme.WithAlpha(edge, Selected ? 150 : 90), 3, 10);                     // 전설/신화는 바깥에 빛무리
            else if (Selected) c.Stroke(r.Inflate(3), unchecked((int)0x90FFE08A), 3, 10);
            c.Gradient(r, unchecked((int)0xFF293644), unchecked((int)0xFF111B25), 8);
            if (tier >= 1) c.Gradient(r.Inflate(-2), UiTheme.WithAlpha(edge, 90), UiTheme.WithAlpha(edge, 10), 7);
            UiRect art = new UiRect(r.X + r.W * 0.12f, r.Y + r.H * 0.12f, r.W * 0.76f, r.H * 0.62f);
            c.Icon(UiIconKind.Equip, IconId, art, tier);
            for (int k = 0; k < tier; ++k)                                                                                  // 단계만큼 위쪽에 작은 점
            {
                float px = r.CenterX - tier * 5f / 2f + k * 5f;
                c.Fill(new UiRect(px, r.Y + 6, 3.4f, 3.4f), edge, 1.7f);
            }
            UiRect band = new UiRect(r.X + 3, r.Bottom - r.H * 0.24f, r.W - 6, r.H * 0.2f);
            c.Fill(band, unchecked((int)0xD00B131D), 3);
            c.Text(Caption(tier), band, new UiTextStyle(11, tier >= 1 ? edge : UiTheme.TextDim, UiAlign.Center, tier >= 1));
            c.Stroke(r, unchecked((int)0xFF000000), 2.4f, 8);
            c.Stroke(r.Inflate(-1), Selected ? unchecked((int)0xFFF1D39A) : hover ? unchecked((int)0xFFFFFFFF) : edge, Selected ? 2.2f : 1.4f, 8);
        }
    }

    /// <summary>
    /// 갖고 있는 장비 가방: 고른 부위(slotFn)의 장비를 단계 순서로 왼쪽부터 채운다(가방 칸 6개, 빈 칸은 어둡게). 입고 있는 것에는 "착용" 표시가 붙고,
    /// 칸을 누르면 그 단계가 골라진다(Selected, Click). 모든 부위(5)를 골랐으면 칸을 비워 두고 안내만 보인다.
    /// </summary>
    public sealed class UiEquipBag : UiWidget
    {
        public const float CellW = 62, CellH = 76, Gap = 6;
        public int Selected;                                    // 고른 장비의 단계(0 = 없음)
        public Action<int> Click;
        private readonly Func<UiEquipInfo> _info;
        private readonly Func<int> _slot;

        public UiEquipBag(UiRect bounds, Func<UiEquipInfo> info, Func<int> slot) { Bounds = bounds; _info = info; _slot = slot; }
        public override bool HitSelf { get { return true; } }
        public override bool OnPointerDown(float ax, float ay, int button) { return button == 0; }

        public static UiRect Cell(UiRect o, int i) { return new UiRect(o.X + i * (CellW + Gap), o.Y + 2, CellW, CellH); }

        /// <summary>고른 부위에서 갖고 있는 단계들(오름차순). 부위를 고르지 않았거나 모든 부위면 비어 있다.</summary>
        public List<int> Tiers()
        {
            List<int> l = new List<int>();
            int slot = _slot();
            UiEquipInfo i = _info();
            if (slot < 0 || slot >= EquipNames.Slots || !i.Known) return l;
            for (int t = 1; t <= EquipNames.Tiers; ++t) if ((i.Owned[slot] & (1 << t)) != 0) l.Add(t);
            return l;
        }

        public override void OnPointerUp(float ax, float ay, int button)
        {
            if (button != 0 || Click == null) return;
            List<int> t = Tiers();
            for (int k = 0; k < t.Count; ++k) if (Cell(AbsBounds, k).Contains(ax, ay)) { Click(t[k]); return; }
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect o = AbsBounds;
            int slot = _slot();
            List<int> tiers = Tiers();
            UiEquipInfo info = _info();
            int worn = slot >= 0 && slot < EquipNames.Slots && info.Known ? info.Worn[slot] : 0;
            for (int k = 0; k < EquipNames.Tiers; ++k)
            {
                UiRect r = Cell(o, k);
                if (k >= tiers.Count) { c.Fill(r, unchecked((int)0xB0111B25), 6); c.Stroke(r, unchecked((int)0x607C8995), 1, 6); continue; }
                int tier = tiers[k], edge = EquipNames.Color(tier);
                bool hover = IsHover(ctx);
                c.Gradient(r, unchecked((int)0xFF293644), unchecked((int)0xFF111B25), 6);
                c.Gradient(r.Inflate(-2), UiTheme.WithAlpha(edge, 70), UiTheme.WithAlpha(edge, 8), 5);
                c.Icon(UiIconKind.Equip, (uint)slot, new UiRect(r.X + r.W * 0.12f, r.Y + 4, r.W * 0.76f, r.H * 0.6f), tier);
                c.Fill(new UiRect(r.X + 2, r.Bottom - 18, r.W - 4, 16), unchecked((int)0xD00B131D), 3);
                c.Text(EquipNames.TierName(tier), new UiRect(r.X + 2, r.Bottom - 18, r.W - 4, 16), new UiTextStyle(11, edge, UiAlign.Center, true));
                if (tier == worn)
                {
                    UiRect chip = new UiRect(r.X + 3, r.Y + 3, 28, 15);
                    c.Fill(chip, unchecked((int)0xF0D7B77E), 6);
                    c.Text("착용", chip, new UiTextStyle(10, unchecked((int)0xFF1A1408), UiAlign.Center, true));
                }
                c.Stroke(r, unchecked((int)0xFF000000), 2f, 6);
                c.Stroke(r.Inflate(-1), tier == Selected ? unchecked((int)0xFFF1D39A) : hover && Cell(o, k).Contains(ctx.PointerX, ctx.PointerY) ? unchecked((int)0xFFFFFFFF) : edge, tier == Selected ? 2.2f : 1.2f, 6);
            }
            if (tiers.Count == 0)
            {
                string msg = slot >= EquipNames.Slots ? "부위를 하나 고르면 갖고 있는 장비가 나옵니다." : !info.Known ? "장비 정보를 받는 중입니다." : "갖고 있는 장비가 없습니다. [지급]으로 받으세요.";
                c.Text(msg, new UiRect(o.X, o.Y + 2, o.W, CellH), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Center));
            }
        }
    }
}
