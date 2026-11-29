// AttendanceData.cs : 출석 이벤트 정의(서버 구동 시 로드되는 불변 데이터). 기획 데이터의 Attendance/AttendanceReward 시트에 대응한다.
using System.Collections.Generic;

namespace Game.ZoneCore;

/// <summary>
/// 출석 이벤트(7일/15일/30일 같은 종류). 이벤트 하나는 Days 일 동안 하루에 한 번 출석하고, 날(1..Days)마다 보상이 정해져 있다.
/// 누적 출석이라 빠진 날이 있어도 출석 일수는 줄지 않으며, 이벤트마다 캐릭터당 한 번 끝까지 받는다. 보상은 재화(CurrencyId) 또는 소모품(ItemId) 중 하나를 Count 만큼이다.
/// 로드가 끝나면 변경하지 않으며 존들이 같은 인스턴스를 공유한다.
/// </summary>
public sealed class AttendanceData
{
    /// <summary>표가 가질 수 있는 이벤트 수와 이벤트 하나의 최대 일수. ZoneCore 는 ZoneCommon 을 모르므로 여기에 두고, 같은 값인지는 존 서버(BattleZone.Attendance)가 컴파일 때 확인한다.</summary>
    public const int MaxEvents = 6;
    public const int MaxDays = 30;

    public sealed class Reward
    {
        public uint Day;                // 몇 번째 출석에 받는가(1..이벤트의 Days)
        public uint CurrencyId;         // 재화 보상(ItemId 와 둘 중 하나만)
        public uint ItemId;             // 소모품 보상
        public uint Count;

        public bool IsCurrency => CurrencyId != 0;
    }

    public sealed class Event
    {
        public uint Id;
        public string Name = string.Empty;
        public string Desc = string.Empty;
        public uint Days;               // 이 이벤트의 총 출석 일수(7/15/30 등)
        public readonly List<Reward> Rewards = new List<Reward>();

        /// <summary>그 날(1부터)의 보상들(표 순서).</summary>
        public List<Reward> RewardsOf(uint day)
        {
            List<Reward> r = new List<Reward>();
            foreach (Reward x in Rewards)
                if (x.Day == day)
                    r.Add(x);
            return r;
        }
    }

    private readonly Dictionary<uint, Event> _events = new Dictionary<uint, Event>();
    private readonly List<uint> _order = new List<uint>();

    public int Count => _events.Count;

    public bool Enabled => _events.Count != 0;

    /// <summary>이벤트를 등록한다(번호 순서가 아니라 등록한 순서가 표시 순서다). 같은 ID 가 이미 있으면 false.</summary>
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

    public bool Validate(CurrencyData currencies, ConsumableData consumables, uint maxItemStack, out string error)
    {
        if (_events.Count > MaxEvents) { error = $"attendance: {_events.Count} events, but a character tracks at most {MaxEvents}"; return false; }
        foreach (Event e in Events)
        {
            if (e.Id == 0) { error = "attendance: event id must be >= 1"; return false; }
            if (e.Name.Length == 0) { error = $"attendance {e.Id}: name is empty"; return false; }
            if (e.Days < 1 || e.Days > MaxDays) { error = $"attendance {e.Id}: days must be 1..{MaxDays}"; return false; }
            bool[] has = new bool[e.Days + 1];
            foreach (Reward r in e.Rewards)
            {
                string at = $"attendance {e.Id} day {r.Day}";
                if (r.Day < 1 || r.Day > e.Days) { error = $"{at}: day must be 1..{e.Days}"; return false; }
                has[r.Day] = true;
                if ((r.CurrencyId == 0) == (r.ItemId == 0)) { error = $"{at}: exactly one of currency/item"; return false; }
                if (r.Count < 1) { error = $"{at}: count must be >= 1"; return false; }
                if (r.IsCurrency)
                {
                    if (!currencies.Has(r.CurrencyId)) { error = $"{at}: unknown currency {r.CurrencyId}"; return false; }
                    if (currencies.IsPaid(r.CurrencyId)) { error = $"{at}: paid currency {r.CurrencyId} cannot be granted by the zone server"; return false; }
                    if (r.Count > currencies.MaxOf(r.CurrencyId)) { error = $"{at}: count above the currency cap {currencies.MaxOf(r.CurrencyId)}"; return false; }
                }
                else
                {
                    if (consumables.Find(r.ItemId) == null) { error = $"{at}: item {r.ItemId} is not in the Consumable table"; return false; }
                    if (r.Count > maxItemStack) { error = $"{at}: count must be <= {maxItemStack}"; return false; }
                }
            }
            for (uint d = 1; d <= e.Days; ++d)
            {
                if (!has[d]) { error = $"attendance {e.Id}: day {d} has no reward"; return false; }
                Dictionary<uint, ulong> sums = new Dictionary<uint, ulong>();           // 같은 날 같은 아이템의 합도 가방 한 종류의 상한을 넘으면 안 된다
                foreach (Reward r in e.RewardsOf(d))
                    if (!r.IsCurrency)
                    {
                        sums.TryGetValue(r.ItemId, out ulong have);
                        sums[r.ItemId] = have + r.Count;
                        if (sums[r.ItemId] > maxItemStack) { error = $"attendance {e.Id} day {d}: item {r.ItemId} total above {maxItemStack}"; return false; }
                    }
            }
        }
        error = string.Empty;
        return true;
    }
}
