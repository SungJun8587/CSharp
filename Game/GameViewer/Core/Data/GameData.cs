//***************************************************************************
// GameData.cs : XlsxConverter 이 만든 JSON 표(Hero/Monster/Skill/Status/HeroSkill/Block/Spawn)를 읽어 뷰어용으로 보관.
// 서버와 같은 JSON 을 쓰므로 이름/사거리/반경/쿨다운이 서버 값과 항상 일치한다.
// 파일이 없거나 비어 있어도 동작한다(이름은 "#id"로 표시). 경고는 Warnings 에 모인다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Core.Util;

namespace GameViewer.Core.Data
{
    public sealed class HeroRow { public uint Id; public string Name; public int MaxHp; public int Attack, Defense; public double AttackRange; public uint AttackIntervalMs; public double Speed; public int MaxMp; }
    /// <summary>스킬 개방 조건(HeroSkill 표의 한 행). Price 0이면 UnlockLevel 에 이르면 고정 칸 Slot(1~6)으로 자동 지급, 아니면 PriceCurrencyId 재화로 사서 상점 칸(7·8)에 장착한다.</summary>
    public sealed class SkillUnlockRow { public uint UnlockLevel = 1, PriceCurrencyId, Price, Slot; public bool IsFree { get { return Price == 0; } } }
    /// <summary>판다 단계 표(PetTier). Price 0 이면 UnlockLevel 에 이르면 자동 지급, 아니면 PriceCurrencyId 재화로 산다(1 = 골드, 3 = 레드 다이아는 존에서 사고, 2 = 블루 다이아는 결제 서버로만 산다).</summary>
    /// <summary>재화 표(Currency). 관리 도구가 있는 재화를 모두 늘어놓는 데 쓴다.</summary>
    public sealed class CurrencyRow { public uint Id, MaxAmount; public string Name = ""; }
    public sealed class PetTierRow { public uint Tier, UnlockLevel, PriceCurrencyId, Price, Attack, AttackIntervalMs, HpBonusPermille, DefenseBonusPermille; public string Name = ""; public bool IsFree { get { return Price == 0; } } }
    /// <summary>상점 상품(Shop 표). Count 개 묶음을 CurrencyId 재화 Price 에 판다. DailyLimit 이 0이 아니면 하루에 살 수 있는 묶음 수다.</summary>
    public sealed class ShopProductRow { public uint Id, ItemId, Count = 1, CurrencyId, Price, DailyLimit; }
    /// <summary>출석 보상 한 줄(AttendanceReward 표). 재화(CurrencyId)나 소모품(ItemId) 중 하나를 Count 만큼 준다.</summary>
    public sealed class AttendanceRewardRow { public uint Day, CurrencyId, ItemId, Count; public bool IsCurrency { get { return CurrencyId != 0; } } }
    /// <summary>출석 이벤트(Attendance + AttendanceReward 표). Days 일 동안 하루에 한 번 출석하고 날마다 보상이 있다.</summary>
    public sealed class AttendanceEventRow
    {
        public uint Id, Days; public string Name, Desc, Title;
        public readonly List<AttendanceRewardRow> Rewards = new List<AttendanceRewardRow>();
        public List<AttendanceRewardRow> RewardsOf(uint day) { List<AttendanceRewardRow> l = new List<AttendanceRewardRow>(); foreach (AttendanceRewardRow r in Rewards) if (r.Day == day) l.Add(r); return l; }
    }
    /// <summary>성장 이벤트 보상 한 줄(GrowthReward 표). Cond 1 = 누적 접속일 Target 일, 2 = 레벨 Target. 재화(CurrencyId)나 소모품(ItemId) 중 하나를 Count 만큼 준다. No 는 이벤트 안의 보상 번호(1~31).</summary>
    public sealed class GrowthRewardRow { public uint No, Cond, Target, CurrencyId, ItemId, Count; public bool IsCurrency { get { return CurrencyId != 0; } } }
    /// <summary>성장 이벤트(Growth + GrowthReward 표). Days 가 0 이 아니면 처음 본 날부터 그 일수 동안의 기간 이벤트, 0 이면 기간이 없다.</summary>
    public sealed class GrowthEventRow
    {
        public uint Id, Days; public string Name = "", Title = "", Desc = "";
        public readonly List<GrowthRewardRow> Rewards = new List<GrowthRewardRow>();
    }
    /// <summary>강화 단계 한 줄(Enhance 표): Level 로 올리는 한 번의 시도. 성공률(천분율), 재료/골드, 하락 규칙, 보호권, 연속 실패 보정/보장, 누적 능력치 보너스(천분율).</summary>
    public sealed class EnhanceLevelRow { public uint Level, Rate, StoneItemId, Stones, Gold, Floor, ProtectItemId, PityStep, PityGuarantee, Bonus; public bool FailDown; }
    /// <summary>승급 한 줄(EquipUpgrade 표): Category 1 = 장비, 2 = 장신구. Tier 단계를 얻는 데 드는 조각과 골드.</summary>
    public sealed class EquipUpgradeRow { public uint Category, Tier, PieceItemId, Pieces, Gold; }
    /// <summary>패키지 보상 한 줄(PackageReward 표). 재화(CurrencyId)나 소모품(ItemId) 중 하나를 Count 만큼 준다. Level 0 이면 구매 즉시, 아니면 영웅이 그 레벨 이상일 때 받는다. No 는 패키지 안의 보상 번호(1~32).</summary>
    public sealed class ShopPackageRewardRow { public uint No, Level, CurrencyId, ItemId, Count; public bool IsCurrency { get { return CurrencyId != 0; } } public uint Bit { get { return 1u << (int)(No - 1); } } }
    /// <summary>패키지 상품(Package + PackageReward 표). 캐릭터마다 한 번 산다.</summary>
    public sealed class ShopPackageRow
    {
        public uint Id, CurrencyId, Price, MinLevel; public string Name = "", Desc = "";
        public readonly List<ShopPackageRewardRow> Rewards = new List<ShopPackageRewardRow>();
    }
    /// <summary>소모품 효과(Consumable 표). 가방/상점의 이름과 설명을 만드는 데 쓴다.</summary>
    public sealed class ConsumableInfoRow { public uint Id; public string Name = ""; public int HpHeal, MpHeal; public uint HeroExp, PetExp; public bool Teleport, Material, NoSlot; }
    /// <summary>퀘스트 목표 한 줄(QuestObjective 표). 진행은 서버가 판정하고 뷰어는 글(Text)과 목표 수량(Count)만 쓴다. ZoneId 가 0이 아니면 이동 안내 지점이다.</summary>
    public sealed class QuestObjectiveRow { public uint No, TargetId, Count = 1, ZoneId; public string Kind = "", Target = "", Text = "", Tip = ""; public float X, Y, Radius; }
    /// <summary>퀘스트 보상 한 줄(QuestReward 표): 재화, 소모품, 영웅 경험치, 장비(부위 0~4 + 단계), 장신구(종류 0~5 + 단계) 중 하나.</summary>
    public sealed class QuestRewardRow
    {
        public uint No, CurrencyId, ItemId, EquipSlot, EquipTier, AccKind, AccTier, Count; public bool HeroExp;
    }
    /// <summary>퀘스트(Quest + QuestObjective + QuestReward 표). 서버와 같은 JSON 이다. GiverNpcId 가 0이면 열리자마자 자동 시작, TurnInNpcId 가 0이면 목표를 채우는 즉시 자동 완료다.</summary>
    public sealed class QuestRow
    {
        public const string Tutorial = "Tutorial", Main = "Main", Side = "Side", Daily = "Daily";
        public uint Id, MinLevel, PrereqId, GiverNpcId, TurnInNpcId;
        public string Category = "", Name = "", Summary = "";
        public string[] Story = new string[0], Done = new string[0];
        public bool IsDaily, Skippable;
        public readonly List<QuestObjectiveRow> Objectives = new List<QuestObjectiveRow>();
        public readonly List<QuestRewardRow> Rewards = new List<QuestRewardRow>();
        public bool AutoStart { get { return GiverNpcId == 0; } }
        public bool AutoComplete { get { return TurnInNpcId == 0; } }
        /// <summary>서브/일일만 포기할 수 있다(첫 걸음과 본편은 이야기가 끊긴다).</summary>
        public bool CanAbandon { get { return Category == Side || (Category == Daily && GiverNpcId != 0); } }
        public static string CategoryName(string c) { switch (c) { case Tutorial: return "첫 걸음"; case Main: return "본편"; case Side: return "서브"; case Daily: return "일일"; default: return c; } }
    }
    public sealed class MonsterRow { public uint Id; public string Name; public int MaxHp, Attack, Defense; public double AttackRange, Speed, AggroRange; public uint AttackIntervalMs; }
    public sealed class SkillRow
    {
        public uint Id; public string Name;
        public uint MpCost;                     // 시전에 드는 MP (0 이면 MP를 쓰지 않는다)
        public string Shape = "Single";         // Single / Area / Self / Cone / Line (서버 ESkillShape)
        public bool IsAlly;                     // Target == Ally: 아군(시전자 포함)에게 효과를 낸다
        public bool IsArea;                     // Shape == Area: 지정한 지점 중심 (기존 코드가 쓰는 값)
        public double Range, Radius, ProjectileSpeed, Angle;
        public uint CooldownMs, CastTimeMs, StatusId, MaxTargets, DamagePercent, HealPercent; public int FlatDamage, FlatHeal;
        public bool IsSingle { get { return Shape == "Single"; } }
        public bool IsSelf { get { return Shape == "Self"; } }
        public bool IsCone { get { return Shape == "Cone"; } }
        public bool IsLine { get { return Shape == "Line"; } }
        /// <summary>Cone/Line: 좌표는 방향만 정한다(거리는 보지 않는다).</summary>
        public bool IsAimed { get { return IsCone || IsLine; } }
        /// <summary>시전자 중심으로 퍼지는지 (Self). 연출은 범위(Area)와 같은 폭발로 그린다.</summary>
        public bool IsBurst { get { return IsArea || IsSelf; } }
        public bool Heals { get { return HealPercent != 0 || FlatHeal != 0; } }
    }
    public sealed class StatusRow { public uint Id; public string Name; public bool IsDot, TargetsSelf; public string Kind; public uint TickMs; public uint DamagePercent; public int AttackPercent, DefensePercent, SpeedPercent; public uint DurationMs; public int FlatHeal; }
    public sealed class BlockRow { public bool IsCircle; public float X, Y, W, H, R; }
    public sealed class SpawnRow { public uint MonsterId, Count; public float X, Y, Radius; }
    public sealed class BossPhaseRow { public uint Phase, HpBelowPercent, EnterStatusId; }
    public sealed class BossRow
    {
        public uint Id, MonsterId, EnrageAfterMs, EnrageStatusId; public string Name;
        public readonly List<BossPhaseRow> Phases = new List<BossPhaseRow>();      // Phase 오름차순

        /// <summary>서버 규칙과 같다: hp*100 &lt;= HpBelowPercent*maxHp 를 만족하는 가장 높은 페이즈 번호(1부터).</summary>
        public int PhaseFor(int hp, int maxHp)
        {
            int phase = 1;
            if (maxHp <= 0) return phase;
            for (int i = 0; i < Phases.Count; ++i)
                if ((long)hp * 100 <= (long)Phases[i].HpBelowPercent * maxHp) phase = (int)Phases[i].Phase;
            return phase;
        }
    }

    /// <summary>NPC(Npc 표). Kind 가 PetGift 이면 PetTier 의 판다를 주고, Talk 이면 이야기만 들려 주고(Intro 쪽을 읽고 닫는다), Shop 이면 이야기 끝에 상점 창을 연다. 대사는 글 상태별로 있고 Intro 는 '|' 로 쪽을 나눈다.</summary>
    public sealed class NpcRow
    {
        public uint Id, ZoneId, PetTier, MinLevel;
        public uint TargetZone;                                // Gate(차원의 문지기)만: 이 문지기가 보내 주는 존
        public string Name = "", Kind = "";
        public float X, Y;
        public string[] Intro = new string[0];                 // 선물을 받기 전 이야기(쪽마다 한 장면)
        public string Ready = "", TooLow = "", Done = "", Thanks = "";
        public string Title = "";                              // 이름 아래에 보이는 칭호(비우면 종류에 따른 기본 칭호)
        public int LookOverride = -1;                          // 모습 번호(0 노인, 1 상인, 2 교관, 3 약초꾼, 4 숲지기, 5 죽공예 장인, 6 판다 돌보미). 비우면 종류에 따라 정한다
        /// <summary>NPC 의 모습 번호: 정해 주지 않으면 판다 선물은 노인, 상점은 상인, 진급은 교관, 그 밖은 약초꾼.</summary>
        public int Look { get { return LookOverride >= 0 && LookOverride <= 6 ? LookOverride : IsGate ? 4 : IsPromote ? 2 : IsShop ? 1 : string.Equals(Kind, "PetGift", StringComparison.OrdinalIgnoreCase) ? 0 : 3; } }
        public string TitleShown { get { return Title.Length > 0 ? Title : IsGate ? "차원의 문지기" : IsPromote ? "진급 심사관" : IsShop ? "상인" : string.Equals(Kind, "PetGift", StringComparison.OrdinalIgnoreCase) ? "판다의 벗" : "이야기꾼"; } }
        /// <summary>종류 색(0xAARRGGBB): 판다 선물 금색, 상점 주황, 진급 파랑, 이야기 연초록. 월드의 이름표/발밑 고리와 대화창 초상 테두리가 같이 쓴다.</summary>
        public int AccentArgb { get { return IsGate ? unchecked((int)0xFFC09CFF) : IsPromote ? unchecked((int)0xFF6EAAFF) : IsShop ? unchecked((int)0xFFFFB05C) : string.Equals(Kind, "PetGift", StringComparison.OrdinalIgnoreCase) ? unchecked((int)0xFFFFD664) : unchecked((int)0xFFA0E0B0); } }
        /// <summary>차원의 문지기: ZoneLink 의 관문마다 그 앞에 서는 NPC(표에 없고 관문에서 만들어진다). 대화 뒤 TargetZone 으로 건넌다.</summary>
        public bool IsGate { get { return TargetZone != 0 && string.Equals(Kind, "Gate", StringComparison.OrdinalIgnoreCase); } }
        public bool IsPromote { get { return string.Equals(Kind, "Promote", StringComparison.OrdinalIgnoreCase); } }
        public bool IsShop { get { return string.Equals(Kind, "Shop", StringComparison.OrdinalIgnoreCase); } }
        public bool IsPetGift { get { return string.Equals(Kind, "PetGift", StringComparison.OrdinalIgnoreCase) && PetTier != 0; } }
    }

    /// <summary>계급(Rank 표). 서버와 같은 표를 읽는다. 번호 0 이 훈련병이다.</summary>
    public sealed class RankRow
    {
        public uint Rank, MinLevel, Merit;
        public string Name = "";
    }

    public sealed class GameData
    {
        public readonly Dictionary<uint, HeroRow> Heroes = new Dictionary<uint, HeroRow>();
        public readonly Dictionary<uint, MonsterRow> Monsters = new Dictionary<uint, MonsterRow>();
        public readonly Dictionary<uint, SkillRow> Skills = new Dictionary<uint, SkillRow>();
        public readonly SortedDictionary<uint, CurrencyRow> Currencies = new SortedDictionary<uint, CurrencyRow>();      // Currency 표(없으면 비어 있다)
        public readonly List<uint> HeroExpToNext = new List<uint>();       // 레벨 n 의 다음 레벨까지 필요 경험치(인덱스 n-1)
        public uint HeroMaxLevel;                                           // Level 표의 가장 높은 레벨(없으면 0)
        public readonly List<uint> PetExpToNext = new List<uint>();        // 판다 레벨 n 의 다음 레벨까지 필요 경험치(인덱스 n-1)
        public uint PetMaxLevel;                                            // PetLevel 표의 가장 높은 레벨(없으면 0)
        public readonly List<ShopProductRow> ShopProducts = new List<ShopProductRow>();            // Shop 표(표의 순서. 없으면 비어 있다)
        public readonly List<EnhanceLevelRow> EnhanceLevels = new List<EnhanceLevelRow>();      // Enhance 표(레벨 순. 없으면 비어 있다)
        public readonly List<EquipUpgradeRow> EquipUpgrades = new List<EquipUpgradeRow>();      // EquipUpgrade 표(없으면 비어 있다)
        public readonly List<GrowthEventRow> GrowthEvents = new List<GrowthEventRow>();    // Growth/GrowthReward 표(표의 순서. 없으면 비어 있다)
        public readonly List<AttendanceEventRow> AttendanceEvents = new List<AttendanceEventRow>();    // Attendance/AttendanceReward 표(표의 순서. 없으면 비어 있다)
        public readonly List<ShopPackageRow> ShopPackages = new List<ShopPackageRow>();            // Package/PackageReward 표(표의 순서. 없으면 비어 있다)
        public readonly List<QuestRow> Quests = new List<QuestRow>();                              // Quest/QuestObjective/QuestReward 표(표의 순서. 없으면 비어 있다 = 퀘스트 기능 없음)
        // ID 색인: 목록 뒤에 새로 들어온 것만 이어서 넣는다(먼저 들어온 같은 ID 가 이긴다). 목록은 읽어 들일 때만 늘어난다.
        private readonly Dictionary<uint, QuestRow> _questById = new Dictionary<uint, QuestRow>(); private int _questIndexed;
        private readonly Dictionary<uint, NpcRow> _npcById = new Dictionary<uint, NpcRow>(); private int _npcIndexed;
        public QuestRow FindQuest(uint id)
        {
            for (; _questIndexed < Quests.Count; ++_questIndexed) _questById.TryAdd(Quests[_questIndexed].Id, Quests[_questIndexed]);
            QuestRow q; return _questById.TryGetValue(id, out q) ? q : null;
        }
        public NpcRow FindNpc(uint id)
        {
            for (; _npcIndexed < Npcs.Count; ++_npcIndexed) _npcById.TryAdd(Npcs[_npcIndexed].Id, Npcs[_npcIndexed]);
            NpcRow n; return _npcById.TryGetValue(id, out n) ? n : null;
        }
        public readonly Dictionary<uint, ConsumableInfoRow> Consumables = new Dictionary<uint, ConsumableInfoRow>();      // Consumable 표(없으면 비어 있다)
        public readonly SortedDictionary<uint, PetTierRow> PetTiers = new SortedDictionary<uint, PetTierRow>();      // PetTier 표(없으면 비어 있다)
        public readonly Dictionary<uint, StatusRow> Statuses = new Dictionary<uint, StatusRow>();
        public readonly Dictionary<uint, List<uint>> HeroSkills = new Dictionary<uint, List<uint>>();
        public readonly Dictionary<ulong, SkillUnlockRow> SkillUnlocks = new Dictionary<ulong, SkillUnlockRow>();     // (영웅 ID << 32 | 스킬 ID) -> 개방 조건
        public uint Terrain;                                                // 지형(장애물/배경)을 가져오는 존 번호. 보통 자기 번호, 시험장(0)은 ZoneRule 의 Terrain 이나 고른 값
        public readonly List<BlockRow> Blocks = new List<BlockRow>();      // 선택한 존(의 지형)의 것만
        public readonly List<RankRow> Ranks = new List<RankRow>();         // Rank 표(번호 순. 없으면 비어 있다 = 계급 기능 없음)
        public string RankName(uint rank) { return rank < Ranks.Count ? Ranks[(int)rank].Name : ""; }
        public GameViewer.Core.Logic.AccessoryTable Accessories = new GameViewer.Core.Logic.AccessoryTable();      // 장신구 효과(Accessory.json, 없으면 비어 있음)
    public GameViewer.Core.Logic.EquipBonusTable Equips = GameViewer.Core.Logic.EquipBonusTable.CreateDefault();      // 장비 능력치(Equip.json, 없으면 서버의 내장 기본표와 같은 값)
        public readonly List<NpcRow> Npcs = new List<NpcRow>();            // 선택한 존의 NPC(Npc 표, 선택 사항)
        public readonly List<SpawnRow> Spawns = new List<SpawnRow>();      // 선택한 존의 것만
        public readonly Dictionary<uint, uint> ZoneMinLevels = new Dictionary<uint, uint>();      // ZoneRule 의 입장 최소 레벨(모든 존)
        public uint MinLevelOf(uint zoneId) { uint v; return ZoneMinLevels.TryGetValue(zoneId, out v) ? v : 0u; }
        public readonly List<GameViewer.Core.Logic.ZoneGate> Gates = new List<GameViewer.Core.Logic.ZoneGate>();   // 선택한 존의 관문(ZoneLink 표, 선택 사항)
        public GameViewer.Core.Logic.CombatPowerRule CombatPower = new GameViewer.Core.Logic.CombatPowerRule();      // 전투력 가중치(CombatPower.json). 몬스터 강함 표시에 쓴다
        private readonly Dictionary<uint, uint> _monsterPower = new Dictionary<uint, uint>();
        public readonly Dictionary<uint, BossRow> Bosses = new Dictionary<uint, BossRow>();       // 몬스터 ID -> 보스 (Boss/BossPhase 시트. 없으면 비어 있음)
        public readonly List<string> Warnings = new List<string>();

        // 서버 FieldZoneConfig 기본 영역과 같다(0..1000). 필요하면 뷰어 설정으로 덮어쓴다.
        /// <summary>이 존 지형의 맵 파일(Maps/zone{Terrain}.map.json). 없으면 null 이고 기존 절차적 지형을 그린다.</summary>
        public Game.MapCore.MapFile Map;
        /// <summary>맵 파일이 있는 폴더(Atlas.json 과 그림도 여기에 둔다). Map 이 null 이면 빈 문자열.</summary>
        public string MapDir = "";
        public float WorldMinX = 0, WorldMinY = 0, WorldMaxX = 1000, WorldMaxY = 1000;

        /// <summary>폴더의 &lt;표&gt;.json 파일들을 읽는다.</summary>
        public static GameData Load(string dir, uint zoneId) { return Load(dir, zoneId, 0); }

        /// <summary>terrainOverride 가 0 이 아니면 시험장(0 번 존)은 ZoneRule 대신 그 존의 지형을 쓴다(서버 없이 시험장을 고를 때).</summary>
        public static GameData Load(string dir, uint zoneId, uint terrainOverride)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                GameData d0 = new GameData();
                d0.Warnings.Add("GameData folder not found: " + dir + " (names/ranges unavailable)");
                return d0;
            }
            GameData d = Load(delegate (string table)
            {
                string path = Path.Combine(dir, table + ".json");
                return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
            }, zoneId, terrainOverride);
            d.AttachMap(dir);
            return d;
        }

        /// <summary>맵 파일 위치: dir/Maps/zone{지형}.map.json</summary>
        public static string MapPath(string dir, uint terrain) { return Path.Combine(dir, "Maps", "zone" + terrain + ".map.json"); }

        /// <summary>이 존 지형의 맵 파일이 있으면 읽는다. 없으면 조용히 넘어가고(기존 지형), 있는데 읽지 못하면 경고만 남기고 기존 지형으로 그린다.</summary>
        private void AttachMap(string dir)
        {
            string path = MapPath(dir, Terrain);
            if (!File.Exists(path)) return;
            Game.MapCore.MapFile m = Game.MapCore.MapIo.Load(path, out string err);
            if (m == null) { Warnings.Add("map file " + path + " not used: " + err); return; }
            Map = m; MapDir = Path.GetDirectoryName(path);
            if (m.ZoneId != Terrain) Warnings.Add("map " + Path.GetFileName(path) + " is for zone " + m.ZoneId + " but the terrain is " + Terrain);
            int expected = Game.MapCore.BlockExport.BuildBlocks(m).Count;          // 맵을 내보낸 Block.json 과 같은 행 수여야 보이는 것과 막히는 것이 같다(서버는 Block.json 으로 충돌을 판정한다)
            if (expected != Blocks.Count) Warnings.Add("Block.json has " + Blocks.Count + " rows for zone " + Terrain + " but the map " + Path.GetFileName(path) + " has " + expected + " colliders: export the map again");
            float ww = WorldMaxX - WorldMinX, wh = WorldMaxY - WorldMinY;
            if (Math.Abs(m.WorldWidth - ww) > 1f || Math.Abs(m.WorldHeight - wh) > 1f)
                Warnings.Add("map " + Path.GetFileName(path) + " is " + m.WorldWidth + "x" + m.WorldHeight + " world units but the zone is " + ww + "x" + wh);
        }

        /// <summary>
        /// 파일 시스템 없이 읽는다. readTable 은 표 이름("Hero", "Monster" ...)을 받아 그 JSON 텍스트를 돌려주고, 없으면 null 이다.
        /// Unity 에서는 Resources.Load&lt;TextAsset&gt;(name)?.text 나 어드레서블/StreamingAssets 읽기를 넘기면 된다.
        /// </summary>
        public static GameData Load(Func<string, string> readTable, uint zoneId, uint terrainOverride = 0)
        {
            GameData d = new GameData();
            d.Terrain = zoneId;
            uint allMonsters = 0, allBosses = 0;          // ZoneRule: 모든 일반 몬스터/보스를 이 마릿수씩 세운다(서버 AllSpawnLayout 과 같은 칸)
            foreach (Dictionary<string, object> o in Rows(d, readTable, "ZoneRule", true))
            {
                if (U(o, "MinLevel") != 0) d.ZoneMinLevels[U(o, "ZoneId")] = U(o, "MinLevel");
                if (U(o, "ZoneId") == zoneId)
                {
                    if (U(o, "Terrain") != 0) d.Terrain = U(o, "Terrain");
                    allMonsters = U(o, "AllMonsterCount"); allBosses = U(o, "AllBossCount");
                }
            }
            d.LoadCombatPower(readTable);
            if (zoneId == GameViewer.Core.Logic.ZoneTheme.TestZone)
            {
                if (terrainOverride != 0) d.Terrain = terrainOverride;
                else if (d.Terrain == zoneId) d.Terrain = 1;
                GameViewer.Core.Logic.ZoneTheme.TestTerrain = d.Terrain;     // 시험장을 그리는 쪽(ZoneTheme.For)이 같은 지형을 보게 한다
            }

            foreach (Dictionary<string, object> o in Rows(d, readTable, "Hero"))
            {
                HeroRow r = new HeroRow();
                r.Id = U(o, "Id"); r.Name = MiniJson.Str(o, "Name", "#" + r.Id);
                r.MaxHp = (int)MiniJson.Num(o, "MaxHp", 0); r.Attack = (int)MiniJson.Num(o, "Attack", 0); r.Defense = (int)MiniJson.Num(o, "Defense", 0);
                r.AttackRange = MiniJson.Num(o, "AttackRange", 2); r.AttackIntervalMs = U(o, "AttackIntervalMs"); r.Speed = MiniJson.Num(o, "Speed", 5); r.MaxMp = (int)MiniJson.Num(o, "MaxMp", 0);
                d.Heroes[r.Id] = r;
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Monster"))
            {
                MonsterRow r = new MonsterRow();
                r.Id = U(o, "Id"); r.Name = MiniJson.Str(o, "Name", "#" + r.Id);
                r.MaxHp = (int)MiniJson.Num(o, "MaxHp", 0); r.Attack = (int)MiniJson.Num(o, "Attack", 0); r.Defense = (int)MiniJson.Num(o, "Defense", 0); r.AttackRange = MiniJson.Num(o, "AttackRange", 2);
                r.AttackIntervalMs = U(o, "AttackIntervalMs"); r.Speed = MiniJson.Num(o, "Speed", 3); r.AggroRange = MiniJson.Num(o, "AggroRange", 8);
                d.Monsters[r.Id] = r;
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Rank", true))
            {
                RankRow r = new RankRow();
                r.Rank = U(o, "Rank"); r.Name = MiniJson.Str(o, "Name", ""); r.MinLevel = U(o, "MinLevel"); r.Merit = U(o, "Merit");
                if (r.Rank != d.Ranks.Count || r.Name.Length == 0) { d.Ranks.Clear(); d.Warnings.Add("Rank.json: 계급 번호가 0 부터 이어지지 않거나 이름이 비어 있어 계급표를 쓰지 않습니다"); break; }      // 번호가 이어지지 않으면 서버와 같은 표가 아니다: 계급 기능 없음
                d.Ranks.Add(r);
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "PetTier", true))
            {
                PetTierRow r = new PetTierRow();
                r.Tier = U(o, "Tier"); if (r.Tier == 0 || r.Tier > 5) continue;
                r.Name = MiniJson.Str(o, "Name", "#" + r.Tier); r.UnlockLevel = U(o, "UnlockLevel"); r.PriceCurrencyId = U(o, "PriceCurrencyId"); r.Price = U(o, "Price");
                r.Attack = U(o, "Attack"); r.AttackIntervalMs = U(o, "AttackIntervalMs"); r.HpBonusPermille = U(o, "HpBonusPermille"); r.DefenseBonusPermille = U(o, "DefenseBonusPermille");
                d.PetTiers[r.Tier] = r;
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Consumable", true))
            {
                ConsumableInfoRow r = new ConsumableInfoRow { Id = U(o, "Id") };
                if (r.Id == 0) continue;
                r.Name = MiniJson.Str(o, "Name", "#" + r.Id); r.HpHeal = (int)MiniJson.Num(o, "HpHeal", 0); r.MpHeal = (int)MiniJson.Num(o, "MpHeal", 0); r.HeroExp = U(o, "HeroExp"); r.PetExp = U(o, "PetExp"); r.Teleport = MiniJson.Bool(o, "Teleport", false); r.Material = MiniJson.Bool(o, "Material", false); r.NoSlot = MiniJson.Bool(o, "NoSlot", false);
                d.Consumables[r.Id] = r;
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Shop", true))
            {
                ShopProductRow r = new ShopProductRow { Id = U(o, "Id"), ItemId = U(o, "ItemId"), Count = Math.Max(1u, U(o, "Count")), CurrencyId = U(o, "CurrencyId"), Price = U(o, "Price"), DailyLimit = U(o, "DailyLimit") };
                if (r.Id != 0 && r.ItemId != 0) d.ShopProducts.Add(r);
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Attendance", true))
            {
                AttendanceEventRow r = new AttendanceEventRow { Id = U(o, "Id"), Days = Math.Min(30u, U(o, "Days")) };
                if (r.Id == 0 || r.Days == 0) continue;
                r.Name = MiniJson.Str(o, "Name", "#" + r.Id); r.Desc = MiniJson.Str(o, "Desc", "");
                r.Title = MiniJson.Str(o, "Title", "");
                d.AttendanceEvents.Add(r);
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "AttendanceReward", true))
            {
                AttendanceEventRow ev = null;
                foreach (AttendanceEventRow x in d.AttendanceEvents) if (x.Id == U(o, "EventId")) { ev = x; break; }
                uint day = U(o, "Day");
                if (ev == null || day < 1 || day > ev.Days) continue;
                ev.Rewards.Add(new AttendanceRewardRow { Day = day, CurrencyId = U(o, "CurrencyId"), ItemId = U(o, "ItemId"), Count = Math.Max(1u, U(o, "Count")) });
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Enhance", true))
            {
                EnhanceLevelRow r = new EnhanceLevelRow { Level = U(o, "Level"), Rate = U(o, "RatePermille"), StoneItemId = U(o, "StoneItemId"), Stones = U(o, "Stones"), Gold = U(o, "Gold"), Floor = U(o, "Floor"), ProtectItemId = U(o, "ProtectItemId"), PityStep = U(o, "PityStepPermille"), PityGuarantee = U(o, "PityGuarantee"), Bonus = U(o, "BonusPermille"), FailDown = MiniJson.Bool(o, "FailDown", false) };
                if (r.Level != 0) d.EnhanceLevels.Add(r);
            }
            d.EnhanceLevels.Sort(delegate (EnhanceLevelRow a, EnhanceLevelRow b) { return a.Level.CompareTo(b.Level); });
            foreach (Dictionary<string, object> o in Rows(d, readTable, "EquipUpgrade", true))
            {
                EquipUpgradeRow r = new EquipUpgradeRow { Category = U(o, "Category"), Tier = U(o, "Tier"), PieceItemId = U(o, "PieceItemId"), Pieces = U(o, "Pieces"), Gold = U(o, "Gold") };
                if (r.Category != 0 && r.Tier != 0) d.EquipUpgrades.Add(r);
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Growth", true))
            {
                GrowthEventRow r = new GrowthEventRow { Id = U(o, "Id"), Days = Math.Min(365u, U(o, "Days")) };
                if (r.Id == 0) continue;
                r.Name = MiniJson.Str(o, "Name", "#" + r.Id); r.Title = MiniJson.Str(o, "Title", ""); r.Desc = MiniJson.Str(o, "Desc", "");
                d.GrowthEvents.Add(r);
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "GrowthReward", true))
            {
                GrowthEventRow ev = null;
                foreach (GrowthEventRow x in d.GrowthEvents) if (x.Id == U(o, "EventId")) { ev = x; break; }
                uint no = U(o, "No"), cond = U(o, "Cond");
                if (ev == null || no < 1 || no > 31 || (cond != 1 && cond != 2)) continue;
                ev.Rewards.Add(new GrowthRewardRow { No = no, Cond = cond, Target = Math.Max(1u, U(o, "Target")), CurrencyId = U(o, "CurrencyId"), ItemId = U(o, "ItemId"), Count = Math.Max(1u, U(o, "Count")) });
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Package", true))
            {
                ShopPackageRow r = new ShopPackageRow { Id = U(o, "Id"), CurrencyId = U(o, "CurrencyId"), Price = U(o, "Price"), MinLevel = U(o, "MinLevel") };
                if (r.Id == 0) continue;
                r.Name = MiniJson.Str(o, "Name", "#" + r.Id); r.Desc = MiniJson.Str(o, "Desc", "");
                d.ShopPackages.Add(r);
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "PackageReward", true))
            {
                uint no = U(o, "No"); if (no < 1 || no > 32) continue;
                ShopPackageRow pk = null;
                foreach (ShopPackageRow x in d.ShopPackages) if (x.Id == U(o, "PackageId")) { pk = x; break; }
                if (pk == null) continue;
                pk.Rewards.Add(new ShopPackageRewardRow { No = no, Level = U(o, "Level"), CurrencyId = U(o, "CurrencyId"), ItemId = U(o, "ItemId"), Count = Math.Max(1u, U(o, "Count")) });
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Quest", true))
            {
                QuestRow q = new QuestRow { Id = U(o, "Id") };
                if (q.Id == 0 || d.FindQuest(q.Id) != null) continue;
                q.Category = MiniJson.Str(o, "Category", ""); q.Name = MiniJson.Str(o, "Name", "#" + q.Id); q.Summary = MiniJson.Str(o, "Summary", "");
                q.Story = SplitPages(MiniJson.Str(o, "Story", "")); q.Done = SplitPages(MiniJson.Str(o, "Done", ""));
                q.MinLevel = U(o, "MinLevel"); q.PrereqId = U(o, "PrereqId"); q.GiverNpcId = U(o, "GiverNpcId"); q.TurnInNpcId = U(o, "TurnInNpcId");
                q.IsDaily = MiniJson.Str(o, "Repeat", "") == "Daily"; q.Skippable = MiniJson.Bool(o, "Skippable", false);
                d.Quests.Add(q);
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "QuestObjective", true))
            {
                QuestRow q = d.FindQuest(U(o, "QuestId"));
                if (q == null) continue;
                q.Objectives.Add(new QuestObjectiveRow
                {
                    No = U(o, "No"), Kind = MiniJson.Str(o, "Kind", ""), TargetId = U(o, "TargetId"), Target = MiniJson.Str(o, "Target", ""), Count = Math.Max(1u, o.ContainsKey("Count") ? U(o, "Count") : 1u),
                    Text = MiniJson.Str(o, "Text", ""), Tip = MiniJson.Str(o, "Tip", ""), ZoneId = U(o, "ZoneId"), X = (float)MiniJson.Num(o, "X", 0), Y = (float)MiniJson.Num(o, "Y", 0), Radius = (float)MiniJson.Num(o, "Radius", 0),
                });
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "QuestReward", true))
            {
                QuestRow q = d.FindQuest(U(o, "QuestId"));
                if (q == null) continue;
                q.Rewards.Add(new QuestRewardRow
                {
                    No = U(o, "No"), CurrencyId = U(o, "CurrencyId"), ItemId = U(o, "ItemId"), HeroExp = MiniJson.Bool(o, "HeroExp", false),
                    EquipSlot = U(o, "EquipSlot"), EquipTier = U(o, "EquipTier"), AccKind = U(o, "AccKind"), AccTier = U(o, "AccTier"), Count = U(o, "Count"),
                });
            }
            foreach (QuestRow q in d.Quests) { q.Objectives.Sort((x, y) => x.No.CompareTo(y.No)); q.Rewards.Sort((x, y) => x.No.CompareTo(y.No)); }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Currency", true))
            {
                CurrencyRow r = new CurrencyRow { Id = U(o, "Id") };
                if (r.Id == 0) continue;
                r.Name = MiniJson.Str(o, "Name", "#" + r.Id);
                r.MaxAmount = U(o, "MaxAmount");
                d.Currencies[r.Id] = r;
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Level", true))
            {
                uint lv = U(o, "Level"); if (lv > d.HeroMaxLevel) d.HeroMaxLevel = lv;
                if (lv >= 1) { while (d.HeroExpToNext.Count < lv) d.HeroExpToNext.Add(0); d.HeroExpToNext[(int)lv - 1] = U(o, "ExpToNext"); }
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "PetLevel", true))
            {
                uint lv = U(o, "Level"); if (lv > d.PetMaxLevel) d.PetMaxLevel = lv;
                if (lv >= 1) { while (d.PetExpToNext.Count < lv) d.PetExpToNext.Add(0); d.PetExpToNext[(int)lv - 1] = U(o, "ExpToNext"); }
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Skill"))
            {
                SkillRow r = new SkillRow();
                r.Id = U(o, "Id"); r.Name = MiniJson.Str(o, "Name", "#" + r.Id);
                r.MpCost = U(o, "MpCost");
                r.Shape = MiniJson.Str(o, "Shape", "Single"); r.IsArea = r.Shape == "Area";
                r.IsAlly = MiniJson.Str(o, "Target", "Enemy") == "Ally";
                r.Angle = MiniJson.Num(o, "Angle", 0); r.HealPercent = U(o, "HealPercent"); r.FlatHeal = (int)MiniJson.Num(o, "FlatHeal", 0);
                r.Range = MiniJson.Num(o, "Range", 3); r.Radius = MiniJson.Num(o, "Radius", 0); r.ProjectileSpeed = MiniJson.Num(o, "ProjectileSpeed", 0);
                r.DamagePercent = U(o, "DamagePercent"); r.FlatDamage = (int)MiniJson.Num(o, "FlatDamage", 0); r.CooldownMs = U(o, "CooldownMs"); r.CastTimeMs = U(o, "CastTimeMs"); r.StatusId = U(o, "StatusId"); r.MaxTargets = U(o, "MaxTargets");
                d.Skills[r.Id] = r;
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Status"))
            {
                StatusRow r = new StatusRow();
                r.Id = U(o, "Id"); r.Name = MiniJson.Str(o, "Name", "#" + r.Id);
                r.Kind = MiniJson.Str(o, "Kind", "Dot"); r.IsDot = r.Kind == "Dot"; r.TargetsSelf = MiniJson.Str(o, "Target", "Hit") == "Self"; r.TickMs = U(o, "TickMs"); r.DamagePercent = U(o, "DamagePercent");
                r.AttackPercent = (int)MiniJson.Num(o, "AttackPercent", 0); r.DefensePercent = (int)MiniJson.Num(o, "DefensePercent", 0);
                r.SpeedPercent = (int)MiniJson.Num(o, "SpeedPercent", 0); r.DurationMs = U(o, "DurationMs"); r.FlatHeal = (int)MiniJson.Num(o, "FlatHeal", 0);
                d.Statuses[r.Id] = r;
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "HeroSkill"))
            {
                uint hero = U(o, "HeroId");
                List<uint> list;
                if (!d.HeroSkills.TryGetValue(hero, out list)) { list = new List<uint>(); d.HeroSkills[hero] = list; }
                list.Add(U(o, "SkillId"));
                SkillUnlockRow ur = new SkillUnlockRow { UnlockLevel = Math.Max(1u, U(o, "UnlockLevel")), PriceCurrencyId = U(o, "PriceCurrencyId"), Price = U(o, "Price"), Slot = U(o, "Slot") };
                d.SkillUnlocks[((ulong)hero << 32) | list[list.Count - 1]] = ur;
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Block"))
            {
                if (U(o, "ZoneId") != d.Terrain) continue;
                BlockRow r = new BlockRow();
                r.IsCircle = MiniJson.Str(o, "Type", "Rect") == "Circle";
                r.X = (float)MiniJson.Num(o, "X", 0); r.Y = (float)MiniJson.Num(o, "Y", 0);
                r.W = (float)MiniJson.Num(o, "W", 0); r.H = (float)MiniJson.Num(o, "H", 0); r.R = (float)MiniJson.Num(o, "R", 0);
                d.Blocks.Add(r);
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Spawn"))
            {
                if (U(o, "ZoneId") != zoneId) continue;
                SpawnRow r = new SpawnRow();
                r.MonsterId = U(o, "MonsterId"); r.Count = U(o, "Count");
                r.X = (float)MiniJson.Num(o, "X", 0); r.Y = (float)MiniJson.Num(o, "Y", 0); r.Radius = (float)MiniJson.Num(o, "Radius", 0);
                d.Spawns.Add(r);
            }
            // 장비 능력치(Equip)도 선택 사항이다: 있으면 그 칸만 덮어쓴다(없는 칸은 기본값 그대로)
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Equip", true))
            {
                uint slot = U(o, "Slot"), tier = U(o, "Tier");
                if (slot >= GameViewer.Core.Logic.EquipBonusTable.Slots || tier < 1 || tier > GameViewer.Core.Logic.EquipBonusTable.MaxTier) continue;
                d.Equips.Set((int)slot, (int)tier, new GameViewer.Core.Logic.EquipBonus { Attack = U(o, "AttackPermille"), Defense = U(o, "DefensePermille"), Hp = U(o, "HpPermille"), Mp = U(o, "MpPermille") });
            }
            // 장신구(Accessory)도 선택 사항이다: 없으면 장신구 창이 정보 없음으로 보인다
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Accessory", true))
            {
                uint kind = U(o, "Kind"), tier = U(o, "Tier");
                if (kind >= GameViewer.Core.Logic.AccessoryTable.Kinds || tier < 1 || tier > GameViewer.Core.Logic.AccessoryTable.MaxTier) continue;
                d.Accessories.Set((int)kind, (int)tier, new GameViewer.Core.Logic.AccessoryBonus { Attack = U(o, "AttackPermille"), Defense = U(o, "DefensePermille"), Hp = U(o, "HpPermille"), Mp = U(o, "MpPermille"), Exp = U(o, "ExpPermille"), Merit = U(o, "MeritPermille"), Speed = U(o, "SpeedPermille") });
            }
            // NPC(Npc)도 선택 사항이다
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Npc", true))
            {
                if (U(o, "ZoneId") != zoneId) continue;
                NpcRow n = new NpcRow();
                n.Id = U(o, "Id"); n.ZoneId = zoneId; n.Name = MiniJson.Str(o, "Name", "NPC"); n.Kind = MiniJson.Str(o, "Kind", "");
                n.X = (float)MiniJson.Num(o, "X", 0); n.Y = (float)MiniJson.Num(o, "Y", 0); n.PetTier = U(o, "PetTier"); n.MinLevel = U(o, "MinLevel");
                string intro = MiniJson.Str(o, "Intro", "");
                n.Intro = intro.Length == 0 ? new string[0] : intro.Split('|');
                n.Ready = MiniJson.Str(o, "Ready", ""); n.TooLow = MiniJson.Str(o, "TooLow", ""); n.Done = MiniJson.Str(o, "Done", ""); n.Thanks = MiniJson.Str(o, "Thanks", "");
                n.Title = MiniJson.Str(o, "Title", ""); n.LookOverride = (int)MiniJson.Num(o, "Look", -1);
                if (n.Id != 0) d.Npcs.Add(n);
            }
            // 존 사이 관문(ZoneLink)도 선택 사항이다
            foreach (Dictionary<string, object> o in Rows(d, readTable, "ZoneLink", true))
            {
                if (U(o, "ZoneId") != zoneId) continue;
                string e = MiniJson.Str(o, "Edge", "E");
                GameViewer.Core.Logic.ZoneGate g = new GameViewer.Core.Logic.ZoneGate();
                g.Edge = e.Length > 0 ? char.ToUpperInvariant(e[0]) : 'E';
                if ("WENS".IndexOf(g.Edge) < 0) continue;
                g.Pos = (float)MiniJson.Num(o, "Pos", 500); g.Width = (float)MiniJson.Num(o, "Width", 24);
                g.TargetZone = U(o, "TargetZone"); g.TargetX = (float)MiniJson.Num(o, "TargetX", 500); g.TargetY = (float)MiniJson.Num(o, "TargetY", 500);
                if (g.TargetZone != 0) d.Gates.Add(g);
            }
            for (int gi = 0; gi < d.Gates.Count; ++gi)          // 관문마다 문지기 NPC 를 세운다(모든 존이 같은 규칙)
                d.Npcs.Add(GameViewer.Core.Logic.ZoneGates.Keeper(d.Gates[gi], zoneId, gi, d.WorldMinX, d.WorldMinY, d.WorldMaxX, d.WorldMaxY));
            // 보스 정의는 선택 사항이다 (서버가 보스 없이 구동할 수도 있으므로 파일이 없어도 경고하지 않는다).
            Dictionary<uint, BossRow> byId = new Dictionary<uint, BossRow>();
            foreach (Dictionary<string, object> o in Rows(d, readTable, "Boss", true))
            {
                BossRow r = new BossRow();
                r.Id = U(o, "Id"); r.MonsterId = U(o, "MonsterId"); r.Name = MiniJson.Str(o, "Name", "#" + r.Id);
                r.EnrageAfterMs = U(o, "EnrageAfterMs"); r.EnrageStatusId = U(o, "EnrageStatusId");
                byId[r.Id] = r; d.Bosses[r.MonsterId] = r;
            }
            foreach (Dictionary<string, object> o in Rows(d, readTable, "BossPhase", true))
            {
                BossRow b;
                if (!byId.TryGetValue(U(o, "BossId"), out b)) continue;
                BossPhaseRow p = new BossPhaseRow();
                p.Phase = U(o, "Phase"); p.HpBelowPercent = U(o, "HpBelowPercent"); p.EnterStatusId = U(o, "EnterStatusId");
                b.Phases.Add(p);
            }
            foreach (BossRow b in byId.Values) b.Phases.Sort(delegate (BossPhaseRow x, BossPhaseRow y) { return x.Phase.CompareTo(y.Phase); });
            if (allMonsters != 0 || allBosses != 0) AddAllSpawns(d, allMonsters, allBosses);
            return d;
        }

        /// <summary>'|' 로 나뉜 글(퀘스트의 받을 때/끝낼 때 말)을 쪽으로 가른다. 빈 쪽은 버린다.</summary>
        private static string[] SplitPages(string text)
        {
            List<string> l = new List<string>();
            foreach (string t in text.Split('|')) { string x = t.Trim(); if (x.Length > 0) l.Add(x); }
            return l.ToArray();
        }

        private static uint U(Dictionary<string, object> o, string key)
        {
            double v = MiniJson.Num(o, key, 0);
            return v < 0 ? 0u : (uint)v;
        }

        // 표 하나의 {"<table>":[ {...}, ... ]} 행을 돌려준다. 없거나 깨지면 경고만 남기고 빈 목록.
        // 서버 ZoneServer/AllSpawnLayout.cs 와 같은 규칙: 보스는 첫 줄부터, 일반 몬스터는 그 다음 줄부터 ID 순으로 한 칸에 한 종류.
        private static void AddAllSpawns(GameData d, uint monsterCount, uint bossCount)
        {
            const float ox = 46f, oy = 40f, step = 24f, radius = 6f; const int cols = 7;
            List<uint> boss = new List<uint>(), regular = new List<uint>();
            foreach (uint id in d.Monsters.Keys) (d.Bosses.ContainsKey(id) ? boss : regular).Add(id);
            boss.Sort(); regular.Sort();
            int bossRows = (boss.Count + cols - 1) / cols;
            if (bossCount != 0)
                for (int i = 0; i < boss.Count; ++i)
                    d.Spawns.Add(new SpawnRow { MonsterId = boss[i], Count = bossCount, X = ox + step * (i % cols), Y = oy + step * (i / cols), Radius = radius });
            if (monsterCount != 0)
                for (int i = 0; i < regular.Count; ++i)
                    d.Spawns.Add(new SpawnRow { MonsterId = regular[i], Count = monsterCount, X = ox + step * (i % cols), Y = oy + step * (i / cols + bossRows), Radius = radius });
        }

        // 표 이름 -> (읽은 텍스트, 파싱한 행). 존을 옮길 때마다 같은 표(특히 모든 존의 행이 든 Block.json)를 다시 파싱하지 않게 텍스트가 같으면 재사용한다.
        // 행은 읽기만 하므로(바꾸는 코드가 없다) 여러 GameData 가 같은 행 객체를 나눠 써도 된다.
        private static readonly Dictionary<string, KeyValuePair<string, List<Dictionary<string, object>>>> RowCache = new Dictionary<string, KeyValuePair<string, List<Dictionary<string, object>>>>();

        private static List<Dictionary<string, object>> Rows(GameData d, Func<string, string> readTable, string table, bool optional = false)
        {
            List<Dictionary<string, object>> rows = new List<Dictionary<string, object>>();
            try
            {
                string text = readTable(table);
                if (text == null) { if (!optional) d.Warnings.Add(table + ".json not found"); return rows; }
                lock (RowCache)
                {
                    KeyValuePair<string, List<Dictionary<string, object>>> hit;
                    if (RowCache.TryGetValue(table, out hit) && string.Equals(hit.Key, text, StringComparison.Ordinal)) return hit.Value;
                }
                Dictionary<string, object> root = MiniJson.AsObject(MiniJson.Parse(text));
                object arrObj;
                List<object> arr = (root != null && root.TryGetValue(table, out arrObj)) ? MiniJson.AsArray(arrObj) : null;
                if (arr == null) { d.Warnings.Add(table + ".json has no \"" + table + "\" array"); return rows; }
                foreach (object o in arr)
                {
                    Dictionary<string, object> row = MiniJson.AsObject(o);
                    if (row != null) rows.Add(row);
                }
                lock (RowCache) RowCache[table] = new KeyValuePair<string, List<Dictionary<string, object>>>(text, rows);
            }
            catch (Exception e)
            {
                d.Warnings.Add(table + ".json: " + e.Message);
            }
            return rows;
        }

        /// <summary>CombatPower.json(객체 하나)에서 가중치를 읽는다. 없거나 틀리면 기본값을 쓴다.</summary>
        private void LoadCombatPower(Func<string, string> readTable)
        {
            try
            {
                string text = readTable("CombatPower");
                Dictionary<string, object> o = text == null ? null : MiniJson.AsObject(MiniJson.Parse(text));
                if (o == null) return;
                GameViewer.Core.Logic.CombatPowerRule r = new GameViewer.Core.Logic.CombatPowerRule();
                r.OffenseWeight = MiniJson.Num(o, "OffenseWeight", r.OffenseWeight); r.DefenseWeight = MiniJson.Num(o, "DefenseWeight", r.DefenseWeight); r.MaxHpWeight = MiniJson.Num(o, "MaxHpWeight", r.MaxHpWeight);
                if (r.OffenseWeight >= 0 && r.DefenseWeight >= 0 && r.MaxHpWeight >= 0) CombatPower = r;
            }
            catch (Exception e) { Warnings.Add("CombatPower.json: " + e.Message); }
        }

        /// <summary>몬스터 하나의 전투력(표에 없으면 0). 한 번 구한 값은 기억한다.</summary>
        public uint MonsterPower(uint monsterId)
        {
            uint p;
            if (_monsterPower.TryGetValue(monsterId, out p)) return p;
            MonsterRow r;
            p = Monsters.TryGetValue(monsterId, out r) ? CombatPower.OfMonster(r.Attack, r.Defense, r.MaxHp, r.AttackIntervalMs) : 0u;
            _monsterPower[monsterId] = p;
            return p;
        }

        /// <summary>내 전투력(myPower) 대비 몬스터의 강함 단계.</summary>
        public GameViewer.Core.Logic.StrengthTier MonsterTier(uint monsterId, uint myPower) { return GameViewer.Core.Logic.MonsterStrength.Tier(MonsterPower(monsterId), myPower); }

        public string HeroName(uint id) { HeroRow r; return Heroes.TryGetValue(id, out r) ? r.Name : "#" + id; }
        public string MonsterName(uint id) { MonsterRow r; return Monsters.TryGetValue(id, out r) ? r.Name : "#" + id; }
        public string SkillName(uint id) { SkillRow r; return Skills.TryGetValue(id, out r) ? r.Name : (id >= GameViewer.Core.World.WorldModel.BasicAttackSkillIdBase ? "기본 공격" : "#" + id); }
        public string StatusName(uint id) { StatusRow r; return Statuses.TryGetValue(id, out r) ? r.Name : "#" + id; }
        public SkillRow Skill(uint id) { SkillRow r; return Skills.TryGetValue(id, out r) ? r : null; }
        public HeroRow Hero(uint id) { HeroRow r; return Heroes.TryGetValue(id, out r) ? r : null; }
        public MonsterRow Monster(uint id) { MonsterRow r; return Monsters.TryGetValue(id, out r) ? r : null; }
        public BossRow BossOf(uint monsterId) { BossRow r; return Bosses.TryGetValue(monsterId, out r) ? r : null; }
        public StatusRow Status(uint id) { StatusRow r; return Statuses.TryGetValue(id, out r) ? r : null; }

        /// <summary>영웅 ID 목록(오름차순). 영웅 선택 화면과 같은 순서가 필요한 곳에서 쓴다.</summary>
        public List<uint> HeroIds()
        {
            List<uint> ids = new List<uint>(Heroes.Keys);
            ids.Sort();
            return ids;
        }

        /// <summary>스킬의 개방 조건. 표에 없으면 처음부터 쓰는 무료 스킬로 본다.</summary>
        public SkillUnlockRow UnlockOf(uint heroId, uint skillId) { SkillUnlockRow r; return SkillUnlocks.TryGetValue(((ulong)heroId << 32) | skillId, out r) ? r : new SkillUnlockRow(); }

        public List<uint> SkillsOf(uint heroId)
        {
            List<uint> l;
            return HeroSkills.TryGetValue(heroId, out l) ? l : new List<uint>();
        }

        /// <summary>heroId 가 0 이면 서버 기본 영웅 — 모르므로 ID 가 가장 작은 영웅으로 추정한다.</summary>
        public uint ResolveHeroId(uint heroId)
        {
            if (heroId != 0) return heroId;
            uint best = 0;
            foreach (uint id in Heroes.Keys) if (best == 0 || id < best) best = id;
            return best;
        }
    }
}
