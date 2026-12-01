// GrowthData.cs : 성장 이벤트 정의(서버 구동 시 로드되는 불변 데이터). 기획 데이터의 Growth/GrowthReward 시트에 대응한다.
using System.Collections.Generic;

namespace Game.ZoneCore;

/// <summary>
/// 성장 이벤트: 캐릭터가 이벤트를 처음 본 날부터 Days 일(0 이면 기간 없는 상시) 동안 "누적 접속일" 또는 "레벨 도달" 목표를 채우고 보상을 직접 받는다.
/// 보상 한 줄(Reward)이 목표 하나다. 번호(No 1..MaxRewards)가 받은 기록 비트의 자리다. 재화는 유료가 아닌 것, 아이템은 소모품만 줄 수 있다.
/// 로드가 끝나면 변경하지 않으며 존들이 같은 인스턴스를 공유한다.
/// </summary>
public sealed class GrowthData
{
    /// <summary>표가 가질 수 있는 이벤트 수(캐릭터 상태의 성장 기록 칸 수와 같다)와 이벤트 하나의 최대 보상 수(받은 기록 비트 31개).</summary>
    public const int MaxEvents = 6;
    public const int MaxRewards = 31;
    public const uint MaxDays = 365;

    public const byte CondDay = 1;          // 누적 접속일이 Target 이상
    public const byte CondLevel = 2;        // 레벨이 Target 이상

    public sealed class Reward
    {
        public uint No;                 // 1..MaxRewards. 받은 기록 비트는 No-1
        public byte Cond;               // CondDay / CondLevel
        public uint Target;             // 접속일 수 또는 레벨
        public uint CurrencyId;         // 재화 보상(ItemId 와 둘 중 하나만)
        public uint ItemId;             // 소모품 보상
        public uint Count;

        public bool IsCurrency => CurrencyId != 0;
        public uint Bit => 1u << (int)(No - 1);
    }

    public sealed class Event
    {
        public uint Id;
        public string Name = string.Empty;
        public string Desc = string.Empty;
        public uint Days;               // 기간(일). 0 이면 기간 없음
        public readonly List<Reward> Rewards = new List<Reward>();

        public Reward? FindReward(uint no)
        {
            foreach (Reward r in Rewards)
                if (r.No == no)
                    return r;
            return null;
        }

        /// <summary>모든 보상 비트(번호가 1..n 이 아니어도 가진 번호의 비트만).</summary>
        public uint AllBits
        {
            get
            {
                uint m = 0;
                foreach (Reward r in Rewards)
                    m |= r.Bit;
                return m;
            }
        }
    }

    private readonly Dictionary<uint, Event> _events = new Dictionary<uint, Event>();
    private readonly List<uint> _order = new List<uint>();

    public int Count => _events.Count;

    public bool Enabled => _events.Count != 0;

    /// <summary>이벤트를 등록한다(등록한 순서가 표시 순서다). 같은 ID 가 이미 있으면 false.</summary>
    public bool Add(Event e)
    {
        if (!_events.TryAdd(e.Id, e))
            return false;
        _order.Add(e.Id);
        return true;
    }

    public Event? Find(uint id) => _events.TryGetValue(id, out Event? e) ? e : null;

    public IEnumerable<Event> Events
    {
        get
        {
            foreach (uint id in _order)
                yield return _events[id];
        }
    }

    public bool Validate(CurrencyData currencies, ConsumableData consumables, uint maxItemStack, uint maxLevel, out string error)
    {
        if (_events.Count > MaxEvents) { error = $"growth: {_events.Count} events, but a character tracks at most {MaxEvents}"; return false; }
        foreach (Event e in Events)
        {
            if (e.Id == 0) { error = "growth: event id must be >= 1"; return false; }
            if (e.Name.Length == 0) { error = $"growth {e.Id}: name is empty"; return false; }
            if (e.Days > MaxDays) { error = $"growth {e.Id}: days must be 0..{MaxDays}"; return false; }
            if (e.Rewards.Count == 0) { error = $"growth {e.Id}: no rewards"; return false; }
            uint seen = 0;
            foreach (Reward r in e.Rewards)
            {
                string at = $"growth {e.Id} reward {r.No}";
                if (r.No < 1 || r.No > MaxRewards) { error = $"{at}: no must be 1..{MaxRewards}"; return false; }
                if ((seen & r.Bit) != 0) { error = $"{at}: duplicate no"; return false; }
                seen |= r.Bit;
                if (r.Cond != CondDay && r.Cond != CondLevel) { error = $"{at}: unknown condition {r.Cond}"; return false; }
                if (r.Target < 1) { error = $"{at}: target must be >= 1"; return false; }
                if (r.Cond == CondDay && e.Days != 0 && r.Target > e.Days) { error = $"{at}: day target {r.Target} is beyond the event's {e.Days} days"; return false; }
                if (r.Cond == CondLevel && maxLevel != 0 && r.Target > maxLevel) { error = $"{at}: level target {r.Target} is above the max level {maxLevel}"; return false; }
                if (!RewardRules.ValidateGrant(r.CurrencyId, r.ItemId, r.Count, currencies, consumables, maxItemStack, out string why)) { error = $"{at}: {why}"; return false; }
            }
            Dictionary<uint, ulong> sums = new Dictionary<uint, ulong>();           // [모두 받기]는 한 이벤트의 보상을 한꺼번에 주므로 같은 아이템의 합도 가방 한 종류의 상한을 넘으면 안 된다
            foreach (Reward r in e.Rewards)
                if (!r.IsCurrency)
                {
                    if (!RewardRules.AddItemSum(sums, r.ItemId, r.Count, maxItemStack)) { error = $"growth {e.Id}: item {r.ItemId} total above {maxItemStack}"; return false; }
                }
        }
        error = string.Empty;
        return true;
    }
}
