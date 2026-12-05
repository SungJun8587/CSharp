//***************************************************************************
// GameViewer.Tests : 의존성 없는 콘솔 테스트. mono/mcs 와 dotnet 양쪽에서 동작한다. 종료 코드 0 = 전부 통과.
//  - 패킷 크기를 C++ sizeof 표(cpp_packet_sizes.txt)와 대조
//  - 프레이머/파서/JSON/데이터 로더/월드 모델 단위 테스트
//  - 가짜 Gateway(TCP)를 띄워 로그인 -> 입장 -> 전투 패킷 -> 명령 송신까지 왕복 테스트
//***************************************************************************
using System;
using System.Collections.Generic;
using System.IO;

namespace GameViewer.Tests
{
    public static class T
    {
        public static int Passed, Failed;
        public static void Check(bool ok, string what)
        {
            if (ok) { ++Passed; return; }
            ++Failed; Console.WriteLine("  FAIL: " + what);
        }
        public static void Eq<A>(A expect, A actual, string what)
        {
            if (EqualityComparer<A>.Default.Equals(expect, actual)) { ++Passed; return; }
            ++Failed; Console.WriteLine("  FAIL: " + what + " expected=" + expect + " actual=" + actual);
        }
        public static void Near(double expect, double actual, double eps, string what)
        {
            if (Math.Abs(expect - actual) <= eps) { ++Passed; return; }
            ++Failed; Console.WriteLine("  FAIL: " + what + " expected=" + expect + " actual=" + actual);
        }
        public static void Run(string name, Action a)
        {
            Console.WriteLine("[" + name + "]");
            try { a(); }
            catch (Exception e) { ++Failed; Console.WriteLine("  EXCEPTION: " + e); }
        }
    }

    public static class Program
    {
        /// <summary>테스트 파일/폴더를 실행 위치 기준으로 찾는다.</summary>
        public static string Dir(string sub)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] cands = new string[] { Path.Combine(baseDir, sub), sub, Path.Combine(baseDir, ".." + Path.DirectorySeparatorChar + sub) };
            foreach (string c in cands) if (Directory.Exists(c) || File.Exists(c)) return c;
            return sub;
        }

        /// <summary>GameViewer 의 Assets 폴더(sprites.json 이 있는 곳)를 실행 위치에서 위로 올라가며 찾는다. 시험은 GameViewer 밖(GameTest)에 있으므로 Assets\ 와 GameViewer\Assets\ 를 모두 본다. 없으면 null.</summary>
        public static string AssetsDir()
        {
            for (string d = AppDomain.CurrentDomain.BaseDirectory; d != null; d = Path.GetDirectoryName(d))
            {
                string a = Path.Combine(d, "Assets");
                if (File.Exists(Path.Combine(a, "sprites.json"))) return a;
                a = Path.Combine(d, "GameViewer", "Assets");
                if (File.Exists(Path.Combine(a, "sprites.json"))) return a;
            }
            return null;
        }

        public static int Main(string[] args)
        {
            GameViewer.Core.Ui.NpcDialogWindow.DefaultCharMs = 0;      // 대화창 시험은 글이 한 번에 보이는 쪽을 쓴다(나타나는 효과는 NpcTests.Dialog 가 따로 시험한다)
            T.Run("packet sizes vs C++ sizeof", PacketTests.SizesMatchCpp);
            T.Run("packet defs vs server generated", PacketTests.MatchesServerGenerated);
            T.Run("packet field layout vs server generated", PacketTests.FieldLayoutMatchesServer);
            T.Run("framer", PacketTests.Framer);
            T.Run("parsers", PacketTests.Parsers);
            T.Run("builders", PacketTests.Builders);
            T.Run("minijson", DataTests.MiniJsonBasics);
            T.Run("gamedata", DataTests.GameDataLoads);
            T.Run("skill unlocks", DataTests.SkillUnlocks);
            T.Run("gamedata without files", DataTests.GameDataLoadsWithoutFiles);
            T.Run("hero ids", DataTests.HeroIdsSorted);
            T.Run("core has no ui dependency", DataTests.CoreHasNoUiDependency);
            T.Run("zone theme", ZoneThemeTests.Basics);
            T.Run("zone gates", ZoneThemeTests.Gates);
            T.Run("zone terrain pick", ZoneThemeTests.TestTerrainPick);
            T.Run("zone terrain data", ZoneThemeTests.TestTerrainData);
            T.Run("terrain cheat packets", WorldTests.TerrainCheat);
            T.Run("zone all spawns", ZoneThemeTests.TestAllSpawns);
            T.Run("gate travel steps", ZoneThemeTests.GateTravelSteps);
            T.Run("gate keepers", ZoneThemeTests.GateKeepers);
            T.Run("demo gate arrival", DemoTests.GateArrival);
            T.Run("boss stage fx", BossFxTests.Stage);
            T.Run("sfx synth", SfxTests.SynthIsSane);
            T.Run("sfx wav", SfxTests.WavHeader);
            T.Run("sfx rules", SfxTests.Rules);
            T.Run("skill bar order", SkillBarTests.Order);
            T.Run("boss presentation rules", BossFxTests.All);
            T.Run("damage number style", BossFxTests.Damage);
            T.Run("hit materials", HitMaterialTests.All);
            T.Run("light rules", LightTests.All);
            T.Run("weather and day/night rules", WeatherTests.All);
            T.Run("map decoration placement", DecorTests.All);
            T.Run("shared render math", MxTests.All);
            T.Run("ping meter", PingTests.Meter);
            T.Run("ping packets", PingTests.Packets);
            T.Run("ping session", PingTests.Session);
            T.Run("config", DataTests.Config);
            T.Run("world: move/spawn", WorldTests.MoveAndSpawn);
            T.Run("world: AOI reset and replay", AoiResetTests.Replay);
            T.Run("exp and level", WorldTests.ExpAndLevel);
            T.Run("level up effect", WorldTests.LevelUpEffect);
            T.Run("sprites match monster table", DataTests.SpritesMatchMonsters);
            T.Run("rank and pet icon assets", DataTests.RankAndPetIcons);
            T.Run("wallet", WorldTests.Wallet);
            T.Run("world: damage/death/respawn", WorldTests.DamageDeathRespawn);
            T.Run("world: combat power", WorldTests.CombatPower);
            T.Run("pet: packets", PetTests.Packets);
            T.Run("pet: power preview", PetTests.Preview);
            T.Run("power: packets", PowerTests.Packets);
            T.Run("power: texts", PowerTests.Text);
            T.Run("power: source", PowerTests.Source);
            T.Run("power: window", PowerTests.Window);
            T.Run("player: nicknames", PetTests.PlayerNames);
            T.Run("pet: zone gate and tint", PetTests.ZoneGate);
            T.Run("pet: follow", PetTests.Follow);
            T.Run("pet: never hidden behind the hero", PetTests.NotHidden);
            T.Run("pet: attack scene look", PetTests.AttackLook);
            T.Run("pet: attack scene", PetTests.Attack);
            T.Run("pet: world flow", PetTests.WorldFlow);
            T.Run("pet: book rules", PetTests.BookRules);
            T.Run("pet: request packets and result", PetTests.ReqPackets);
            T.Run("pet: window", PetTests.Window);
            T.Run("pet: tier table", PetTests.TierTable);
            T.Run("admin: packets", AdminClientTests.Packets);
            T.Run("admin: sim packets", AdminClientTests.SimPackets);
            T.Run("admin: window", AdminClientTests.Window);
            T.Run("admin: rank and merit modes", AdminClientTests.RankMerit);
            T.Run("admin: combat power tab", AdminClientTests.CombatTab);
            T.Run("admin: combat power tab what-if (equipment/accessory)", AdminClientTests.CombatTabWhatIf);
            T.Run("admin: reopen state", AdminClientTests.ReopenState);
            T.Run("admin: larger window and grouped combat tab", AdminClientTests.SimLayout);
            T.Run("admin: typing in the amount box", AdminClientTests.AmountTyping);
            T.Run("admin: mail tab", AdminClientTests.MailTab);
            T.Run("admin: server info packet", ServerInfoTests.Packet);
            T.Run("admin: server settings tab", ServerInfoTests.Tab);
            T.Run("admin: server list packet", ServerInfoTests.ListPacket);
            T.Run("admin: server tab picks a server", ServerInfoTests.ServerPick);
            T.Run("settings: auto teleport lives under the item tab", ServerInfoTests.TeleportSetting);
            T.Run("mail: packets", MailClientTests.Packets);
            T.Run("mail: text", MailClientTests.Text);
            T.Run("mail: model", MailClientTests.Model);
            T.Run("mail: backend", MailClientTests.Backend);
            T.Run("monster strength: tiers", MonsterStrengthTests.Tiers);
            T.Run("monster strength: help texts", MonsterStrengthTests.HelpTexts);
            T.Run("monster strength: power", MonsterStrengthTests.Power);
            T.Run("monster strength: weights", MonsterStrengthTests.Weights);
            T.Run("hero: packet", HeroTests.Packet);
            T.Run("hero: world", HeroTests.World);
            T.Run("hero: window", HeroTests.Window);
            T.Run("ui: window size tiers", HeroTests.WindowTiers);
            T.Run("ui: skill window", HeroTests.SkillBook);
            T.Run("hero: texts", HeroTests.Texts);
            T.Run("hero: keys", HeroTests.Keys);
            T.Run("world: skills", WorldTests.Skills);
            T.Run("skill shapes: data", SkillAimTests.DataShapes);
            T.Run("skill shapes: request values", SkillAimTests.Resolve);
            T.Run("skill shapes: effects", SkillAimTests.Effects);
            T.Run("monster traits", AttackPoseTests.Traits);
            T.Run("attack pose: strike", AttackPoseTests.Strike);
            T.Run("attack pose: styles", AttackPoseTests.Styles);
            T.Run("attack pose: cast and kinds", AttackPoseTests.CastAndKinds);
            T.Run("attack pose: baked frames", AttackPoseTests.BakedFrames);
            T.Run("attack pose: hit reaction", AttackPoseTests.HitReaction);
            T.Run("attack pose: swipe and world", AttackPoseTests.SwipeAndWorld);
            T.Run("tension: low hp", TensionTests.LowHp);
            T.Run("tension: heartbeat", TensionTests.Heartbeat);
            T.Run("tension: kill streak", TensionTests.Streak);
            T.Run("tension: threats", TensionTests.Threats);
            T.Run("tension: boss warning", TensionTests.BossWarning);
            T.Run("tension: streak in world", TensionTests.StreakInWorld);
            T.Run("tension: sfx", TensionTests.SfxMapping);
            T.Run("world: status", WorldTests.Status);
            T.Run("demo: simulation", DemoTests.SimulationRuns);
            T.Run("demo: client commands", DemoTests.ClientCommandsReachTheSimulator);
            T.Run("demo: dead cannot act", DemoTests.DeadCannotAct);
            T.Run("attendance: packets", AttendanceViewTests.Packets);
            T.Run("teleport: packets", TeleportTests.Packets);
            T.Run("teleport: world applies", TeleportTests.WorldApplies);
            T.Run("teleport: data and text", TeleportTests.DataAndText);
            T.Run("teleport: applicable", TeleportTests.Applicable);
            T.Run("attendance: world", AttendanceViewTests.WorldApplies);
            T.Run("attendance: data", AttendanceViewTests.DataTable);
            T.Run("attendance: window", AttendanceViewTests.Window);
            T.Run("attendance: event configurations", AttendanceViewTests.Configurations);
            T.Run("enhance: packets", EnhanceViewTests.Packets);
            T.Run("enhance: world", EnhanceViewTests.WorldApplies);
            T.Run("enhance: data table", EnhanceViewTests.DataTable);
            T.Run("enhance: rules", EnhanceViewTests.Rules);
            T.Run("enhance: window", EnhanceViewTests.Window);
            T.Run("growth: packets", GrowthViewTests.Packets);
            T.Run("growth: world", GrowthViewTests.WorldApplies);
            T.Run("growth: data", GrowthViewTests.DataTable);
            T.Run("growth: rules", GrowthViewTests.Rules);
            T.Run("growth: window", GrowthViewTests.Window);
            T.Run("items: packets", ItemTests.Packets);
            T.Run("items: world", ItemTests.WorldApplies);
            T.Run("items: potion pick and keys", ItemTests.PotionPick);
            T.Run("items: potion policy and auto use", ItemTests.PotionPolicyAndAuto);
            T.Run("items: pickup flow", ItemTests.PickupFlow);
            T.Run("items: pickup effects", ItemTests.PickupFx);
            T.Run("items: server bag", ItemTests.ServerBag);
            T.Run("items: coin effects and dock flash", ItemTests.CoinFx);
            T.Run("items: demo potions", ItemTests.DemoPotions);
            T.Run("scenic: density", ScenicTests.Density);
            T.Run("scenic: prefers roads", ScenicTests.PrefersRoad);
            T.Run("scenic: avoids a dense grove", ScenicTests.AvoidsDenseForest);
            T.Run("scenic: open point", ScenicTests.OpenPoint);
            T.Run("scenic: road names", ScenicTests.RoadNames);
            T.Run("scenic: face while walking", ScenicTests.FaceAim);
            T.Run("autopilot prefers an open-ground monster", SessionTests.AutoPilotPrefersOpenGround);
            T.Run("autopilot resumes auto after a picked chase", SessionTests.AutoPilotResumesAfterChase);
            T.Run("rush: route planner", RushTests.Planner);
            T.Run("rush: zone 1 routes", RushTests.PlannerOnZoneData);
            T.Run("rush: npc walk accepted by server", RushTests.NpcRushLegsAcceptedByServer);
            T.Run("rush: planned legs are accepted by the server block map", RushTests.PlannerLegsAcceptedByServer);
            T.Run("bossmap: rush to spot", NpcTests.RushToSpot);
            T.Run("autobutton: rules", AutoButtonTests.Rules);
            T.Run("autobutton: with rush", AutoButtonTests.WithRush);
            T.Run("bossmap: marks", BossMapTests.Marks);
            T.Run("bossmap: hit test", BossMapTests.HitTest);
            T.Run("npc: packets", NpcTests.Packets);
            T.Run("npc: table", NpcTests.Table);
            T.Run("npc: rules", NpcTests.Rules);
            T.Run("npc: dialog", NpcTests.Dialog);
            T.Run("npc: guide", NpcTests.Guide);
            T.Run("npc: rush to npc", NpcTests.RushToNpc);
            T.Run("rank: packets", RankTests.Packets);
            T.Run("rank: table", RankTests.Table);
            T.Run("rank icon shapes", RankTests.Shapes);
            T.Run("rank: world", RankTests.WorldApply);
            T.Run("equip: packets", EquipUiTests.Packets);
            T.Run("equip: world", EquipUiTests.World);
            T.Run("equip: table", EquipUiTests.Table);
            T.Run("equip: bag tab", EquipUiTests.BagTab);
            T.Run("equip: gain packets", EquipUiTests.GainPackets);
            T.Run("equip: gain world", EquipUiTests.GainWorld);
            T.Run("equip: gain prompt", EquipUiTests.GainPrompt);
            T.Run("equip: bag wear", EquipUiTests.BagWear);
            T.Run("equip: names", EquipUiTests.Names);
            T.Run("equip: hero window", EquipUiTests.Window);
            T.Run("equip: admin slots", EquipUiTests.AdminSlots);
            T.Run("equip: admin auto tier", EquipUiTests.AdminAutoTier);
            T.Run("accessory: packets", AccessoryUiTests.Packets);
            T.Run("accessory: world", AccessoryUiTests.World);
            T.Run("accessory: table", AccessoryUiTests.Table);
            T.Run("accessory: bag tab", AccessoryUiTests.Window);
            T.Run("accessory: hero tab", AccessoryUiTests.HeroTab);
            T.Run("accessory: server source", AccessoryUiTests.ServerSource);
            T.Run("hero: nickname and rank box", HeroTests.NicknameRank);
            T.Run("npc: world map click", EquipUiTests.MapNpc);
            T.Run("rank: rules", RankTests.Rules);
            T.Run("rank: guide", RankTests.Guide);
            T.Run("rank: dialog", RankTests.Dialog);
            T.Run("rush: boss rush in demo", RushTests.RushInDemo);
            T.Run("boss attack fx rules", BossAttackTests.Rules);
            T.Run("potion fx rules", PotionFxTests.Rules);
            T.Run("boss view: data", BossViewTests.BossData);
            T.Run("boss view: phases", BossViewTests.PhaseTracking);
            T.Run("boss view: ghost hp / shake", BossViewTests.GhostHpAndShake);
            T.Run("entity: walking", BossViewTests.Walking);
            T.Run("demo: boss", BossViewTests.DemoBoss);
            T.Run("session e2e (fake gateway)", SessionTests.EndToEnd);
            T.Run("session: failures", SessionTests.Failures);
            T.Run("session: skill book", SessionTests.SkillBook);
            T.Run("account: packets", AccountFlowTests.Packets);
            T.Run("account: input checks and options", AccountFlowTests.Checks);
            T.Run("account: login / character flow", AccountFlowTests.Flow);
            T.Run("account: rejected login, legacy login", AccountFlowTests.LoginRejectedAndLegacy);
            T.Run("account: token reconnect", AccountFlowTests.TokenReconnect);
            T.Run("account: adopt login across sessions", AccountFlowTests.AdoptLoginAcrossSessions);
            T.Run("account: saved login store", AccountFlowTests.SavedLoginStore);
            T.Run("account: seeded (auto) login", AccountFlowTests.SeededLogin);
            T.Run("account: seeded token rejected", AccountFlowTests.SeededTokenRejected);
            T.Run("autopilot", SessionTests.AutoPilotChasesAndAttacks);
            T.Run("autopilot routes around obstacles", SessionTests.AutoPilotRoutesAroundObstacles);
            T.Run("autopilot prefers a nearby boss", SessionTests.AutoPilotPrefersNearbyBoss);
            T.Run("live: settings", LiveTests.Settings);
            T.Run("forest: path", ForestTests.Path);
            T.Run("forest: camera", ForestTests.Camera);
            T.Run("forest: layout", ForestTests.Layout);
            T.Run("forest: meshes", ForestTests.Meshes);
            T.Run("forest: textures", ForestTests.Textures);
            T.Run("forest: shadow and sun", ForestTests.Shadow);
            T.Run("forest: shader text", ForestTests.ShaderText);
            T.Run("forest: assets", ForestTests.Assets);
            T.Run("forest: hero models", ForestTests.HeroModels);
            T.Run("forest: hero meshes", ForestTests.HeroMeshes);
            T.Run("zone camera: basics", ZoneCameraTests.Basics);
            T.Run("zone camera: round trip", ZoneCameraTests.RoundTrip);
            T.Run("zone camera: GL matrix", ZoneCameraTests.MatrixMatchesProject);
            T.Run("zone camera: local approximation", ZoneCameraTests.LocalApproximation);
            T.Run("zone camera: local view", ZoneCameraTests.LocalViewIsExactAtItsPoint);
            T.Run("zone camera: ground bounds", ZoneCameraTests.GroundBoundsCoverScreen);
            T.Run("forest: hero stage", ForestTests.HeroStage);
            T.Run("pandas: clearings", PandaTests.Clearings);
            T.Run("pandas: models", PandaTests.Mesh);
            T.Run("pandas: troop", PandaTests.Troop);
            T.Run("pandas: poses", PandaTests.Poses);
            T.Run("pandas: limbs", PandaTests.Limbs);
            T.Run("pandas: rolling and neck", PandaTests.Rolling);
            T.Run("pandas: play pairs", PandaTests.Pairs);
            T.Run("pandas: tree pandas", PandaTests.TreePandas);
            T.Run("live: reconnect policy", LiveTests.ReconnectPolicyTest);
            T.Run("live: reconnect session", LiveTests.ReconnectSession);
            T.Run("live: combo", LiveTests.Combo);
            T.Run("live: hit feedback in world", LiveTests.WorldFeedback);
            T.Run("live: zone intro", LiveTests.Intro);
            T.Run("live: map projection", LiveTests.MapProj);
            T.Run("live: log tabs", LiveTests.LogTabs);
            T.Run("live: status looks", LiveTests.StatusLooks);
            T.Run("live2: bgm synth", Live2Tests.BgmSynthTest);
            T.Run("live2: bgm director", Live2Tests.Director);
            T.Run("live2: key bindings", Live2Tests.Keys);
            T.Run("live2: skill tips", Live2Tests.Tips);
            T.Run("live2: server list", Live2Tests.Servers);
            T.Run("live2: server probe", Live2Tests.Probe);
            T.Run("live2: feedback scale / settings", Live2Tests.FeedbackScale);
            T.Run("ui: widgets", UiTests.Widgets);
            T.Run("ui: lists", UiTests.Lists);
            T.Run("ui: bag model", UiTests.Bag);
            T.Run("ui: manager", UiTests.Manager);
            T.Run("ui: dialogs", UiTests.Dialogs);
            T.Run("ui: inventory", UiTests.InventoryScreen);
            T.Run("ui: bag expand", UiTests.BagExpand);
            T.Run("ui: potion row (no slot)", UiTests.PotionRow);
            T.Run("ui: shop", UiTests.ShopScreen);
            T.Run("ui: shop packages", UiTests.ShopPackages);
            T.Run("ui: shop server data", UiTests.ShopServerData);
            T.Run("quest: tables", QuestTests.RealTables);
            T.Run("quest: red diamond rewards", QuestTests.RedDiamondRewards);
            T.Run("quest: chains", QuestTests.Chains);
            T.Run("quest: client names", QuestTests.ClientNames);
            T.Run("quest: places", QuestTests.WorldPlaces);
            T.Run("quest: economy", QuestTests.Economy);
            T.Run("quest: rejects", QuestTests.Rejects);
            T.Run("quest: indexes", QuestTests.Indexes);
            T.Run("quest: engine", QuestTests.Engine);
            T.Run("quest: state wire", QuestTests.Wire);
            T.Run("quest: packets", QuestTests.Packets);
            T.Run("quest: constants", QuestTests.Constants);
            T.Run("quest view: packets", QuestViewTests.Packets);
            T.Run("quest view: tables", QuestViewTests.Tables);
            T.Run("quest view: world", QuestViewTests.World);
            T.Run("quest view: builder", QuestViewTests.Builder);
            T.Run("quest view: backend", QuestViewTests.Backend);
            T.Run("quest view: guide", QuestViewTests.Guide);
            T.Run("quest view: dump", QuestViewTests.Dump);
            T.Run("quest view: window", QuestViewTests.QuestScreen);
            T.Run("quest view: npc window", QuestViewTests.NpcScreen);
            T.Run("quest view: tracker", QuestViewTests.Tracker);
            T.Run("quest view: tracker lines", QuestViewTests.TrackerLines);
            T.Run("region: contains", RegionTests.Contains);
            T.Run("region: tracking and banner", RegionTests.Tracking);
            T.Run("region: zone1 bamboo", RegionTests.Zone1Bamboo);
            T.Run("map: baking", MapTests.Baking);
            T.Run("map: overview", MapTests.Overview);
            T.Run("map: chunk seams", MapTests.Seams);
            T.Run("map: attach to zone data", MapTests.Attach);
            T.Run("ui: mail", UiTests.MailScreen);
            T.Run("ui: mail detail", UiTests.MailDetailScreen);
            T.Run("ui: settings", UiTests.SettingsScreen);
            T.Run("ui: dock", UiTests.DockBar);
            T.Run("model3d: loader", Model3DTests.Loader);
            T.Run("model3d: skinning", Model3DTests.Skinning);
            T.Run("model3d: sampling", Model3DTests.Sampling);
            T.Run("model3d: animator", Model3DTests.Animator);
            T.Run("model3d: camera", Model3DTests.Camera);
            T.Run("model3d: registry", Model3DTests.Registry);
            T.Run("model3d: vertex buffer", Model3DTests.VertexBuffer);
            T.Run("model3d: manifest", Model3DTests.Manifest);
            T.Run("model3d: real models", Model3DTests.RealModels);
            T.Run("config: renderer option", UiTests.RendererOption);
            T.Run("ui: draw checks", UiTests.DrawChecks);

            Console.WriteLine();
            Console.WriteLine("passed " + T.Passed + ", failed " + T.Failed);
            return T.Failed == 0 ? 0 : 1;
        }
    }
}
