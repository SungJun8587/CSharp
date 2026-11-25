//***************************************************************************
// PetBookRules.cs : 판다 창의 단추 규칙(서버 HandlePetBuy/HandlePetEquip 의 검사와 같은 순서). GL/UI 와 무관해 테스트할 수 있다.
//   서버가 최종 판정하므로 여기는 "눌러도 되는 단추인가"만 가린다.
//***************************************************************************
using System.Globalization;
using GameViewer.Core.Data;

namespace GameViewer.Core.Logic
{
    public enum PetAction { None, Buy, Equip, Unequip }

    public struct PetActionInfo
    {
        public PetAction Action;
        public string Label, Status;
        public bool CanAfford;
    }

    public static class PetBookRules
    {
        public const uint GoldId = 1;
        /// <summary>결제 서버로만 사는 유료 재화(블루 다이아). 그 밖의 재화(골드, 레드 다이아)는 존 서버가 차감하므로 존에서 산다.</summary>
        public const uint PaidId = 2;

        /// <param name="balance">t.PriceCurrencyId 재화의 보유량</param>
        public static PetActionInfo For(PetTierRow t, bool owned, bool equipped, uint heroLevel, uint balance)
        {
            PetActionInfo a = new PetActionInfo { Action = PetAction.None, Label = "", Status = "", CanAfford = true };
            if (t == null) return a;
            if (owned)
            {
                a.Action = equipped ? PetAction.Unequip : PetAction.Equip;
                a.Label = equipped ? "해제" : "장착"; a.Status = equipped ? "장착 중" : "보유";
                return a;
            }
            string lv = "Lv " + t.UnlockLevel.ToString(CultureInfo.InvariantCulture);
            if (t.IsFree) { a.Status = heroLevel >= t.UnlockLevel ? "곧 지급" : lv + " 에 지급"; a.Label = a.Status; return a; }
            if (heroLevel < t.UnlockLevel) { a.Status = lv + " 필요"; a.Label = a.Status; return a; }
            string price = t.Price.ToString("N0", CultureInfo.InvariantCulture);
            if (t.PriceCurrencyId == PaidId) { a.Status = "유료 " + price; a.Label = "유료 재화"; return a; }       // 서버가 PaidOnly 로 거절한다
            a.Action = PetAction.Buy; a.Label = "구매 " + price; a.Status = price + " " + GameViewer.Core.Ui.UiWallet.Name(t.PriceCurrencyId); a.CanAfford = balance >= t.Price;
            return a;
        }

        /// <summary>경험치 막대 비율 0..1(최대 레벨이거나 다음 필요량 0 이면 1).</summary>
        public static float Fill(uint exp, uint expToNext)
        {
            if (expToNext == 0) return 1f;
            float f = (float)exp / expToNext;
            return f < 0f ? 0f : f > 1f ? 1f : f;
        }
    }
}
