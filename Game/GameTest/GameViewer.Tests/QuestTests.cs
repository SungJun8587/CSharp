using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Game.ZoneCommon;
using Game.ZoneCore;
using GameViewer.Core.Logic;
using GameViewer.Core.Ui;

namespace GameViewer.Tests
{
    /// <summary>퀘스트 표(Quest/QuestObjective/QuestReward): 형식과 값 검사, 연결(선행 사슬), 지도 위 위치, 경험치 배분, 키 이름과 창 ID 가 클라이언트와 맞는지.</summary>
    public static class QuestTests
    {
        /// <summary>서버의 진짜 GameData(시험용 fixture 에는 퀘스트 표가 없다)를 실행 위치에서 위로 올라가며 찾는다. 없으면 null.</summary>
        static string RealDir()
        {
            for (string d = AppDomain.CurrentDomain.BaseDirectory; d != null; d = Path.GetDirectoryName(d))
            {
                string c = Path.Combine(d, "GameData");
                if (File.Exists(Path.Combine(c, "Quest.json"))) return c;
            }
            return null;
        }

        static List<JsonElement> Rows(string dir, string file)
        {
            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, file))))
            {
                List<JsonElement> list = new List<JsonElement>();
                foreach (JsonProperty p in doc.RootElement.EnumerateObject())
                    foreach (JsonElement e in p.Value.EnumerateArray()) list.Add(e.Clone());
                return list;
            }
        }

        static HashSet<uint> Ids(string dir, string file, string key)
        {
            HashSet<uint> s = new HashSet<uint>();
            foreach (JsonElement e in Rows(dir, file)) s.Add(e.GetProperty(key).GetUInt32());
            return s;
        }

        sealed class World
        {
            public QuestData Data; public QuestRefs Refs; public CurrencyData Currencies = new CurrencyData(); public ConsumableData Consumables = new ConsumableData();
            public string Dir; public List<JsonElement> Spawns, Npcs, Levels;
        }

        static World Load()
        {
            string dir = RealDir();
            if (dir == null) { Console.WriteLine("  (skip: GameData/Quest.json not found above the test folder)"); return null; }
            World w = new World { Dir = dir };
            foreach (JsonElement e in Rows(dir, "Currency.json"))
                w.Currencies.AddCurrency(new CurrencyData.Currency { Id = e.GetProperty("Id").GetUInt32(), Name = e.GetProperty("Name").GetString(), MaxAmount = e.GetProperty("MaxAmount").GetUInt32(), Paid = e.TryGetProperty("Paid", out JsonElement p) && p.GetBoolean() });
            foreach (JsonElement e in Rows(dir, "Consumable.json"))
                w.Consumables.Add(new ConsumableTemplate { ItemId = e.GetProperty("Id").GetUInt32(), Name = e.GetProperty("Name").GetString(), HeroExp = e.TryGetProperty("HeroExp", out JsonElement h) ? h.GetUInt32() : 0u });
            HashSet<uint> items = Ids(dir, "Consumable.json", "Id"); items.UnionWith(Ids(dir, "DropGroup.json", "RefId")); items.UnionWith(Ids(dir, "PetFood.json", "ItemId"));
            HashSet<uint> monsters = Ids(dir, "Monster.json", "Id"), skills = Ids(dir, "Skill.json", "Id"), npcs = Ids(dir, "Npc.json", "Id"), zones = Ids(dir, "ZoneRule.json", "ZoneId");
            uint maxRank = 0; foreach (uint r in Ids(dir, "Rank.json", "Rank")) maxRank = Math.Max(maxRank, r);
            w.Levels = Rows(dir, "Level.json"); w.Spawns = Rows(dir, "Spawn.json"); w.Npcs = Rows(dir, "Npc.json");
            w.Refs = new QuestRefs { HasMonster = monsters.Contains, HasSkill = skills.Contains, HasNpc = npcs.Contains, HasItem = items.Contains, HasZone = zones.Contains, MaxLevel = (uint)w.Levels.Count, MaxRank = maxRank, MaxPetTier = (uint)Rows(dir, "PetTier.json").Count };
            string err;
            T.Check(QuestData.TryParse(File.ReadAllText(Path.Combine(dir, "Quest.json")), File.ReadAllText(Path.Combine(dir, "QuestObjective.json")), File.ReadAllText(Path.Combine(dir, "QuestReward.json")), out w.Data, out err), "quest tables parse: " + err);
            return w;
        }

        public static void RealTables()
        {
            World w = Load(); if (w == null) return;
            string err;
            T.Check(w.Data.Validate(w.Refs, w.Currencies, w.Consumables, 99, out err), "quest tables validate: " + err);
            T.Check(w.Data.Count >= 20, "quest count");
            int tut = 0, main = 0, side = 0, daily = 0;
            foreach (uint id in w.Data.Ids) { QuestData.Quest q = w.Data.Find(id); if (q.Category == QuestData.CategoryTutorial) ++tut; else if (q.Category == QuestData.CategoryMain) ++main; else if (q.Category == QuestData.CategorySide) ++side; else ++daily; }
            T.Eq(13, tut, "tutorial quests"); T.Eq(15, main, "main quests"); T.Eq(31, side, "side quests"); T.Eq(4, daily, "daily quests");
        }

        public static void RedDiamondRewards()
        {
            World w = Load(); if (w == null) return;
            const uint RedDiamond = 3, Cap = 50;
            uint total = 0; int quests = 0;
            foreach (uint id in w.Data.Ids)
            {
                QuestData.Quest q = w.Data.Find(id); bool any = false;
                foreach (QuestData.Reward r in q.Rewards)
                {
                    if (!r.IsCurrency || r.CurrencyId != RedDiamond) continue;
                    T.Check(r.Count > 0 && r.Count <= Cap, "quest " + id + " pays at most " + Cap + " red diamonds in one go");
                    total += r.Count; any = true;
                }
                if (any) ++quests;
            }
            T.Check(quests >= 10 && total > 0, "red diamonds are spread over several quests");
            // 죽봉(NPC 6)의 서브 퀘스트: 두 번째 땅에 닿은 뒤 381 -> 382 -> 383 한 줄이다.
            T.Eq(108u, w.Data.Find(381).PrereqId, "bamboo keeper chain starts after reaching zone 2");
            T.Eq(381u, w.Data.Find(382).PrereqId, "bamboo keeper step 2");
            T.Eq(382u, w.Data.Find(383).PrereqId, "bamboo keeper step 3");
            T.Eq(108u, w.Data.Find(391).PrereqId, "panda keeper chain starts after reaching zone 2");
            T.Eq(391u, w.Data.Find(392).PrereqId, "panda keeper step 2");
            for (uint id = 391; id <= 392; ++id) T.Check(w.Data.Find(id).GiverNpcId == 8 && w.Data.Find(id).TurnInNpcId == 0 && w.Data.Find(id).AutoComplete, "quest " + id + " is given at NPC 8 and completes by itself");
            for (uint id = 381; id <= 383; ++id) T.Check(w.Data.Find(id).GiverNpcId == 6 && w.Data.Find(id).TurnInNpcId == 0 && w.Data.Find(id).AutoComplete, "quest " + id + " is given at NPC 6 and completes by itself");
        }

        public static void Chains()
        {
            World w = Load(); if (w == null) return;
            // 튜토리얼은 1 -> 2 -> ... -> 13 한 줄이다(선행 = 바로 앞).
            for (uint id = 1; id <= 13; ++id)
            {
                QuestData.Quest q = w.Data.Find(id);
                T.Check(q != null && q.Category == QuestData.CategoryTutorial && q.PrereqId == (id == 1 ? 0u : id - 1) && q.AutoStart && q.AutoComplete && q.Skippable, "tutorial step " + id);
            }
            // 본편은 튜토리얼 끝(13) 다음에 101 -> ... -> 108, 이어서 2장 111 -> ... -> 117 한 줄이다.
            T.Eq(13u, w.Data.Find(101).PrereqId, "main starts after the tutorial");
            for (uint id = 102; id <= 108; ++id) T.Eq(id - 1, w.Data.Find(id).PrereqId, "main step " + id);
            T.Eq(108u, w.Data.Find(111).PrereqId, "chapter 2 follows chapter 1");
            for (uint id = 112; id <= 117; ++id) T.Eq(id - 1, w.Data.Find(id).PrereqId, "main step " + id);
            // 모든 퀘스트가 시작점에서 선행 사슬로 닿는다(고아가 없다).
            HashSet<uint> seen = new HashSet<uint>(); Queue<uint> open = new Queue<uint>();
            foreach (QuestData.Quest r in w.Data.Roots()) { seen.Add(r.Id); open.Enqueue(r.Id); }
            while (open.Count > 0) foreach (QuestData.Quest n in w.Data.After(open.Dequeue())) if (seen.Add(n.Id)) open.Enqueue(n.Id);
            T.Eq(w.Data.Count, seen.Count, "every quest is reachable from a root");
            // 일일은 선행 없이 저절로 시작하고, 목표를 채우면 NPC 를 거치지 않고 바로 완료(보상)된다.
            foreach (uint id in w.Data.Ids) { QuestData.Quest q = w.Data.Find(id); if (q.Daily) T.Check(q.PrereqId == 0 && q.GiverNpcId == 0 && q.AutoStart && q.TurnInNpcId == 0 && q.AutoComplete, "daily quest " + id); }
        }

        public static void ClientNames()
        {
            // 도움말의 {Key:동작} 이름은 키 설정 동작 이름과 같고, OpenWindow 의 창 ID 는 클라이언트 창 ID 와 같다.
            List<string> a = new List<string>(Enum.GetNames(typeof(BindAction)));
            T.Eq(a.Count, QuestData.KeyActions.Length, "key action count");
            foreach (string n in QuestData.KeyActions) T.Check(a.Contains(n), "key action " + n);
            HashSet<string> win = new HashSet<string> { InventoryWindow.WindowId, SkillBookWindow.WindowId, PetWindow.WindowId, HeroWindow.WindowId, MailWindow.WindowId, ShopWindow.WindowId, PowerWindow.WindowId };
            T.Eq(win.Count, QuestData.Windows.Length, "window count");
            foreach (string n in QuestData.Windows) T.Check(win.Contains(n), "window " + n);
            T.Eq("Q 키", QuestData.ExpandKeys("{Key:BasicAttack} 키", k => k == "BasicAttack" ? "Q" : null), "expand known key");
            T.Eq("{Key:Nope} 와 R", QuestData.ExpandKeys("{Key:Nope} 와 {Key:PotionHp}", k => k == "PotionHp" ? "R" : null), "unknown key stays");
            T.Eq("그대로", QuestData.ExpandKeys("그대로", k => "X"), "no placeholder");
        }

        public static void WorldPlaces()
        {
            World w = Load(); if (w == null) return;
            Game.ZoneCore.BlockMap map;
            T.Check(BlockMapFile.Load(Path.Combine(w.Dir, "Block.json"), 1, 0f, 0f, 1000f, 1000f, 1.0f, out map) && map != null, "block map loads");
            if (map == null) return;
            Vec2 spawn = new Vec2(100f, 100f);
            foreach (uint id in w.Data.Ids)
                foreach (QuestData.Objective o in w.Data.Find(id).Objectives)
                {
                    if (!o.HasPlace || o.ZoneId != 1) continue;
                    string at = "quest " + id + " objective " + o.No;
                    T.Check(!map.IsBlocked(new Vec2(o.X, o.Y)), at + " place is walkable");
                    List<Vec2> path = new List<Vec2>();
                    T.Check(map.FindPath(spawn, new Vec2(o.X, o.Y), path), at + " place is reachable from the start");
                    if (o.Kind == QuestData.Kind.Kill && o.TargetId != 0)                                  // 사냥 안내 지점은 그 몬스터의 서식지다
                    {
                        bool near = false;
                        foreach (JsonElement s in w.Spawns)
                        {
                            if (s.GetProperty("ZoneId").GetUInt32() != o.ZoneId || s.GetProperty("MonsterId").GetUInt32() != o.TargetId) continue;
                            float dx = s.GetProperty("X").GetSingle() - o.X, dy = s.GetProperty("Y").GetSingle() - o.Y;
                            if (Math.Sqrt(dx * dx + dy * dy) <= 1.0) near = true;
                        }
                        T.Check(near, at + " guide point is the monster's spawn");
                    }
                }
            // 지역 이름 목표는 존 1 지도에 있는 지역이다.
            string err;
            string mapPath = Path.Combine(w.Dir, "Maps", "zone1.map.json");
            Game.MapCore.MapFile mf = Game.MapCore.MapIo.Load(mapPath, out err);
            T.Check(mf != null, "zone 1 map loads " + err);
            if (mf != null)
                foreach (uint id in w.Data.Ids)
                    foreach (QuestData.Objective o in w.Data.Find(id).Objectives)
                        if (o.Kind == QuestData.Kind.EnterRegion)
                        {
                            Game.MapCore.MapRegion r = mf.Regions.Find(x => x.Name == o.Target);
                            T.Check(r != null && r.Contains(o.X, o.Y), "quest " + id + " region '" + o.Target + "' exists and holds the guide point");
                        }
            // NPC 목표/받는 곳/완료하는 곳은 그 NPC 가 있는 존에서만 의미가 있으니 NPC 표와 존이 어긋나지 않는지 본다(존 1의 NPC 만 튜토리얼에 쓴다).
            foreach (uint id in w.Data.Ids)
            {
                QuestData.Quest q = w.Data.Find(id);
                if (q.Category != QuestData.CategoryTutorial) continue;
                foreach (QuestData.Objective o in q.Objectives)
                    if (o.Kind == QuestData.Kind.TalkNpc)
                        foreach (JsonElement n in w.Npcs) if (n.GetProperty("Id").GetUInt32() == o.TargetId) T.Eq(1u, n.GetProperty("ZoneId").GetUInt32(), "tutorial npc " + o.TargetId + " is in zone 1");
            }
        }

        public static void Economy()
        {
            World w = Load(); if (w == null) return;
            // 튜토리얼(1~13)이 주는 영웅 경험치(직접 + 영웅 경험치 물약)와, 레벨 5가 되는 데 필요한 누적 경험치를 비교한다.
            // 모자라는 만큼(사냥으로 채울 몫)은 250 이하이고, 넘쳐서 레벨 6이 되는 일은 없다.
            long given = 0;
            for (uint id = 1; id <= 13; ++id)
                foreach (QuestData.Reward r in w.Data.Find(id).Rewards)
                {
                    if (r.HeroExp) given += r.Count;
                    else if (r.IsItem) { ConsumableTemplate c = w.Consumables.Find(r.ItemId); given += (long)c.HeroExp * r.Count; }
                }
            long need5 = 0, need6 = 0;
            for (int i = 0; i < 5; ++i) { long e = w.Levels[i].GetProperty("ExpToNext").GetUInt32(); if (i < 4) need5 += e; need6 += e; }
            T.Check(need5 - given <= 250, "tutorial exp is within 250 of level 5 (given " + given + ", need " + need5 + ")");
            T.Check(given < need6, "tutorial exp does not reach level 6 by itself");
            // 일일 보상은 같은 레벨대 본편 보상보다 작다(성장은 본편이 주도).
            long daily = 0, main = 0;
            foreach (uint id in w.Data.Ids)
                foreach (QuestData.Reward r in w.Data.Find(id).Rewards)
                    if (r.HeroExp) { if (w.Data.Find(id).Daily) daily += r.Count; else if (w.Data.Find(id).Category == QuestData.CategoryMain) main += r.Count; }
            T.Check(daily > 0 && daily < main, "daily exp is smaller than the main story exp");
        }

        // ------------------------------------------------------------------ 진행 엔진(QuestBook)

        const string EQ = "{\"Quest\":[" +
            "{\"Id\":1,\"Category\":\"Tutorial\",\"Name\":\"a\",\"Summary\":\"a\",\"Skippable\":true}," +
            "{\"Id\":2,\"Category\":\"Main\",\"Name\":\"b\",\"Summary\":\"b\",\"MinLevel\":2,\"PrereqId\":1,\"GiverNpcId\":5,\"TurnInNpcId\":5}," +
            "{\"Id\":3,\"Category\":\"Side\",\"Name\":\"c\",\"Summary\":\"c\",\"GiverNpcId\":5,\"TurnInNpcId\":5}," +
            "{\"Id\":4,\"Category\":\"Daily\",\"Name\":\"d\",\"Summary\":\"d\",\"GiverNpcId\":5,\"TurnInNpcId\":5,\"Repeat\":\"Daily\"}," +
            "{\"Id\":5,\"Category\":\"Main\",\"Name\":\"e\",\"Summary\":\"e\",\"PrereqId\":2}," +
            "{\"Id\":6,\"Category\":\"Side\",\"Name\":\"f\",\"Summary\":\"f\",\"GiverNpcId\":5,\"TurnInNpcId\":5}]}";
        const string EO = "{\"QuestObjective\":[" +
            "{\"QuestId\":1,\"No\":1,\"Kind\":\"Kill\",\"Count\":2,\"Text\":\"k\"}," +
            "{\"QuestId\":2,\"No\":1,\"Kind\":\"ReachLevel\",\"Count\":3,\"Text\":\"l\"}," +
            "{\"QuestId\":3,\"No\":1,\"Kind\":\"TalkNpc\",\"TargetId\":7,\"Text\":\"t\"}," +
            "{\"QuestId\":3,\"No\":2,\"Kind\":\"OpenWindow\",\"Target\":\"pet\",\"Text\":\"w\"}," +
            "{\"QuestId\":4,\"No\":1,\"Kind\":\"Kill\",\"TargetId\":9,\"Text\":\"k\"}," +
            "{\"QuestId\":5,\"No\":1,\"Kind\":\"WearEquip\",\"TargetId\":2,\"Count\":1,\"Text\":\"e\"}," +
            "{\"QuestId\":6,\"No\":1,\"Kind\":\"Reach\",\"Text\":\"r\",\"ZoneId\":1,\"X\":10.0,\"Y\":10.0,\"Radius\":5.0}]}";
        const string ER = "{\"QuestReward\":[{\"QuestId\":1,\"No\":1,\"CurrencyId\":1,\"Count\":10}]}";

        static QuestData EngineData()
        {
            QuestData d; string err;
            T.Check(QuestData.TryParse(EQ, EO, ER, out d, out err), "engine tables parse: " + err);
            return d;
        }

        public static void Engine()
        {
            QuestData d = EngineData();
            QuestSnapshot snap = new QuestSnapshot { Level = 1 };
            QuestBook b = new QuestBook();
            List<uint> started = new List<uint>();

            // 자동 시작은 선행/레벨이 맞는 NPC 없는 퀘스트만(1). 2~6 은 NPC 가 준다.
            T.Eq(1, b.AutoStart(d, 1, 100, snap, started), "one auto start");
            T.Eq(1, started.Count, "started id list"); T.Eq(1u, started[0], "started id");
            // 세기: 대상 0 = 아무 몬스터, 목표 수량에서 멈춘다. 바뀐 줄만 기록한다.
            b.Count(QuestData.Kind.Kill, 77);
            T.Eq(1, b.Changes.Count, "one change"); T.Eq(1, (int)b.Find(1).Value[0], "kill 1/2");
            b.Count(QuestData.Kind.Kill, 77);
            T.Eq(1, b.Changes.Count, "consecutive rises of one goal are one change"); T.Eq(2, (int)b.Changes[0].Value, "the change keeps the last value");
            b.ClearChanges(); b.Count(QuestData.Kind.Kill, 77, 5);
            T.Eq(2, (int)b.Find(1).Value[0], "kill count stops at the goal"); T.Eq(0, b.Changes.Count, "no change once the goal is full");
            List<uint> fin = new List<uint>(); b.Finished(fin); T.Eq(1, fin.Count, "finished list");
            T.Eq(QuestBook.Result.Ok, b.Complete(d, 1, 100), "complete 1"); T.Check(b.IsDone(d.Find(1), 100) && b.Find(1) == null, "1 is done and no longer active");
            T.Eq(QuestBook.Result.NotActive, b.Complete(d, 1, 100), "complete twice");

            // 받기 조건: 레벨, 선행, 중복.
            T.Eq(QuestBook.Result.LevelLow, b.Accept(d, 2, 1, 100, snap), "level low");
            T.Eq(QuestBook.Result.PrereqMissing, b.Accept(d, 5, 9, 100, snap), "prereq missing");
            T.Eq(QuestBook.Result.Ok, b.Accept(d, 2, 2, 100, snap), "accept 2");
            T.Eq(QuestBook.Result.AlreadyActive, b.Accept(d, 2, 2, 100, snap), "accept twice");
            T.Eq(QuestBook.Result.Unknown, b.Accept(d, 99, 2, 100, snap), "unknown quest");
            // 상태 목표는 지금 모습으로 채워진다(단조 증가).
            snap.Level = 3; b.Sync(snap);
            T.Eq(QuestBook.Result.Ok, b.Complete(d, 2, 100), "complete 2 after level 3");
            T.Eq(QuestBook.Result.AlreadyDone, b.Accept(d, 2, 3, 100, snap), "done quest cannot be taken again");
            snap.Level = 2; b.Sync(snap);
            // 5 는 선행(2)이 끝나 자동 시작한다. 장비 단계 2 이상을 1부위 입어야 한다.
            started.Clear(); T.Eq(1, b.AutoStart(d, 3, 100, snap, started), "5 auto starts"); T.Eq(5u, started[0], "started 5");
            snap.EquipTiers[0] = 1; b.Sync(snap); T.Eq(0, (int)b.Find(5).Value[0], "tier 1 does not count");
            snap.EquipTiers[0] = 2; b.Sync(snap); T.Check(QuestBook.IsFinished(d.Find(5), b.Find(5)), "tier 2 counts");
            // 본편은 포기할 수 없다.
            T.Eq(QuestBook.Result.NotAllowed, b.Abandon(d, 5), "main cannot be abandoned");

            // 목표가 둘인 서브: 대화 대상이 다르면 안 채워지고, 창은 이름으로 채운다. 포기하면 처음부터 다시 받는다.
            T.Eq(QuestBook.Result.Ok, b.Accept(d, 3, 3, 100, snap), "accept 3");
            b.Count(QuestData.Kind.TalkNpc, 8); T.Eq(0, (int)b.Find(3).Value[0], "talk to the wrong npc");
            b.Count(QuestData.Kind.TalkNpc, 7); T.Eq(1, (int)b.Find(3).Value[0], "talk to the npc");
            T.Check(!QuestBook.IsFinished(d.Find(3), b.Find(3)), "one goal is not enough");
            b.OpenWindow("inventory"); T.Check(!QuestBook.IsFinished(d.Find(3), b.Find(3)), "another window does not count");
            b.OpenWindow("pet"); T.Check(QuestBook.IsFinished(d.Find(3), b.Find(3)), "both goals fill it");
            T.Eq(QuestBook.Result.Ok, b.Abandon(d, 3), "abandon a side quest"); T.Check(b.Find(3) == null && !b.Done.ContainsKey(3), "abandon returns to before accept");
            T.Eq(QuestBook.Result.Ok, b.Accept(d, 3, 3, 100, snap), "accept again"); T.Eq(0, (int)b.Find(3).Value[0], "progress restarts");

            // 위치 목표: 다른 존이거나 원 밖이면 안 채운다.
            T.Eq(QuestBook.Result.Ok, b.Accept(d, 6, 3, 100, snap), "accept 6");
            T.Check(b.WantsPosition(1) && !b.WantsPosition(2), "wants position (only in its own zone)");
            b.Position(2, 10f, 10f); b.Position(1, 30f, 30f); T.Eq(0, (int)b.Find(6).Value[0], "outside the circle / other zone");
            b.Position(1, 12f, 11f); T.Check(QuestBook.IsFinished(d.Find(6), b.Find(6)), "inside the circle"); T.Check(!b.WantsPosition(1), "no position goals left");

            // 일일: 날이 바뀌면 진행과 완료 기록이 사라지고 다시 받을 수 있다.
            T.Eq(QuestBook.Result.Ok, b.Accept(d, 4, 3, 100, snap), "accept daily");
            b.Count(QuestData.Kind.Kill, 9); T.Eq(QuestBook.Result.Ok, b.Complete(d, 4, 100), "complete daily");
            T.Eq(QuestBook.Result.AlreadyDone, b.Accept(d, 4, 3, 100, snap), "daily is done today");
            T.Eq(0, b.Rollover(d, 100), "same day changes nothing");
            T.Eq(1, b.Rollover(d, 101), "new day clears the daily record (counts it)");
            T.Eq(QuestBook.Result.Ok, b.Accept(d, 4, 3, 101, snap), "daily again the next day");
            T.Check(b.Rollover(d, 102) == 1 && b.Find(4) == null, "an unfinished daily expires too");

            // 건너뛰기: 건너뛸 수 있는 것만, 보상 없이 완료 처리. 한 번 하면 더 없다.
            QuestBook s = new QuestBook();
            T.Eq(1, s.SkipTutorial(d, 100), "skip tutorial"); T.Check(s.Done.ContainsKey(1), "skipped quest is done"); T.Eq(0, s.SkipTutorial(d, 100), "nothing left to skip");

            // 되살리기: 표에 없는 것, 중복, 지난 날의 일일을 버리고 진행은 목표 수량으로 줄인다.
            QuestBook r = new QuestBook();
            r.Restore(d, 100,
                new[] { (3u, 100u, new ushort[] { 9, 9, 0, 0, 0, 0, 0, 0 }), (99u, 100u, new ushort[8]), (4u, 99u, new ushort[8]), (3u, 100u, new ushort[8]) },
                new[] { (1u, 100u), (99u, 100u) });
            T.Eq(1, r.Active.Count, "restored active"); T.Eq(1, (int)r.Find(3).Value[0], "progress clamped to the goal"); T.Eq(1, r.Done.Count, "restored done");
        }

        public static void Wire()
        {
            PlayerState st = new PlayerState { CharId = 7, HeroId = 1, Level = 5 };
            QuestRecord a = new QuestRecord(3, 20000); a.Progress[0] = 4; a.Progress[7] = 9; st.Quests.Add(a);
            st.Quests.Add(new QuestRecord(101, 20001));
            st.QuestsDone.Add(new QuestDoneRecord(1, 19990)); st.QuestsDone.Add(new QuestDoneRecord(128, 20000));
            byte[] buf = new byte[ZoneStateSave.PacketSize];
            T.Eq(buf.Length, new ZoneStateSave { State = st }.Write(buf), "state size");
            T.Check(ZoneStateSave.TryRead(buf, out ZoneStateSave back), "state reads back");
            T.Eq(2, back.State.Quests.Count, "active count"); T.Eq((ushort)3, back.State.Quests[0].QuestId, "active id"); T.Eq((ushort)20000, back.State.Quests[0].Day, "active day");
            T.Eq((ushort)4, back.State.Quests[0].Progress[0], "progress 0"); T.Eq((ushort)9, back.State.Quests[0].Progress[7], "progress 7");
            T.Eq(2, back.State.QuestsDone.Count, "done count"); T.Eq((ushort)128, back.State.QuestsDone[1].QuestId, "done id"); T.Eq((ushort)20000, back.State.QuestsDone[1].Day, "done day");
            T.Eq(5u, back.State.Level, "other fields survive");
            // 한도를 넘는 개수는 읽기에서 거절한다.
            byte[] bad = (byte[])buf.Clone();
            T.Check(ZoneStateSave.TryRead(bad, out _), "baseline reads");
            int at = bad.Length - PlayerState.GrowthBlockSize - PlayerState.EnhanceBlockSize - PlayerState.AttendanceBlockSize - PlayerState.QuestBlockSize; bad[at] = (byte)(PlayerState.MaxQuestActive + 1);
            T.Check(!ZoneStateSave.TryRead(bad, out _), "too many active quests are rejected");
            // 퀘스트 블록은 출석 블록 바로 앞이고, 둘이 상태 패킷 맨 끝이다.
            T.Eq(PlayerState.QuestBlockSize, 4 + 16 * 20 + 128 * 4, "quest block size");
        }

        public static void Packets()
        {
            byte[] b = new byte[ZcQuestReq.Size];
            new ZcQuestReq { Op = (byte)QuestOp.Accept, QuestId = 12, Arg = 34 }.Write(b);
            T.Check(ZcQuestReq.TryRead(b, out ZcQuestReq q) && q.Op == (byte)QuestOp.Accept && q.QuestId == 12 && q.Arg == 34, "req round trip");
            T.Check(!ZcQuestReq.TryRead(new byte[ZcQuestReq.Size - 1], out _), "short req");
            byte[] r = new byte[ZcQuestRes.Size];
            new ZcQuestRes { Op = (byte)QuestOp.Completed, Result = (byte)QuestResult.BagFull, QuestId = 9, Extra = 1 }.Write(r);
            T.Check(ZcQuestRes.TryRead(r, out ZcQuestRes rr) && rr.Result == (byte)QuestResult.BagFull && rr.QuestId == 9 && rr.Extra == 1, "res round trip");
            ZcQuestNotify n = ZcQuestNotify.Create(); n.ActiveCount = 2; n.ActiveIds[0] = 5; n.ActiveIds[1] = 6; n.Progress[1][2] = 77; n.DoneCount = 1; n.DoneIds[0] = 3;
            byte[] nb = new byte[ZcQuestNotify.Size]; n.Write(nb);
            T.Check(ZcQuestNotify.TryRead(nb, out ZcQuestNotify nn) && nn.ActiveCount == 2 && nn.ActiveIds[1] == 6 && nn.Progress[1][2] == 77 && nn.DoneCount == 1 && nn.DoneIds[0] == 3, "notify round trip");
            T.Eq(584, ZcQuestNotify.Size, "notify size is fixed");
            T.Eq(2085, (int)QuestPacketType.Req, "req type"); T.Eq(2088, (int)QuestPacketType.Progress, "progress type");
            // QuestBook 의 결과 번호는 패킷의 결과 번호와 같은 자리를 쓴다(서버가 그대로 옮긴다).
            foreach (QuestBook.Result v in Enum.GetValues(typeof(QuestBook.Result))) T.Eq(v.ToString(), ((QuestResult)(byte)v).ToString(), "result " + v);
        }

        public static void Constants()
        {
            // 퀘스트 표의 한도는 저장/패킷의 한도와 같다(서버의 장비/장신구 한도와는 BattleZone.Quest.cs 가 컴파일 때 맞춘다).
            T.Eq(QuestData.EquipSlots, PlayerState.EquipSlots, "equip slots");
            T.Eq(QuestData.MaxQuests, PlayerState.MaxQuestDone, "done record count = quest count"); T.Eq(QuestData.MaxActive, PlayerState.MaxQuestActive, "active record count"); T.Eq(QuestData.MaxObjectives, PlayerState.MaxQuestObjectives, "objective count");
            T.Eq(QuestBook.MaxDone, QuestData.MaxQuests, "book done limit");
        }

        const string Q1 = "{\"Quest\":[{\"Id\":1,\"Category\":\"Tutorial\",\"Name\":\"가\",\"Summary\":\"나\",\"Skippable\":true}]}";
        const string O1 = "{\"QuestObjective\":[{\"QuestId\":1,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"pet\",\"Text\":\"창\"}]}";
        const string R1 = "{\"QuestReward\":[{\"QuestId\":1,\"No\":1,\"CurrencyId\":1,\"Count\":10}]}";

        static CurrencyData Gold() { CurrencyData c = new CurrencyData(); c.AddCurrency(new CurrencyData.Currency { Id = 1, Name = "골드", MaxAmount = 1000 }); return c; }

        static string Check(string q, string o, string r)
        {
            QuestData d; string err;
            if (!QuestData.TryParse(q, o, r, out d, out err)) return "parse: " + err;
            return d.Validate(new QuestRefs { MaxLevel = 50 }, Gold(), new ConsumableData(), 99, out err) ? "" : err;
        }

        public static void Indexes()
        {
            // 열리자마자 시작하는 퀘스트 색인과 아이템 보상 합계(표에서 한 번 만든다).
            string q = "{\"Quest\":[{\"Id\":1,\"Category\":\"Tutorial\",\"Name\":\"가\",\"Summary\":\"나\"},{\"Id\":2,\"Category\":\"Side\",\"Name\":\"가\",\"Summary\":\"나\",\"GiverNpcId\":7},{\"Id\":3,\"Category\":\"Tutorial\",\"Name\":\"가\",\"Summary\":\"나\",\"PrereqId\":1}]}";
            string o = "{\"QuestObjective\":[{\"QuestId\":1,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"pet\",\"Text\":\"창\"},{\"QuestId\":2,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"pet\",\"Text\":\"창\"},{\"QuestId\":3,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"pet\",\"Text\":\"창\"}]}";
            string r = "{\"QuestReward\":[{\"QuestId\":2,\"No\":1,\"ItemId\":5,\"Count\":2},{\"QuestId\":2,\"No\":2,\"CurrencyId\":1,\"Count\":3},{\"QuestId\":2,\"No\":3,\"ItemId\":5,\"Count\":4},{\"QuestId\":2,\"No\":4,\"ItemId\":6,\"Count\":1}]}";
            QuestData d; string err;
            T.Check(QuestData.TryParse(q, o, r, out d, out err), "parse " + err);
            T.Eq(2, d.AutoStartIds.Count, "auto start ids"); T.Eq(1u, d.AutoStartIds[0], "auto start order"); T.Eq(3u, d.AutoStartIds[1], "auto start order 2");
            T.Check(ReferenceEquals(d.AutoStartIds, d.AutoStartIds), "the index is built once");
            QuestData.Quest side = d.Find(2);
            T.Eq(2, side.ItemRewards.Count, "same items are merged");
            T.Eq(5u, side.ItemRewards[0].Key, "first item"); T.Eq(6u, side.ItemRewards[0].Value, "2 + 4 of the same item"); T.Eq(6u, side.ItemRewards[1].Key, "second item");
            T.Eq(0, d.Find(1).ItemRewards.Count, "no item rewards");
            QuestData.Quest extra = new QuestData.Quest { Id = 9, Category = "Tutorial" };
            d.Add(extra); T.Eq(3, d.AutoStartIds.Count, "adding a quest rebuilds the index");
        }

        public static void Rejects()
        {
            T.Eq("", Check(Q1, O1, R1), "a minimal quest is valid");
            T.Check(Check(Q1.Replace("Tutorial", "Epic"), O1, R1).Contains("category"), "unknown category");
            T.Check(Check(Q1, O1.Replace("OpenWindow", "Dance"), R1).StartsWith("parse"), "unknown kind");
            T.Check(Check(Q1, O1.Replace("\"pet\"", "\"nowhere\""), R1).Contains("window"), "unknown window");
            T.Check(Check(Q1, O1.Replace("\"Text\"", "\"Count\":3,\"Text\""), R1).Contains("count must be 1"), "an OpenWindow goal counts once");
            T.Check(Check(Q1, O1.Replace("\"No\":1", "\"No\":2"), R1).Contains("numbers"), "objective numbering gap");
            T.Check(Check(Q1, O1, R1.Replace("\"CurrencyId\":1", "\"CurrencyId\":1,\"HeroExp\":true")).Contains("exactly one"), "two reward kinds");
            T.Check(Check(Q1, O1, R1.Replace("\"CurrencyId\":1,", "")).Contains("exactly one"), "no reward kind");
            T.Check(Check(Q1, O1, R1.Replace("10", "5000")).Contains("cap"), "reward above the currency cap");
            T.Check(Check(Q1, O1.Replace("\"Text\":\"창\"", "\"Text\":\"창\",\"Tip\":\"{Key:Fly} 키\""), R1).Contains("Key"), "unknown key action in a tip");
            T.Check(Check(Q1.Replace("\"Skippable\":true", "\"PrereqId\":1"), O1, R1).Contains("itself"), "self prereq");
            T.Check(Check(Q1.Replace("\"Skippable\":true", "\"PrereqId\":9"), O1, R1).Contains("unknown prereq"), "unknown prereq");
            T.Check(Check(Q1.Replace("Tutorial", "Main").Replace("\"Skippable\":true", "\"Skippable\":true"), O1, R1).Contains("tutorial"), "only tutorial quests are skippable");
            T.Check(Check(Q1.Replace("Tutorial", "Daily"), O1, R1).Contains("Daily"), "daily needs Repeat and no prereq");
            T.Check(Check(Q1, "{\"QuestObjective\":[]}", R1).Contains("objectives"), "a quest needs objectives");
            T.Check(Check("{\"Quest\":[{\"Id\":1,\"Category\":\"Main\",\"Name\":\"가\",\"Summary\":\"나\",\"PrereqId\":2},{\"Id\":2,\"Category\":\"Main\",\"Name\":\"가\",\"Summary\":\"나\",\"PrereqId\":1}]}",
                O1.Replace("}]}", "},{\"QuestId\":2,\"No\":1,\"Kind\":\"OpenWindow\",\"Target\":\"pet\",\"Text\":\"창\"}]}"), R1.Replace("}]}", "},{\"QuestId\":2,\"No\":1,\"CurrencyId\":1,\"Count\":10}]}")).Contains("loops"), "prereq loop");
            // 퀘스트 ID 는 저장/패킷이 u16 이라 65535 까지다(넘으면 잘려서 다른 퀘스트가 된다).
            string big = "{\"Quest\":[{\"Id\":65536,\"Category\":\"Tutorial\",\"Name\":\"가\",\"Summary\":\"나\"}]}";
            T.Check(Check(big, O1.Replace("\"QuestId\":1", "\"QuestId\":65536"), R1.Replace("\"QuestId\":1", "\"QuestId\":65536")).Contains("id must be"), "quest id above u16");
            T.Eq("", Check(big.Replace("65536", "65535"), O1.Replace("\"QuestId\":1", "\"QuestId\":65535"), R1.Replace("\"QuestId\":1", "\"QuestId\":65535")), "quest id 65535 is the largest allowed");
            QuestData dup; string err;
            T.Check(!QuestData.TryParse("{\"Quest\":[{\"Id\":1},{\"Id\":1}]}", "{}", "{}", out dup, out err), "duplicate quest id");
            T.Check(!QuestData.TryParse("not json", "{}", "{}", out dup, out err), "broken json");
        }
    }
}
