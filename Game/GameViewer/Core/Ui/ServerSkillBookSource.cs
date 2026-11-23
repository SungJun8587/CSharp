//***************************************************************************
// ServerSkillBookSource.cs : 스킬 창이 읽는 값을 뷰어 세션(서버가 알려 준 현황)에서 모으고, 단추를 누르면 서버에 요청을 보낸다.
// 읽을 때마다 같은 UiSkillBookInfo 를 다시 채운다(줄 객체는 스킬 ID 별로 한 번만 만든다).
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Ui
{
    public sealed class ServerSkillBookSource : IUiSkillBookSource
    {
        private readonly Func<ViewerSession> _session;
        private readonly Func<long> _now;
        private readonly UiSkillBookInfo _info = new UiSkillBookInfo();
        private readonly Dictionary<ulong, UiSkillRow> _rows = new Dictionary<ulong, UiSkillRow>();
        private GameData _rowsFor;

        public ServerSkillBookSource(Func<ViewerSession> session, Func<long> now) { _session = session; _now = now; }

        public UiSkillBookInfo Get()
        {
            ViewerSession s = _session();
            UiSkillBookInfo b = _info;
            b.Skills.Clear();
            b.Message = "";
            if (s == null || s.State != SessionState.InZone) { b.Known = false; return b; }
            GameData d = s.Data;
            if (!ReferenceEquals(_rowsFor, d)) { _rows.Clear(); _rowsFor = d; }
            uint hero = s.HeroId;
            b.Known = s.World.SkillBookKnown;
            b.HeroName = d.HeroName(hero);
            b.Gold = s.World.Gold;
            if (!b.Known) return b;

            List<uint> all = d.SkillsOf(hero);
            for (int i = 0; i < b.Slots.Length; ++i)
            {
                UiSkillSlot slot = new UiSkillSlot();
                foreach (uint k in all) if (s.SlotOf(k) == i + 1) slot.SkillId = k;
                slot.LockLevel = s.SlotLockLevel(i + 1);
                slot.DesignatedId = slot.LockLevel > 0 ? s.DesignatedSkill(i + 1) : 0;
                b.Slots[i] = slot;
            }
            for (int i = 0; i < all.Count; ++i) b.Skills.Add(Row(s, d, hero, all[i]));

            if (s.World.LastSkillResult != SkillOpResult.Ok && _now() - s.World.LastSkillOpMs < 4000) b.Message = SkillOpResult.Text(s.World.LastSkillResult);
            return b;
        }

        private UiSkillRow Row(ViewerSession s, GameData d, uint hero, uint id)
        {
            ulong key = ((ulong)hero << 32) | id;
            UiSkillRow r;
            if (!_rows.TryGetValue(key, out r))
            {
                r = new UiSkillRow { Id = id, Name = d.SkillName(id) };
                SkillRow sk = d.Skill(id);
                if (sk != null)
                {
                    r.Info = (sk.MpCost > 0 ? "MP " + sk.MpCost.ToString(CultureInfo.InvariantCulture) + "   " : "") + "재사용 " + (sk.CooldownMs / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "초   사거리 " + sk.Range.ToString("0.#", CultureInfo.InvariantCulture);
                    ServerHeroInfo.BuildTip(r.Tip, sk);
                }
                _rows[key] = r;
            }
            SkillUnlockRow u = d.UnlockOf(hero, id);
            r.Owned = s.Owns(id);
            r.Slot = s.SlotOf(id);
            r.Action = SkillBookRules.ActionFor(s, id);
            r.CanAfford = true;
            switch (r.Action)
            {
                case SkillBookAction.Unequip: r.ActionLabel = "해제"; r.Status = "장착 중 [" + r.Slot.ToString(CultureInfo.InvariantCulture) + "]"; break;
                case SkillBookAction.Equip: r.ActionLabel = "장착"; r.Status = "보유 (미장착)"; break;
                case SkillBookAction.Buy:
                    r.CanAfford = SkillBookRules.Wallet(s, u) >= u.Price;
                    r.ActionLabel = "구매 " + SkillBookRules.PriceText(u);
                    r.Status = r.CanAfford ? "구매 가능" : "재화 부족";
                    break;
                default:
                    if (r.Owned && u.IsFree) { r.ActionLabel = "고정"; r.Status = "칸 " + r.Slot.ToString(CultureInfo.InvariantCulture) + " 고정"; }
                    else { r.ActionLabel = "-"; r.Status = u.IsFree ? "Lv " + u.UnlockLevel.ToString(CultureInfo.InvariantCulture) + " 에 개방" : "Lv " + u.UnlockLevel.ToString(CultureInfo.InvariantCulture) + " 부터 구매"; }
                    break;
            }
            return r;
        }

        public void Act(uint skillId, int target)
        {
            ViewerSession s = _session();
            if (s == null) return;
            switch (SkillBookRules.ActionFor(s, skillId))
            {
                case SkillBookAction.Buy: s.BuySkill(skillId); break;
                case SkillBookAction.Unequip: s.EquipSkill(skillId, 0); break;
                case SkillBookAction.Equip:
                    {
                        byte slot = SkillBookRules.TargetSlot(s, target);
                        if (slot == 0) s.World.AddLog(_now(), 1, "열려 있는 빈 상점 칸(7·8)이 없습니다. 칸을 눌러 고르거나 먼저 스킬을 해제해 주세요");
                        else s.EquipSkill(skillId, slot);
                        break;
                    }
            }
        }
    }
}
