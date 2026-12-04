//***************************************************************************
// EnhanceWindow.cs : 장비 강화/승급 창. 위 탭은 [강화] [승급].
// 강화: 왼쪽에 부위 6칸(장비 5 + 장신구 묶음)과 강화 레벨, 오른쪽에 고른 부위의 다음 단계 성공률(연속 실패 보정 포함), 실패 규칙, 필요한 강화석/골드와 보유량, 보호권 선택, [강화] 버튼.
// 승급: 장비 부위/장신구 종류마다 갖고 있는 가장 높은 단계의 다음 단계를 조각과 골드로 얻는다([승급]).
// 확률과 비용 판정은 모두 서버가 한다. 창은 데이터 표와 서버 현황으로 미리 계산해 보여 줄 뿐이다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Ui
{
    public static class EnhanceNames
    {
        public const int Slots = 6;                 // 0~4 장비 부위, 5 장신구 묶음
        public static string SlotName(int slot) { return slot >= 0 && slot < EquipNames.Slots ? EquipNames.Slot[slot] : "장신구"; }
    }

    /// <summary>강화/승급 창이 보는 표와 현황(데이터 표와 서버 현황에서 만든다).</summary>
    public sealed class UiEnhance
    {
        public readonly List<EnhanceLevelRow> Levels = new List<EnhanceLevelRow>();
        public readonly List<EquipUpgradeRow> Upgrades = new List<EquipUpgradeRow>();
        public readonly byte[] Level = new byte[EnhanceNames.Slots], Streak = new byte[EnhanceNames.Slots];
        public readonly byte[] EquipOwned = new byte[EquipNames.Slots], AccOwned = new byte[AccessoryNames.Kinds];
        public Func<uint, uint> Count = delegate { return 0u; };           // 아이템 보유 수
        public Func<uint> Gold = delegate { return 0u; };
        public int Version;                                                // 값이 바뀔 때 오른다(창이 다시 그린다)

        public bool Enabled { get { return Levels.Count > 0; } }
        public int MaxLevel { get { return Levels.Count; } }
        public EnhanceLevelRow Row(uint level) { return level >= 1 && level <= Levels.Count ? Levels[(int)level - 1] : null; }
        public uint BonusOf(uint level) { EnhanceLevelRow r = Row(level); return r != null ? r.Bonus : 0u; }
        public EquipUpgradeRow Upgrade(uint category, uint tier) { foreach (EquipUpgradeRow r in Upgrades) if (r.Category == category && r.Tier == tier) return r; return null; }

        /// <summary>그 부위에 갖고 있는 장비가 있는가(장신구 묶음은 어느 종류든).</summary>
        public bool Owns(int slot)
        {
            if (slot < 0 || slot >= EnhanceNames.Slots) return false;
            if (slot < EquipNames.Slots) return EquipOwned[slot] != 0;
            foreach (byte b in AccOwned) if (b != 0) return true;
            return false;
        }

        /// <summary>갖고 있는 가장 높은 단계(없으면 0). category 1 = 장비 부위, 2 = 장신구 종류.</summary>
        public int Highest(int category, int index)
        {
            byte m = category == 1 ? (index >= 0 && index < EquipOwned.Length ? EquipOwned[index] : (byte)0) : (index >= 0 && index < AccOwned.Length ? AccOwned[index] : (byte)0);
            for (int t = EquipNames.Tiers; t >= 1; --t) if ((m & (1 << t)) != 0) return t;
            return 0;
        }

        /// <summary>서버의 EnhanceData.EffectiveRate 와 같은 규칙: 기본 + 연속 실패 x 보정(최대 1000), 보장 횟수에 이르면 1000.</summary>
        public static uint EffectiveRate(EnhanceLevelRow l, uint streak)
        {
            if (l.PityGuarantee != 0 && streak >= l.PityGuarantee) return 1000;
            ulong r = (ulong)l.Rate + (ulong)l.PityStep * streak;
            return r > 1000 ? 1000u : (uint)r;
        }
    }

    public interface IEnhanceBackend
    {
        void Refresh();                                                                  // 창을 열 때: 서버에 현황을 다시 묻는다
        void Enhance(int slot, bool protect, Action<UiResult> done);
        void Upgrade(int category, int index, Action<UiResult> done);
        bool Pump();                                                                     // 프레임마다: 서버 응답과 상태를 반영한다. 화면을 다시 계산해야 하면 true
    }

    /// <summary>서버 없이 창을 볼 때 쓰는 백엔드(요청은 모두 거절한다).</summary>
    public sealed class LocalEnhanceBackend : IEnhanceBackend
    {
        public void Refresh() { }
        public bool Pump() { return false; }
        public void Enhance(int slot, bool protect, Action<UiResult> done) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); }
        public void Upgrade(int category, int index, Action<UiResult> done) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); }
    }

    /// <summary>강화/승급 창.</summary>
    public sealed class EnhanceWindow : UiWindow
    {
        public const string WindowId = "enhance";
        private const float WinH = 500, RowH = 46, ListW = 276, InnerW = UiWindowSize.WideW - 2 * UiWindowSize.Pad;
        private const float FootH = 66, FootBtnW = 152;          // 오른쪽 패널 아래 단추 줄(구분선 아래)
        private const float ListY = 80, PanelX = UiWindowSize.Pad + ListW + 14, PanelW = InnerW - ListW - 14;

        private readonly UiEnhance _m;
        private readonly ItemCatalog _catalog;
        private readonly IEnhanceBackend _backend;
        private readonly UiTabBar _tabs;
        private readonly UiScrollList _list;
        private readonly UiButton _act;
        private readonly UiCheckbox _protect;
        private int _seen = -1, _sel;
        private long _nowMs;
        private bool _pending;

        public EnhanceWindow(UiEnhance model, ItemCatalog catalog, IEnhanceBackend backend) : base(WindowId, "장비 강화", UiWindowSize.WideW, WinH)
        {
            _m = model; _catalog = catalog; _backend = backend;
            _tabs = Add(new UiTabBar(new[] { "강화", "승급" }, new UiRect(UiWindowSize.Pad, 40, InnerW, 30), delegate (int i) { _sel = 0; _list.Selected = 0; _list.ScrollTo(0, true); Refresh(); }));
            _list = Add(new UiScrollList(new UiRect(UiWindowSize.Pad, ListY, ListW, WinH - ListY - UiWindowSize.Pad), RowH, delegate { return RowCount; }));
            _list.DrawRow = DrawRow;
            _list.SelectChanged = delegate (int row) { if (row >= 0) _sel = row; Refresh(); };
            _protect = Add(new UiCheckbox("보호권 사용", new UiRect(PanelX + 14, WinH - UiWindowSize.Pad - 46, PanelW - 14 - FootBtnW - 28, 24), false, delegate { Refresh(); }));
            _act = Add(new UiButton("강화", new UiRect(PanelX + PanelW - 14 - FootBtnW, WinH - UiWindowSize.Pad - 54, FootBtnW, 40), Act) { Style = UiButtonStyle.Primary });
            Refresh();
        }

        public UiTabBar Tabs { get { return _tabs; } }
        public UiScrollList List { get { return _list; } }
        public UiButton ActionButton { get { return _act; } }
        public UiCheckbox ProtectBox { get { return _protect; } }
        public int SelectedRow { get { return _sel; } }
        public bool UpgradeTab { get { return _tabs.Selected == 1; } }

        private int RowCount { get { return UpgradeTab ? EquipNames.Slots + AccessoryNames.Kinds : EnhanceNames.Slots; } }

        public override void OnOpen() { _backend.Refresh(); Refresh(); }

        public override void OnUpdate(UiContext ctx)
        {
            _nowMs = ctx.NowMs;
            bool changed = _backend.Pump();
            // 재료 보유량은 골드나 강화 레벨과 독립적으로 바뀔 수 있다.
            if (changed || _seen != _m.Version || !_pending) Refresh();
        }

        // 업그레이드 탭의 줄 번호 -> (분류, 번호)
        private static void Target(int row, out int category, out int index) { if (row < EquipNames.Slots) { category = 1; index = row; } else { category = 2; index = row - EquipNames.Slots; } }

        /// <summary>데이터 표에 이름이 없을 때(표 없는 데모 등)도 번호 대신 쓰는 재료 이름.</summary>
        private static string DefaultName(uint id)
        {
            switch (id)
            {
                case 1301: return "강화석";
                case 1302: return "고급 강화석";
                case 1303: return "강화 보호권";
                case 1311: return "전설 조각";
                case 1312: return "신화 조각";
            }
            return "아이템 " + id;
        }

        private string ItemName(uint id) { ItemInfo i = _catalog != null ? _catalog.Get(id) : null; return i != null && !string.IsNullOrEmpty(i.Name) ? i.Name : DefaultName(id); }

        private void Act()
        {
            Refresh();
            if (!_act.Enabled || _pending) return;
            _pending = true;
            _act.Enabled = false;
            _act.Text = "처리 중...";
            if (UpgradeTab) { int c, i; Target(_sel, out c, out i); _backend.Upgrade(c, i, Report); }
            else _backend.Enhance(_sel, _protect.Checked && _protect.Visible, Report);
        }

        private void Report(UiResult r)
        {
            _pending = false;
            UiManager mg = Manager;
            if (mg != null && r != null && r.Message.Length > 0) mg.Toast(r.Message, r.Ok ? UiTheme.Text : UiTheme.Bad);
            Refresh();
        }

        private EnhanceLevelRow NextRow() { return _m.Row((uint)_m.Level[_sel] + 1); }

        private void Refresh()
        {
            _seen = _m.Version;
            if (_sel < 0 || _sel >= RowCount) _sel = 0;
            if (UpgradeTab)
            {
                _protect.Visible = false;
                _act.Text = "승급";
                int c, i; Target(_sel, out c, out i);
                int hi = _m.Highest(c, i);
                EquipUpgradeRow up = hi > 0 && hi < EquipNames.Tiers ? _m.Upgrade((uint)c, (uint)hi + 1) : null;
                _act.Enabled = up != null && _m.Count(up.PieceItemId) >= up.Pieces && _m.Gold() >= up.Gold;
            }
            else
            {
                _act.Text = "강화";
                EnhanceLevelRow nx = NextRow();
                _protect.Visible = nx != null && nx.FailDown && nx.ProtectItemId != 0 && _m.Owns(_sel) && _m.Level[_sel] > nx.Floor;       // 하한 위에서만 떨어질 수 있다
                if (_protect.Visible) { uint have = _m.Count(nx.ProtectItemId); _protect.Text = ItemName(nx.ProtectItemId) + " 사용 (보유 " + have + ")"; if (have == 0) _protect.Checked = false; }
                else _protect.Checked = false;
                _act.Enabled = nx != null && _m.Owns(_sel) && _m.Count(nx.StoneItemId) >= nx.Stones && _m.Gold() >= nx.Gold && (!_protect.Checked || _m.Count(nx.ProtectItemId) > 0);
            }
            if (_pending) { _act.Enabled = false; _act.Text = "처리 중..."; }
        }

        private static string Pct(uint permille) { return (permille / 10.0).ToString("0.#", CultureInfo.InvariantCulture) + "%"; }

        private static UiTextStyle St(float size, int argb, UiAlign al = UiAlign.Left, bool bold = false) { return new UiTextStyle(size, argb, al, bold); }

        /// <summary>장비 아이콘 칸: 어두운 판 + 단계 색 은은한 빛 + 단계 색 테두리(없는 장비는 어둡게).</summary>
        private static void GearBox(IUiCanvas c, UiRect r, uint id, int tier, bool dim)
        {
            int tc = EquipNames.Color(tier);
            c.Fill(r.Offset(0, 1.5f), unchecked((int)0x50000000), 8);
            c.Gradient(r, unchecked((int)0xFF2A3140), unchecked((int)0xFF11151D), 8);
            if (tier >= 1) c.Gradient(r.Inflate(-2), UiTheme.WithAlpha(tc, 80), UiTheme.WithAlpha(tc, 8), 7);
            c.Icon(UiIconKind.Equip, id, r.Inflate(-r.W * 0.08f), tier);
            if (dim) c.Fill(r, unchecked((int)0x80101820), 8);
            c.Stroke(r, tier >= 1 ? tc : unchecked((int)0x40FFFFFF), 1.6f, 8);
        }

        /// <summary>강화 탭의 줄(부위)에 보일 아이콘 ID 와 갖고 있는 가장 높은 단계. 장신구 묶음은 가장 높은 종류.</summary>
        private void EnhanceIcon(int slot, out uint id, out int tier)
        {
            if (slot < EquipNames.Slots) { id = (uint)slot; tier = _m.Highest(1, slot); return; }
            int bestKind = 0; tier = 0;
            for (int k = 0; k < AccessoryNames.Kinds; ++k) { int t = _m.Highest(2, k); if (t > tier) { tier = t; bestKind = k; } }
            id = (uint)(EquipNames.AccessorySlot + bestKind);
        }

        private static void Bar(IUiCanvas c, UiRect bar, float f, int top, int bot)
        {
            c.Fill(bar.Offset(0, 1), unchecked((int)0x60000000), 5);
            c.Gradient(bar, unchecked((int)0xFF10141C), unchecked((int)0xFF1C2230), 5);
            if (f > 0f) c.Gradient(new UiRect(bar.X + 1, bar.Y + 1, (bar.W - 2) * Math.Min(1f, f), bar.H - 2), top, bot, 4);
            c.Stroke(bar, unchecked((int)0xA0C8A45A), 1f, 5);
        }

        /// <summary>재료 한 줄: 아이콘 칸, 이름 x 필요 수, 보유 수(모자라면 붉게).</summary>
        private bool _costDrawn;                                         // 이번 그리기에서 재료 줄을 그렸는가(안 그렸으면 아래에 보유 재료 줄을 보인다)

        private void Cost(IUiCanvas c, UiRect p, ref float y, UiIconKind kind, uint id, string name, uint need, uint have)
        {
            _costDrawn = true;
            bool ok = have >= need;
            UiRect row = new UiRect(p.X + 12, y, p.W - 24, 36);
            c.Gradient(row, unchecked((int)0xD0293542), unchecked((int)0xD017202B), 6);
            c.Stroke(row, ok ? unchecked((int)0x605E8F5E) : unchecked((int)0x80A04848), 1f, 6);
            UiRect ic = new UiRect(row.X + 4, row.Y + 4, 28, 28);
            c.Gradient(ic, unchecked((int)0xFF2A3140), unchecked((int)0xFF11151D), 6);
            c.Icon(kind, id, ic.Inflate(-2), 0);
            c.Stroke(ic, unchecked((int)0x50FFFFFF), 1f, 6);
            c.Text(name + " x" + need.ToString("N0", CultureInfo.InvariantCulture), new UiRect(row.X + 42, row.Y + 4, row.W - 160, 28), St(13, UiTheme.Text));
            c.Text((ok ? "보유 " + have.ToString("N0", CultureInfo.InvariantCulture) : "부족 " + (need - have).ToString("N0", CultureInfo.InvariantCulture)), new UiRect(row.Right - 118, row.Y + 4, 110, 28), St(12, ok ? UiTheme.Good : UiTheme.Bad, UiAlign.Right, true));
            y += 40;
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            base.DrawSelf(c, ctx);
            UiRect w = AbsBounds;
            UiRect p = new UiRect(w.X + UiWindowSize.Pad + ListW + 14, w.Y + ListY, PanelW, WinH - ListY - UiWindowSize.Pad);
            c.Gradient(p, unchecked((int)0xE025303D), unchecked((int)0xE0131C26), 8);
            c.Gradient(new UiRect(p.X + 1, p.Y + 1, p.W - 2, 90), unchecked((int)0x22FFFFFF), 0, 7);
            c.Stroke(p, unchecked((int)0xB8C5A570), 1.4f, 8);
            c.Icon(UiIconKind.Enhance, 0, new UiRect(p.Right - 48, p.Y + 6, 36, 36), 0);                       // 강화 아이콘(독 단추와 같은 그림)
            UiRect foot = new UiRect(p.X + 1, p.Bottom - FootH, p.W - 2, FootH - 1);                                      // 단추 줄: 어두운 바탕 + 금빛 구분선
            c.Gradient(foot, unchecked((int)0x30000000), unchecked((int)0x60000000), 7);
            c.Gradient(new UiRect(p.X + 14, p.Bottom - FootH, p.W - 28, 1.5f), unchecked((int)0x00C8A55A), unchecked((int)0xB0C8A55A), 0);
            float y = p.Y + 12;
            if (!_protect.Visible) DrawHint(c, p);
            _costDrawn = false;
            if (UpgradeTab) DrawUpgrade(c, p, y); else DrawEnhance(c, p, y);
            if (!_costDrawn) DrawStock(c, p);
        }

        /// <summary>단추 줄 왼쪽의 한 줄 안내: 지금 할 수 있는지, 안 되면 왜 안 되는지.</summary>
        private void DrawHint(IUiCanvas c, UiRect p)
        {
            string t; int col = UiTheme.TextDim;
            if (UpgradeTab)
            {
                int cat, idx; Target(_sel, out cat, out idx);
                int hi = _m.Highest(cat, idx);
                EquipUpgradeRow up = hi > 0 && hi < EquipNames.Tiers ? _m.Upgrade((uint)cat, (uint)hi + 1) : null;
                if (hi == 0) t = "장비가 없습니다";
                else if (hi >= EquipNames.Tiers) t = "최고 단계입니다";
                else if (up == null) t = "승급할 수 없는 단계입니다";
                else if (_m.Count(up.PieceItemId) < up.Pieces) { t = "재료가 부족합니다"; col = UiTheme.Bad; }
                else if (_m.Gold() < up.Gold) { t = "골드가 부족합니다"; col = UiTheme.Bad; }
                else { t = "승급할 수 있습니다"; col = UiTheme.Good; }
            }
            else
            {
                EnhanceLevelRow nx = NextRow();
                if (!_m.Enabled) return;
                if (!_m.Owns(_sel)) t = "장비가 없습니다";
                else if (nx == null) t = "최대 강화입니다";
                else if (_m.Count(nx.StoneItemId) < nx.Stones) { t = "재료가 부족합니다"; col = UiTheme.Bad; }
                else if (_m.Gold() < nx.Gold) { t = "골드가 부족합니다"; col = UiTheme.Bad; }
                else { t = "강화할 수 있습니다"; col = UiTheme.Good; }
            }
            c.Text(t, new UiRect(p.X + 16, p.Bottom - FootH + 20, p.W - FootBtnW - 48, 24), new UiTextStyle(13, col, UiAlign.Left, true));
        }

        /// <summary>이 탭에서 쓰는 재료(강화석/보호권, 승급 조각)를 한 번씩, 표에 나온 순서로.</summary>
        private List<uint> StockIds()
        {
            List<uint> l = new List<uint>();
            if (UpgradeTab) { foreach (EquipUpgradeRow u in _m.Upgrades) if (u.PieceItemId != 0 && !l.Contains(u.PieceItemId)) l.Add(u.PieceItemId); }
            else foreach (EnhanceLevelRow e in _m.Levels) { if (e.StoneItemId != 0 && !l.Contains(e.StoneItemId)) l.Add(e.StoneItemId); if (e.ProtectItemId != 0 && !l.Contains(e.ProtectItemId)) l.Add(e.ProtectItemId); }
            if (l.Count == 0) l.AddRange(UpgradeTab ? DefaultPieces : DefaultStones);          // 표가 없는 데이터(데모 등)에서도 재료 그림은 보이게 기본 재료를 쓴다
            return l;
        }

        private static readonly uint[] DefaultStones = { 1301, 1302, 1303 }, DefaultPieces = { 1311, 1312 };

        /// <summary>재료 줄이 없는 화면(승급 불가, 장비 없음 등)의 아래쪽에 보이는 보유 재료 줄: 아이콘과 이름, 보유 수.</summary>
        private void DrawStock(IUiCanvas c, UiRect p)
        {
            List<uint> ids = StockIds();
            if (ids.Count == 0) return;
            float top = p.Bottom - FootH - 92;
            c.Text(UpgradeTab ? "승급 재료 보유" : "강화 재료 보유", new UiRect(p.X + 14, top, p.W - 28, 16), St(12, UiTheme.TextDim, UiAlign.Left, true));
            float cw = Math.Min(190f, (p.W - 28) / ids.Count);
            for (int i = 0; i < ids.Count; ++i)
            {
                UiRect chip = new UiRect(p.X + 14 + i * cw, top + 20, cw - 6, 54);
                uint have = _m.Count(ids[i]);
                c.Gradient(chip, unchecked((int)0xD0293542), unchecked((int)0xD017202B), 7);
                c.Stroke(chip, unchecked((int)0x40FFFFFF), 1f, 7);
                UiRect ic = new UiRect(chip.X + 5, chip.Y + 5, 44, 44);
                c.Gradient(ic, unchecked((int)0xFF2A3140), unchecked((int)0xFF11151D), 7);
                c.Icon(UiIconKind.Item, ids[i], ic.Inflate(-1), 0);
                c.Stroke(ic, unchecked((int)0x50FFFFFF), 1f, 7);
                c.Text(ItemName(ids[i]), new UiRect(chip.X + 54, chip.Y + 8, chip.W - 58, 18), St(12, UiTheme.Text, UiAlign.Left, true));
                c.Text("x " + have.ToString("N0", CultureInfo.InvariantCulture), new UiRect(chip.X + 54, chip.Y + 28, chip.W - 58, 18), St(13, have > 0 ? UiTheme.Gold : UiTheme.TextDim, UiAlign.Left, true));
            }
        }

        /// <summary>안내 카드: 왼쪽 색 띠와 동그란 표시, 굵은 제목, 아래에 쉬운 설명. kind 0 = 안내(파랑), 1 = 달성(금색), 2 = 없음(회색).</summary>
        private static void Notice(IUiCanvas c, UiRect p, float y, int kind, string title, string body)
        {
            int ac = kind == 1 ? UiTheme.Gold : kind == 2 ? unchecked((int)0xFF8E9AB0) : unchecked((int)0xFF6CA8FF);
            string glyph = kind == 1 ? "★" : kind == 2 ? "!" : "i";
            UiRect card = new UiRect(p.X + 14, y, p.W - 28, 58);
            c.Gradient(card, UiTheme.WithAlpha(ac, 46), UiTheme.WithAlpha(ac, 12), 8);
            c.Stroke(card, UiTheme.WithAlpha(ac, 120), 1f, 8);
            c.Fill(new UiRect(card.X, card.Y + 6, 4, card.H - 12), ac, 2);
            UiRect dot = new UiRect(card.X + 16, card.Y + (card.H - 30) / 2f, 30, 30);
            c.Fill(dot, UiTheme.WithAlpha(ac, 70), 15); c.Stroke(dot, ac, 1.4f, 15);
            c.Text(glyph, dot, new UiTextStyle(16, ac, UiAlign.Center, true));
            c.Text(title, new UiRect(card.X + 58, card.Y + 7, card.W - 68, 22), new UiTextStyle(15, UiTheme.Text, UiAlign.Left, true));
            c.Text(body, new UiRect(card.X + 58, card.Y + 30, card.W - 68, 24), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true));
        }

        private void DrawEnhance(IUiCanvas c, UiRect p, float y)
        {
            int s = _sel;
            uint lv = _m.Level[s];
            uint iid; int itier; EnhanceIcon(s, out iid, out itier);
            bool owned = _m.Owns(s);
            GearBox(c, new UiRect(p.X + 14, y, 64, 64), iid, itier, !owned);
            c.Text(EnhanceNames.SlotName(s) + (lv > 0 ? " +" + lv : ""), new UiRect(p.X + 90, y + 2, p.W - 160, 24), St(17, UiTheme.TextTitle, UiAlign.Left, true));
            UiRect chip = new UiRect(p.X + 90, y + 28, 74, 18);
            c.Fill(chip, UiTheme.WithAlpha(EquipNames.Color(itier), 60), 9); c.Stroke(chip, UiTheme.WithAlpha(EquipNames.Color(itier), 200), 1f, 9);
            c.Text(itier > 0 ? EquipNames.TierName(itier) + " 단계" : "장비 없음", chip, St(11, EquipNames.Color(itier), UiAlign.Center, true));
            EnhanceLevelRow nx = NextRow();
            if (_m.Enabled && owned && nx != null)
                c.Text("+" + lv + "  →  +" + nx.Level, new UiRect(p.X + 90, y + 46, p.W - 160, 20), St(15, UiTheme.Text, UiAlign.Left, true));
            y += 76;
            if (!_m.Enabled) { Notice(c, p, y, 0, "강화 정보를 불러오지 못했습니다", "창을 닫았다가 다시 열어 보세요."); return; }
            if (!owned) { Notice(c, p, y, 2, "장비가 없습니다", "이 부위의 장비를 먼저 얻으면 강화할 수 있습니다."); return; }
            if (nx == null) { Notice(c, p, y, 1, "최대 강화입니다", "+" + _m.MaxLevel + " 단계까지 모두 강화했습니다."); return; }
            uint streak = _m.Level[s] == lv ? _m.Streak[s] : 0u;
            uint rate = UiEnhance.EffectiveRate(nx, streak);
            int rc = rate >= 700 ? UiTheme.Good : rate >= 400 ? UiTheme.Gold : UiTheme.Bad;
            c.Text("성공률 " + Pct(rate), new UiRect(p.X + 14, y, p.W - 28, 20), St(16, rc, UiAlign.Left, true));
            y += 24;
            Bar(c, new UiRect(p.X + 14, y, p.W - 28, 10), rate / 1000f, rate >= 700 ? unchecked((int)0xFF8BEA9A) : rate >= 400 ? unchecked((int)0xFFFFE27A) : unchecked((int)0xFFFF8A78), rate >= 700 ? unchecked((int)0xFF2E9A48) : rate >= 400 ? unchecked((int)0xFFC4811C) : unchecked((int)0xFFB03A2E));
            y += 18;
            if (nx.PityStep > 0 && streak > 0) { c.Text("연속 실패 " + streak + "회 보정 +" + Pct((uint)Math.Min(1000UL, (ulong)nx.PityStep * streak)), new UiRect(p.X + 14, y, p.W - 28, 16), St(12, UiTheme.Good)); y += 18; }
            if (nx.PityGuarantee > 0) { c.Text("연속 실패 " + Math.Min(streak, nx.PityGuarantee) + " / " + nx.PityGuarantee + "회 에 성공 확정", new UiRect(p.X + 14, y, p.W - 28, 16), St(12, UiTheme.TextDim)); y += 18; }
            c.Text("능력치 보너스 +" + Pct(_m.BonusOf(lv)) + " → +" + Pct(nx.Bonus), new UiRect(p.X + 14, y, p.W - 28, 16), St(12, nx.Bonus > _m.BonusOf(lv) ? UiTheme.Good : UiTheme.Text, UiAlign.Left, true));
            y += 20;
            string fail = nx.FailDown && lv > nx.Floor ? "실패하면 레벨 -1 (최저 +" + nx.Floor + "). 보호권으로 막을 수 있습니다." : nx.FailDown ? "+" + nx.Floor + " 아래로는 떨어지지 않습니다." : "실패해도 레벨이 내려가지 않습니다.";
            c.Text(fail, new UiRect(p.X + 14, y, p.W - 28, 16), St(12, nx.FailDown && lv > nx.Floor ? UiTheme.Bad : UiTheme.TextDim));
            y += 26;
            c.Text("필요한 재료", new UiRect(p.X + 14, y, p.W - 28, 16), St(12, UiTheme.TextDim, UiAlign.Left, true));
            y += 20;
            Cost(c, p, ref y, UiIconKind.Item, nx.StoneItemId, ItemName(nx.StoneItemId), nx.Stones, _m.Count(nx.StoneItemId));
            Cost(c, p, ref y, UiIconKind.Currency, 1, UiWallet.Name(1), nx.Gold, _m.Gold());
        }

        private void DrawUpgrade(IUiCanvas c, UiRect p, float y)
        {
            int cat, idx; Target(_sel, out cat, out idx);
            int hi = _m.Highest(cat, idx);
            uint iid = (uint)(cat == 1 ? idx : EquipNames.AccessorySlot + idx);
            string name = EquipNames.SlotName(cat == 1 ? idx : EquipNames.AccessorySlot + idx);
            c.Text(name, new UiRect(p.X + 14, y, p.W - 90, 24), St(17, UiTheme.TextTitle, UiAlign.Left, true));
            y += 32;
            int to = hi > 0 && hi < EquipNames.Tiers ? hi + 1 : 0;
            // 무대: 지금 단계 -> 다음 단계 (큰 아이콘 둘, 화살표, 단계 딱지)
            UiRect stage = new UiRect(p.X + 14, y, p.W - 28, 118);
            c.Gradient(stage, unchecked((int)0x90202838), unchecked((int)0x90121824), 8);
            c.Gradient(new UiRect(stage.X + 1, stage.Y + 1, stage.W - 2, stage.H * 0.45f), unchecked((int)0x1EFFFFFF), 0, 7);
            c.Stroke(stage, unchecked((int)0x50C8A55A), 1f, 8);
            float cx = stage.CenterX, iy = stage.Y + 8;
                        if (hi > 0) c.Gradient(new UiRect(cx - 84 - 48, iy + 40 - 48, 96, 96), UiTheme.WithAlpha(EquipNames.Color(hi), 46), 0, 48);          // 아이콘 뒤 은은한 빛(아이콘 한가운데에 맞춘다)
            if (to > 0) c.Gradient(new UiRect(cx + 84 - 48, iy + 40 - 48, 96, 96), UiTheme.WithAlpha(EquipNames.Color(to), 60), 0, 48);
            GearBox(c, new UiRect(cx - 124, iy, 80, 80), iid, hi, hi == 0);
            if (to > 0)
            {
                c.Text("→", new UiRect(cx - 38, iy + 20, 76, 40), St(30, UiTheme.Gold, UiAlign.Center, true));
                GearBox(c, new UiRect(cx + 44, iy, 80, 80), iid, to, false);
            }
            UiRect c1 = new UiRect(cx - 124, iy + 84, 80, 20);
            c.Fill(c1, UiTheme.WithAlpha(EquipNames.Color(hi), 60), 10); c.Stroke(c1, UiTheme.WithAlpha(EquipNames.Color(hi), 190), 1f, 10);
            c.Text(hi > 0 ? EquipNames.TierName(hi) : "없음", c1, St(12, hi > 0 ? EquipNames.Color(hi) : UiTheme.TextDim, UiAlign.Center, true));
            if (to > 0)
            {
                UiRect c2 = new UiRect(cx + 44, iy + 84, 80, 20);
                c.Fill(c2, UiTheme.WithAlpha(EquipNames.Color(to), 70), 10); c.Stroke(c2, UiTheme.WithAlpha(EquipNames.Color(to), 220), 1f, 10);
                c.Text(EquipNames.TierName(to), c2, St(12, EquipNames.Color(to), UiAlign.Center, true));
            }
            y += 128;
            if (hi == 0) { Notice(c, p, y, 2, "승급할 장비가 없습니다", "이 부위의 장비를 먼저 얻으세요."); return; }
            if (hi >= EquipNames.Tiers) { Notice(c, p, y, 1, "최고 단계입니다", EquipNames.TierName(hi) + " 단계는 더 이상 승급할 수 없습니다."); return; }
            EquipUpgradeRow up = _m.Upgrade((uint)cat, (uint)hi + 1);
            if (up == null)
            {
                // 승급표(EquipUpgrade)가 아예 없으면 데이터가 없는 것이고, 표에 그 단계가 없을 때만 드랍 전용이다
                if (_m.Upgrades.Count == 0) Notice(c, p, y, 0, "승급 정보를 불러오지 못했습니다", "창을 닫았다가 다시 열어 보세요.");
                else Notice(c, p, y, 0, EquipNames.TierName(hi + 1) + " 단계는 드랍 전용입니다", "승급으로는 얻을 수 없습니다. 몬스터와 보스를 처치해서 얻으세요.");
                return;
            }
            c.Text("승급해도 아래 단계 장비는 그대로 남습니다.", new UiRect(p.X + 14, y, p.W - 28, 16), St(12, UiTheme.TextDim));
            y += 28;
            c.Text("필요한 재료", new UiRect(p.X + 14, y, p.W - 28, 16), St(12, UiTheme.TextDim, UiAlign.Left, true));
            y += 20;
            Cost(c, p, ref y, UiIconKind.Item, up.PieceItemId, ItemName(up.PieceItemId), up.Pieces, _m.Count(up.PieceItemId));
            Cost(c, p, ref y, UiIconKind.Currency, 1, UiWallet.Name(1), up.Gold, _m.Gold());
        }

        private void DrawRow(IUiCanvas c, int row, UiRect r, bool sel, bool hover)
        {
            UiRect card = new UiRect(r.X + 2, r.Y + 3, r.W - 4, r.H - 6);
            bool picked = row == _sel;
            c.Gradient(card, picked ? unchecked((int)0xE0685337) : unchecked((int)0xD02B3744), picked ? unchecked((int)0xD0382C20) : unchecked((int)0xD017202B), 7);
            c.Stroke(card, picked ? unchecked((int)0xFFF1D39A) : hover ? unchecked((int)0xB8C5A570) : unchecked((int)0x607C8995), picked ? 2f : 1f, 7);
            UiRect ib = new UiRect(card.X + 6, card.Y + 3, card.H - 6, card.H - 6);
            float tx = ib.Right + 8;
            if (UpgradeTab)
            {
                int cat, idx; Target(row, out cat, out idx);
                int hi = _m.Highest(cat, idx);
                GearBox(c, ib, (uint)(cat == 1 ? idx : EquipNames.AccessorySlot + idx), hi, hi == 0);
                c.Text(EquipNames.SlotName(cat == 1 ? idx : EquipNames.AccessorySlot + idx), new UiRect(tx, card.Y + 4, 100, 18), St(13, UiTheme.TextTitle, UiAlign.Left, true));
                c.Text(hi > 0 ? EquipNames.TierName(hi) : "없음", new UiRect(tx, card.Y + 21, 100, 14), St(11, hi > 0 ? EquipNames.Color(hi) : UiTheme.TextDim));
                EquipUpgradeRow up = hi > 0 && hi < EquipNames.Tiers ? _m.Upgrade((uint)cat, (uint)hi + 1) : null;
                bool can = up != null && _m.Count(up.PieceItemId) >= up.Pieces && _m.Gold() >= up.Gold;
                if (up != null) c.Text(can ? "승급 가능" : EquipNames.TierName(hi + 1) + " 필요", new UiRect(card.Right - 110, card.Y + 12, 100, 18), St(12, can ? UiTheme.Good : UiTheme.TextDim, UiAlign.Right, can));
                return;
            }
            uint lv = _m.Level[row];
            bool owned = _m.Owns(row);
            uint iid; int itier; EnhanceIcon(row, out iid, out itier);
            GearBox(c, ib, iid, itier, !owned);
            c.Text(EnhanceNames.SlotName(row), new UiRect(tx, card.Y + 4, 100, 18), St(13, owned ? UiTheme.TextTitle : UiTheme.TextDim, UiAlign.Left, true));
            c.Text(owned ? (lv >= _m.MaxLevel && _m.Enabled ? "최대 강화" : "다음 +" + (lv + 1)) : "장비 없음", new UiRect(tx, card.Y + 21, 110, 14), St(11, UiTheme.TextDim));
            c.Text(lv > 0 ? "+" + lv : "-", new UiRect(card.Right - 78, card.Y + 8, 68, 22), St(17, lv > 0 ? UiTheme.Gold : UiTheme.TextDim, UiAlign.Right, true));
        }
    }

    /// <summary>강화/승급을 서버와 연결하는 IEnhanceBackend. 표는 데이터 표(Enhance/EquipUpgrade)에서, 현황과 보유량은 World 에서 Pump 가 모델에 옮겨 적는다.</summary>
    public sealed class ServerEnhanceBackend : IEnhanceBackend
    {
        private readonly UiEnhance _m;
        private readonly Func<ViewerSession> _session;
        private Action<UiResult> _done; private int _seq; private bool _isUp;
        private uint _gold; private int _hash;

        public ServerEnhanceBackend(UiEnhance model, Func<ViewerSession> session)
        {
            _m = model; _session = session;
            _m.Count = delegate (uint id) { ViewerSession s = _session(); return s != null ? s.World.ItemCount(id) : 0u; };
            _m.Gold = delegate { ViewerSession s = _session(); return s != null ? s.World.Gold : 0u; };
        }

        /// <summary>데이터 표로 단계표와 승급표를 다시 만든다. 접속(또는 존 이동)으로 데이터가 바뀔 때 부른다.</summary>
        public void SyncData(GameData data)
        {
            _m.Levels.Clear(); _m.Upgrades.Clear();
            if (data != null) { _m.Levels.AddRange(data.EnhanceLevels); _m.Upgrades.AddRange(data.EquipUpgrades); }
            if (_m.Levels.Count == 0) _m.Levels.AddRange(EnhanceDefaults.Levels());          // 데이터 폴더에 표가 없으면 기본 표로 보여 준다(서버가 실제 규칙을 정한다)
            if (_m.Upgrades.Count == 0) _m.Upgrades.AddRange(EnhanceDefaults.Upgrades());
            ++_m.Version;
        }

        private static bool Live(ViewerSession s) { return s != null && s.State == SessionState.InZone; }

        public void Refresh() { ViewerSession s = _session(); if (Live(s)) s.RequestEnhanceState(); }

        public void Enhance(int slot, bool protect, Action<UiResult> done)
        {
            ViewerSession s = _session();
            if (!Live(s)) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); return; }
            if (_done != null) { done(UiResult.Fail("이전 요청을 처리하는 중입니다")); return; }
            _seq = s.World.EnhanceSeq; _done = done; _isUp = false;
            if (!s.Enhance((byte)slot, protect)) { _done = null; done(UiResult.Fail("요청을 보내지 못했습니다")); }
        }

        public void Upgrade(int category, int index, Action<UiResult> done)
        {
            ViewerSession s = _session();
            if (!Live(s)) { done(UiResult.Fail("서버에 접속해 있지 않습니다")); return; }
            if (_done != null) { done(UiResult.Fail("이전 요청을 처리하는 중입니다")); return; }
            _seq = s.World.UpgradeSeq; _done = done; _isUp = true;
            if (!s.UpgradeEquip((byte)category, (byte)index)) { _done = null; done(UiResult.Fail("요청을 보내지 못했습니다")); }
        }

        public bool Pump()
        {
            ViewerSession s = _session();
            bool changed = false;
            if (!Live(s))
            {
                if (_done != null) { Action<UiResult> d = _done; _done = null; d(UiResult.Fail("서버와 연결이 끊겼습니다")); changed = true; }
                return changed;
            }
            WorldModel w = s.World;
            int h = 17;
            for (int i = 0; i < EnhanceNames.Slots; ++i) h = h * 31 + w.EnhanceLevels[i] * 7 + w.EnhanceStreaks[i];
            for (int i = 0; i < EquipNames.Slots; ++i) h = h * 31 + w.MyEquipOwned[i];
            for (int i = 0; i < AccessoryNames.Kinds; ++i) h = h * 31 + w.MyAccOwned[i];
            uint gold = w.Gold;
            if (h != _hash || gold != _gold)
            {
                _hash = h; _gold = gold;
                Array.Copy(w.EnhanceLevels, _m.Level, EnhanceNames.Slots); Array.Copy(w.EnhanceStreaks, _m.Streak, EnhanceNames.Slots);
                Array.Copy(w.MyEquipOwned, _m.EquipOwned, EquipNames.Slots); Array.Copy(w.MyAccOwned, _m.AccOwned, AccessoryNames.Kinds);
                ++_m.Version; changed = true;
            }
            if (_done != null)
            {
                if (!_isUp && w.EnhanceSeq != _seq && w.LastEnhanceRes != null)
                {
                    ZcEnhanceRes r = w.LastEnhanceRes; Action<UiResult> d = _done; _done = null;
                    d(r.Result == (byte)EnhanceResult.Ok ? (r.Success != 0 ? UiResult.Success(ZcEnhanceRes.Text(r)) : UiResult.Fail(ZcEnhanceRes.Text(r))) : UiResult.Fail(ZcEnhanceRes.Text(r)));
                    changed = true;
                }
                else if (_isUp && w.UpgradeSeq != _seq && w.LastUpgradeRes != null)
                {
                    ZcUpgradeRes r = w.LastUpgradeRes; Action<UiResult> d = _done; _done = null;
                    string t = ZcUpgradeRes.Text(r);
                    if (r.Result == (byte)UpgradeResult.Ok) t = EquipNames.TierName(r.Tier) + " " + EquipNames.SlotName(r.Category == 1 ? r.Index : EquipNames.AccessorySlot + r.Index) + " 승급!";
                    d(r.Result == (byte)UpgradeResult.Ok ? UiResult.Success(t) : UiResult.Fail(t));
                    changed = true;
                }
            }
            return changed;
        }
    }
}
