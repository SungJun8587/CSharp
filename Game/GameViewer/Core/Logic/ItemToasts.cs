//***************************************************************************
// ItemToasts.cs : 아이템을 얻었을 때의 화면 연출 데이터(UI 비의존).
//  - ItemToasts : 오른쪽에 쌓여 올라갔다 사라지는 획득 알림. 같은 아이템을 연달아 얻으면 한 줄에 합친다.
//  - ItemFly    : 주운 아이템이 바닥에서 내 쪽으로 빨려 드는 연출. 아이템이 사라질 때 만들고, 획득 통지가 오면 "내가 주웠다"로 확정한다.
//***************************************************************************
using System.Collections.Generic;

namespace GameViewer.Core.Logic
{
    public sealed class ItemToast
    {
        public uint ItemId, Count;
        public long StartMs, LastMs;
    }

    public sealed class ItemToasts
    {
        public const int MaxCount = 5;           // 동시에 보이는 줄 수
        public const long LifeMs = 2800;         // 마지막으로 얻은 뒤 이 시간이 지나면 사라진다
        public const long MergeMs = 2200;        // 이 안에 같은 아이템을 또 얻으면 한 줄에 합친다

        public readonly List<ItemToast> Items = new List<ItemToast>();

        public void Add(uint itemId, uint count, long now)
        {
            if (count == 0) return;
            for (int i = Items.Count - 1; i >= 0; --i)
            {
                ItemToast t = Items[i];
                if (t.ItemId != itemId || now - t.LastMs > MergeMs) continue;
                t.Count = (uint)System.Math.Min((ulong)uint.MaxValue, (ulong)t.Count + count); t.LastMs = now;
                return;
            }
            ItemToast n = new ItemToast { ItemId = itemId, Count = count, StartMs = now, LastMs = now };
            Items.Add(n);
            while (Items.Count > MaxCount) Items.RemoveAt(0);
        }

        public void Update(long now)
        {
            for (int i = Items.Count - 1; i >= 0; --i)
                if (now - Items[i].LastMs > LifeMs) Items.RemoveAt(i);
        }

        public void Clear() { Items.Clear(); }
    }

    /// <summary>재화를 얻었다는 사실(골드 연출용). 처치로 얻은 것이면 쓰러진 자리가, 아니면 내 위치가 출발점이다.</summary>
    public sealed class CoinEvent
    {
        public uint CurrencyId, Gained;
        public float X, Y;
        public long Ms;
    }

    public sealed class ItemFly
    {
        public const long LifeMs = 900;          // 만들어진 뒤 이 시간이 지나면 정리한다
        public const long ResolveMs = 250;       // 이 안에 획득 통지가 없으면 남이 주웠거나 사라진 것으로 본다

        public uint ItemId, Count;
        public float X, Y;                       // 바닥에 있던 자리(월드 좌표)
        public long StartMs;
        public bool Mine;                        // 내가 주웠다(획득 통지를 받았다)
    }
}
