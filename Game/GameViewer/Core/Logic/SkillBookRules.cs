//***************************************************************************
// SkillBookRules.cs : 스킬 창의 판정 규칙(화면과 무관). 단추가 지금 하는 일, 장착할 칸, 가격 글자.
// 보유/장착/결제는 모두 서버가 정한다. 여기서는 서버가 알려 준 현황(ViewerSession)으로 "무슨 단추를 보일지"만 정한다.
//***************************************************************************
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Logic
{
    public enum SkillBookAction { None, Buy, Equip, Unequip }

    public static class SkillBookRules
    {
        /// <summary>이 스킬의 단추가 지금 하는 일. 살 수 없는 상태(레벨 부족 등)면 None 이다.</summary>
        public static SkillBookAction ActionFor(ViewerSession s, uint skillId)
        {
            SkillUnlockRow u = s.Data.UnlockOf(s.HeroId, skillId);
            if (s.Owns(skillId)) return u.IsFree ? SkillBookAction.None : (s.SlotOf(skillId) != 0 ? SkillBookAction.Unequip : SkillBookAction.Equip);
            if (u.IsFree || s.World.MyLevel < u.UnlockLevel) return SkillBookAction.None;
            return SkillBookAction.Buy;
        }

        /// <summary>장착할 상점 칸(7·8). 고른 칸이 열려 있으면 그 칸, 아니면 열려 있는 첫 빈 칸, 없으면 0.</summary>
        public static byte TargetSlot(ViewerSession s, int chosen)
        {
            if (chosen > ViewerSession.FixedSlots && chosen <= ViewerSession.MaxEquipped && s.SlotLockLevel(chosen) == 0) return (byte)chosen;
            for (byte i = ViewerSession.FixedSlots + 1; i <= ViewerSession.MaxEquipped; ++i)
            {
                if (s.SlotLockLevel(i) != 0) continue;
                bool used = false;
                foreach (uint id in s.Data.SkillsOf(s.HeroId)) if (s.SlotOf(id) == i) used = true;
                if (!used) return i;
            }
            return 0;
        }

        public static string PriceText(SkillUnlockRow u)
        {
            return u.Price.ToString("N0") + (u.PriceCurrencyId == ZcCurrencyNotify.Gold ? " G" : " #" + u.PriceCurrencyId);
        }

        public static uint Wallet(ViewerSession s, SkillUnlockRow u) { uint a; s.World.Wallet.TryGetValue(u.PriceCurrencyId, out a); return a; }
    }
}
