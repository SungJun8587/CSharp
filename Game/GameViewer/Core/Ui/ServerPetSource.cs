//***************************************************************************
// ServerPetSource.cs : 판다 창이 읽는 값을 뷰어 세션(서버가 알려 준 현황 + PetTier 표)에서 모으고, 단추를 누르면 서버에 요청을 보낸다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Ui
{
    public sealed class ServerPetSource : IUiPetSource
    {
        private readonly Func<ViewerSession> _session;
        private readonly Func<long> _now;
        private readonly UiPetInfo _info = new UiPetInfo();
        private readonly Dictionary<byte, UiPetRow> _rows = new Dictionary<byte, UiPetRow>();

        public ServerPetSource(Func<ViewerSession> session, Func<long> now) { _session = session; _now = now; }

        public UiPetInfo Get()
        {
            ViewerSession s = _session();
            UiPetInfo b = _info;
            b.Rows.Clear(); b.Message = "";
            if (s == null || s.State != SessionState.InZone || s.Data == null || s.Data.PetTiers.Count == 0) { b.Known = false; return b; }
            ZcPetNotify book = s.World.MyPets;
            b.Known = book != null;
            b.Gold = s.World.Gold;
            uint red; s.World.Wallet.TryGetValue(ZcCurrencyNotify.RedDiamond, out red); b.RedDiamond = red;
            if (!b.Known) return b;
            uint level = s.World.MyLevel;
            foreach (KeyValuePair<uint, PetTierRow> kv in s.Data.PetTiers)
            {
                byte tier = (byte)kv.Key; PetTierRow t = kv.Value;
                UiPetRow r;
                if (!_rows.TryGetValue(tier, out r)) { r = new UiPetRow { Tier = tier }; _rows[tier] = r; }
                int idx = -1; for (int i = 0; i < book.Count; ++i) if (book.Tiers[i] == tier) idx = i;
                r.Name = t.Name; r.Owned = idx >= 0; r.Equipped = idx >= 0 && book.Equipped == tier;
                r.Level = idx >= 0 ? book.Levels[idx] : 0u; r.Exp = idx >= 0 ? book.Exps[idx] : 0u; r.ExpToNext = idx >= 0 ? book.ExpToNexts[idx] : 0u;
                r.MaxLevel = idx >= 0 && r.ExpToNext == 0;
                uint balance; s.World.Wallet.TryGetValue(t.PriceCurrencyId, out balance);
                PetActionInfo a = PetBookRules.For(t, r.Owned, r.Equipped, level, balance);
                r.Action = a.Action; r.ActionLabel = a.Label; r.Status = a.Status; r.CanAfford = a.CanAfford;
                r.UnlockLevel = t.UnlockLevel;
                r.AttackText = t.Attack.ToString(CultureInfo.InvariantCulture); r.IntervalText = (t.AttackIntervalMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "초";
                r.HpText = "+" + (t.HpBonusPermille / 10.0).ToString("0.#", CultureInfo.InvariantCulture) + "%"; r.DefText = "+" + (t.DefenseBonusPermille / 10.0).ToString("0.#", CultureInfo.InvariantCulture) + "%";
                r.Stats = "공격 " + t.Attack.ToString(CultureInfo.InvariantCulture) + " (" + (t.AttackIntervalMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "초마다, 몬스터에게만)   체력 +" + (t.HpBonusPermille / 10.0).ToString("0.#", CultureInfo.InvariantCulture) + "%  방어 +" + (t.DefenseBonusPermille / 10.0).ToString("0.#", CultureInfo.InvariantCulture) + "%  (최대 레벨 기준)";
                r.Tip.Clear(); r.Tip.Add(t.Name); r.Tip.Add(r.Stats);
                b.Rows.Add(r);
            }
            if (s.World.LastPetResult != 0 && _now() - s.World.LastPetOpMs < 4000) b.Message = ZcPetResNotify.Text(s.World.LastPetResult);
            return b;
        }

        public void Act(byte tier)
        {
            ViewerSession s = _session();
            if (s == null) return;
            UiPetInfo b = Get();
            for (int i = 0; i < b.Rows.Count; ++i)
            {
                UiPetRow r = b.Rows[i];
                if (r.Tier != tier) continue;
                if (r.Action == PetAction.Buy && r.CanAfford) s.BuyPet(tier);
                else if (r.Action == PetAction.Equip) s.EquipPet(tier);
                else if (r.Action == PetAction.Unequip) s.EquipPet(0);
                return;
            }
        }
    }
}
