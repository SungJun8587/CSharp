// ConsumableData.cs : 소모품(물약 등) 효과 정의(서버 구동 시 로드되는 불변 데이터)
using System.Collections.Generic;
using Game.Generated;

namespace Game.ZoneCore;

/// <summary>
/// 소모품 한 종류의 효과. 기획 데이터의 Consumable 시트에 대응한다.
/// 사용하면 체력/MP를 즉시 회복하고, 상태 효과(StatusId)가 있으면 사용자 본인에게 걸고, 경험치(HeroExp/PetExp)가 있으면 영웅/장착한 판다에게 준다.
/// 같은 CooldownGroup(0이면 그룹 없음)의 소모품은 재사용 대기를 공유한다.
/// </summary>
public sealed class ConsumableTemplate
{
    public uint ItemId;             // 아이템 종류 (0 불가)
    public string Name = string.Empty;
    public int HpHeal;              // 즉시 체력 회복량 (0 이상)
    public int MpHeal;              // 즉시 MP 회복량 (0 이상)
    public uint StatusId;           // 사용자에게 거는 상태 효과 (Status 표, 0이면 없음)
    public uint HotStatusId;        // 즉시 회복에 더해 거는 지속 체력 회복(Status 표의 Hot, 0이면 없음)
    public uint HeroExp;            // 사용하면 영웅이 얻는 경험치 (0이면 없음)
    public uint PetExp;             // 사용하면 장착한 판다가 얻는 경험치 (0이면 없음)
    public uint CooldownMs;         // 사용 뒤 재사용 대기 (0이면 없음)
    public uint CooldownGroup;      // 재사용 대기를 나누는 묶음 (0이면 이 아이템만)
    public bool Material;           // 재료(강화석/조각/보호권 등): 쓰는 아이템이 아니라 강화/승급에서 소모된다. 일반 사용(ZcItemUseReq)은 NotUsable 이고 다른 효과는 없다
    public bool NoSlot;             // 가방 칸을 차지하지 않는 소모품(일반 물약): 따로 쌓아 두고 칸 수에 세지 않는다. 보관 상한은 MaxItemStack 그대로
    public bool Teleport;           // 순간이동 캡슐: 일반 사용(ZcItemUseReq)으로는 쓸 수 없고, NPC/보스에게 가는 중에 ZcTeleportReq 로 쓴다(다른 효과는 없다)

    /// <summary>재사용 대기를 기록하는 키. 그룹이 있으면 그룹 번호, 없으면 아이템 ID(그룹 번호와 겹치지 않게 상위 비트를 켠다).</summary>
    public ulong CooldownKey => CooldownGroup != 0 ? CooldownGroup : 0x100000000UL | ItemId;
}

/// <summary>소모품 정의 모음. 로드가 끝나면 변경하지 않으며 존들이 같은 인스턴스를 공유한다.</summary>
public sealed class ConsumableData
{
    private readonly Dictionary<uint, ConsumableTemplate> _byId = new Dictionary<uint, ConsumableTemplate>();

    /// <summary>정의된 소모품 수.</summary>
    public int Count => _byId.Count;

    /// <summary>소모품을 추가한다. ID가 0이거나 이미 있으면 false.</summary>
    /// <summary>칸 없음 소모품 종류 수의 상한. 저장 상태/가방 통지의 여유 자리(PlayerState.NoSlotReserve)와 같아야 한다(시험이 확인한다).</summary>
    public const int MaxNoSlot = 8;

    private int NoSlotCount()
    {
        int n = 0;
        foreach (ConsumableTemplate t in _byId.Values)
            if (t.NoSlot)
                ++n;
        return n;
    }

    public bool Add(ConsumableTemplate t) => t.ItemId != 0 && _byId.TryAdd(t.ItemId, t);

    /// <summary>아이템 ID의 소모품 정의. 없으면 null.</summary>
    public ConsumableTemplate? Find(uint itemId) => _byId.TryGetValue(itemId, out ConsumableTemplate? t) ? t : null;

    /// <summary>값 범위를 검사한다. 효과가 하나도 없는 항목, 음수 회복량, 알 수 없는 상태 효과는 오류다.</summary>
    /// <param name="heroes">상태 효과 참조를 확인할 영웅/스킬 데이터 (null이면 참조는 검사하지 않는다)</param>
    public bool Validate(HeroData? heroes, out string error)
    {
        foreach (ConsumableTemplate t in _byId.Values)
        {
            if (t.HpHeal < 0 || t.MpHeal < 0)
            {
                error = $"consumable {t.ItemId}: hpHeal/mpHeal must be >= 0";
                return false;
            }
            if (!t.Teleport && !t.Material && t.HpHeal == 0 && t.MpHeal == 0 && t.StatusId == 0 && t.HotStatusId == 0 && t.HeroExp == 0 && t.PetExp == 0)
            {
                error = $"consumable {t.ItemId}: has no effect";
                return false;
            }
            if (t.NoSlot && NoSlotCount() > MaxNoSlot)
            {
                error = $"consumable {t.ItemId}: too many noSlot consumables (max {MaxNoSlot})";
                return false;
            }
            if (t.NoSlot && (t.Teleport || t.Material))
            {
                error = $"consumable {t.ItemId}: noSlot cannot be combined with teleport/material";
                return false;
            }
            if (t.StatusId != 0 && heroes != null)
            {
                StatusTemplate? s = heroes.FindStatus(t.StatusId);
                if (s == null)
                {
                    error = $"consumable {t.ItemId}: unknown statusId {t.StatusId}";
                    return false;
                }
                if (s.Kind == EStatusKind.Dot || s.Kind == EStatusKind.Stun || s.Kind == EStatusKind.Root)
                {
                    error = $"consumable {t.ItemId}: status {t.StatusId} is harmful (kind {s.Kind})";
                    return false;
                }
            }
            if (t.HotStatusId != 0 && heroes != null)
            {
                StatusTemplate? h = heroes.FindStatus(t.HotStatusId);
                if (h == null)
                {
                    error = $"consumable {t.ItemId}: unknown hotStatusId {t.HotStatusId}";
                    return false;
                }
                if (h.Kind != EStatusKind.Hot)
                {
                    error = $"consumable {t.ItemId}: hotStatusId {t.HotStatusId} must be a Hot status (kind {h.Kind})";
                    return false;
                }
            }
            if (t.CooldownGroup != 0)
            {
                foreach (ConsumableTemplate o in _byId.Values)
                {
                    if (o.CooldownGroup == t.CooldownGroup && o.CooldownMs != t.CooldownMs)
                    {
                        error = $"consumable {t.ItemId}/{o.ItemId}: same cooldownGroup {t.CooldownGroup} but different cooldownMs";
                        return false;
                    }
                }
            }
        }
        error = string.Empty;
        return true;
    }
}
