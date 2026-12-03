//***************************************************************************
// UiModels.cs : 화면(가방/상점/우편)이 쓰는 클라이언트 쪽 데이터 모델.
// 서버가 정답을 쥐는 구조다: 화면은 *Backend 인터페이스로 요청만 보내고, 결과(UiResult)와 갱신된 모델로 다시 그린다.
// 아래 Local* 백엔드는 서버 없이 화면을 확인하는 데모용(같은 모델을 직접 고친다). 실제 서버 연동은 같은 인터페이스를 패킷으로 구현한다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Globalization;
using Core.Ui;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Ui
{
    public sealed class UiResult
    {
        public bool Ok; public string Message;
        public static UiResult Success(string msg = "") { return new UiResult { Ok = true, Message = msg }; }
        public static UiResult Fail(string msg) { return new UiResult { Ok = false, Message = msg }; }
    }

    public enum ItemKind { Equip, Consumable, Material, Etc }

    public sealed class ItemInfo
    {
        public uint Id; public string Name; public ItemKind Kind; public int Grade;
        public bool NoSlot;                                  // 가방 칸을 차지하지 않는 아이템(일반 물약): 칸 대신 '물약 보관' 줄에 쌓인다
        public uint MaxStack = 9999; public uint BuyPrice; public uint SellPrice; public string Desc = "";
        public bool Usable { get { return Kind == ItemKind.Consumable || Kind == ItemKind.Equip; } }
        public static string KindName(ItemKind k)
        {
            switch (k) { case ItemKind.Equip: return "장비"; case ItemKind.Consumable: return "소모품"; case ItemKind.Material: return "재료"; default: return "기타"; }
        }
    }

    public sealed class ItemCatalog
    {
        private readonly Dictionary<uint, ItemInfo> _items = new Dictionary<uint, ItemInfo>();
        public int Version;                                  // Add 할 때마다 오른다(이름을 미리 만들어 둔 글이 낡았는지 알아보는 데 쓴다)
        public void Add(ItemInfo i) { _items[i.Id] = i; ++Version; }
        public ItemInfo Get(uint id) { ItemInfo i; return _items.TryGetValue(id, out i) ? i : null; }
        public IEnumerable<ItemInfo> All { get { return _items.Values; } }

        /// <summary>소모품 표(Consumable)의 이름과 효과 설명을 채운다. 이미 있는 아이템(데모 설명 등)은 그대로 둔다.</summary>
        public void AddConsumables(GameViewer.Core.Data.GameData data)
        {
            if (data == null) return;
            foreach (GameViewer.Core.Data.ConsumableInfoRow r in data.Consumables.Values)
            {
                ItemInfo have;
                if (_items.TryGetValue(r.Id, out have)) { if (r.NoSlot) have.NoSlot = true; have.MaxStack = 9999; continue; }           // 이미 있는 항목(데모 값)도 칸 없음 여부는 표를, 최대 수량은 서버 한도(GameConsts.MaxItemStack 9999)를 따른다(데모의 99 로 두면 많이 가진 사람이 못 산다)
                List<string> parts = new List<string>();
                if (r.HpHeal > 0) parts.Add("체력을 " + r.HpHeal.ToString("N0", CultureInfo.InvariantCulture) + " 회복한다.");
                if (r.MpHeal > 0) parts.Add("마나를 " + r.MpHeal.ToString("N0", CultureInfo.InvariantCulture) + " 회복한다.");
                if (r.HeroExp > 0) parts.Add("영웅이 경험치 " + r.HeroExp.ToString("N0", CultureInfo.InvariantCulture) + "을 얻는다.");
                if (r.PetExp > 0) parts.Add("장착한 판다가 경험치 " + r.PetExp.ToString("N0", CultureInfo.InvariantCulture) + "을 얻는다.");
                if (r.Teleport) parts.Add("NPC나 보스 위치를 골라 이동하는 중에 전투창의 캡슐 칸을 누르면, 그 곁으로 곧바로 순간이동한다(전투 중이거나 가까운 곳에는 쓸 수 없다).");
                if (r.Material) parts.Add("강화와 승급에 쓰는 재료다. 직접 쓸 수는 없다.");
                if (r.NoSlot) parts.Add("가방 칸을 차지하지 않고 따로 보관된다.");
                Add(new ItemInfo { Id = r.Id, Name = r.Name, NoSlot = r.NoSlot, Kind = r.Material ? ItemKind.Material : ItemKind.Consumable, Grade = (r.HeroExp > 0 || r.PetExp > 0 || r.Teleport || r.Material) ? 1 : 0, Desc = string.Join(" ", parts.ToArray()) });
            }

            AddEnhanceMaterials();
        }

        /// <summary>강화/승급 재료는 표에 이름이 없어도 번호 대신 이름이 나오게 기본 항목을 둔다(표에 있으면 표가 우선).</summary>
        private void AddEnhanceMaterials()
        {
            ItemInfo[] d =
            {
                new ItemInfo { Id = 1301, Name = "강화석", Kind = ItemKind.Material, Grade = 1, MaxStack = 999, BuyPrice = 0, SellPrice = 0, Desc = "장비 강화에 쓰는 재료. 직접 쓸 수는 없다." },
                new ItemInfo { Id = 1302, Name = "고급 강화석", Kind = ItemKind.Material, Grade = 2, MaxStack = 999, BuyPrice = 0, SellPrice = 0, Desc = "높은 단계의 강화에 쓰는 재료. 직접 쓸 수는 없다." },
                new ItemInfo { Id = 1303, Name = "강화 보호권", Kind = ItemKind.Material, Grade = 2, MaxStack = 999, BuyPrice = 0, SellPrice = 0, Desc = "강화에 실패해도 강화 레벨이 내려가지 않게 한다." },
                new ItemInfo { Id = 1311, Name = "전설 조각", Kind = ItemKind.Material, Grade = 3, MaxStack = 999, BuyPrice = 0, SellPrice = 0, Desc = "전설 단계로 승급하는 데 쓰는 조각. 직접 쓸 수는 없다." },
                new ItemInfo { Id = 1312, Name = "신화 조각", Kind = ItemKind.Material, Grade = 4, MaxStack = 999, BuyPrice = 0, SellPrice = 0, Desc = "신화 단계로 승급하는 데 쓰는 조각. 직접 쓸 수는 없다." },
            };
            foreach (ItemInfo i in d) if (Get(i.Id) == null) Add(i);
        }

        /// <summary>서버 없이 화면을 확인하기 위한 가짜 아이템 목록.</summary>
        public static ItemCatalog Demo()
        {
            ItemCatalog c = new ItemCatalog();
            c.Add(new ItemInfo { Id = 1001, Name = "체력 물약", NoSlot = true, Kind = ItemKind.Consumable, Grade = 0, MaxStack = 99, BuyPrice = 50, SellPrice = 12, Desc = "마셔서 체력을 즉시 100, 이어서 5초 동안 200 회복한다." });
            c.Add(new ItemInfo { Id = 1002, Name = "마나 물약", NoSlot = true, Kind = ItemKind.Consumable, Grade = 0, MaxStack = 99, BuyPrice = 60, SellPrice = 15, Desc = "마셔서 마나를 200 회복한다." });
            c.Add(new ItemInfo { Id = 1003, Name = "고급 체력 물약", Kind = ItemKind.Consumable, Grade = 1, MaxStack = 99, BuyPrice = 260, SellPrice = 65, Desc = "체력을 즉시 400, 이어서 8초 동안 800 회복한다. 사용 후 3초 동안 방어력이 30% 오른다." });
            c.Add(new ItemInfo { Id = 1005, Name = "고급 마나 물약", Kind = ItemKind.Consumable, Grade = 1, MaxStack = 99, BuyPrice = 280, SellPrice = 70, Desc = "마나를 800 회복한다. 사용 후 5초 동안 공격력이 20% 오른다." });
            c.Add(new ItemInfo { Id = 1004, Name = "귀환 주문서", Kind = ItemKind.Consumable, Grade = 1, MaxStack = 20, BuyPrice = 300, SellPrice = 75, Desc = "사용하면 5초 뒤 마을로 돌아간다. 이동하거나 공격받으면 취소된다." });
            c.Add(new ItemInfo { Id = 2001, Name = "수련자의 검", Kind = ItemKind.Equip, Grade = 0, MaxStack = 1, BuyPrice = 800, SellPrice = 200, Desc = "공격력 +12" });
            c.Add(new ItemInfo { Id = 2002, Name = "숲 수호자의 활", Kind = ItemKind.Equip, Grade = 2, MaxStack = 1, BuyPrice = 6400, SellPrice = 1600, Desc = "공격력 +48, 치명타 확률 +3%" });
            c.Add(new ItemInfo { Id = 2003, Name = "달빛 로브", Kind = ItemKind.Equip, Grade = 3, MaxStack = 1, BuyPrice = 24000, SellPrice = 6000, Desc = "마법 공격력 +85, 마나 +120" });
            c.Add(new ItemInfo { Id = 2004, Name = "불멸의 왕관", Kind = ItemKind.Equip, Grade = 4, MaxStack = 1, BuyPrice = 0, SellPrice = 50000, Desc = "모든 능력치 +25. 착용 중 사망 시 한 번 즉시 부활한다." });
            c.Add(new ItemInfo { Id = 3001, Name = "고블린의 이빨", Kind = ItemKind.Material, Grade = 0, MaxStack = 999, BuyPrice = 0, SellPrice = 4, Desc = "고블린에게서 얻는 재료." });
            c.Add(new ItemInfo { Id = 3002, Name = "철 광석", Kind = ItemKind.Material, Grade = 0, MaxStack = 999, BuyPrice = 30, SellPrice = 8, Desc = "무기 제작에 쓰는 광석." });
            c.Add(new ItemInfo { Id = 3003, Name = "푸른 정령석", Kind = ItemKind.Material, Grade = 2, MaxStack = 99, BuyPrice = 0, SellPrice = 400, Desc = "정령의 힘이 깃든 돌. 장비 강화에 쓴다." });
            c.Add(new ItemInfo { Id = 5001, Name = "대나무", Kind = ItemKind.Etc, Grade = 0, MaxStack = 999, BuyPrice = 0, SellPrice = 1, Desc = "싱싱한 대나무. 판다 펫의 먹이로 경험치 1을 준다." });
            c.Add(new ItemInfo { Id = 5002, Name = "황금 대나무", Kind = ItemKind.Etc, Grade = 3, MaxStack = 999, BuyPrice = 0, SellPrice = 20, Desc = "금빛으로 빛나는 대나무. 판다 펫의 먹이로 경험치 5를 준다." });
            c.Add(new ItemInfo { Id = 4001, Name = "오래된 열쇠", Kind = ItemKind.Etc, Grade = 1, MaxStack = 1, BuyPrice = 0, SellPrice = 0, Desc = "어딘가의 문을 여는 열쇠." });
            return c;
        }
    }

    /// <summary>재화 보유량. 순서는 처음 넣은 순서를 지킨다(골드, 블루 다이아, 레드 다이아).</summary>
    public sealed class UiWallet
    {
        private readonly List<KeyValuePair<uint, ulong>> _list = new List<KeyValuePair<uint, ulong>>();
        public IList<KeyValuePair<uint, ulong>> List { get { return _list.AsReadOnly(); } }
        public static string Name(uint id) { return id == 1 ? "골드" : (id == 2 ? "블루 다이아" : (id == 3 ? "레드 다이아" : "재화 " + id.ToString(CultureInfo.InvariantCulture))); }

        public ulong Get(uint id) { for (int i = 0; i < _list.Count; ++i) if (_list[i].Key == id) return _list[i].Value; return 0; }
        public void Set(uint id, ulong v)
        {
            for (int i = 0; i < _list.Count; ++i) if (_list[i].Key == id) { _list[i] = new KeyValuePair<uint, ulong>(id, v); return; }
            _list.Add(new KeyValuePair<uint, ulong>(id, v));
        }
        public void Clear() { _list.Clear(); }
        public void Add(uint id, ulong v) { Set(id, Get(id) + v); }
        public bool Spend(uint id, ulong v) { ulong cur = Get(id); if (cur < v) return false; Set(id, cur - v); return true; }
    }

    /// <summary>가방 칸. 칸 위치가 있고(끌어서 옮김), 일부 칸은 잠겨 있을 수 있다(Unlocked 이후).</summary>
    public sealed class UiBag : IUiSlotSource
    {
        public readonly uint[] Id;
        public readonly uint[] Cnt;
        public int Unlocked;
        public int Step;                            // 가방 확장 단계(0 = 처음 칸 수). 서버가 알려 준 값을 SetStep 으로 반영한다
        public readonly ItemCatalog Catalog;
        public ItemKind? Filter;                    // 탭 필터: 가방 창(UiBagView)은 그 종류의 아이템만 앞에서부터 보여 준다(다른 종류는 아예 감춘다)
        public event Action Changed;
        private readonly List<KeyValuePair<uint, uint>> _potions = new List<KeyValuePair<uint, uint>>();

        /// <summary>칸을 차지하지 않는 아이템(일반 물약)의 보유 목록(아이템 번호순). 가방 칸(Id/Cnt)에는 들어가지 않는다.</summary>
        public IList<KeyValuePair<uint, uint>> Potions { get { return _potions.AsReadOnly(); } }

        public UiBag(ItemCatalog catalog, int capacity, int unlocked)
        {
            Catalog = catalog; Id = new uint[capacity]; Cnt = new uint[capacity]; Unlocked = Math.Min(unlocked, capacity);
        }

        /// <summary>확장 단계를 반영한다: 열린 칸 수(Unlocked)가 그 단계의 칸 수가 된다(칸 수 표 안에서만).</summary>
        public void SetStep(int step)
        {
            Step = BagRules.Clamp(step);
            int n = Math.Min(BagRules.SlotsAt(Step), Id.Length);
            if (n != Unlocked) { Unlocked = n; Notify(); }
        }

        /// <summary>다음 확장의 비용(재화는 BagRules.CurrencyId). 끝까지 늘렸으면 0.</summary>
        public uint NextCost { get { return BagRules.CostToNext(Step); } }

        public int SlotCount { get { return Id.Length; } }
        public int Used { get { int n = 0; for (int i = 0; i < Unlocked; ++i) if (Id[i] != 0) ++n; return n; } }
        public int Free { get { return Unlocked - Used; } }
        private void Notify() { if (Changed != null) Changed(); }

        public UiSlotView GetSlot(int i)
        {
            ItemInfo info = Id[i] != 0 ? Catalog.Get(Id[i]) : null;
            UiSlotView v = new UiSlotView { ItemId = Id[i], Count = Cnt[i], Grade = info != null ? info.Grade : 0, Locked = i >= Unlocked, Icon = UiIconKind.Item };
            return v;
        }

        public UiTooltip GetSlotTooltip(int i)
        {
            if (Id[i] == 0) return null;
            return ItemTip(Catalog.Get(Id[i]), Id[i], Cnt[i]);
        }

        public static UiTooltip ItemTip(ItemInfo info, uint id, uint count)
        {
            UiTooltip t = new UiTooltip();
            if (info == null) return t.Add("알 수 없는 아이템 (" + id + ")", UiTheme.Bad, 13);
            t.Add(info.Name, UiTheme.Grade(info.Grade), 14);
            t.Add(UiTheme.GradeName(info.Grade) + " · " + ItemInfo.KindName(info.Kind) + (count > 1 ? "   보유 " + count : ""), UiTheme.TextDim, 11);
            if (info.Desc.Length > 0) t.Add(info.Desc, UiTheme.Text, 12, true);
            if (info.SellPrice > 0) t.Add("판매가 " + info.SellPrice.ToString("N0", CultureInfo.InvariantCulture) + " 골드", UiTheme.Gold, 11);
            return t;
        }

        /// <summary>모든 칸을 비운다.</summary>
        public void Clear()
        {
            for (int i = 0; i < Id.Length; ++i) { Id[i] = 0; Cnt[i] = 0; }
            _potions.Clear();
            Notify();
        }

        /// <summary>서버가 알려 준 보유 목록(아이템 ID -> 수량)에 맞춘다. 서버는 종류별 총량만 알고 칸 위치는 모르므로,
        /// 이미 있는 칸은 제자리에 두고(수량만 고침), 없어진 것은 비우고, 새로 생긴 것(또는 한 칸에 안 들어가는 나머지)은 빈 칸에 채운다.
        /// 바뀐 것이 있을 때만 Changed 를 알린다.</summary>
        public void SyncFrom(IDictionary<uint, uint> owned)
        {
            bool changed = false;
            Dictionary<uint, ulong> left = new Dictionary<uint, ulong>();
            List<KeyValuePair<uint, uint>> pots = new List<KeyValuePair<uint, uint>>();
            foreach (KeyValuePair<uint, uint> kv in owned)
            {
                if (kv.Value == 0 || kv.Key == 0) continue;
                ItemInfo pi = Catalog.Get(kv.Key);
                if (pi != null && pi.NoSlot) pots.Add(kv);                 // 칸을 쓰지 않는 아이템은 가방 칸이 아니라 물약 줄로 간다
                else left[kv.Key] = kv.Value;
            }
            pots.Sort(delegate (KeyValuePair<uint, uint> a, KeyValuePair<uint, uint> b) { return a.Key.CompareTo(b.Key); });
            bool samePots = pots.Count == _potions.Count;
            for (int i = 0; samePots && i < pots.Count; ++i) samePots = pots[i].Key == _potions[i].Key && pots[i].Value == _potions[i].Value;
            if (!samePots) { _potions.Clear(); _potions.AddRange(pots); changed = true; }
            for (int i = 0; i < Unlocked; ++i)
            {
                if (Id[i] == 0) continue;
                ulong r;
                if (!left.TryGetValue(Id[i], out r) || r == 0) { Id[i] = 0; Cnt[i] = 0; changed = true; continue; }
                ItemInfo info = Catalog.Get(Id[i]);
                uint max = info != null ? info.MaxStack : 9999;
                uint put = (uint)Math.Min(r, (ulong)max);
                if (Cnt[i] != put) { Cnt[i] = put; changed = true; }
                left[Id[i]] = r - put;
            }
            List<uint> keys = new List<uint>(left.Keys);
            keys.Sort();
            foreach (uint id in keys)
            {
                ItemInfo info = Catalog.Get(id);
                uint max = info != null ? info.MaxStack : 9999;
                ulong r = left[id];
                for (int i = 0; i < Unlocked && r > 0; ++i)
                {
                    if (Id[i] != 0) continue;
                    uint put = (uint)Math.Min(r, (ulong)max);
                    Id[i] = id; Cnt[i] = put; r -= put; changed = true;
                }
            }
            if (changed) Notify();
        }

        public uint CountOf(uint itemId)
        {
            uint n = 0;
            for (int i = 0; i < Unlocked; ++i) if (Id[i] == itemId) n += Cnt[i];
            for (int i = 0; i < _potions.Count; ++i) if (_potions[i].Key == itemId) n += _potions[i].Value;
            return n;
        }

        /// <summary>count 개를 넣을 공간이 있는가.</summary>
        public bool CanAdd(uint itemId, uint count)
        {
            ItemInfo info = Catalog.Get(itemId);
            uint max = info != null ? info.MaxStack : 9999;
            if (info != null && info.NoSlot) return (ulong)CountOf(itemId) + count <= max;       // 칸을 쓰지 않으니 상한만 본다
            ulong room = 0;
            int free = 0;
            for (int i = 0; i < Unlocked; ++i)
            {
                if (Id[i] == itemId) room += max - Cnt[i];
                else if (Id[i] == 0) ++free;
            }
            room += (ulong)free * max;
            return room >= count;
        }

        /// <summary>전부 넣거나 아무것도 안 넣는다.</summary>
        public bool Add(uint itemId, uint count)
        {
            if (itemId == 0 || count == 0 || !CanAdd(itemId, count)) return false;
            ItemInfo info = Catalog.Get(itemId);
            uint max = info != null ? info.MaxStack : 9999;
            if (info != null && info.NoSlot)
            {
                int k = _potions.FindIndex(delegate (KeyValuePair<uint, uint> kv) { return kv.Key == itemId; });
                if (k >= 0) _potions[k] = new KeyValuePair<uint, uint>(itemId, _potions[k].Value + count);
                else { _potions.Add(new KeyValuePair<uint, uint>(itemId, count)); _potions.Sort(delegate (KeyValuePair<uint, uint> x, KeyValuePair<uint, uint> y) { return x.Key.CompareTo(y.Key); }); }
                Notify();
                return true;
            }
            for (int i = 0; i < Unlocked && count > 0; ++i)
                if (Id[i] == itemId && Cnt[i] < max) { uint put = Math.Min(count, max - Cnt[i]); Cnt[i] += put; count -= put; }
            for (int i = 0; i < Unlocked && count > 0; ++i)
                if (Id[i] == 0) { uint put = Math.Min(count, max); Id[i] = itemId; Cnt[i] = put; count -= put; }
            Notify();
            return true;
        }

        public bool Remove(int slot, uint count)
        {
            if (slot < 0 || slot >= Unlocked || Id[slot] == 0 || count == 0 || Cnt[slot] < count) return false;
            Cnt[slot] -= count;
            if (Cnt[slot] == 0) Id[slot] = 0;
            Notify();
            return true;
        }

        /// <summary>from 을 to 로 옮긴다. 빈 칸이면 이동, 같은 아이템이면 합치고(넘치면 남김), 다르면 맞바꾼다.</summary>
        public bool Move(int from, int to)
        {
            if (from == to || from < 0 || to < 0 || from >= Unlocked || to >= Unlocked || Id[from] == 0) return false;
            if (Id[to] == 0) { Id[to] = Id[from]; Cnt[to] = Cnt[from]; Id[from] = 0; Cnt[from] = 0; }
            else if (Id[to] == Id[from])
            {
                ItemInfo info = Catalog.Get(Id[from]);
                uint max = info != null ? info.MaxStack : 9999;
                uint put = Math.Min(Cnt[from], max - Cnt[to]);
                if (put == 0) { Swap(from, to); }
                else { Cnt[to] += put; Cnt[from] -= put; if (Cnt[from] == 0) Id[from] = 0; }
            }
            else Swap(from, to);
            Notify();
            return true;
        }

        private void Swap(int a, int b) { uint i = Id[a], c = Cnt[a]; Id[a] = Id[b]; Cnt[a] = Cnt[b]; Id[b] = i; Cnt[b] = c; }

        /// <summary>종류 -> 등급 높은 순 -> 번호 순으로 모으고 같은 아이템은 합친다.</summary>
        public void Sort()
        {
            Dictionary<uint, ulong> total = new Dictionary<uint, ulong>();
            for (int i = 0; i < Unlocked; ++i) if (Id[i] != 0) { ulong v; total.TryGetValue(Id[i], out v); total[Id[i]] = v + Cnt[i]; }
            List<uint> ids = new List<uint>(total.Keys);
            ids.Sort(delegate (uint a, uint b)
            {
                ItemInfo x = Catalog.Get(a), y = Catalog.Get(b);
                int kx = x != null ? (int)x.Kind : 99, ky = y != null ? (int)y.Kind : 99;
                if (kx != ky) return kx.CompareTo(ky);
                int gx = x != null ? x.Grade : 0, gy = y != null ? y.Grade : 0;
                if (gx != gy) return gy.CompareTo(gx);
                return a.CompareTo(b);
            });
            for (int i = 0; i < Id.Length; ++i) { Id[i] = 0; Cnt[i] = 0; }
            int slot = 0;
            foreach (uint id in ids)
            {
                ItemInfo info = Catalog.Get(id);
                ulong left = total[id];
                uint max = info != null ? info.MaxStack : 9999;
                while (left > 0 && slot < Unlocked) { uint put = (uint)Math.Min(left, max); Id[slot] = id; Cnt[slot] = put; left -= put; ++slot; }
            }
            Notify();
        }
    }

    // ---------------------------------------------------------------- 백엔드 인터페이스(서버가 정답)

    public interface IInventoryBackend
    {
        void Move(int from, int to);
        void Use(int slot, Action<UiResult> done);
        void Discard(int slot, uint count, Action<UiResult> done);
        void Sort();
    }

    /// <summary>칸을 차지하지 않는 아이템(물약 줄)을 아이템 번호로 쓰는 백엔드.</summary>
    public interface IItemUseBackend
    {
        void UseItem(uint itemId, Action<UiResult> done);
    }

    /// <summary>상점 상품 한 줄. ProductId 는 서버 Shop 표의 상품 ID, Count 는 한 묶음에 든 개수(Price 는 묶음 하나의 값), DailyLimit 이 0이 아니면 하루에 살 수 있는 묶음 수이고 DailyLeft 는 오늘 남은 수(모르거나 한도가 없으면 uint.MaxValue)다.</summary>
    public sealed class UiShopEntry
    {
        public uint ItemId; public uint Price; public uint CurrencyId = 1;
        public uint ProductId; public uint Count = 1; public uint DailyLimit; public uint DailyLeft = uint.MaxValue;
        public bool Limited { get { return DailyLimit != 0; } }
    }

    /// <summary>패키지 보상 한 줄. Level 이 0이면 구매 즉시 받고, 아니면 영웅이 그 레벨 이상일 때 받는다. No 는 패키지 안의 보상 번호(1~32)다.</summary>
    public sealed class UiPackageReward
    {
        public uint No, Level, Id, Count; public bool IsCurrency;      // IsCurrency 면 Id 는 재화 ID, 아니면 아이템 ID
    }

    /// <summary>패키지 상품. 캐릭터마다 한 번 산다. Owned/ClaimedMask 는 서버가 알려 주는 상태다.</summary>
    public sealed class UiPackage
    {
        public uint Id; public string Name = ""; public string Desc = ""; public uint CurrencyId = 1, Price, MinLevel;
        public readonly List<UiPackageReward> Rewards = new List<UiPackageReward>();
        public bool Owned; public uint ClaimedMask;

        public bool IsClaimed(UiPackageReward r) { return r.No >= 1 && r.No <= 32 && (ClaimedMask & (1u << (int)(r.No - 1))) != 0; }
        /// <summary>산 패키지에서 지금 받을 수 있는 보상 수(아직 안 받았고 영웅 레벨이 닿았다).</summary>
        public int Claimable(uint heroLevel) { int n = 0; if (Owned) foreach (UiPackageReward r in Rewards) if (!IsClaimed(r) && heroLevel >= r.Level) ++n; return n; }
        public int ClaimedCount { get { int n = 0; foreach (UiPackageReward r in Rewards) if (IsClaimed(r)) ++n; return n; } }
    }

    public interface IShopBackend
    {
        void Buy(int entry, uint count, Action<UiResult> done);          // entry: 상점 목록 번호(같은 물건이 재화별로 따로 있을 수 있다)
        void Sell(int bagSlot, uint count, Action<UiResult> done);
        bool CanSell { get; }                                            // 판매를 받는가(받지 않으면 판매 탭을 감춘다)
        IList<UiPackage> Packages { get; }                               // 패키지 상품(없으면 패키지 탭을 감춘다)
        uint HeroLevel { get; }                                          // 패키지 보상을 받을 수 있는지 가리는 영웅 레벨
        void BuyPackage(int index, Action<UiResult> done);
        void Claim(int index, uint no, Action<UiResult> done);           // no 0 = 지금 받을 수 있는 보상 전부
        void Refresh();                                                  // 상점 창을 열 때: 오늘 남은 구매 수와 산 패키지를 서버에서 다시 받는다
        bool Pump();                                                     // 프레임마다: 서버 응답과 상태를 반영한다. 화면을 다시 계산해야 하면 true
    }

    public sealed class UiMailItem
    {
        public bool IsCurrency; public uint Id; public uint Count;      // IsCurrency 면 Id 는 재화 ID
    }

    /// <summary>우편 상세의 보상 목록 한 줄. Kind: 0 구역 제목(Text), 1 보상(아이템/재화), 2 패키지 이름(Text). Level 이 0 보다 크면 그 레벨에 받는 보상이다.</summary>
    public sealed class UiMailRow
    {
        public const int Section = 0, Reward = 1, Package = 2;
        public int Kind; public string Text = ""; public bool IsCurrency; public uint Id, Count, Level; public string Name = "";
    }

    public sealed class UiMail
    {
        public string Message;                                          // 보낸 사람이 쓴 글(보상 목록은 빼고). null 이면 Body 를 쓴다
        public readonly List<UiMailRow> Rows = new List<UiMailRow>();   // 상세 보상 목록(비어 있으면 Items 로 만든다)
        public uint Id; public string Sender = ""; public string Title = ""; public string Body = ""; public string SentText = "";
        public int DaysLeft = 30;                                       // 남은 일수. 음수면 기한 없음
        public bool Read, Claimed;
        public bool HasPackage;                                         // 보상이 패키지다(받으면 패키지를 얻는다. 구매 즉시 보상이 없어도 받을 수 있다)
        public readonly List<UiMailItem> Items = new List<UiMailItem>();
        public bool HasItems { get { return Items.Count > 0 || HasPackage; } }
        public bool Claimable { get { return HasItems && !Claimed; } }
    }

    public interface IMailBackend
    {
        void Read(uint mailId);
        void Claim(uint mailId, Action<UiResult> done);
        void ClaimAll(Action<UiResult> done);
        void DeleteRead(Action<UiResult> done);
        void Refresh();                                                  // 우편함 창을 열 때: 서버에서 우편함을 다시 받는다
    }

    public sealed class UiMailbox
    {
        public readonly List<UiMail> Mails = new List<UiMail>();
        public event Action Changed;
        public void Notify() { if (Changed != null) Changed(); }
        public int Unread { get { int n = 0; foreach (UiMail m in Mails) if (!m.Read) ++n; return n; } }
        public int Unclaimed { get { int n = 0; foreach (UiMail m in Mails) if (m.Claimable) ++n; return n; } }
        public UiMail Find(uint id) { foreach (UiMail m in Mails) if (m.Id == id) return m; return null; }
    }

    // ---------------------------------------------------------------- 데모용 로컬 백엔드

    /// <summary>가방 확장을 요청하는 백엔드(IInventoryBackend 와 함께 구현한다). 결과는 done 으로 돌려준다. Pump 는 서버 결과를 기다리는 구현이 매 갱신 때 부른다.</summary>
    public interface IBagExpander
    {
        void Expand(Action<UiResult> done);
        void Pump();
    }

    public sealed class LocalInventoryBackend : IInventoryBackend, IBagExpander
    {
        private readonly UiBag _bag; private readonly UiWallet _wallet;
        public LocalInventoryBackend(UiBag bag, UiWallet wallet = null) { _bag = bag; _wallet = wallet; }
        public void Pump() { }
        public void Expand(Action<UiResult> done)
        {
            uint cost = _bag.NextCost;
            if (cost == 0) { done(UiResult.Fail("더 늘릴 수 없습니다")); return; }
            if (_wallet != null && !_wallet.Spend(BagRules.CurrencyId, cost)) { done(UiResult.Fail(UiWallet.Name(BagRules.CurrencyId) + "이(가) 부족합니다")); return; }
            _bag.SetStep(_bag.Step + 1);
            done(UiResult.Success("가방이 " + _bag.Unlocked + "칸이 되었습니다"));
        }
        public void Move(int from, int to) { _bag.Move(from, to); }
        public void Sort() { _bag.Sort(); }
        public void Use(int slot, Action<UiResult> done)
        {
            ItemInfo info = _bag.Id[slot] != 0 ? _bag.Catalog.Get(_bag.Id[slot]) : null;
            if (info == null) { done(UiResult.Fail("사용할 수 없는 아이템입니다")); return; }
            if (info.Kind == ItemKind.Consumable) { _bag.Remove(slot, 1); done(UiResult.Success(info.Name + "을(를) 사용했습니다")); }
            else if (info.Kind == ItemKind.Equip) done(UiResult.Success(info.Name + "을(를) 장착했습니다 (데모: 장착 칸 없음)"));
            else done(UiResult.Fail("사용할 수 없는 아이템입니다"));
        }
        public void Discard(int slot, uint count, Action<UiResult> done)
        {
            ItemInfo info = _bag.Id[slot] != 0 ? _bag.Catalog.Get(_bag.Id[slot]) : null;
            string n = info != null ? info.Name : "아이템";
            if (_bag.Remove(slot, count)) done(UiResult.Success(n + " " + count + "개를 버렸습니다")); else done(UiResult.Fail("버릴 수 없습니다"));
        }
    }

    public sealed class LocalShopBackend : IShopBackend
    {
        private readonly UiBag _bag; private readonly UiWallet _wallet; private readonly List<UiShopEntry> _entries;
        private readonly List<UiPackage> _packages = new List<UiPackage>();
        public uint Level = 12;                                           // 데모 영웅 레벨(패키지 보상 시험용)
        public LocalShopBackend(UiBag bag, UiWallet wallet, List<UiShopEntry> entries) { _bag = bag; _wallet = wallet; _entries = entries; }
        public LocalShopBackend(UiBag bag, UiWallet wallet, List<UiShopEntry> entries, IEnumerable<UiPackage> packages) : this(bag, wallet, entries) { _packages.AddRange(packages); }

        public bool CanSell { get { return true; } }
        public IList<UiPackage> Packages { get { return _packages; } }
        public uint HeroLevel { get { return Level; } }
        public void Refresh() { }
        public bool Pump() { return false; }

        public void Buy(int entry, uint count, Action<UiResult> done)
        {
            UiShopEntry e = entry >= 0 && entry < _entries.Count ? _entries[entry] : null;
            if (e == null || count == 0) { done(UiResult.Fail("판매하지 않는 물건입니다")); return; }
            if (e.Limited && e.DailyLeft != uint.MaxValue && e.DailyLeft < count) { done(UiResult.Fail("오늘 살 수 있는 수량을 넘었습니다")); return; }
            ulong cost = (ulong)e.Price * count;
            uint itemId = e.ItemId; uint items = e.Count * count;
            if (_wallet.Get(e.CurrencyId) < cost) { done(UiResult.Fail(UiWallet.Name(e.CurrencyId) + "이(가) 부족합니다")); return; }
            if (!_bag.CanAdd(itemId, items)) { done(UiResult.Fail("가방에 공간이 부족합니다")); return; }
            _wallet.Spend(e.CurrencyId, cost);
            _bag.Add(itemId, items);
            if (e.Limited && e.DailyLeft != uint.MaxValue) e.DailyLeft -= count;
            ItemInfo info = _bag.Catalog.Get(itemId);
            done(UiResult.Success((info != null ? info.Name : "아이템") + " " + items + "개를 구매했습니다"));
        }
        public void Sell(int slot, uint count, Action<UiResult> done)
        {
            if (slot < 0 || slot >= _bag.Unlocked || _bag.Id[slot] == 0 || count == 0 || _bag.Cnt[slot] < count) { done(UiResult.Fail("팔 수 없습니다")); return; }
            ItemInfo info = _bag.Catalog.Get(_bag.Id[slot]);
            if (info == null || info.SellPrice == 0) { done(UiResult.Fail("팔 수 없는 아이템입니다")); return; }
            _bag.Remove(slot, count);
            _wallet.Add(1, (ulong)info.SellPrice * count);
            done(UiResult.Success(info.Name + " " + count + "개를 판매했습니다 (+" + ((ulong)info.SellPrice * count).ToString("N0", CultureInfo.InvariantCulture) + " 골드)"));
        }

        /// <summary>보상 목록이 전부 가방에 들어가는가(같은 아이템은 합쳐 본다).</summary>
        private bool CanGrant(List<UiPackageReward> rewards)
        {
            UiBag probe = new UiBag(_bag.Catalog, _bag.SlotCount, _bag.Unlocked);
            Array.Copy(_bag.Id, probe.Id, _bag.Id.Length); Array.Copy(_bag.Cnt, probe.Cnt, _bag.Cnt.Length);
            foreach (UiPackageReward r in rewards) if (!r.IsCurrency && !probe.Add(r.Id, r.Count)) return false;
            return true;
        }

        private void Grant(UiPackage p, List<UiPackageReward> rewards)
        {
            foreach (UiPackageReward r in rewards)
            {
                if (r.IsCurrency) _wallet.Add(r.Id, r.Count); else _bag.Add(r.Id, r.Count);
                p.ClaimedMask |= 1u << (int)(r.No - 1);
            }
        }

        public void BuyPackage(int index, Action<UiResult> done)
        {
            UiPackage p = index >= 0 && index < _packages.Count ? _packages[index] : null;
            if (p == null) { done(UiResult.Fail("없는 패키지입니다")); return; }
            if (p.Owned) { done(UiResult.Fail("이미 구매한 패키지입니다")); return; }
            if (Level < p.MinLevel) { done(UiResult.Fail("레벨이 부족합니다")); return; }
            if (_wallet.Get(p.CurrencyId) < p.Price) { done(UiResult.Fail(UiWallet.Name(p.CurrencyId) + "이(가) 부족합니다")); return; }
            List<UiPackageReward> now = new List<UiPackageReward>();
            foreach (UiPackageReward r in p.Rewards) if (r.Level == 0) now.Add(r);
            if (!CanGrant(now)) { done(UiResult.Fail("가방에 공간이 부족합니다")); return; }
            _wallet.Spend(p.CurrencyId, p.Price);
            p.Owned = true;
            Grant(p, now);
            done(UiResult.Success(p.Name + "을(를) 구매했습니다"));
        }

        public void Claim(int index, uint no, Action<UiResult> done)
        {
            UiPackage p = index >= 0 && index < _packages.Count ? _packages[index] : null;
            if (p == null) { done(UiResult.Fail("없는 패키지입니다")); return; }
            if (!p.Owned) { done(UiResult.Fail("구매하지 않은 패키지입니다")); return; }
            List<UiPackageReward> todo = new List<UiPackageReward>();
            foreach (UiPackageReward r in p.Rewards)
            {
                if (no != 0 && r.No != no) continue;
                if (p.IsClaimed(r)) { if (no != 0) { done(UiResult.Fail("이미 받은 보상입니다")); return; } continue; }
                if (Level < r.Level) { if (no != 0) { done(UiResult.Fail("레벨이 부족합니다")); return; } continue; }
                todo.Add(r);
            }
            if (todo.Count == 0) { done(UiResult.Fail(no != 0 ? "받을 수 없는 보상입니다" : "지금 받을 수 있는 보상이 없습니다")); return; }
            if (!CanGrant(todo)) { done(UiResult.Fail("가방에 공간이 부족합니다")); return; }
            Grant(p, todo);
            done(UiResult.Success("보상 " + todo.Count + "개를 받았습니다"));
        }
    }

    public sealed class LocalMailBackend : IMailBackend
    {
        private readonly UiMailbox _box; private readonly UiBag _bag; private readonly UiWallet _wallet;
        public LocalMailBackend(UiMailbox box, UiBag bag, UiWallet wallet) { _box = box; _bag = bag; _wallet = wallet; }
        public void Read(uint id) { UiMail m = _box.Find(id); if (m != null && !m.Read) { m.Read = true; _box.Notify(); } }
        public void Refresh() { }

        private string TryClaim(UiMail m)
        {
            if (!m.Claimable) return null;
            // 가방 공간은 첨부 전체를 합쳐 본다(일부만 받는 일이 없게 전부 되거나 전부 안 된다).
            UiBag probe = new UiBag(_bag.Catalog, _bag.SlotCount, _bag.Unlocked);
            Array.Copy(_bag.Id, probe.Id, _bag.Id.Length); Array.Copy(_bag.Cnt, probe.Cnt, _bag.Cnt.Length);
            foreach (UiMailItem it in m.Items)
                if (!it.IsCurrency && !probe.Add(it.Id, it.Count)) return "가방에 공간이 부족합니다";
            foreach (UiMailItem it in m.Items)
            {
                if (it.IsCurrency) _wallet.Add(it.Id, it.Count); else _bag.Add(it.Id, it.Count);
            }
            m.Claimed = true; m.Read = true;
            return "";
        }

        public void Claim(uint id, Action<UiResult> done)
        {
            UiMail m = _box.Find(id);
            string r = m == null ? "우편을 찾을 수 없습니다" : TryClaim(m);
            _box.Notify();
            if (r == null) done(UiResult.Fail("받을 첨부가 없습니다")); else if (r.Length == 0) done(UiResult.Success("첨부를 받았습니다")); else done(UiResult.Fail(r));
        }

        public void ClaimAll(Action<UiResult> done)
        {
            int ok = 0; string fail = null;
            foreach (UiMail m in _box.Mails)
            {
                string r = TryClaim(m);
                if (r == null) continue;
                if (r.Length == 0) ++ok; else { fail = r; break; }
            }
            _box.Notify();
            if (ok == 0 && fail != null) done(UiResult.Fail(fail));
            else if (ok == 0) done(UiResult.Fail("받을 첨부가 없습니다"));
            else done(UiResult.Success(ok + "통의 첨부를 받았습니다" + (fail != null ? " (" + fail + ")" : "")));
        }

        public void DeleteRead(Action<UiResult> done)
        {
            int n = _box.Mails.RemoveAll(m => m.Read && !m.Claimable);
            _box.Notify();
            done(n > 0 ? UiResult.Success("읽은 우편 " + n + "통을 삭제했습니다") : UiResult.Fail("삭제할 우편이 없습니다"));
        }
    }
}
