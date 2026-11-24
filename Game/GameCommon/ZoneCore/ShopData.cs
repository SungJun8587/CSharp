// ShopData.cs : 상점 상품 정의(서버 구동 시 로드되는 불변 데이터)
using System.Collections.Generic;

namespace Game.ZoneCore;

/// <summary>
/// 재화로 소모품을 사는 상점. 기획 데이터의 Shop 시트에 대응한다. 상품 한 줄 = 아이템 한 종류를 Count 개씩, CurrencyId 재화 Price 에 판다.
/// 존 서버가 차감하는 재화(유료가 아닌 재화)만 쓸 수 있다. 판다 구매는 이 표가 아니라 판다 단계 표(PriceCurrencyId/Price)를 쓴다.
/// 로드가 끝나면 변경하지 않으며 존들이 같은 인스턴스를 공유한다.
/// </summary>
public sealed class ShopData
{
    /// <summary>한 번에 살 수 있는 상품 수량 상한(구매 요청의 Quantity).</summary>
    public const uint MaxQuantity = 99;

    public sealed class Product
    {
        public uint Id;                 // 상품 ID (구매 요청이 가리키는 값)
        public uint ItemId;             // 지급하는 아이템 종류
        public uint Count = 1;          // 한 번 살 때 지급하는 수량
        public uint CurrencyId;         // 가격 재화
        public uint Price;              // 가격(Count 개 묶음 하나의 값)
        public uint DailyLimit;         // 하루에 살 수 있는 묶음 수(0이면 제한 없음). KST 자정에 초기화된다
    }

    private readonly Dictionary<uint, Product> _byId = new Dictionary<uint, Product>();

    public int Count => _byId.Count;

    /// <summary>상품을 추가한다. ID가 0이거나 이미 있으면 false.</summary>
    public bool Add(Product p) => p.Id != 0 && _byId.TryAdd(p.Id, p);

    public Product? Find(uint productId) => _byId.TryGetValue(productId, out Product? p) ? p : null;

    /// <summary>
    /// 값 범위를 검사한다. 첫 번째 오류만 설명으로 돌려준다.
    /// 검사 항목: 가격 재화가 정의돼 있고 유료가 아니다, 가격은 1 이상이고 재화 상한 이하(그 이상은 어떤 지갑으로도 못 산다),
    /// 수량은 1 이상이고 MaxItemStack 이하, 일일 한도가 있는 상품 수는 maxLimited(캐릭터가 추적하는 수) 이하, 지급 아이템은 소모품 표에 있다(소모품이 아닌 아이템은 아직 상점에 올릴 수 없다).
    /// </summary>
    public bool Validate(CurrencyData currencies, ConsumableData consumables, uint maxItemStack, int maxLimited, out string error)
    {
        int limited = 0;
        foreach (Product p in _byId.Values)
        {
            if (p.DailyLimit != 0)
                ++limited;
            if (!currencies.Has(p.CurrencyId)) { error = $"shop product {p.Id}: unknown currency {p.CurrencyId}"; return false; }
            if (currencies.IsPaid(p.CurrencyId)) { error = $"shop product {p.Id}: paid currency {p.CurrencyId} cannot be spent by the zone server"; return false; }
            if (p.Price < 1 || p.Price > currencies.MaxOf(p.CurrencyId)) { error = $"shop product {p.Id}: price must be 1..{currencies.MaxOf(p.CurrencyId)}"; return false; }
            if (p.Count < 1 || p.Count > maxItemStack) { error = $"shop product {p.Id}: count must be 1..{maxItemStack}"; return false; }
            if (consumables.Find(p.ItemId) == null) { error = $"shop product {p.Id}: item {p.ItemId} is not in the Consumable table"; return false; }
        }
        if (limited > maxLimited) { error = $"shop: {limited} products have a daily limit, but a character tracks at most {maxLimited}"; return false; }
        error = string.Empty;
        return true;
    }
}
