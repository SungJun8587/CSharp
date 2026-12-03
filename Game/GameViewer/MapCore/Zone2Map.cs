// Zone2Map.cs : 존 2 "약초 들판과 버섯 늪"의 설계. 같은 인자면 항상 같은 맵이다.
//
//   월드 1000 x 1000 (칸 2, 500 x 500 칸). 서쪽 관문(0, 500)은 존 1 로 이어지고(도착 (14, 500)), 약초꾼 무(NPC 2)의 약초 막사가 그 바로 안쪽(26, 506)에 있다.
//   막사는 안전한 초입이다: 천막 집, 약초밭 울타리, 모닥불, 가로등. 초입 둘레의 작은 무리(꼬마 새, 분홍 슬라임)만 가까이 있다.
//   도로(흙길, 폭 약 6.4)  M 서쪽 관문 -> 약초 막사 -> 중앙 -> 보스 공터 / N 중앙 -> 북동쪽 전망터(개울 다리), G 약초 막사 -> 북서쪽 숲 끝(개울 다리) / E 보스 공터 -> 동쪽 바위 언덕 /
//                          S 보스 공터 -> 남쪽 숲길 / W 중앙 -> 남서쪽 초원 / X 동쪽 -> 버섯 늪
//   물: 북동에서 서쪽으로 흐르는 개울(도로 N, G 가 지나는 곳만 다리), 남동쪽 버섯 늪의 못 네 개(물은 걸을 수 없고 둘레는 모래 둑).
//   지형: 서쪽은 꽃 핀 약초 들판, 북쪽/중앙은 풀밭과 숲 군락, 남동쪽은 어두운 버섯 늪(숲 바닥), 동쪽은 바위 언덕, 북동쪽에 버섯 숲.
//   스폰: Spawn 표의 존 2 행과 같다(폭탄 괴물 14 / 들비둘기 27 / 꼬마 새 28 / 분홍 슬라임 29 / 독버섯 5, 보스 공터에 왕 슬라임 101).
//   대나무 군락: 남서쪽 초원 끝(285, 858)의 타원 숲(존 1 의 군락과 다른 곳). 도로 W 끝에서 오솔길이 숲을 가로지르고 쉼터 공터에 대나무 장인 죽봉(NPC 6)이 있다.
//   지역 이름: 약초 들판, 버섯 늪, 바위 언덕, 버섯 숲, 남서쪽 대나무 군락(미니맵/월드맵에 이름이 보이고 들어서면 알림).
//   여름 느낌: 바닥은 tile_u_*(풀/흙/이끼 낀 돌/어두운 숲 바닥, 물가는 풀 섞인 진흙길), 나무는 푸른 활엽수 8종(tree_u, 꽃 핀 벚꽃/흰꽃 나무 2종은 뺐다)과 덤불 10종(bush_u)이다(Tools/AddSummerArt.py 가 Atlas 에 덧붙인다).
//   식생 그림: 소나무 7종(pine_k), 풀 3종(bush_k3..5), 바위 5종(rock_k)은 시트에서 잘라 Atlas 에 덧붙인 것이다(Tools/AddKoreanNatureArt.py). 가을 단풍나무(tree_k)와 노란 덤불(bush_k1, bush_k2)은 더 이상 쓰지 않지만 Atlas 에는 남아 있다.
using System;
using System.Collections.Generic;

namespace Game.MapCore;

public static class Zone2Map
{
    public const uint ZoneId = 2;

    public const float GateX = 14f, GateY = 500f;                  // 서쪽 관문 도착 지점(ZoneLink 의 TargetX/TargetY)
    public const float CampX = 40f, CampY = 520f;                   // 약초 막사
    public const float BossX = 560f, BossY = 600f, BossClearing = 48f;
    public const float RoadHalf = 3.2f;

    // 존 2 식생 그림(AddNatureTemplates). 이름 앞부분(pine_/tree_/bush_)은 그리기 코드의 바람 흔들림 규칙과 같다.
    private static readonly string[] Pines = { "pine_k1", "pine_k2", "pine_k3", "pine_k4", "pine_k5", "pine_k6", "pine_k7" };
    private static readonly string[] Leafy = { "tree_u1", "tree_u2", "tree_u3", "tree_u4", "tree_u5", "tree_u6", "tree_u9", "tree_u10" };         // tree_u7(분홍)/tree_u8(흰색)은 꽃 핀 나무라 여름 맵에 쓰지 않는다
    private static readonly string[] Shrubs = { "bush_u1", "bush_u2", "bush_u3", "bush_u4", "bush_u5", "bush_u6", "bush_u7", "bush_u8", "bush_u9", "bush_u10" };
    private static readonly string[] Grasses = { "bush_k3", "bush_k4", "bush_k5" };
    private static readonly string[] Rocks = { "rock_k1", "rock_k2", "rock_k3", "rock_k4", "rock_k5" };

    private static string[] Join(params string[][] parts)
    {
        List<string> all = new List<string>();
        foreach (string[] p in parts) all.AddRange(p);
        return all.ToArray();
    }

    /// <summary>존 2 의 소나무/활엽수/덤불/풀/바위 템플릿. 그림이 없으면(Atlas 에 이 이름이 없으면) 기본 크기의 색 사각형으로 계속 동작한다. 충돌은 줄기/바위 아래쪽의 작은 원이다(수관 아래로는 걸을 수 있다).</summary>
    internal static void AddNatureTemplates(MapFile m, AtlasFile? a)
    {
        void Add(ObjectTemplate t) { m.Templates[t.Name] = t; }
        // 소나무: 이름, 기본 가로/세로(월드), 가중치, 차지 반경, 충돌 반경
        (string N, float W, float H, float Wt, float R, float C)[] pines =
        {
            ("pine_k1", 8.7f, 8.7f, 3f, 2.8f, 0.9f), ("pine_k2", 8.3f, 8.2f, 3f, 2.7f, 0.8f), ("pine_k3", 4.6f, 6.9f, 2.5f, 1.9f, 0.55f), ("pine_k4", 8.5f, 7.4f, 3f, 2.7f, 0.8f),
            ("pine_k5", 7.4f, 7.5f, 2.5f, 2.5f, 0.75f), ("pine_k6", 6.1f, 6.9f, 2.5f, 2.2f, 0.65f), ("pine_k7", 7.0f, 7.3f, 2.5f, 2.4f, 0.7f),
        };
        foreach (var p in pines) Add(Zone1Map.Tpl(p.N, a, p.W, p.H, 0.97f, p.Wt, p.R, true, Zone1Map.Circle(0, -0.4f, p.C)));
        // 여름 활엽수(tree_u*, 시트에서 잘라 Atlas 에 덧붙인 것: Tools/AddSummerArt.py)와 덤불(bush_u*). 크기는 그림에서 읽고, 충돌은 줄기 아래쪽의 작은 원이다.
        for (int i = 1; i <= 10; ++i) if (i != 7 && i != 8) Add(Zone1Map.Tpl("tree_u" + i, a, 7f, 8.5f, 0.97f, 1.2f, 2.6f, true, Zone1Map.Circle(0, -0.4f, 0.75f)));
        for (int i = 1; i <= 10; ++i) { bool big = i <= 3; Add(Zone1Map.Tpl("bush_u" + i, a, 4.5f, 4f, 0.92f, 2f, big ? 1.9f : 1.3f, false, Zone1Map.Circle(0, -0.5f, big ? 1.1f : 0.8f))); }
        Add(Zone1Map.Tpl("bush_k3", a, 4.1f, 3.3f, 0.92f, 1.5f, 1.0f, false));                       // 풀 무더기(걸을 수 있다)
        Add(Zone1Map.Tpl("bush_k4", a, 5.4f, 3.6f, 0.92f, 1.5f, 1.2f, false));
        Add(Zone1Map.Tpl("bush_k5", a, 4.2f, 3.3f, 0.92f, 1.5f, 1.0f, false));
        Add(Zone1Map.Tpl("rock_k1", a, 3.8f, 3.7f, 0.94f, 3f, 1.8f, false, Zone1Map.Circle(0, -0.8f, 1.4f)));
        Add(Zone1Map.Tpl("rock_k2", a, 5.0f, 5.0f, 0.94f, 2f, 2.3f, false, Zone1Map.Circle(0, -1.0f, 1.9f)));
        Add(Zone1Map.Tpl("rock_k3", a, 5.3f, 3.2f, 0.94f, 2f, 2.0f, false, Zone1Map.Circle(0, -0.7f, 1.7f)));
        Add(Zone1Map.Tpl("rock_k4", a, 7.1f, 5.5f, 0.94f, 1f, 3.0f, false, Zone1Map.Circle(0, -1.5f, 2.8f)));
        Add(Zone1Map.Tpl("rock_k5", a, 8.0f, 6.9f, 0.94f, 0.6f, 3.5f, false, Zone1Map.Circle(0, -1.8f, 3.3f)));
        // 상점 가판: 약초꾼 무 뒤에 물약/약초 가판 하나(다른 가판 그림은 아틀라스에 있고 다른 존이 쓴다)
        Zone1Map.AddShop(m, a, "shop_alchemy");
        Zone1Map.AddTraining(m, a, "training_camp");
        // 항아리/단지: 작은 원 충돌
        (string N, float W, float H)[] jars = { ("jar_k1", 1.7f, 1.5f), ("jar_k2", 1.7f, 1.4f), ("jar_k3", 1.6f, 1.5f), ("jar_k4", 1.8f, 1.6f), ("jar_k5", 2.2f, 1.8f), ("jar_k6", 1.2f, 1.3f), ("jar_k7", 1.7f, 1.6f), ("jar_k8", 1.6f, 1.4f), ("jar_k9", 2.6f, 2.0f) };
        foreach (var j in jars) { ObjectTemplate jt = Zone1Map.Tpl(j.N, a, j.W, j.H, 0.94f, 0, 0, false, Zone1Map.Circle(0, -0.3f, j.W * 0.3f)); Zone1Map.Shrink(jt, JarScale); Add(jt); }
    }

    /// <summary>존 2 항아리/장독을 키우는 배율(그림 크기와 충돌 모양 모두): 가판 옆에서 작아 보이지 않는 크기.</summary>
    internal const float JarScale = 3.0f;
    /// <summary>야전 훈련교관(70, 520) 뒤 훈련소 그림을 놓는 점(Zone1Map.AddTraining 설명 참고).</summary>
    /// <summary>존 2 의 집(이끼 지붕 목조집 house_k5) 두 채: 중앙 야영지 장터의 판다 돌보미 담의 집, 대나무 숲 쉼터의 대나무 장인 죽봉의 집. 놓는 점은 집 아래쪽 가운데이고,
    /// NPC 는 집 문 앞 (놓는 점 + (0, 3))에 선다(담 (534, 502), 죽봉 (289, 860)). 월드는 y 순서로 그려서 NPC 의 y 가 집보다 커야 NPC 가 집에 가려지지 않는다.</summary>
    internal static readonly (float X, float Y, bool Flip)[] Houses = { (534f, 499f, false), (289f, 857f, true) };

    internal const float TrainingX = 69.6f, TrainingY = 525.4f;

    /// <summary>들판 꽃의 색을 여름 들꽃으로 섞는다: 흰 꽃 약 4할, 노랑 3할, 연보라 1.5할, 분홍 1.5할(분홍만 많으면 봄 들판처럼 보인다). 칸 위치로만 정해 같은 씨앗이면 늘 같다.</summary>
    private static void SummerFlowerMix(MapFile m)
    {
        for (int i = 0; i < m.Objects.Count; ++i)
        {
            MapObject o = m.Objects[i];
            if (o.Template != "flowers_a" && o.Template != "flowers_b") continue;
            int h = (int)((uint)(o.X * 7.31f + o.Y * 13.17f) * 2654435761u >> 24) % 100;        // 0..99, 위치에서 정해지는 값
            if (o.Template == "flowers_b") o.Template = h < 30 ? "flowers_b" : (h < 70 ? "flowers_c" : "flowers_d");
            else if (h < 25) o.Template = "flowers_c";
        }
    }

    private const ushort Grass = Zone1Map.Grass, Meadow = Zone1Map.Meadow, Dirt = Zone1Map.Dirt, Stone = Zone1Map.Stone, Sand = Zone1Map.Sand, Water = Zone1Map.Water, Bridge = Zone1Map.Bridge, Forest = Zone1Map.Forest;

    // 남서쪽 대나무 군락(존 1 의 군락과 다른 곳): 남서쪽 초원 끝의 타원 숲. 도로 W 의 끝에서 오솔길이 숲을 가로지르고 가운데 쉼터 공터에 숲지기가 산다.
    public const float BambooX = 285f, BambooY = 858f, BambooRx = 100f, BambooRy = 56f;
    public const string BambooRegionName = "남서쪽 대나무 군락";        // 이름에 "대나무 군락"이 들어 있어 존 1 의 군락처럼 '찍으면 안의 NPC 에게 간다'
    public const float BambooClearingR = 8.5f, TrailHalf = 2.4f;
    public const float BambooNpcX = 289f, BambooNpcY = 860f;          // 대나무 장인 죽봉(NPC 6)의 자리: 쉼터 공터
    public static readonly (float X, float Y)[] BambooTrail = { (150, 800), (190, 822), (232, 846), (270, 862), (315, 862), (358, 842), (400, 818) };

    private static bool InBamboo(float x, float y, float ts, int seed)
    {
        float e = Zone1Map.Ellipse(x, y, BambooX, BambooY, BambooRx, BambooRy), wob = 0.82f + 0.36f * MapNoise.ValueNoise((int)(x / ts), (int)(y / ts), 9, seed + 161);
        return e <= wob * wob;
    }

    /// <summary>대나무 군락: 타원(둘레 잡음) 안의 나무/덤불/바위류를 치우고 바닥을 숲 바닥으로 바꾼 뒤 대나무로 채운다. 오솔길과 쉼터 공터는 비운다. 두 번 해도 같은 결과다.</summary>
    public static void AddBambooGrove(MapFile m, int seed = 1)
    {
        float ts = m.TileSize; int W = m.Width, H = m.Height;
        List<(float X, float Y)> trail = Zone1Map.Smooth(BambooTrail, 10);
        float cx0 = BambooNpcX - 4f, cy0 = BambooNpcY + 2f;
        Func<float, float, float> trailDist = (x, y) => Math.Min(Zone1Map.DistTo(trail, x, y), (float)Math.Sqrt((x - cx0) * (x - cx0) + (y - cy0) * (y - cy0)) - (BambooClearingR - TrailHalf));
        m.Objects.RemoveAll(o => o.Template.StartsWith("bamboo_"));
        string[] cleared = Join(new[] { "stump", "log", "flowers_a", "flowers_b", "flowers_c", "flowers_d", "mushrooms" }, Pines, Leafy, Shrubs, Grasses, Rocks);
        m.Objects.RemoveAll(o => Array.IndexOf(cleared, o.Template) >= 0 && (InBamboo(o.X, o.Y, ts, seed) || trailDist(o.X, o.Y) < TrailHalf + 2.2f));
        m.Objects.RemoveAll(o => (o.Template == "tuft" || o.Template == "mushrooms") && trailDist(o.X, o.Y) < TrailHalf);
        float x0 = BambooX - BambooRx * 1.3f, x1 = BambooX + BambooRx * 1.3f, y0 = BambooY - BambooRy * 1.3f, y1 = BambooY + BambooRy * 1.3f;
        for (int y = Math.Max(0, (int)(y0 / ts)); y <= Math.Min(H - 1, (int)(y1 / ts)); ++y)                      // 숲 바닥(짙은 흙)
            for (int x = Math.Max(0, (int)(x0 / ts)); x <= Math.Min(W - 1, (int)(x1 / ts)); ++x)
            {
                ushort cur = m.Tiles[y * W + x];
                if ((cur == Grass || cur == Meadow) && InBamboo((x + 0.5f) * ts, (y + 0.5f) * ts, ts, seed)) m.Tiles[y * W + x] = Forest;
            }
        float tx0 = Math.Min(BambooTrail[0].X, x0) - 8f, ty0 = Math.Min(BambooTrail[0].Y, y0) - 8f, tx1 = Math.Max(BambooTrail[BambooTrail.Length - 1].X, x1) + 8f, ty1 = Math.Max(BambooTrail[BambooTrail.Length - 1].Y, y1) + 8f;
        for (int y = Math.Max(0, (int)(ty0 / ts)); y <= Math.Min(H - 1, (int)(ty1 / ts)); ++y)                    // 길 바닥(흙): 물과 다리는 건드리지 않는다
            for (int x = Math.Max(0, (int)(tx0 / ts)); x <= Math.Min(W - 1, (int)(tx1 / ts)); ++x)
            {
                ushort cur = m.Tiles[y * W + x]; if (cur == Water || cur == Bridge || cur == Stone || cur == Sand) continue;
                if (trailDist((x + 0.5f) * ts, (y + 0.5f) * ts) < TrailHalf) m.Tiles[y * W + x] = Dirt;
            }
        List<(float X, float Y)> keep = new List<(float, float)>();
        foreach (MapObject o in m.Objects) if (o.Template.StartsWith("house_") || o.Template == "crate" || o.Template == "sign" || o.Template == "lamp" || o.Template == "barrel" || o.Template == "campfire" || o.Template == "well" || o.Template == "fence_h" || o.Template.StartsWith("shop_") || o.Template.StartsWith("jar_")) keep.Add((o.X, o.Y));
        m.Regions.RemoveAll(r => r.Name == BambooRegionName);
        m.Regions.Add(new MapRegion { Name = BambooRegionName, Icon = "bamboo", Desc = "남서쪽 초원 끝의 대나무 숲. 대나무 장인이 숲 한가운데에 산다.", X = BambooX, Y = BambooY, Rx = BambooRx, Ry = BambooRy });
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = x0, MinY = y0, MaxX = x1, MaxY = y1, Density = 4f, Seed = seed * 11 + 41,
            Reject = (x, y) =>
            {
                if (!InBamboo(x, y, ts, seed)) return true;
                float td = trailDist(x, y);
                if (td < TrailHalf + 1.6f) return true;
                if (td < TrailHalf + 4.5f && MapNoise.ValueNoise((int)(x * 3f), (int)(y * 3f), 2, seed + 171) < 0.55f) return true;
                int cx = (int)(x / ts), cy = (int)(y / ts);
                for (int dy = -2; dy <= 2; ++dy) for (int dx = -2; dx <= 2; ++dx)
                {
                    ushort t = m.TileAt(cx + dx, cy + dy);
                    if (t != Grass && t != Meadow && t != Forest) return true;
                }
                foreach ((float X, float Y) k in keep) if (Math.Abs(k.X - x) < 9f && Math.Abs(k.Y - y) < 8f) return true;
                foreach (SpawnArea sp in m.Spawns) if ((x - sp.X) * (x - sp.X) + (y - sp.Y) * (y - sp.Y) < sp.Radius * sp.Radius * 0.72f) return true;
                return false;
            }, Only = new[] { "bamboo_a", "bamboo_b", "bamboo_c" } }));
    }

    // 스폰 구성: Spawn.json 의 존 2 행과 같다(몬스터, 마릿수, x, y, 반경).
    private static readonly (uint Monster, uint Count, float X, float Y, float R)[] SpawnPlan =
    {
        (14, 6, 650, 180, 35), (27, 6, 620, 430, 35), (28, 6, 230, 640, 35), (29, 6, 480, 780, 35), (5, 6, 820, 780, 35),
        (14, 6, 300, 300, 35), (27, 6, 800, 480, 35), (28, 6, 180, 430, 35), (29, 6, 400, 520, 35), (5, 6, 850, 300, 35),
        (14, 4, 114, 164, 20), (27, 4, 164, 114, 20), (28, 4, 69, 535, 20), (29, 4, 69, 465, 20),
        (5, 4, 931, 465, 20), (14, 4, 931, 535, 20), (27, 4, 535, 931, 20), (28, 4, 465, 931, 20),
        (101, 1, BossX, BossY, 20),
    };

    public static MapFile Build(AtlasFile? atlas = null, int seed = 1)
    {
        const int W = 500, H = 500; const float ts = 2f;
        MapFile m = MapFile.Create(ZoneId, W, H, ts, Grass);
        m.TileDefs.Add(new TileDef { Id = Grass, Name = "grass", Sprite = "tile_u_grass", Color = 0x9bb518, Priority = 4 });
        m.TileDefs.Add(new TileDef { Id = Meadow, Name = "meadow", Sprite = "tile_u_grass", Color = 0x9bb518, Priority = 5 });
        m.TileDefs.Add(new TileDef { Id = Dirt, Name = "dirt", Sprite = "tile_u_dirt", Color = 0xbda047, Priority = 2 });
        m.TileDefs.Add(new TileDef { Id = Stone, Name = "stone", Sprite = "tile_u_stone", Color = 0xa1936e, Priority = 3 });
        m.TileDefs.Add(new TileDef { Id = Sand, Name = "sand", Sprite = "tile_u_trail", Color = 0xd4aa61, Priority = 1 });
        m.TileDefs.Add(new TileDef { Id = Water, Name = "water", Sprite = "tile_k_water", Color = 0x236278, Blocked = true, Priority = 0 });
        m.TileDefs.Add(new TileDef { Id = Bridge, Name = "bridge", Sprite = "tile_k_bridge", Color = 0x705439, Priority = 9, Blend = false });
        m.TileDefs.Add(new TileDef { Id = Forest, Name = "forest floor", Sprite = "tile_u_forest", Color = 0x3b601c, Priority = 3 });
        Zone1Map.AddTemplates(m, atlas);
        AddNatureTemplates(m, atlas);
        Zone1Map.AddBambooTemplates(m, atlas);

        // ---- 도로, 개울, 못
        var roadM = Zone1Map.Smooth(new (float, float)[] { (0, 500), (60, 506), (150, 520), (260, 545), (360, 525), (450, 550), (520, 575), (560, 600) });
        var roadN = Zone1Map.Smooth(new (float, float)[] { (360, 525), (330, 420), (310, 340), (300, 300), (400, 250), (520, 215), (650, 180), (760, 150), (840, 120) });
        var roadE = Zone1Map.Smooth(new (float, float)[] { (560, 600), (610, 530), (620, 430), (700, 460), (800, 480), (870, 495), (931, 500) });
        var roadNE = Zone1Map.Smooth(new (float, float)[] { (800, 480), (820, 400), (850, 300), (860, 250) });
        var roadS = Zone1Map.Smooth(new (float, float)[] { (560, 600), (520, 700), (480, 780), (480, 860), (500, 931) });
        var roadX = Zone1Map.Smooth(new (float, float)[] { (560, 600), (640, 690), (720, 750), (820, 780), (880, 800) });
        var roadW = Zone1Map.Smooth(new (float, float)[] { (260, 545), (240, 600), (230, 640), (190, 720), (150, 800) });
        var roadG = Zone1Map.Smooth(new (float, float)[] { (150, 520), (160, 440), (180, 430), (170, 330), (140, 220), (114, 164) });         // 막사 -> 북서쪽 숲 끝
        List<List<(float X, float Y)>> roads = new List<List<(float, float)>> { roadM, roadN, roadE, roadNE, roadS, roadX, roadW, roadG };
        var creek = Zone1Map.Smooth(new (float, float)[] { (1020, 90), (940, 120), (880, 190), (760, 215), (700, 270), (620, 330), (520, 350), (440, 330), (400, 360), (330, 380), (260, 372), (200, 352), (150, 340), (90, 318), (30, 300), (-20, 290) });
        List<List<(float X, float Y)>> bridges = new List<List<(float, float)>> { roadN, roadG };
        (float Cx, float Cy, float Rx, float Ry)[] ponds = { (900, 700, 40, 26), (700, 700, 34, 24), (770, 880, 42, 28), (910, 880, 34, 22), (330, 150, 44, 30) };

        // ---- 지면
        for (int y = 0; y < H; ++y)
        {
            for (int x = 0; x < W; ++x)
            {
                float wx = (x + 0.5f) * ts, wy = (y + 0.5f) * ts;
                ushort t = Grass;
                float n = MapNoise.ValueNoise(x, y, 16, seed + 100), n2 = MapNoise.ValueNoise(x, y, 6, seed + 107);

                // 생물군: 서쪽 약초 들판(풀밭) / 남동쪽 버섯 늪(숲 바닥) / 북동쪽 버섯 숲 / 동쪽 바위 언덕
                float west = Math.Clamp((430f - wx) / 280f, 0f, 1f) + (n2 - 0.5f) * 0.5f;
                float marsh = Math.Clamp(1f - Zone1Map.Ellipse(wx, wy, 800f, 790f, 250f, 190f), 0f, 1f) * 2.2f + (n - 0.5f) * 0.7f;
                float glade = Math.Clamp(1f - Zone1Map.Ellipse(wx, wy, 850f, 300f, 110f, 80f), 0f, 1f) * 2.4f + (n2 - 0.5f) * 0.5f;
                float hill = Math.Clamp(1f - Zone1Map.Ellipse(wx, wy, 935f, 500f, 80f, 90f), 0f, 1f) * 2.4f + (n - 0.5f) * 0.6f;
                if (hill > 0.5f) t = n2 > 0.6f ? Dirt : Stone;
                else if (marsh > 0.5f || glade > 0.5f) t = Forest;
                else if (west > 0.36f || MapNoise.ValueNoise(x + 200, y + 80, 12, seed + 103) > 0.7f) t = Meadow;

                // 물과 둑
                float dCreek = Zone1Map.DistTo(creek, wx, wy);
                float wob = 0.84f + 0.32f * MapNoise.ValueNoise(x, y, 9, seed + 140), wob2 = wob * wob;
                bool inPond = false, nearPond = false;
                foreach ((float Cx, float Cy, float Rx, float Ry) p in ponds)
                {
                    float e = Zone1Map.Ellipse(wx, wy, p.Cx, p.Cy, p.Rx, p.Ry) / wob2;
                    if (e <= 1f) inPond = true; else if (e <= 1.45f) nearPond = true;
                }
                bool water = dCreek < 5.5f + 1.0f * (float)Math.Sin(wx * 0.06f) + 1.3f * (n2 - 0.5f) || inPond;
                bool shore = !water && (dCreek < 9.5f + 2.2f * (n - 0.5f) || nearPond);
                if (water) t = Water; else if (shore) t = Sand;

                // 도로: 물 위는 다리
                float dRoad = float.MaxValue; foreach (var r in roads) dRoad = Math.Min(dRoad, Zone1Map.DistTo(r, wx, wy));
                if (dRoad < RoadHalf + 1.1f * (n2 - 0.5f) && !water) t = Dirt;
                if (water)
                {
                    float dBridge = float.MaxValue; foreach (var r in bridges) dBridge = Math.Min(dBridge, Zone1Map.DistTo(r, wx, wy));
                    if (dBridge < RoadHalf + 1.0f) t = Bridge; else t = Water;
                }

                // 막사 마당과 보스 공터
                float dc = (float)Math.Sqrt((wx - CampX) * (wx - CampX) + (wy - CampY) * (wy - CampY));
                float db = (float)Math.Sqrt((wx - BossX) * (wx - BossX) + (wy - BossY) * (wy - BossY));
                if (dc < 12f + 2f * (wob - 1f) * 4f && t != Water) t = Dirt;
                if (db < 10f) t = Stone; else if (db < BossClearing * wob && t != Water && t != Bridge) t = Dirt;

                m.Tiles[y * W + x] = t;
            }
        }

        Zone1Map.StampDirt(m, TrainingX, TrainingY);                                                         // 야전 훈련교관 뒤 훈련소 바닥은 흙

        // ---- 막사와 소품
        void Obj(string tpl, float x, float y, float rot = 0f, bool flip = false) { m.Objects.Add(new MapObject { Template = tpl, X = x, Y = y, Rotation = rot, Flip = flip }); }
        foreach ((float X, float Y, bool Flip) h in Houses) Obj("house_k5", h.X, h.Y, 0, h.Flip);             // 집은 두 채뿐이고, 집마다 그 앞에 NPC 가 선다(Houses 설명)
        Obj("sign", 28, 488); Obj("sign", 372, 548); Obj("sign", 566, 556); Obj("sign", 640, 540);                                           // 관문 안내판과 갈림길
        Obj("campfire", 52, 512); Obj("log", 47.5f, 513.5f); Obj("barrel", 55f, 508.5f); Obj("crate", 48.5f, 508.5f, 10f);
        Obj("crate", 30, 540); Obj("crate", 33, 543f, 12f); Obj("barrel", 24, 543);
        for (int i = 0; i < 4; ++i) Obj("fence_h", 70f + i * 5.5f, 556f);                                                               // 약초밭 울타리(위)
        for (int i = 0; i < 4; ++i) Obj("fence_h", 70f + i * 5.5f, 538f);                                                                // 약초밭 울타리(아래, 가운데는 비워 드나든다)
        Obj("flowers_a", 76, 547); Obj("flowers_b", 82, 549); Obj("flowers_a", 88, 546); Obj("flowers_b", 93, 548); Obj("mushrooms", 80, 551); Obj("tuft", 86, 551);
        Obj("lamp", 38, 506);
        Zone1Map.StampHouses(m);                                                                             // 집은 흙 위에 선다
        Obj("training_camp", TrainingX, TrainingY);                                                          // 야전 훈련교관(70, 520) 뒤 훈련소
        Obj("shop_alchemy", 26, 503.2f);                                                                  // 약초꾼 무(26, 506) 바로 뒤
        Obj("jar_k3", 26.3f, 524.5f); Obj("jar_k6", 48.1f, 525.3f);
        for (int i = 0; i < 8; ++i) { double a = i * Math.PI * 2 / 8; Obj("mushrooms", 400f + (float)Math.Cos(a) * 11f, 660f + (float)Math.Sin(a) * 9f); }      // 요정 고리
        for (int i = 0; i < 7; ++i) { double a = i * Math.PI * 2 / 7 + 0.3; Obj(i % 2 == 0 ? "rock_k1" : "rock_k3", 700f + (float)Math.Cos(a) * 13f, 300f + (float)Math.Sin(a) * 11f); }   // 개울가 돌무리
        Obj("sign", 925, 482); Obj("rock_k4", 905, 520); Obj("rock_k2", 955, 480); Obj("rock_k5", 950, 525);
        Obj("campfire", 520, 508); Obj("log", 515.5f, 509.5f); Obj("log", 524.5f, 509f, 6f, true); Obj("barrel", 523f, 504.5f); Obj("crate", 516.5f, 504.5f, 10f);       // 중앙 야영지
        Obj("jar_k9", 526, 526); Obj("jar_k2", 550, 526); Obj("jar_k4", 497, 500); Obj("jar_k8", 515.5f, 499);   // 중앙 야영지 장터
        Obj("jar_k5", 290.9f, 869.3f); Obj("jar_k1", 266, 864);                                                  // 숲지기 쉼터
        Obj("campfire", 440, 262); Obj("log", 435.5f, 263.5f); Obj("barrel", 443f, 258.5f);
        Obj("rock_k2", 524, 636); Obj("rock_k4", 600, 608); Obj("rock_k1", 530, 570); Obj("rock_k3", 592, 644);
        Obj("crate", 830, 760); Obj("barrel", 833, 757);
        Obj("sign", 836, 128); Obj("rock_k2", 852, 118); Obj("campfire", 826, 112); Obj("log", 821.5f, 113.5f);                                   // 북동쪽 길 끝 전망터

        // ---- 식생
        List<(float X, float Y)> keep = new List<(float, float)>();
        foreach (MapObject o in m.Objects) keep.Add((o.X, o.Y));
        bool Near(float x, float y, float cx, float cy, float r) { return (x - cx) * (x - cx) + (y - cy) * (y - cy) < r * r; }
        Func<float, float, bool> reject = (x, y) =>
        {
            foreach (var r in roads) if (Zone1Map.DistTo(r, x, y) < RoadHalf + 2.2f) return true;
            if (Near(x, y, BossX, BossY, BossClearing * 1.2f + 3f)) return true;
            if (Near(x, y, GateX, GateY, 26f) || Near(x, y, CampX, CampY, 24f)) return true;
            if (Zone1Map.InTraining(x, y, TrainingX, TrainingY)) return true;
            foreach ((float X, float Y) k in keep) if (Math.Abs(k.X - x) < 9f && Math.Abs(k.Y - y) < 8f) return true;
            foreach (var sp in SpawnPlan) if (Near(x, y, sp.X, sp.Y, sp.R * 0.85f)) return true;
            return false;
        };
        Func<float, float, float> groveAt = (x, y) => MapNoise.ValueNoise((int)(x / ts), (int)(y / ts), 22, seed + 121) + 0.18f * (MapNoise.ValueNoise((int)(x / ts), (int)(y / ts), 7, seed + 122) - 0.5f);
        Func<float, float, bool> hillZone = (x, y) => Zone1Map.Ellipse(x, y, 935f, 500f, 85f, 95f) < 1f;
        Func<float, float, bool> marshZone = (x, y) => Zone1Map.Ellipse(x, y, 800f, 790f, 250f, 190f) < 1f;
        Func<float, float, bool> gladeZone = (x, y) => Zone1Map.Ellipse(x, y, 850f, 300f, 110f, 80f) < 1f;

        // 가장자리 띠(갇힌 느낌의 숲 울타리, 관문 도착 지점은 reject 가 비운다)
        for (int side = 0; side < 4; ++side)
        {
            FillRules edge = side switch
            {
                0 => new FillRules { MinX = 0, MinY = 0, MaxX = 26, MaxY = 1000 },
                1 => new FillRules { MinX = 974, MinY = 0, MaxX = 1000, MaxY = 1000 },
                2 => new FillRules { MinX = 26, MinY = 974, MaxX = 974, MaxY = 1000 },
                _ => new FillRules { MinX = 26, MinY = 0, MaxX = 974, MaxY = 24 },
            };
            edge.Density = 1.9f; edge.Seed = seed * 13 + 2 + side; edge.Reject = reject; edge.Only = Join(Pines, Leafy, Shrubs);
            m.Objects.AddRange(ForestFill.Fill(m, edge));
        }
        // 숲 군락(촘촘)과 빈터(꽃과 덤불, 나무 드문드문)
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000, Density = 1.15f, Seed = seed * 13 + 7,
            Reject = (x, y) => reject(x, y) || hillZone(x, y) || marshZone(x, y) || gladeZone(x, y) || groveAt(x, y) < 0.68f, Only = Join(Pines, Leafy, Shrubs) }));
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000, Density = 0.2f, Seed = seed * 13 + 8,
            Reject = (x, y) => reject(x, y) || hillZone(x, y) || marshZone(x, y) || gladeZone(x, y) || groveAt(x, y) >= 0.68f, Only = new[] { "pine_k3", "pine_k5", "tree_u5", "tree_u6", "tree_u9", "tree_u10", "bush_u8", "bush_u9", "bush_u10" } }));
        // 서쪽 약초 들판: 꽃은 드문드문(여름 풀밭), 풀숲은 촘촘히
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 20, MinY = 20, MaxX = 430, MaxY = 980, Density = 0.3f, Seed = seed * 13 + 9,
            Reject = (x, y) => reject(x, y) || m.TileAt((int)(x / ts), (int)(y / ts)) != Meadow, Only = new[] { "flowers_a", "flowers_b" } }));
        SummerFlowerMix(m);
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 20, MinY = 20, MaxX = 430, MaxY = 980, Density = 0.9f, Seed = seed * 13 + 18,
            Reject = (x, y) => reject(x, y) || m.TileAt((int)(x / ts), (int)(y / ts)) != Meadow, Only = Grasses }));
        // 버섯 늪: 버섯, 그루터기, 통나무, 덤불, 마른 나무
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 540, MinY = 600, MaxX = 1000, MaxY = 1000, Density = 1.5f, Seed = seed * 13 + 10,
            Reject = (x, y) => reject(x, y) || !marshZone(x, y), Only = new[] { "mushrooms" } }));
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 540, MinY = 600, MaxX = 1000, MaxY = 1000, Density = 0.45f, Seed = seed * 13 + 11,
            Reject = (x, y) => reject(x, y) || !marshZone(x, y), Only = new[] { "stump", "log", "bush_u4", "pine_k4", "pine_k6" } }));
        // 북동쪽 버섯 숲: 큰 버섯 무리와 소나무
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 740, MinY = 220, MaxX = 960, MaxY = 380, Density = 1.4f, Seed = seed * 13 + 12,
            Reject = (x, y) => reject(x, y) || !gladeZone(x, y), Only = new[] { "mushrooms", "pine_k3", "pine_k5", "bush_u5" } }));
        // 동쪽 바위 언덕
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 850, MinY = 410, MaxX = 1000, MaxY = 590, Density = 0.9f, Seed = seed * 13 + 14,
            Reject = (x, y) => reject(x, y) || !hillZone(x, y), Only = Join(Rocks, new[] { "pine_k6", "pine_k3" }) }));
        // 땅 장식: 풀숲(어디나)과 버섯/그루터기
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000, Density = 0.3f, Seed = seed * 13 + 15, Spacing = 0.9f,
            Reject = (x, y) => reject(x, y) || hillZone(x, y), Only = new[] { "tuft" } }));
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000, Density = 0.06f, Seed = seed * 13 + 17,
            Reject = (x, y) => reject(x, y) || hillZone(x, y), Only = new[] { "stump", "log" } }));

        // ---- 대나무 군락(숲 채우기가 끝난 뒤에 나무를 치우고 대나무로 채운다)
        AddBambooGrove(m, seed);
        Obj("sign", 254, 836); Obj("crate", 296, 858); Obj("barrel", 299, 861);

        // ---- 지역 이름
        m.Regions.Add(new MapRegion { Name = "약초 들판", Icon = "herb", Desc = "약초꾼 무가 약초를 캐는 꽃 들판.", X = 170, Y = 500, Rx = 170, Ry = 120 });
        m.Regions.Add(new MapRegion { Name = "버섯 늪", Icon = "mushroom", Desc = "독버섯이 자라는 어두운 늪. 물가는 발이 빠진다.", X = 800, Y = 790, Rx = 220, Ry = 160 });
        m.Regions.Add(new MapRegion { Name = "버섯 숲", Icon = "mushroom", Desc = "커다란 버섯이 모인 숲속 빈터.", X = 850, Y = 300, Rx = 100, Ry = 70 });
        m.Regions.Add(new MapRegion { Name = "바위 언덕", Icon = "rock", Desc = "바람이 센 동쪽 바위 언덕.", X = 935, Y = 500, Rx = 70, Ry = 80 });

        // ---- 스폰
        foreach (var sp in SpawnPlan) m.Spawns.Add(new SpawnArea { MonsterId = sp.Monster, Count = sp.Count, X = sp.X, Y = sp.Y, Radius = sp.R });
        return m;
    }

    /// <summary>존 2 맵을 만들어 dataDir 에 설치한다: Maps/zone2.map.json 저장, World.xlsx 의 Block/Spawn 시트와 Block.json/Spawn.json 의 존 2 행을 바꿔 쓴다. 다른 존의 행은 건드리지 않는다.</summary>
    public static bool Install(string dataDir, out string error, out MapFile? map, int seed = 1)
    {
        error = ""; map = null;
        string mapsDir = System.IO.Path.Combine(dataDir, "Maps");
        AtlasFile? atlas = null;
        string atlasPath = System.IO.Path.Combine(mapsDir, "Atlas.json");
        if (System.IO.File.Exists(atlasPath)) atlas = AtlasFile.Load(atlasPath, out _);
        MapFile m = Build(atlas, seed);
        System.IO.Directory.CreateDirectory(mapsDir);
        if (!MapIo.Save(System.IO.Path.Combine(mapsDir, "zone2.map.json"), m, out error)) return false;
        string xlsx = System.IO.Path.Combine(dataDir, "World.xlsx");
        if (System.IO.File.Exists(xlsx) && !BlockExport.ExportToXlsx(m, xlsx, out error)) return false;
        if (!BlockExport.ExportToDirectory(m, dataDir, out error)) return false;
        map = m;
        return true;
    }
}
