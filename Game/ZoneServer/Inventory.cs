// Inventory.cs : 플레이어의 메모리 인벤토리. 접속 중의 상태이며, 저장은 PlayerState 의 가방 구역(CopyTo)으로 한다.
using System.Collections.Generic;
using Game.Generated;

namespace Game.ZoneServer;

/// <summary>
/// 아이템 종류별 수량. 종류 수는 MaxInventorySlots, 한 종류의 수량은 MaxItemStack까지다.
/// 존 스레드에서만 접근한다.
/// </summary>
public sealed class Inventory
{
    private readonly Dictionary<uint, uint> _items = new Dictionary<uint, uint>();

    /// <summary>보유 중인 아이템 종류 수.</summary>
    public int SlotCount => _items.Count;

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
        if (current == 0 && _items.Count >= GameConsts.MaxInventorySlots)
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
    /// 새 종류가 칸 수(MaxInventorySlots)를 넘거나 한 종류의 합이 MaxItemStack을 넘으면 false.
    /// </summary>
    public bool CanAddAll(IReadOnlyList<KeyValuePair<uint, uint>> items)
    {
        Dictionary<uint, ulong> add = new Dictionary<uint, ulong>();
        foreach (KeyValuePair<uint, uint> it in items)
        {
            if (it.Key == 0 || it.Value == 0)
                return false;
            add.TryGetValue(it.Key, out ulong have);
            add[it.Key] = have + it.Value;
        }
        int slots = _items.Count;
        foreach (KeyValuePair<uint, ulong> a in add)
        {
            _items.TryGetValue(a.Key, out uint current);
            if (current == 0)
                ++slots;
            if ((ulong)current + a.Value > GameConsts.MaxItemStack)
                return false;
        }
        return slots <= GameConsts.MaxInventorySlots;
    }

    /// <summary>아이템 여러 종류를 전부 넣거나 아무것도 넣지 않는다(CanAddAll 이 true일 때만 넣는다).</summary>
    public bool TryAddAll(IReadOnlyList<KeyValuePair<uint, uint>> items)
    {
        if (!CanAddAll(items))
            return false;
        foreach (KeyValuePair<uint, uint> it in items)
        {
            _items.TryGetValue(it.Key, out uint current);
            _items[it.Key] = current + it.Value;
        }
        return true;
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
