//***************************************************************************
// EquipGainWindow.cs : 처치 보상으로 얻은 장비가 지금 입은 것보다 좋으면 "입을까요?" 하고 묻는 작은 창.
// 전투를 막지 않도록 모달이 아니고 화면 오른쪽 아래에 뜬다(게임 입력은 그대로 받는다). [장착]을 누르면 서버에 장착을 요청하고(ZcEquipWearReq),
// [나중에]나 X 는 그냥 닫는다(얻은 장비는 그대로 갖고 있다). 같은 부위에서 더 높은 단계를 얻으면 낮은 것은 묻지 않는다.
// "좋다"는 같은 부위에서 단계가 더 높다는 뜻이다(Equip 표는 같은 부위에서 단계가 오르면 보너스가 줄지 않는다).
//***************************************************************************
using System;
using System.Collections.Generic;
using Core.Ui;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.World;

namespace GameViewer.Core.Ui
{
    /// <summary>장비 제안 창. 한 번에 한 칸(부위, 단계)만 묻는다.</summary>
    public sealed class EquipGainWindow : UiWindow
    {
        public const string WindowId = "equipgain";
        public const float W = 340, H = 176;
        public readonly int Slot, Tier, WornTier;
        private readonly EquipBonusTable _table;
        private readonly Action _wear;
        private readonly UiButton _yes, _no;

        public EquipGainWindow(int slot, int tier, int wornTier, EquipBonusTable table, Action wear) : base(WindowId, "장비 획득", W, H)
        {
            Slot = slot; Tier = tier; WornTier = wornTier; _table = table; _wear = wear;
            Accent = EquipNames.Color(tier);
            Add(new UiIconView(new UiRect(20, TitleH + 18, 64, 64)) { Kind = UiIconKind.Equip, Id = (uint)slot, Grade = tier });
            Add(new UiLabel(EquipNames.ItemName(slot, tier), new UiRect(98, TitleH + 16, W - 118, 22), new UiTextStyle(16, Accent, UiAlign.Left, true)));
            Add(new UiLabel(CurrentText(), new UiRect(98, TitleH + 42, W - 118, 18), new UiTextStyle(12, UiTheme.TextDim)));
            Add(new UiLabel(DiffText(), new UiRect(98, TitleH + 62, W - 118, 36), new UiTextStyle(12, UiTheme.Text, UiAlign.Left, false, true)));
            float by = H - 18 - 30;
            _yes = Add(new UiButton("장착", new UiRect(W / 2 - 128, by, 120, 30), Wear) { Style = UiButtonStyle.Primary });
            _no = Add(new UiButton("나중에", new UiRect(W / 2 + 8, by, 120, 30), Close));
        }

        public UiButton WearButton { get { return _yes; } }
        public UiButton LaterButton { get { return _no; } }

        private void Wear() { Action w = _wear; Close(); if (w != null) w(); }

        public override bool OnKeyDown(int vk)
        {
            if (vk == 13) { Wear(); return true; }
            return false;
        }

        public string CurrentText() { return WornTier >= 1 ? "지금: " + EquipNames.ItemName(Slot, WornTier) : "지금: 입은 장비 없음"; }

        /// <summary>새 장비로 바꾸면 달라지는 보너스를 "공격력 +3%  체력 -1.2%" 처럼 쓴다(달라지는 것이 없으면 빈 글).</summary>
        public string DiffText()
        {
            EquipBonus n = _table.Get(Slot, Tier), o = WornTier >= 1 ? _table.Get(Slot, WornTier) : default(EquipBonus);
            string s = "";
            s += Diff("공격력", n.Attack, o.Attack) + Diff("방어력", n.Defense, o.Defense) + Diff("체력", n.Hp, o.Hp) + Diff("MP", n.Mp, o.Mp);
            return s.Length == 0 ? "바꿔 입으시겠습니까?" : s.TrimEnd() + "\n바꿔 입으시겠습니까?";
        }

        private static string Diff(string name, uint now, uint old)
        {
            if (now == old) return "";
            long d = (long)now - old;
            return name + " " + (d > 0 ? "+" : "-") + (Math.Abs(d) / 10.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%  ";
        }
    }

    /// <summary>획득한 장비를 모아 제안 창을 띄운다. 프레임마다 Update 를 부른다(화면 쪽은 UiManager.Update 옆에서 한 줄).</summary>
    public sealed class EquipGainPrompt
    {
        private readonly Func<ViewerSession> _session;
        private readonly UiManager _ui;
        private readonly List<ZcEquipGainNotify> _pending = new List<ZcEquipGainNotify>();

        public EquipGainPrompt(Func<ViewerSession> session, UiManager ui) { _session = session; _ui = ui; }

        /// <summary>아직 묻지 않은(창에 올리지 않은) 제안 수.</summary>
        public int PendingCount { get { return _pending.Count; } }

        public void Update()
        {
            ViewerSession s = _session();
            EquipGainWindow open = _ui.Find(EquipGainWindow.WindowId) as EquipGainWindow;
            if (s == null || s.State != SessionState.InZone)
            {
                _pending.Clear();
                if (open != null) _ui.Close(open);
                return;
            }

            WorldModel w = s.World;
            while (w.EquipGains.Count > 0)
            {
                ZcEquipGainNotify g = w.EquipGains.Dequeue();
                for (int i = _pending.Count - 1; i >= 0; --i)
                    if (_pending[i].Slot == g.Slot) _pending.RemoveAt(i);          // 같은 부위는 마지막에 얻은 것만 묻는다(낮은 단계를 또 묻지 않는다)
                _pending.Add(g);
            }

            for (int i = _pending.Count - 1; i >= 0; --i)
                if (!Better(w, _pending[i])) _pending.RemoveAt(i);
            if (open != null)
            {
                if (!Better(w, open.Slot, open.Tier)) _ui.Close(open);             // 그 사이 같거나 더 좋은 장비를 입었다
                return;
            }
            if (_pending.Count == 0)
                return;

            ZcEquipGainNotify next = _pending[0];
            _pending.RemoveAt(0);
            Show(s, next.Slot, next.Tier);
        }

        private static bool Better(WorldModel w, ZcEquipGainNotify g) { return Better(w, g.Slot, g.Tier); }

        /// <summary>갖고 있고 지금 입은 것보다 단계가 높은지.</summary>
        private static bool Better(WorldModel w, int slot, int tier)
        {
            return slot >= 0 && slot < ZcEquipNotify.Slots && tier >= 1 && tier <= EquipNames.Tiers
                && (w.MyEquipOwned[slot] & (1 << tier)) != 0 && tier > w.MyEquip[slot];
        }

        private void Show(ViewerSession s, int slot, int tier)
        {
            if (!_ui.WindowPositions.ContainsKey(EquipGainWindow.WindowId))
                _ui.WindowPositions[EquipGainWindow.WindowId] = new UiPoint(_ui.Width - EquipGainWindow.W - 24, _ui.Height - EquipGainWindow.H - 150);
            byte b = (byte)slot, t = (byte)tier;
            EquipBonusTable table = s.Data != null ? s.Data.Equips : EquipBonusTable.CreateDefault();
            _ui.Show(new EquipGainWindow(slot, tier, s.World.MyEquip[slot], table, delegate { s.WearEquip(b, t); }));
        }
    }
}
