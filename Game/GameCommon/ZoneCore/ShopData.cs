// ShopData.cs : 상점 상품 정의(서버 구동 시 로드되는 불변 데이터)
using System.Collections.Generic;

namespace Game.ZoneCore;

/// <summary>
/// 재화로 소모품을 사는 상점. 기획 데이터의 Shop 시트에 대응한다. 상품 한 줄 = 아이템 한 종류를 Count 개씩, CurrencyId 재화 Price 에 판다.
/// 존 서버가 차감하는 재화(유료가 아닌 재화)만 쓸 수 있다. 판다 구매는 이 표가 아니라 판다 단계 표(PriceCurrencyId/Price)를 쓴다.
/// 패키지 상품(Package/PackageReward 시트)도 이 상점이 들고 있다: 캐릭터마다 한 번 사고, 보상은 구매 즉시 받거나(Level 0) 영웅이 그 레벨에 이르면 직접 받는다.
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

    /// <summary>패키지 한 묶음에 둘 수 있는 보상 수 상한(받은 보상 표시가 32비트 마스크다).</summary>
    public const int MaxPackageRewards = 32;

    /// <summary>패키지 보상 한 줄. 재화(CurrencyId)나 소모품(ItemId) 중 하나를 Count 만큼 준다. Level 이 0이면 구매 즉시, 아니면 영웅이 그 레벨 이상일 때 받을 수 있다.</summary>
    public sealed class PackageReward
    {
        public uint No;                 // 패키지 안의 보상 번호(1~MaxPackageRewards). 받은 보상 마스크의 비트 번호는 No-1 이고, 번호는 표를 고쳐도 바뀌지 않는다
        public uint Level;              // 0이면 구매 즉시 지급, 아니면 받을 수 있는 영웅 레벨
        public uint CurrencyId;         // 재화 보상(0이면 아이템 보상)
        public uint ItemId;             // 아이템 보상(소모품)
        public uint Count;              // 수량

        public bool IsCurrency => CurrencyId != 0;
        public uint Bit => 1u << (int)(No - 1);
    }

    /// <summary>패키지 상품. 캐릭터마다 한 번만 살 수 있다. 가격은 존 서버가 차감하는 재화(유료가 아닌 재화)다.</summary>
    public sealed class Package
    {
        public uint Id;
        public string Name = string.Empty;
        public string Desc = string.Empty;
        public uint CurrencyId;         // 가격 재화
        public uint Price;
        public uint MinLevel;           // 살 수 있는 최소 영웅 레벨(0이면 제한 없음)
        public readonly List<PackageReward> Rewards = new List<PackageReward>();

        public PackageReward? FindReward(uint no)
        {
            foreach (PackageReward r in Rewards)
                if (r.No == no)
                    return r;
            return null;
        }

        /// <summary>패키지에 정의된 모든 보상의 비트 합.</summary>
        public uint AllBits { get { uint m = 0; foreach (PackageReward r in Rewards) m |= r.Bit; return m; } }

        /// <summary>구매 즉시 지급하는(Level 0) 보상의 비트 합.</summary>
        public uint ImmediateBits { get { uint m = 0; foreach (PackageReward r in Rewards) if (r.Level == 0) m |= r.Bit; return m; } }
    }

    private readonly Dictionary<uint, Product> _byId = new Dictionary<uint, Product>();
    private readonly Dictionary<uint, Package> _packages = new Dictionary<uint, Package>();
    private readonly List<uint> _packageOrder = new List<uint>();

    public int Count => _byId.Count;

    /// <summary>패키지 수.</summary>
    public int PackageCount => _packageOrder.Count;

    /// <summary>패키지 ID(표의 순서).</summary>
    public IReadOnlyList<uint> PackageIds => _packageOrder;

    /// <summary>패키지를 추가한다. ID가 0이거나 이미 있으면 false.</summary>
    public bool AddPackage(Package p)
    {
        if (p.Id == 0 || !_packages.TryAdd(p.Id, p))
            return false;
        _packageOrder.Add(p.Id);
        return true;
    }

    public Package? FindPackage(uint packageId) => _packages.TryGetValue(packageId, out Package? p) ? p : null;

    /// <summary>일일 한도가 있는 상품 ID(ID 순). 상태 통지가 이 상품들의 남은 한도를 알린다.</summary>
    public List<uint> LimitedProductIds()
    {
        List<uint> ids = new List<uint>();
        foreach (Product p in _byId.Values)
            if (p.DailyLimit != 0)
                ids.Add(p.Id);
        ids.Sort();
        return ids;
    }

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

    /// <summary>
    /// 패키지를 검사한다. 첫 번째 오류만 설명으로 돌려준다.
    /// 검사 항목: 패키지 수는 maxPackages(캐릭터가 추적하는 수) 이하, 이름이 있다, 가격 재화는 정의돼 있고 유료가 아니며 가격은 1 이상이고 재화 상한 이하, 보상은 1개 이상 32개 이하,
    /// 보상 번호는 1~32이고 패키지 안에서 겹치지 않는다, 보상은 재화와 아이템 중 정확히 하나이고 수량은 1 이상이다(재화는 정의된 유료가 아닌 재화이고 상한 이하, 아이템은 소모품 표에 있고 MaxItemStack 이하),
    /// 보상 레벨은 maxLevel 이하(maxLevel 이 0이면 검사하지 않는다), 살 수 있는 최소 레벨도 maxLevel 이하다.
    /// </summary>
    public bool ValidatePackages(CurrencyData currencies, ConsumableData consumables, uint maxLevel, uint maxItemStack, int maxPackages, out string error)
    {
        if (_packages.Count > maxPackages) { error = $"package: {_packages.Count} packages, but a character tracks at most {maxPackages}"; return false; }
        foreach (uint id in _packageOrder)
        {
            Package p = _packages[id];
            if (p.Name.Length == 0) { error = $"package {p.Id}: name is empty"; return false; }
            if (!currencies.Has(p.CurrencyId)) { error = $"package {p.Id}: unknown currency {p.CurrencyId}"; return false; }
            if (currencies.IsPaid(p.CurrencyId)) { error = $"package {p.Id}: paid currency {p.CurrencyId} cannot be spent by the zone server"; return false; }
            if (p.Price < 1 || p.Price > currencies.MaxOf(p.CurrencyId)) { error = $"package {p.Id}: price must be 1..{currencies.MaxOf(p.CurrencyId)}"; return false; }
            if (maxLevel != 0 && p.MinLevel > maxLevel) { error = $"package {p.Id}: minLevel {p.MinLevel} is above the max level {maxLevel}"; return false; }
            if (p.Rewards.Count == 0 || p.Rewards.Count > MaxPackageRewards) { error = $"package {p.Id}: rewards must be 1..{MaxPackageRewards}"; return false; }
            uint seen = 0;
            foreach (PackageReward r in p.Rewards)
            {
                if (r.No < 1 || r.No > MaxPackageRewards) { error = $"package {p.Id}: reward no must be 1..{MaxPackageRewards}"; return false; }
                if ((seen & r.Bit) != 0) { error = $"package {p.Id}: duplicate reward no {r.No}"; return false; }
                seen |= r.Bit;
                if ((r.CurrencyId == 0) == (r.ItemId == 0)) { error = $"package {p.Id} reward {r.No}: exactly one of currency/item"; return false; }
                if (r.Count < 1) { error = $"package {p.Id} reward {r.No}: count must be >= 1"; return false; }
                if (maxLevel != 0 && r.Level > maxLevel) { error = $"package {p.Id} reward {r.No}: level {r.Level} is above the max level {maxLevel}"; return false; }
                if (r.IsCurrency)
                {
                    if (!currencies.Has(r.CurrencyId)) { error = $"package {p.Id} reward {r.No}: unknown currency {r.CurrencyId}"; return false; }
                    if (currencies.IsPaid(r.CurrencyId)) { error = $"package {p.Id} reward {r.No}: paid currency {r.CurrencyId} cannot be granted by the zone server"; return false; }
                    if (r.Count > currencies.MaxOf(r.CurrencyId)) { error = $"package {p.Id} reward {r.No}: count above the currency cap {currencies.MaxOf(r.CurrencyId)}"; return false; }
                }
                else
                {
                    if (consumables.Find(r.ItemId) == null) { error = $"package {p.Id} reward {r.No}: item {r.ItemId} is not in the Consumable table"; return false; }
                    if (r.Count > maxItemStack) { error = $"package {p.Id} reward {r.No}: count must be <= {maxItemStack}"; return false; }
                }
            }
        }
        error = string.Empty;
        return true;
    }
}
