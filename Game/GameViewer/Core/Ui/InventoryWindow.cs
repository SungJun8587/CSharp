//***************************************************************************
// InventoryWindow.cs : 아이템 가방 창. 종류 탭(그 종류만 보이고 나머지는 감춘다), 칸 끌어서 이동/교환, 더블클릭/우클릭 사용, 선택 정보, 정렬, 재화 줄.
// 창 밖(월드)에 끌어 놓으면 버리기 확인을 띄운다. 모든 변경은 IInventoryBackend 로 요청한다.
//***************************************************************************
using System;
using System.Globalization;
using Core.Ui;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Ui
{
    public sealed class InventoryWindow : UiWindow
    {
        public const string WindowId = "inventory";
        private static readonly string[] TabNames = { "전체", "장비", "소모품", "재료", "기타" };
        private readonly UiBag _bag;
        private readonly UiWallet _wallet;
        private readonly IInventoryBackend _backend;
        private readonly UiSlotGrid _grid;
        private readonly UiPotionStrip _potions;
        private readonly UiBagView _view;
        private readonly UiIconView _icon;
        private readonly UiLabel _name, _kind, _price, _empty;
        private readonly UiGlyphView _emptyIcon;
        private readonly UiButton _use, _discard, _expand;
        private readonly Func<UiEquipInfo> _equip;
        private readonly Action<int, int> _wearEquip;
        private readonly IUiAccessorySource _acc;
        private readonly UiTabBar _sub, _tabs;
        /// <summary>장비 탭의 부위 보기 줄: 이름과 그 부위 번호(-1 = 전체, 0~4 = 장비 부위, 5 = 장신구).</summary>
        private static readonly string[] SubNames = { "전체", "무기", "투구", "갑옷", "장갑", "신발", "장신구" };
        private static readonly int[] SubSlots = { -1, 0, 2, 1, 4, 3, EquipNames.AccessorySlot };

        /// <param name="equip">장비 현황(없으면 장비 탭에 아이템 표의 장비만 나온다). 장비 탭은 갖고 있는 장비(부위 x 단계)를 칸으로 보여 준다.</param>
        /// <param name="acc">장신구 현황과 장착 요청(없으면 장비 탭에 장신구가 나오지 않는다). 장신구는 장비 부위 5 이후의 번호(EquipNames.AccessorySlot + 종류)로 장비와 같은 칸에 나온다.</param>
        /// <param name="wearEquip">장비 칸의 [장착](더블클릭/우클릭 포함)이 부르는 동작(부위, 단계). 없으면 장비 칸은 보기 전용이다.</param>
        /// <summary>가방 창 크기: 옆 여백을 줄이고 칸을 키워(칸 62, 6열 x 5줄) 일반 키 큰 창보다 넓고 높다.</summary>
        public const float W = 460, H = 610;

        public InventoryWindow(UiBag bag, UiWallet wallet, IInventoryBackend backend, Func<UiEquipInfo> equip = null, Action<int, int> wearEquip = null, IUiAccessorySource acc = null) : base(WindowId, "가방", W, H)
        {
            Variant = 1;                                                    // 가방 배지 틀
            _bag = bag; _wallet = wallet; _backend = backend; _equip = equip; _wearEquip = wearEquip; _acc = acc;
            _tabs = Add(new UiTabBar(TabNames, new UiRect(UiWindowSize.Pad, UiWindowSize.Top, W - 2 * UiWindowSize.Pad, 28), OnTab));
            _view = new UiBagView(bag, equip, acc != null ? (Func<UiAccessoryInfo>)acc.Get : null);
            _sub = Add(new UiTabBar(SubNames, new UiRect(UiWindowSize.Pad, 70, W - 2 * UiWindowSize.Pad, 24), OnSub));       // 장비 탭에서만 보이는 부위 보기
            _sub.Visible = false;
            const float Cell = 62, Gap = 4, GridW = 6 * Cell + 5 * Gap, GridH = 5 * Cell + 4 * Gap, PanelW = W - 2 * UiWindowSize.Pad;
            _grid = Add(new UiSlotGrid((W - GridW) / 2, 100, 6, _view) { Cell = Cell, Gap = Gap, ViewRows = 5, PremiumInventory = true });       // 한 줄 6칸, 5줄이 보이고 42칸(7줄)까지는 휠로 넘긴다. 가운데에 둔다
            _grid.Fit();
            Add(new UiLabel("가방 사용량", new UiRect(UiWindowSize.Pad, 76, 90, 18), new UiTextStyle(13, UiTheme.TextDim)) { TextFn = delegate { return _sub.Visible ? "" : "가방 사용량"; } });
            Add(new UiLabel("", new UiRect(W - UiWindowSize.Pad - 150, 76, 150, 18), new UiTextStyle(13, UiTheme.Gold, UiAlign.Right, true)) { TextFn = delegate { return _sub.Visible ? "" : _bag.Used.ToString("N0", CultureInfo.InvariantCulture) + " / " + _bag.Unlocked.ToString("N0", CultureInfo.InvariantCulture); } });
            _potions = Add(new UiPotionStrip(bag, new UiRect(UiWindowSize.Pad, 100 + GridH + 5, PanelW, 26), delegate (uint id) { UsePotion(id); }));
            _grid.SelectChanged = delegate { Refresh(); };
            _grid.Activate = UseSlot;
            _grid.Dropped = delegate (UiDragPayload p, int to) { if (p.Source != _grid) return; int a = _view.Real(p.Index), b = _view.Real(to); if (a >= 0 && b >= 0 && a != b) _backend.Move(a, b); };
            _grid.DroppedOutside = OnDroppedOutside;

            UiPanel info = Add(new UiPanel(new UiRect(UiWindowSize.Pad, 100 + GridH + 38, PanelW, 94)) { Fill = unchecked((int)0xF018222D), Border = unchecked((int)0xFFAD9162), Radius = 8 });
            _icon = info.Add(new UiIconView(new UiRect(12, 14, 56, 56)));
            _name = info.Add(new UiLabel("", new UiRect(80, 8, PanelW - 92, 22), new UiTextStyle(16, UiTheme.Text, UiAlign.Left, true)));
            _kind = info.Add(new UiLabel("", new UiRect(80, 30, PanelW - 92, 18), new UiTextStyle(13, UiTheme.TextDim)));
            _price = info.Add(new UiLabel("", new UiRect(80, 48, PanelW - 92, 16), new UiTextStyle(12, UiTheme.Gold)));
            _empty = info.Add(new UiLabel("칸을 눌러 아이템을 선택하세요.\n끌어서 옮기고, 더블클릭이나 우클릭으로 씁니다.", new UiRect(16, 12, PanelW - 32, 60), new UiTextStyle(12, UiTheme.TextDim, UiAlign.Left, false, true)));
            _emptyIcon = info.Add(new UiGlyphView(new UiRect(14, 14, 24, 24), UiGlyph.Info));
            if (UiSkin.GlyphOn) _empty.Bounds = new UiRect(46, 12, PanelW - 62, 60); else _emptyIcon.Visible = false;
            _use = info.Add(new UiButton("사용", new UiRect(PanelW - 10 - 80 - 6 - 80, 66, 80, 26), delegate { UseSlot(_grid.Selected); }) { Style = UiButtonStyle.Primary });
            _discard = info.Add(new UiButton("버리기", new UiRect(PanelW - 10 - 80, 66, 80, 26), delegate { ConfirmDiscard(_grid.Selected); }));

            float row = UiWindowSize.BottomRow(H, 28) - 10, fx = 40;      // 틀 아래 모서리 장식(배지 보석)에 겹치지 않게 위로 10, 양옆 40 띄운다
                      // 맨 아래 줄: 정렬 | 칸 수 | 재화(재화 줄이 남는 폭을 모두 쓴다. 서로 겹치지 않는다)
            Add(new UiButton("정렬", new UiRect(fx, row, 58, 28), delegate { _backend.Sort(); }) { Glyph = UiGlyph.Sort, Style = UiButtonStyle.Primary });
            _expand = Add(new UiButton("", new UiRect(fx + 62, row, 106, 28), delegate { ConfirmExpand(); }) { Glyph = UiGlyph.Expand });       // 칸 수(쓴 칸 / 열린 칸)를 보이고, 누르면 가방 확장을 묻는다
            RefreshExpand();
            float cx = fx + 62 + 106 + 6;
            Add(new UiCurrencyBar(new UiRect(cx, row, W - fx - cx, 28), delegate { return _wallet.List; }));
            _bag.Changed += Refresh;
            Refresh();
        }

        public UiSlotGrid Grid { get { return _grid; } }

        /// <summary>칸을 차지하지 않는 물약을 모아 보여 주는 줄(누르면 쓴다).</summary>
        public UiPotionStrip Potions { get { return _potions; } }
        public UiButton UseButton { get { return _use; } }

        public override void OnOpen() { Refresh(); }
        public override void OnClose() { _bag.Changed -= Refresh; _bag.Filter = null; }

        private void OnTab(int i)
        {
            _bag.Filter = i == 0 ? (ItemKind?)null : (ItemKind)(i - 1);
            _sub.Visible = _bag.Filter == ItemKind.Equip;
            _view.EquipFilter = _sub.Visible ? SubSlots[_sub.Selected] : -1;
            _grid.SelectSlot(-1); Refresh();
        }

        private void OnSub(int i) { _view.EquipFilter = SubSlots[i]; _grid.SelectSlot(-1); Refresh(); }

        /// <summary>종류 탭을 고른다(0 전체, 1 장비, 2 소모품, 3 재료, 4 기타).</summary>
        public void ShowTab(int i) { _tabs.Selected = i; OnTab(i); }

        /// <summary>장비 탭의 부위 보기를 고른다(0 전체, 1 무기, 2 투구, 3 갑옷, 4 장갑, 5 신발, 6 장신구).</summary>
        public void ShowSub(int i) { _sub.Selected = i; OnSub(i); }

        /// <summary>장비 탭의 부위 보기 줄.</summary>
        public UiTabBar SubTabs { get { return _sub; } }

        public override void OnUpdate(UiContext ctx)
        {
            base.OnUpdate(ctx);
            IBagExpander ex = _backend as IBagExpander;
            if (ex != null) ex.Pump();                  // 서버가 알려 준 확장 결과를 받아 알린다
            Refresh();
        }          // 서버가 알려 준 착용/보유/실패 사유가 바로 정보 칸에 보이게

        /// <summary>가방 칸 수 버튼의 글자와 상태: 끝까지 늘렸으면 "쓴/열린"만 보이고 눌리지 않는다.</summary>
        private void RefreshExpand()
        {
            string n = _bag.Used.ToString(CultureInfo.InvariantCulture) + "/" + _bag.Unlocked.ToString(CultureInfo.InvariantCulture);
            bool can = _bag.NextCost > 0 && _backend is IBagExpander;
            _expand.Text = can ? n + " 확장" : n;
            _expand.Enabled = can;
            _expand.Style = can && _wallet.Get(BagRules.CurrencyId) >= _bag.NextCost ? UiButtonStyle.Primary : UiButtonStyle.Normal;
        }

        /// <summary>확장 확인창: 비용과 늘어나는 칸 수를 보이고, 재화가 모자라면 확인창 없이 알린다. 판정은 서버가 한다.</summary>
        private void ConfirmExpand()
        {
            UiManager m = Manager;
            IBagExpander ex = _backend as IBagExpander;
            uint cost = _bag.NextCost;
            if (m == null || ex == null || cost == 0) return;
            string cur = UiWallet.Name(BagRules.CurrencyId);
            ulong have = _wallet.Get(BagRules.CurrencyId);
            if (have < cost) { m.Toast(cur + "이(가) 부족합니다 (보유 " + have.ToString("N0", CultureInfo.InvariantCulture) + " / 필요 " + cost.ToString("N0", CultureInfo.InvariantCulture) + ")", UiTheme.Bad); return; }
            int step = _bag.Step;
            UiDialog.Confirm(m, "가방 확장", cur + " " + cost.ToString("N0", CultureInfo.InvariantCulture) + "개를 내고 가방을 " + BagRules.ExpandSlots + "칸 늘립니다.\n(" + BagRules.SlotsAt(step) + "칸 → " + BagRules.SlotsAt(step + 1) + "칸)", "확장",
                delegate
                {
                    if (_bag.Step == step) ex.Expand(Report);           // 그 사이 단계가 바뀌었으면(다른 창에서 늘렸으면) 하지 않는다
                });
        }

        private void Refresh()
        {
            RefreshExpand();
            int s = _view.Real(_grid.Selected);
            int es, et;
            if (_view.Equip(_grid.Selected, out es, out et)) { ShowEquip(es, et); return; }
            _icon.Kind = UiIconKind.Item;
            _price.Style = _price.Style.With(UiTheme.Gold);
            bool has = s >= 0 && s < _bag.SlotCount && _bag.Id[s] != 0;       // 빈 칸을 골라 둔 채로도 키보드로 이동할 수 있다(정보는 비움)
            _empty.Visible = !has; _emptyIcon.Visible = !has && UiSkin.GlyphOn;
            _icon.Visible = _name.Visible = _kind.Visible = _price.Visible = _use.Visible = _discard.Visible = has;
            if (!has) return;
            ItemInfo info = _bag.Catalog.Get(_bag.Id[s]);
            _icon.Id = _bag.Id[s]; _icon.Grade = info != null ? info.Grade : 0;
            _name.Text = info != null ? info.Name : "알 수 없는 아이템";
            _name.Style = _name.Style.With(UiTheme.Grade(_icon.Grade));
            _kind.Text = info == null ? "" : UiTheme.GradeName(info.Grade) + " · " + ItemInfo.KindName(info.Kind) + (_bag.Cnt[s] > 1 ? "   보유 " + _bag.Cnt[s].ToString("N0", CultureInfo.InvariantCulture) : "");
            _price.Text = info != null && info.SellPrice > 0 ? "판매가 " + info.SellPrice.ToString("N0", CultureInfo.InvariantCulture) + " 골드" : "판매 불가";
            _use.Enabled = info != null && info.Usable;
            _use.Text = info != null && info.Kind == ItemKind.Equip ? "장착" : "사용";
        }

        /// <summary>장비 칸을 골랐을 때의 정보. 입는 동작이 연결돼 있으면 [장착](입고 있는 단계는 비활성)을 보이고, 버리기는 없다(장비는 버릴 수 없다).</summary>
        private void ShowEquip(int slot, int tier)
        {
            _empty.Visible = false; _emptyIcon.Visible = false;
            _icon.Visible = _name.Visible = _kind.Visible = _price.Visible = true;
            bool acc = slot >= EquipNames.AccessorySlot, worn = IsWorn(slot, tier);
            _use.Visible = acc ? _acc != null : _wearEquip != null; _discard.Visible = false;
            _use.Text = "장착"; _use.Enabled = !worn;
            _icon.Kind = UiIconKind.Equip; _icon.Id = (uint)slot; _icon.Grade = tier;
            _name.Text = EquipNames.ItemName(slot, tier);
            _name.Style = _name.Style.With(EquipNames.Color(tier));
            _kind.Text = EquipNames.TierName(tier) + (acc ? " · 장신구" : " · 장비") + (worn ? "   착용 중" : "");
            if (!acc) { _price.Text = "판매 불가"; _price.Style = _price.Style.With(UiTheme.Gold); return; }
            string fail = _acc != null ? _acc.LastFailure() : "";                       // 전투 중이면 서버가 거절하고 그 이유를 여기 보인다
            UiAccessoryInfo ai = _acc != null ? _acc.Get() : null;
            _price.Text = fail.Length > 0 ? fail : ai != null && ai.Table.Has(slot - EquipNames.AccessorySlot, tier) ? ai.Table.Get(slot - EquipNames.AccessorySlot, tier).Line() : "효과 표가 없습니다";
            _price.Style = _price.Style.With(fail.Length > 0 ? UiTheme.Bad : UiTheme.Gold);
        }

        /// <summary>그 장비 부위(또는 장신구 칸)의 그 단계를 지금 입고(끼고) 있는가.</summary>
        private bool IsWorn(int slot, int tier)
        {
            if (slot >= EquipNames.AccessorySlot) return _acc != null && _acc.Get().IsWorn(slot - EquipNames.AccessorySlot, tier);
            UiEquipInfo i = _equip != null ? _equip() : null;
            return i != null && i.Known && i.Worn[slot] == tier;
        }

        private void Report(UiResult r)
        {
            UiManager m = Manager;
            if (m != null && r != null && r.Message.Length > 0) m.Toast(r.Message, r.Ok ? UiTheme.Text : UiTheme.Bad);
        }

        private void UseSlot(int viewIndex)
        {
            int es, et;
            if (_view.Equip(viewIndex, out es, out et))
            {
                if (IsWorn(es, et)) return;
                if (es >= EquipNames.AccessorySlot) { if (_acc != null) _acc.Wear(es - EquipNames.AccessorySlot, et); }
                else if (_wearEquip != null) _wearEquip(es, et);
                return;
            }
            int slot = _view.Real(viewIndex);
            if (slot < 0 || _bag.Id[slot] == 0) return;
            ItemInfo info = _bag.Catalog.Get(_bag.Id[slot]);
            if (info == null || !info.Usable) { Report(UiResult.Fail("사용할 수 없는 아이템입니다")); return; }
            _backend.Use(slot, Report);
        }

        private void UsePotion(uint id)
        {
            IItemUseBackend b = _backend as IItemUseBackend;
            if (b == null) { Report(UiResult.Fail("사용할 수 없는 아이템입니다")); return; }
            b.UseItem(id, Report);
        }

        private void ConfirmDiscard(int viewIndex)
        {
            UiManager m = Manager;
            int slot = _view.Real(viewIndex);
            if (m == null || slot < 0 || _bag.Id[slot] == 0) return;
            ItemInfo info = _bag.Catalog.Get(_bag.Id[slot]);
            uint cnt = _bag.Cnt[slot], id = _bag.Id[slot];
            string label = (info != null ? info.Name : "아이템") + (cnt > 1 ? " " + cnt + "개" : "");
            UiDialog.Confirm(m, "아이템 버리기", label + "을(를) 버립니다.\n버린 아이템은 되찾을 수 없습니다.", "버리기",
                delegate
                {
                    if (_bag.Id[slot] == id && _bag.Cnt[slot] == cnt) _backend.Discard(slot, cnt, Report);       // 그 사이 칸이 바뀌었으면 하지 않는다
                }, true);
        }

        private void OnDroppedOutside(UiDragPayload p)
        {
            UiManager m = Manager;
            if (m == null || m.IsOverWindow(m.Ctx.PointerX, m.Ctx.PointerY)) return;       // 다른 창 위에 놓은 것은 그 창이 받을 일
            ConfirmDiscard(p.Index);
        }

        public override bool OnKeyDown(int vk)
        {
            int s = _grid.Selected, cols = _grid.Columns, n = _bag.Unlocked;
            switch (vk)
            {
                case 37: _grid.SelectSlot(s < 0 ? 0 : Math.Max(0, s - 1)); return true;
                case 39: _grid.SelectSlot(s < 0 ? 0 : Math.Min(n - 1, s + 1)); return true;
                case 38: _grid.SelectSlot(s < 0 ? 0 : Math.Max(0, s - cols)); return true;
                case 40: _grid.SelectSlot(s < 0 ? 0 : Math.Min(n - 1, s + cols)); return true;
                case 13: UseSlot(s); return true;
                case 46: ConfirmDiscard(s); return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 가방 칸 격자가 보는 목록. 탭 필터가 없으면 가방 칸 그대로이고, 있으면 그 종류의 아이템만 앞에서부터 차례로 보여 주고
    /// 나머지는 빈 칸(열린 칸 수까지)과 잠긴 칸으로 채운다. 화면 칸 번호(view)를 실제 가방 칸 번호로 바꾸는 것이 Real 이다.
    /// </summary>
    /// <summary>물약 보관 줄: 가방 칸을 차지하지 않는 아이템(일반 물약)을 "아이콘 x 수량" 칩으로 보여 주고, 누르면(왼쪽/오른쪽) 쓴다.</summary>
    public sealed class UiPotionStrip : UiWidget
    {
        public const float ChipW = 72;
        private readonly UiBag _bag;
        private readonly Action<uint> _use;
        public UiPotionStrip(UiBag bag, UiRect bounds, Action<uint> use) { _bag = bag; Bounds = bounds; _use = use; }
        public override bool HitSelf { get { return true; } }
        public override bool WantsHand { get { return Enabled; } }

        /// <summary>i 번째 물약 칩의 화면 영역(창 좌표 아님, 절대 좌표).</summary>
        public UiRect ChipRect(int i) { UiRect r = AbsBounds; return new UiRect(r.X + 66 + UiSkin.GlyphW(18) + i * ChipW, r.Y + 2, ChipW - 4, r.H - 4); }

        private int At(float ax, float ay)
        {
            for (int i = 0; i < _bag.Potions.Count; ++i) if (ChipRect(i).Right <= AbsBounds.Right && ChipRect(i).Contains(ax, ay)) return i;
            return -1;
        }

        public override bool OnPointerDown(float ax, float ay, int button) { return button == 0 || button == 1; }
        public override void OnPointerUp(float ax, float ay, int button)
        {
            if (button != 0 && button != 1) return;
            int i = At(ax, ay);
            if (i >= 0 && _use != null) _use(_bag.Potions[i].Key);
        }

        public override object TooltipKey(float ax, float ay) { int i = At(ax, ay); return i < 0 ? null : (object)_bag.Potions[i].Key; }
        public override UiTooltip BuildTooltip(object key)
        {
            uint id = (uint)key;
            return UiBag.ItemTip(_bag.Catalog.Get(id), id, _bag.CountOf(id)).Add("누르면 사용합니다.", UiTheme.TextDim, 11);
        }

        protected override void DrawSelf(IUiCanvas c, UiContext ctx)
        {
            UiRect r = AbsBounds;
            c.Gradient(r, unchecked((int)0xFF24303D), unchecked((int)0xFF111A24), 5);
            c.Stroke(r, unchecked((int)0xFFAD9162), 1, 5);
            float gw = UiSkin.GlyphW(18);
            UiSkin.Glyph(c, r.X + 8, r.Y + (r.H - 18) / 2f, 18, UiGlyph.Potion);
            c.Text("물약 보관", new UiRect(r.X + 10 + gw, r.Y, 58, r.H), new UiTextStyle(UiSkin.GlyphOn ? 12 : 11, UiSkin.GlyphOn ? UiTheme.TextTitle : UiTheme.TextDim, UiAlign.Left, true));
            if (_bag.Potions.Count == 0)
            {
                c.Text("없음", new UiRect(r.X + 66 + gw, r.Y, 60, r.H), new UiTextStyle(11, UiTheme.Disabled, UiAlign.Left, false));
                return;
            }
            int hover = ctx != null && IsHover(ctx) ? At(ctx.PointerX, ctx.PointerY) : -1;
            for (int i = 0; i < _bag.Potions.Count; ++i)
            {
                UiRect chip = ChipRect(i);
                if (chip.Right > r.Right) break;
                c.Gradient(chip, i == hover ? unchecked((int)0xFF465467) : unchecked((int)0xFF293645), unchecked((int)0xFF141E29), chip.H / 2);
                c.Stroke(chip, i == hover ? unchecked((int)0xFFE8C88D) : unchecked((int)0xFF8E7957), 1, chip.H / 2);
                ItemInfo info = _bag.Catalog.Get(_bag.Potions[i].Key);
                c.Icon(UiIconKind.Item, _bag.Potions[i].Key, new UiRect(chip.X + 4, chip.Y + (chip.H - 16) / 2, 16, 16), info != null ? info.Grade : 0);
                c.Text(_bag.Potions[i].Value.ToString("N0", CultureInfo.InvariantCulture), new UiRect(chip.X + 22, chip.Y, chip.W - 28, chip.H), new UiTextStyle(12, UiTheme.Text, UiAlign.Right, true));
            }
        }
    }

    public sealed class UiBagView : IUiSlotSource
    {
        private readonly UiBag _bag;
        private readonly System.Collections.Generic.List<int> _map = new System.Collections.Generic.List<int>(64);
        private readonly Func<UiEquipInfo> _equip;
        private readonly System.Collections.Generic.List<int> _eq = new System.Collections.Generic.List<int>(32);       // 장비 탭에서 갖고 있는 장비: 부위 * 8 + 단계
        private readonly Func<UiAccessoryInfo> _acc;
        /// <summary>장비 탭의 부위 보기: -1 = 전체, 0~4 = 그 장비 부위, 5(EquipNames.AccessorySlot) = 장신구. 부위를 고르면 아이템 표의 장비 아이템은 감춘다(부위를 모른다).</summary>
        public int EquipFilter = -1;
        public UiBagView(UiBag bag, Func<UiEquipInfo> equip = null, Func<UiAccessoryInfo> acc = null) { _bag = bag; _equip = equip; _acc = acc; }

        public int SlotCount { get { return _bag.SlotCount; } }

        private void Build()
        {
            _map.Clear();
            _eq.Clear();
            bool equipTab = _bag.Filter.Value == ItemKind.Equip;
            for (int i = 0; i < _bag.Unlocked; ++i)
            {
                if (_bag.Id[i] == 0 || (equipTab && EquipFilter >= 0)) continue;
                ItemInfo info = _bag.Catalog.Get(_bag.Id[i]);
                if (info != null && info.Kind == _bag.Filter.Value) _map.Add(i);
            }
            if (!equipTab) return;
            UiEquipInfo e = _equip != null ? _equip() : null;
            if (e != null && e.Known)
                for (int s = 0; s < EquipNames.Slots; ++s)
                {
                    if (EquipFilter >= 0 && EquipFilter != s) continue;
                    for (int t = 1; t <= EquipNames.Tiers; ++t) if ((e.Owned[s] & (1 << t)) != 0 || e.Worn[s] == t) _eq.Add(s * 8 + t);
                }
            UiAccessoryInfo a = _acc != null && (EquipFilter < 0 || EquipFilter == EquipNames.AccessorySlot) ? _acc() : null;
            if (a != null && a.Known)
                for (int k = 0; k < AccessoryNames.Kinds; ++k)
                    for (int t = 1; t <= EquipNames.Tiers; ++t) if (a.Owns(k, t) || a.IsWorn(k, t)) _eq.Add((EquipNames.AccessorySlot + k) * 8 + t);
        }

        /// <summary>장비 탭에서 그 칸이 갖고 있는 장비(부위/단계)이면 true. 장비는 가방 칸이 아니라 부위별 보유 현황이라 Real 은 -1 이다.</summary>
        public bool Equip(int view, out int slot, out int tier)
        {
            slot = tier = 0;
            if (view < 0 || !_bag.Filter.HasValue || _bag.Filter.Value != ItemKind.Equip) return false;
            Build();
            int k = view - _map.Count;
            if (k < 0 || k >= _eq.Count || view >= _bag.Unlocked) return false;
            slot = _eq[k] / 8; tier = _eq[k] % 8;
            return true;
        }

        /// <summary>화면 칸 번호 -> 실제 가방 칸 번호. 필터 중 아이템이 없는 칸이나 범위 밖이면 -1.</summary>
        public int Real(int view)
        {
            if (view < 0 || view >= _bag.SlotCount) return -1;
            if (!_bag.Filter.HasValue) return view;
            Build();
            return view < _map.Count ? _map[view] : -1;
        }

        public UiSlotView GetSlot(int view)
        {
            if (!_bag.Filter.HasValue) return _bag.GetSlot(view);
            int r = Real(view);
            if (r >= 0) return _bag.GetSlot(r);
            int es, et;
            if (Equip(view, out es, out et)) return new UiSlotView { ItemId = (uint)es, Count = 1, Grade = et, Icon = UiIconKind.Equip };
            return new UiSlotView { Locked = view >= _bag.Unlocked, Icon = UiIconKind.Item };
        }

        public UiTooltip GetSlotTooltip(int view)
        {
            int r = Real(view);
            if (r >= 0) return _bag.GetSlotTooltip(r);
            int es, et;
            if (!Equip(view, out es, out et)) return null;
            UiTooltip t = new UiTooltip();
            t.Add(EquipNames.ItemName(es, et), EquipNames.Color(et), 14);
            if (es >= EquipNames.AccessorySlot)
            {
                UiAccessoryInfo a = _acc();
                t.Add(EquipNames.TierName(et) + " · 장신구" + (a.IsWorn(es - EquipNames.AccessorySlot, et) ? "   착용 중" : ""), UiTheme.TextDim, 11);
                if (a.Table.Has(es - EquipNames.AccessorySlot, et)) t.Add(a.Table.Get(es - EquipNames.AccessorySlot, et).Line(), UiTheme.Gold, 11);
                return t;
            }
            UiEquipInfo e = _equip();
            t.Add(EquipNames.TierName(et) + " · 장비" + (e.Worn[es] == et ? "   착용 중" : ""), UiTheme.TextDim, 11);
            return t;
        }
    }
}
