// Inventory.cs : 플레이어의 메모리 인벤토리. 접속 중의 상태이며, 저장은 PlayerState 의 가방 구역(CopyTo)으로 한다.
using System;
using System.Collections.Generic;
using Game.Generated;

namespace Game.ZoneServer;

/// <summary>
/// 아이템 종류별 수량. 종류 수는 Capacity(처음 BaseInventorySlots, 확장하면 늘어 MaxInventorySlots 까지), 한 종류의 수량은 MaxItemStack까지다.
/// 존 스레드에서만 접근한다.
/// </summary>
public sealed class Inventory
{
    private readonly Dictionary<uint, uint> _items = new Dictionary<uint, uint>();

    /// <summary>이 가방의 칸 수(가방 확장 단계에 따라 정해진다). 이미 채운 종류는 줄지 않는다.</summary>
    public int Capacity { get; set; } = (int)GameConsts.BaseInventorySlots;

    /// <summary>칸을 차지하지 않는 아이템인가(일반 물약 등). 없으면 모든 아이템이 칸을 쓴다. 보관 수량 상한(MaxItemStack)은 그대로 적용된다.</summary>
    public Func<uint, bool>? NoSlot { get; set; }

    private bool Takes(uint itemId) => NoSlot == null || !NoSlot(itemId);

    /// <summary>가방 칸을 차지하는 아이템 종류 수(칸을 쓰지 않는 아이템은 세지 않는다).</summary>
    public int SlotCount
    {
        get
        {
            if (NoSlot == null)
                return _items.Count;
            int n = 0;
            foreach (uint id in _items.Keys)
                if (!NoSlot(id))
                    ++n;
            return n;
        }
    }

    /// <summary>아이템 수량. 없으면 0.</summary>
    public uint GetCount(uint itemId) => _items.TryGetValue(itemId, out uint c) ? c : 0;

    /// <summary>아이템을 더한다. 새 종류인데 칸이 없거나, 합이 MaxItemStack을 넘으면 아무것도 바꾸지 않고 false.</summary>
    /// <param name="total">성공하면 더한 뒤의 수량</param>
    public bool TryAdd(uint itemId, uint count, out uint total)
    {
        total = 0;
        if (itemId == 0 || count == 0)
            return false;

        _items.TryGetValue(itemId, out uint current);
        if (current == 0 && Takes(itemId) && SlotCount >= Capacity)
            return false;

        ulong sum = (ulong)current + count;
        if (sum > GameConsts.MaxItemStack)
            return false;

        total = (uint)sum;
        _items[itemId] = total;
        return true;
    }

    /// <summary>
    /// 아이템 여러 종류를 한꺼번에 넣을 수 있는지 본다(같은 아이템이 여럿이면 합쳐서 본다). 바꾸지 않는다.
    /// 새 종류가 칸 수(Capacity)를 넘거나 한 종류의 합이 MaxItemStack을 넘으면 false.
    /// </summary>
    public bool CanAddAll(IReadOnlyList<KeyValuePair<uint, uint>> items)
    {
        if (items.Count == 0)
            return true;
        if (items.Count == 1)           // 가장 흔한 경우(아이템 한 종류)는 합치는 표를 만들지 않는다
        {
            KeyValuePair<uint, uint> one = items[0];
            if (one.Key == 0 || one.Value == 0)
                return false;
            _items.TryGetValue(one.Key, out uint have);
            return (ulong)have + one.Value <= GameConsts.MaxItemStack && (have != 0 || !Takes(one.Key) || SlotCount < Capacity);
        }
        if (!TrySumItems(items, out Dictionary<uint, ulong> add))
            return false;
        int slots = SlotCount;
        foreach (KeyValuePair<uint, ulong> a in add)
        {
            _items.TryGetValue(a.Key, out uint current);
            if (current == 0 && Takes(a.Key))
                ++slots;
            if ((ulong)current + a.Value > GameConsts.MaxItemStack)
                return false;
        }
        return slots <= Capacity;
    }

    /// <summary>
    /// 아이템 여러 종류를 한 번에 받는 우편이 가방이 비었을 때 수령할 수 있는 모양인가: 번호/수량이 0이 아니고, 같은 아이템의 합이 MaxItemStack 이하
    /// (종류 수는 우편의 한도가 BaseInventorySlots 이하로 막는다). 이 조건을 못 지키는 우편은 가방을 비워도 영영 받을 수 없다.
    /// </summary>
    public static bool Claimable(IReadOnlyList<KeyValuePair<uint, uint>> items)
    {
        if (items.Count == 1)
            return items[0].Key != 0 && items[0].Value != 0 && items[0].Value <= GameConsts.MaxItemStack;
        return TrySumItems(items, out _);
    }

    private static bool TrySumItems(IReadOnlyList<KeyValuePair<uint, uint>> items, out Dictionary<uint, ulong> sums)
    {
        sums = new Dictionary<uint, ulong>();
        foreach (KeyValuePair<uint, uint> it in items)
        {
            if (it.Key == 0 || it.Value == 0)
                return false;
            sums.TryGetValue(it.Key, out ulong have);
            if (have + it.Value > GameConsts.MaxItemStack)
                return false;
            sums[it.Key] = have + it.Value;
        }
        return true;
    }

    /// <summary>아이템 여러 종류를 전부 넣거나 아무것도 넣지 않는다(CanAddAll 이 true일 때만 넣는다).</summary>
    public bool TryAddAll(IReadOnlyList<KeyValuePair<uint, uint>> items)
    {
        if (!CanAddAll(items))
            return false;
        AddAll(items);
        return true;
    }

    /// <summary>CanAddAll 로 이미 확인한 아이템 여러 종류를 넣는다(다시 확인하지 않는다. 확인하지 않고 부르면 한도를 넘을 수 있다).</summary>
    public void AddAll(IReadOnlyList<KeyValuePair<uint, uint>> items)
    {
        foreach (KeyValuePair<uint, uint> it in items)
        {
            _items.TryGetValue(it.Key, out uint current);
            _items[it.Key] = current + it.Value;
        }
    }

    /// <summary>아이템을 뺀다. 수량이 모자라면 아무것도 바꾸지 않고 false. 0이 되면 그 종류의 칸이 비워진다.</summary>
    /// <param name="remaining">성공하면 뺀 뒤의 수량</param>
    public bool TryRemove(uint itemId, uint count, out uint remaining)
    {
        remaining = 0;
        if (count == 0 || !_items.TryGetValue(itemId, out uint current) || current < count)
            return false;

        remaining = current - count;
        if (remaining == 0)
            _items.Remove(itemId);
        else
            _items[itemId] = remaining;
        return true;
    }

    /// <summary>보유 중인 (아이템 ID, 수량)을 최대 max개까지 dest 뒤에 덧붙인다(중간 목록을 만들지 않는다). 저장용 상태 스냅샷에 쓴다.</summary>
    public void CopyTo(List<KeyValuePair<uint, uint>> dest, int max)
    {
        if (dest.Count >= max)
            return;
        dest.EnsureCapacity(dest.Count + Math.Min(_items.Count, max - dest.Count));
        foreach (KeyValuePair<uint, uint> it in _items)
        {
            if (dest.Count >= max)
                break;
            dest.Add(it);
        }
    }

    /// <summary>보유 중인 (아이템 ID, 수량) 목록의 복사본. 존 이동/재접속 때 상태를 넘기는 데 쓴다.</summary>
    public List<KeyValuePair<uint, uint>> ToList() => new List<KeyValuePair<uint, uint>>(_items);
}
