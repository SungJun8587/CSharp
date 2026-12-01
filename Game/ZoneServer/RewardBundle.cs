// RewardBundle.cs : 한 번에 주는 보상을 재화/아이템 종류별로 합산한다(성장/출석 등 이벤트 보상이 함께 쓴다).
// 아이템은 처음 들어온 순서를 지켜 내보낸다(우편/가방 통지 순서가 요청마다 같도록). 존의 틱 스레드에서만 쓰며 Clear 로 재사용한다.
using System.Collections.Generic;

namespace Game.ZoneServer;

internal sealed class RewardBundle
{
    private readonly Dictionary<uint, uint> _currencies = new Dictionary<uint, uint>();
    private readonly Dictionary<uint, uint> _items = new Dictionary<uint, uint>();
    private readonly List<uint> _itemOrder = new List<uint>();
    private readonly List<KeyValuePair<uint, uint>> _itemList = new List<KeyValuePair<uint, uint>>();

    public IReadOnlyDictionary<uint, uint> Currencies => _currencies;

    public void Clear()
    {
        _currencies.Clear();
        _items.Clear();
        _itemOrder.Clear();
        _itemList.Clear();
    }

    /// <summary>재화(isCurrency)나 아이템 보상 하나를 더한다.</summary>
    public void Add(bool isCurrency, uint id, uint count)
    {
        if (isCurrency)
        {
            _currencies.TryGetValue(id, out uint c);
            _currencies[id] = c + count;
            return;
        }
        if (!_items.TryGetValue(id, out uint have))
            _itemOrder.Add(id);
        _items[id] = have + count;
    }

    /// <summary>합산한 아이템(들어온 순서)의 목록. 다음 Clear 전까지 유효하다.</summary>
    public IReadOnlyList<KeyValuePair<uint, uint>> Items()
    {
        _itemList.Clear();
        foreach (uint id in _itemOrder)
            _itemList.Add(new KeyValuePair<uint, uint>(id, _items[id]));
        return _itemList;
    }
}
