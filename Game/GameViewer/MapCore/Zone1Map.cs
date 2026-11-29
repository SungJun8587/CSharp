// Zone1Map.cs : 존 1 "초록 골짜기"의 설계. 같은 인자면 항상 같은 맵이다.
//
//   월드 1000 x 1000 (칸 2, 500 x 500 칸). 북쪽 관문(500, 0)은 존 0, 동쪽 관문(1000, 500)은 존 2 로 이어진다.
//   서버 시작점(100, 100) = 북서쪽 마을(돌 광장, 집 6채, 우물, 이정표). 마을은 안전 구역이라 스폰이 없다.
//   도로(흙길, 폭 약 6.4)  A 마을 -> 북쪽 관문 / B 마을 -> 중앙 교차로 -> 동쪽 관문 / C 교차로 -> 보스 공터 /
//                          D 보스 공터 -> 남쪽 강의 다리 -> 남쪽 땅 / E 마을 -> 서쪽 호수 둑 / F 호수 -> 남서쪽 다리 -> 남서쪽 땅
//   강: 남쪽을 가로지르며 물은 걸을 수 없고 도로가 지나는 곳만 다리(걸을 수 있는 타일)다.
//   지형: 북쪽은 짙은 숲, 마을 서쪽은 꽃 핀 초원, 동쪽은 바위 고원, 남쪽은 강 건너 거친 땅, 호수와 연못에는 모래 둑.
//   스폰: 마을에서 멀어질수록 센 몬스터(슬라임 1 -> 닭 25 -> 비둘기 26 -> 박쥐 3 -> 두꺼비 2), 중앙의 보스 공터에 왕 슬라임(101).
//         관문 도착 지점(북 (500,14), 동 (986,500)) 둘레는 비워 둔다.
using System;
using System.Collections.Generic;

namespace Game.MapCore;

public static class Zone1Map
{
    public const uint ZoneId = 1;
    public const float PixelsPerUnit = 24f;                    // 오브젝트 그림: 월드 한 단위 = 24 픽셀(MakeZone1Art.py 와 같다)

    public const float VillageX = 100f, VillageY = 100f;         // 서버 시작점(Config/zoneserver_config.json 의 SpawnX/SpawnY)
    public const float BossX = 560f, BossY = 600f, BossClearing = 48f;
    public const float RoadHalf = 3.2f;
    public const float BambooX = 610f, BambooY = 215f, BambooRx = 100f, BambooRy = 56f;         // 북쪽 숲과 평원이 만나는 곳의 대나무 숲(판다 먹이터). 둘레는 울퉁불퉁하다

    internal const ushort Grass = 1, Meadow = 2, Dirt = 3, Stone = 4, Sand = 5, Water = 6, Bridge = 7, Forest = 8;

    internal static List<(float X, float Y)> Smooth((float X, float Y)[] p, int sub = 14)
    {
        List<(float, float)> r = new List<(float, float)>();
        for (int i = 0; i < p.Length - 1; ++i)
        {
            (float X, float Y) p0 = p[Math.Max(0, i - 1)], p1 = p[i], p2 = p[i + 1], p3 = p[Math.Min(p.Length - 1, i + 2)];
            for (int k = 0; k < sub; ++k)
            {
                float t = k / (float)sub, t2 = t * t, t3 = t2 * t;
                r.Add((0.5f * ((2 * p1.X) + (-p0.X + p2.X) * t + (2 * p0.X - 5 * p1.X + 4 * p2.X - p3.X) * t2 + (-p0.X + 3 * p1.X - 3 * p2.X + p3.X) * t3),
                       0.5f * ((2 * p1.Y) + (-p0.Y + p2.Y) * t + (2 * p0.Y - 5 * p1.Y + 4 * p2.Y - p3.Y) * t2 + (-p0.Y + 3 * p1.Y - 3 * p2.Y + p3.Y) * t3)));
            }
        }
        r.Add(p[p.Length - 1]);
        return r;
    }

    internal static float DistTo(List<(float X, float Y)> path, float x, float y)
    {
        float best = float.MaxValue;
        for (int i = 0; i < path.Count - 1; ++i)
        {
            float ax = path[i].X, ay = path[i].Y, bx = path[i + 1].X, by = path[i + 1].Y, dx = bx - ax, dy = by - ay;
            float len2 = dx * dx + dy * dy, t = len2 > 0f ? Math.Clamp(((x - ax) * dx + (y - ay) * dy) / len2, 0f, 1f) : 0f;
            float ex = ax + dx * t - x, ey = ay + dy * t - y;
            best = Math.Min(best, ex * ex + ey * ey);
        }
        return (float)Math.Sqrt(best);
    }

    internal static float Ellipse(float x, float y, float cx, float cy, float rx, float ry)
    {
        float dx = (x - cx) / rx, dy = (y - cy) / ry;
        return dx * dx + dy * dy;
    }

    /// <summary>(Atlas 가 있으면) 스프라이트 크기에서 템플릿 크기를 읽는다. 없으면 기본 크기.</summary>
    internal static ObjectTemplate Tpl(string name, AtlasFile? atlas, float defW, float defH, float pivotY, float weight, float scatterR, bool fade, params Collider[] colliders)
    {
        float w = defW, h = defH;
        if (atlas != null && atlas.Sprites.TryGetValue(name, out AtlasRect? r)) { w = r.W / PixelsPerUnit; h = r.H / PixelsPerUnit; }
        ObjectTemplate t = new ObjectTemplate { Name = name, Sprite = name, Width = w, Height = h, PivotX = 0.5f, PivotY = pivotY, FadeWhenBehind = fade, ScatterWeight = weight, ScatterRadius = scatterR };
        t.Colliders.AddRange(colliders);
        return t;
    }

    internal static Collider Circle(float x, float y, float r) { return new Collider { Type = Collider.Circle, X = x, Y = y, R = r }; }
    internal static Collider Rect(float x, float y, float w, float h) { return new Collider { Type = Collider.Rect, X = x, Y = y, W = w, H = h }; }

    /// <summary>존 1 에서 둥근 나무(tree_a/b)와 소나무(pine_a/b)를 줄이는 배율(처음 크기의 0.64배: 5분의 1씩 두 번 줄임).</summary>
    internal const float Zone1TreeScale = 0.64f;
    private static readonly string[] ScaledTrees = { "tree_a", "tree_b", "pine_a", "pine_b" };

    /// <summary>템플릿의 그림 크기와 충돌 모양을 k 배로 줄인다(숲 채우기 간격 ScatterRadius 는 그대로 둔다).</summary>
    internal static void Shrink(ObjectTemplate t, float k)
    {
        t.Width *= k; t.Height *= k;
        foreach (Collider c in t.Colliders) { c.X *= k; c.Y *= k; c.W *= k; c.H *= k; c.R *= k; }
    }

    internal static void AddTemplates(MapFile m, AtlasFile? a, float treeScale = 1f)
    {
        void Add(ObjectTemplate t) { m.Templates[t.Name] = t; }
        Add(Tpl("tree_a", a, 8.6f, 8.7f, 0.95f, 5, 2.9f, true, Circle(0, -0.4f, 0.85f)));
        Add(Tpl("tree_b", a, 9.6f, 9.75f, 0.95f, 4, 3.2f, true, Circle(0, -0.4f, 0.95f)));
        Add(Tpl("tree_c", a, 7.6f, 7.6f, 0.95f, 2, 2.7f, true, Circle(0, -0.4f, 0.8f)));
        Add(Tpl("pine_a", a, 4f, 8.9f, 0.95f, 4, 2.0f, true, Circle(0, -0.3f, 0.6f)));
        Add(Tpl("pine_b", a, 5f, 7.5f, 0.95f, 3, 2.1f, true, Circle(0, -0.3f, 0.7f)));
        Add(Tpl("bush_a", a, 4, 2.75f, 0.9f, 3, 1.5f, false, Circle(0, -0.5f, 1.2f)));
        Add(Tpl("bush_b", a, 3.5f, 2.5f, 0.9f, 1.5f, 1.3f, false, Circle(0, -0.5f, 1.0f)));
        Add(Tpl("rock_a", a, 4.75f, 4.55f, 0.92f, 2, 2.3f, false, Circle(0, -1.0f, 1.9f)));
        Add(Tpl("rock_b", a, 4.6f, 4.25f, 0.92f, 1.5f, 2.2f, false, Circle(0, -0.95f, 1.8f)));
        Add(Tpl("rock_c", a, 4.8f, 4.6f, 0.92f, 0.4f, 2.3f, false, Circle(0, -1.0f, 1.9f)));      // 금 광석이 박힌 바위(드물게)
        Add(Tpl("house_k1", a, 13.8f, 12.2f, 0.855f, 0, 0, true, Rect(-5.7f, -3.4f, 11.4f, 3.4f)));     // 목조 기와집(붉은 지붕): 몸체 아래쪽 사각형이 충돌이고 지붕 뒤로 가면 투명해진다
        Add(Tpl("house_k2", a, 13.8f, 12.2f, 0.855f, 0, 0, true, Rect(-5.7f, -3.4f, 11.4f, 3.4f)));     // 같은 집(푸른 지붕)
        Add(Tpl("house_k3", a, 13.8f, 12.2f, 0.855f, 0, 0, true, Rect(-5.7f, -3.4f, 11.4f, 3.4f)));     // 굴뚝이 오른쪽에 있는 집(갈색 지붕)
        Add(Tpl("house_k4", a, 13.8f, 12.2f, 0.855f, 0, 0, true, Rect(-5.7f, -3.4f, 11.4f, 3.4f)));     // 굴뚝이 오른쪽에 있는 집(푸른 지붕)
        Add(Tpl("house_k5", a, 13.8f, 12.2f, 0.855f, 0, 0, true, Rect(-5.7f, -3.4f, 11.4f, 3.4f)));     // 굴뚝이 왼쪽에 있는 집(이끼 낀 녹색 지붕)
        Add(Tpl("crate", a, 2, 2, 0.9f, 0, 0, false, Rect(-0.9f, -1.5f, 1.8f, 1.5f)));
        Add(Tpl("well", a, 3, 3.5f, 0.93f, 0, 0, false, Circle(0, -0.9f, 1.2f)));
        Add(Tpl("sign", a, 2, 3, 0.95f, 0, 0, false, Circle(0, -0.25f, 0.3f)));
        Add(Tpl("flowers_a", a, 2, 1.5f, 0.9f, 0.6f, 0.9f, false));
        Add(Tpl("flowers_b", a, 2, 1.5f, 0.9f, 0.6f, 0.9f, false));
        // 소품(AddZone1Props.py 가 Atlas 에 덧붙인다)
        Add(Tpl("fence_h", a, 5f, 2.25f, 0.9f, 0, 0, false, Rect(-2.4f, -0.5f, 4.8f, 0.5f)));
        Add(Tpl("stump", a, 2.5f, 2f, 0.88f, 0.5f, 1.4f, false, Circle(0, -0.45f, 0.6f)));
        Add(Tpl("log", a, 4f, 2f, 0.88f, 0.4f, 2.0f, false, Rect(-1.6f, -0.75f, 3.2f, 0.75f)));
        Add(Tpl("mushrooms", a, 1.67f, 1.33f, 0.9f, 0.5f, 0.9f, false));
        Add(Tpl("tuft", a, 1.83f, 1.5f, 0.92f, 1, 0.6f, false));
        Add(Tpl("barrel", a, 1.67f, 2.33f, 0.92f, 0, 0, false, Circle(0, -0.4f, 0.55f)));
        Add(Tpl("lamp", a, 1.5f, 4.58f, 0.95f, 0, 0, false, Circle(0, -0.25f, 0.3f)));
        Add(Tpl("campfire", a, 2.5f, 2.25f, 0.85f, 0, 0, false, Circle(0, -0.5f, 0.8f)));
        if (treeScale != 1f) foreach (string n in ScaledTrees) if (m.Templates.TryGetValue(n, out ObjectTemplate? st)) Shrink(st, treeScale);
    }

    internal static void AddBambooTemplates(MapFile m, AtlasFile? a)
    {
        void Add(ObjectTemplate t) { m.Templates[t.Name] = t; }
        Add(Tpl("bamboo_a", a, 10.8f, 10.8f, 0.94f, 3, 2.6f, true, Circle(0, -0.4f, 0.7f)));           // AddBambooArt.py 가 Atlas 에 덧붙인 그림: 줄기가 가늘어 충돌은 작다
        Add(Tpl("bamboo_b", a, 9f, 10f, 0.94f, 2.5f, 2.4f, true, Circle(0, -0.4f, 0.6f)));
        Add(Tpl("bamboo_c", a, 5.3f, 6.6f, 0.94f, 1.5f, 1.7f, true, Circle(0, -0.3f, 0.45f)));
    }

    private static bool InBamboo(float x, float y, float ts, int seed)
    {
        float e = Ellipse(x, y, BambooX, BambooY, BambooRx, BambooRy), wob = 0.82f + 0.36f * MapNoise.ValueNoise((int)(x / ts), (int)(y / ts), 9, seed + 61);
        return e <= wob * wob;
    }

    /// <summary>
    /// 대나무 숲: 타원(둘레 잡음) 안의 나무/덤불/바위류를 치우고 바닥을 숲 바닥으로 바꾼 뒤 대나무로 채운다. 길(흙/돌/물/모래/다리 타일), 스폰 중심, 이미 있는 집/소품 둘레는 비운다.
    /// 이미 있는 맵(m)에 그대로 적용할 수 있고, 두 번 해도 같은 결과다(앞서 놓은 대나무는 지우고 다시 놓는다).
    /// </summary>
    /// <summary>대나무 숲 오솔길: 중앙 도로(B)에서 갈라져 숲을 가로지르는 구불구불한 길. 가운데(BambooX, BambooY + 3)에 쉼터 공터가 있다.</summary>
    public static readonly (float X, float Y)[] BambooTrail = { (338, 322), (400, 296), (455, 268), (505, 244), (550, 230), (610, 218), (655, 212), (695, 196), (722, 172) };
    public const string BambooRegionName = "대나무 군락";
    public const float BambooClearingR = 8.5f, TrailHalf = 2.4f;

    public static void AddBambooGrove(MapFile m, int seed = 1)
    {
        float ts = m.TileSize; int W = m.Width, H = m.Height;
        List<(float X, float Y)> trail = Smooth(BambooTrail, 10);
        float cx0 = BambooX, cy0 = BambooY + 3f;
        Func<float, float, float> trailDist = (x, y) => Math.Min(DistTo(trail, x, y), (float)Math.Sqrt((x - cx0) * (x - cx0) + (y - cy0) * (y - cy0)) - (BambooClearingR - TrailHalf));
        m.Objects.RemoveAll(o => o.Template.StartsWith("bamboo_"));
        string[] cleared = { "tree_a", "tree_b", "tree_c", "pine_a", "pine_b", "bush_a", "bush_b", "rock_a", "rock_b", "rock_c", "stump", "log", "flowers_a", "flowers_b" };
        m.Objects.RemoveAll(o => Array.IndexOf(cleared, o.Template) >= 0 && (InBamboo(o.X, o.Y, ts, seed) || trailDist(o.X, o.Y) < TrailHalf + 2.2f));       // 오솔길 위와 옆의 나무도 치운다
        m.Objects.RemoveAll(o => (o.Template == "tuft" || o.Template == "mushrooms") && trailDist(o.X, o.Y) < TrailHalf);       // 길 위의 풀/버섯
        float x0 = BambooX - BambooRx * 1.3f, x1 = BambooX + BambooRx * 1.3f, y0 = BambooY - BambooRy * 1.3f, y1 = BambooY + BambooRy * 1.3f;
        for (int y = Math.Max(0, (int)(y0 / ts)); y <= Math.Min(H - 1, (int)(y1 / ts)); ++y)                      // 숲 바닥(짙은 흙)
            for (int x = Math.Max(0, (int)(x0 / ts)); x <= Math.Min(W - 1, (int)(x1 / ts)); ++x)
            {
                ushort cur = m.Tiles[y * W + x];
                if ((cur == Grass || cur == Meadow) && InBamboo((x + 0.5f) * ts, (y + 0.5f) * ts, ts, seed)) m.Tiles[y * W + x] = Forest;
            }
        float tx0 = Math.Min(BambooTrail[0].X, x0) - 8f, ty0 = Math.Min(BambooTrail[0].Y, y0) - 8f, tx1 = Math.Max(BambooTrail[BambooTrail.Length - 1].X, x1) + 8f, ty1 = Math.Max(BambooTrail[0].Y, y1) + 8f;
        for (int y = Math.Max(0, (int)(ty0 / ts)); y <= Math.Min(H - 1, (int)(ty1 / ts)); ++y)                    // 길 바닥(흙): 물과 다리는 건드리지 않는다
            for (int x = Math.Max(0, (int)(tx0 / ts)); x <= Math.Min(W - 1, (int)(tx1 / ts)); ++x)
            {
                ushort cur = m.Tiles[y * W + x]; if (cur == Water || cur == Bridge || cur == Stone || cur == Sand) continue;
                if (trailDist((x + 0.5f) * ts, (y + 0.5f) * ts) < TrailHalf) m.Tiles[y * W + x] = Dirt;
            }
        List<(float X, float Y)> keep = new List<(float, float)>();
        foreach (MapObject o in m.Objects) if (o.Template.StartsWith("house_") || o.Template == "crate" || o.Template == "sign" || o.Template == "lamp" || o.Template == "barrel" || o.Template == "campfire" || o.Template == "well" || o.Template == "fence_h") keep.Add((o.X, o.Y));
        m.Regions.RemoveAll(r => r.Name == BambooRegionName);
        m.Regions.Add(new MapRegion { Name = BambooRegionName, Icon = "bamboo", Desc = "판다가 좋아하는 대나무 숲. 오솔길을 따라 걸어 보세요.", X = BambooX, Y = BambooY, Rx = BambooRx, Ry = BambooRy });
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = x0, MinY = y0, MaxX = x1, MaxY = y1, Density = 4f, Seed = seed * 11 + 31,
            Reject = (x, y) =>
            {
                if (!InBamboo(x, y, ts, seed)) return true;
                float td = trailDist(x, y);
                if (td < TrailHalf + 1.6f) return true;                                                          // 길과 길 옆 한 줄은 비운다
                if (td < TrailHalf + 4.5f && MapNoise.ValueNoise((int)(x * 3f), (int)(y * 3f), 2, seed + 71) < 0.55f) return true;        // 그 바깥은 성기게(길이 터널처럼 보이게)
                int cx = (int)(x / ts), cy = (int)(y / ts);
                for (int dy = -2; dy <= 2; ++dy) for (int dx = -2; dx <= 2; ++dx)                                // 길/물/돌 타일 둘레(약 4 단위)는 비운다
                {
                    ushort t = m.TileAt(cx + dx, cy + dy);
                    if (t != Grass && t != Meadow && t != Forest) return true;
                }
                foreach ((float X, float Y) k in keep) if (Math.Abs(k.X - x) < 9f && Math.Abs(k.Y - y) < 8f) return true;
                foreach (SpawnArea sp in m.Spawns) if ((x - sp.X) * (x - sp.X) + (y - sp.Y) * (y - sp.Y) < sp.Radius * sp.Radius * 0.72f) return true;
                return false;
            }, Only = new[] { "bamboo_a", "bamboo_b", "bamboo_c" } }));
    }

    /// <summary>이미 설치된 존 1 맵(Maps/zone1.map.json)에 대나무 숲만 더해 저장하고 Block.json/World.xlsx 를 다시 내보낸다. 다른 곳은 그대로다.</summary>
    public static bool InstallBamboo(string dataDir, out string error, int seed = 1)
    {
        string mapsDir = System.IO.Path.Combine(dataDir, "Maps"), mapPath = System.IO.Path.Combine(mapsDir, "zone1.map.json");
        AtlasFile? atlas = null; string atlasPath = System.IO.Path.Combine(mapsDir, "Atlas.json");
        if (System.IO.File.Exists(atlasPath)) atlas = AtlasFile.Load(atlasPath, out _);
        MapFile? m = MapIo.Load(mapPath, out error); if (m == null) return false;
        AddBambooTemplates(m, atlas); AddBambooGrove(m, seed);
        if (!MapIo.Save(mapPath, m, out error)) return false;
        string xlsx = System.IO.Path.Combine(dataDir, "World.xlsx");
        if (System.IO.File.Exists(xlsx) && !BlockExport.ExportToXlsx(m, xlsx, out error)) return false;
        return BlockExport.ExportToDirectory(m, dataDir, out error);
    }

    // 스폰 구성: (몬스터, 마릿수, x, y, 반경). 마을에서 멀수록 센 몬스터.
    private static readonly (uint Monster, uint Count, float X, float Y, float R)[] SpawnPlan =
    {
        (1, 6, 235, 235, 32), (1, 6, 345, 165, 32), (1, 6, 185, 335, 32),                       // 슬라임: 마을 둘레
        (25, 6, 425, 300, 32), (25, 6, 285, 440, 32), (25, 6, 640, 330, 32),                     // 닭 요괴: 중앙 평원
        (26, 6, 720, 420, 32), (26, 6, 360, 560, 32), (26, 6, 830, 570, 32),                     // 전령 비둘기: 동쪽 고원/교차로 남쪽
        (3, 6, 905, 330, 32), (3, 6, 700, 650, 32), (3, 6, 400, 700, 30),                        // 박쥐: 바위 고원/보스 둘레
        (2, 6, 650, 880, 32), (2, 6, 830, 870, 32), (2, 6, 260, 900, 32),                        // 두꺼비: 강 건너 남쪽 땅
        (1, 4, 470, 125, 18), (2, 4, 905, 430, 18),                                              // 관문 둘레의 작은 무리(북: 슬라임, 동: 두꺼비)
        (101, 1, BossX, BossY, 20),                                                              // 왕 슬라임
    };

    public static MapFile Build(AtlasFile? atlas = null, int seed = 1)
    {
        const int W = 500, H = 500; const float ts = 2f;
        MapFile m = MapFile.Create(ZoneId, W, H, ts, Grass);
        m.TileDefs.Add(new TileDef { Id = Grass, Name = "grass", Sprite = "tile_grass", Color = 0x4a8a3c, Priority = 4 });
        m.TileDefs.Add(new TileDef { Id = Meadow, Name = "meadow", Sprite = "tile_meadow", Color = 0x72a24e, Priority = 5 });
        m.TileDefs.Add(new TileDef { Id = Dirt, Name = "dirt", Sprite = "tile_dirt", Color = 0x8e704a, Priority = 2 });
        m.TileDefs.Add(new TileDef { Id = Stone, Name = "stone", Sprite = "tile_stone", Color = 0x70737a, Priority = 3 });
        m.TileDefs.Add(new TileDef { Id = Sand, Name = "sand", Sprite = "tile_sand", Color = 0xcdb77f, Priority = 1 });
        m.TileDefs.Add(new TileDef { Id = Water, Name = "water", Sprite = "tile_water", Color = 0x2f78b0, Blocked = true, Priority = 0 });
        m.TileDefs.Add(new TileDef { Id = Bridge, Name = "bridge", Sprite = "tile_bridge", Color = 0x8a6238, Priority = 9, Blend = false });
        m.TileDefs.Add(new TileDef { Id = Forest, Name = "forest floor", Sprite = "tile_forest", Color = 0x2c5a34, Priority = 3 });
        AddTemplates(m, atlas, Zone1TreeScale);
        AddBambooTemplates(m, atlas);

        // ---- 도로, 강, 호수
        var roadA = Smooth(new (float, float)[] { (100, 100), (200, 80), (320, 52), (430, 72), (490, 40), (500, 0) });
        var roadB = Smooth(new (float, float)[] { (100, 100), (180, 200), (300, 300), (420, 380), (520, 470), (640, 500), (760, 470), (880, 500), (1000, 500) });
        var roadC = Smooth(new (float, float)[] { (520, 470), (540, 540), (560, 600) });
        var roadD = Smooth(new (float, float)[] { (560, 600), (560, 700), (580, 780), (600, 860), (620, 940) });
        var roadE = Smooth(new (float, float)[] { (100, 100), (110, 220), (160, 340), (200, 460), (240, 580) });
        var roadF = Smooth(new (float, float)[] { (240, 580), (300, 700), (322, 790), (350, 900) });
        var river = Smooth(new (float, float)[] { (-20, 790), (150, 770), (300, 800), (450, 760), (600, 780), (750, 740), (900, 770), (1020, 750) });
        List<List<(float X, float Y)>> roads = new List<List<(float, float)>> { roadA, roadB, roadC, roadD, roadE, roadF };
        List<List<(float X, float Y)>> bridges = new List<List<(float, float)>> { roadD, roadF };
        (float Cx, float Cy, float Rx, float Ry) lake = (95, 600, 78, 58), pond = (800, 300, 52, 36);

        // ---- 지면
        for (int y = 0; y < H; ++y)
        {
            for (int x = 0; x < W; ++x)
            {
                float wx = (x + 0.5f) * ts, wy = (y + 0.5f) * ts;
                ushort t = Grass;

                // 생물군: 북쪽 숲 / 서쪽 초원 / 동쪽 고원 / 남쪽 거친 땅
                float n = MapNoise.ValueNoise(x, y, 16, seed), n2 = MapNoise.ValueNoise(x, y, 6, seed + 7);
                float north = Math.Clamp((250f - wy) / 120f, 0f, 1f) + (n - 0.5f) * 0.9f;
                float west = Math.Clamp((320f - wx) / 200f, 0f, 1f) * Math.Clamp((wy - 140f) / 120f, 0f, 1f) + (n2 - 0.5f) * 0.5f;
                float high = Math.Clamp(1f - Ellipse(wx, wy, 830f, 370f, 190f, 150f), 0f, 1f) * 2f + (n - 0.5f) * 0.8f;
                float south = Math.Clamp((wy - 800f) / 120f, 0f, 1f) + (n2 - 0.5f) * 0.5f;
                if (high > 0.55f) t = n2 > 0.55f ? Dirt : Stone;
                else if (north > 0.5f || south > 0.62f) t = Forest;
                else if (west > 0.38f || (Ellipse(wx, wy, 100f, 100f, 170f, 150f) < 1f && n > 0.45f) || (MapNoise.ValueNoise(x + 300, y + 120, 12, seed + 3) > 0.72f && wy > 240f)) t = Meadow;

                float dvil = (float)Math.Sqrt((wx - VillageX) * (wx - VillageX) + (wy - VillageY) * (wy - VillageY));
                if (dvil < 92f - 14f * (n2 - 0.5f)) t = Meadow;                                       // 마을 둘레는 초원(숲 속 빈터)

                // 물과 둑
                float dRiver = DistTo(river, wx, wy);
                float wob = 0.84f + 0.32f * MapNoise.ValueNoise(x, y, 9, seed + 40), wob2 = wob * wob;        // 호수/연못/공터의 둘레를 울퉁불퉁하게(반듯한 타원/원 방지)
                float lakeE = Ellipse(wx, wy, lake.Cx, lake.Cy, lake.Rx, lake.Ry) / wob2, pondE = Ellipse(wx, wy, pond.Cx, pond.Cy, pond.Rx, pond.Ry) / wob2;
                bool water = dRiver < 6.5f + 1.2f * (float)Math.Sin(wx * 0.05f) + 1.5f * (n2 - 0.5f) || lakeE <= 1f || pondE <= 1f;
                bool shore = !water && (dRiver < 10.5f + 2.5f * (n - 0.5f) || lakeE <= 1.4f || pondE <= 1.45f);
                if (water) t = Water; else if (shore) t = Sand;

                // 도로: 물 위는 다리
                float dRoad = float.MaxValue; foreach (var r in roads) dRoad = Math.Min(dRoad, DistTo(r, wx, wy));
                if (dRoad < RoadHalf + 1.1f * (n2 - 0.5f) && !water) t = Dirt;                  // 길 가장자리도 일정하지 않게
                if (water)
                {
                    float dBridge = float.MaxValue; foreach (var r in bridges) dBridge = Math.Min(dBridge, DistTo(r, wx, wy));
                    if (dBridge < RoadHalf + 1.0f) t = Bridge; else t = Water;
                }

                // 마을 광장과 보스 공터
                float dv = (float)Math.Sqrt((wx - VillageX) * (wx - VillageX) + (wy - VillageY) * (wy - VillageY));
                float db = (float)Math.Sqrt((wx - BossX) * (wx - BossX) + (wy - BossY) * (wy - BossY));
                if (dv < 10f + 2f * (wob - 1f) * 4f) t = Stone; else if (dv < 14f + 3f * (wob - 1f) * 4f && t != Water) t = Dirt;
                if (db < 10f) t = Stone; else if (db < BossClearing * wob && t != Water && t != Bridge) t = Dirt;

                m.Tiles[y * W + x] = t;
            }
        }

        // ---- 마을과 소품
        void Obj(string tpl, float x, float y, float rot = 0f, bool flip = false) { m.Objects.Add(new MapObject { Template = tpl, X = x, Y = y, Rotation = rot, Flip = flip }); }
        Obj("house_k1", 66, 72); Obj("house_k2", 112, 58, 0, true); Obj("house_k3", 60, 120); Obj("house_k4", 148, 68, 0, true); Obj("house_k5", 72, 152); Obj("house_k3", 140, 130, 0, true);
        Obj("well", 116, 86); Obj("sign", 124, 108); Obj("sign", 556, 556);
        Obj("crate", 72, 82); Obj("crate", 74.5f, 85f, 8f); Obj("crate", 158, 158); Obj("crate", 530, 566); Obj("crate", 585, 570, -10f); Obj("crate", 588, 632);
        for (int i = 0; i < 9; ++i) { double a = i * Math.PI * 2 / 9; Obj(i % 2 == 0 ? "rock_a" : "rock_b", 500f + (float)Math.Cos(a) * 15f, 300f + (float)Math.Sin(a) * 15f); }       // 고인돌 둥근 터(중앙 북쪽)
        for (int i = 0; i < 6; ++i) { double a = i * Math.PI * 2 / 6 + 0.4; Obj("rock_b", 760f + (float)Math.Cos(a) * 11f, 640f + (float)Math.Sin(a) * 9f); }        // 남동쪽 작은 돌무리
        Obj("sign", 478, 312); Obj("crate", 130, 540); Obj("crate", 133, 543f, 12f); Obj("sign", 150, 552);                                                          // 호수 낚시터
        Obj("rock_a", 518, 636); Obj("rock_b", 604, 604); Obj("rock_a", 528, 574); Obj("rock_b", 594, 646);

        for (int i = 0; i < 4; ++i) { double a = (150 + i * 60) * Math.PI / 180; Obj("lamp", VillageX + (float)Math.Cos(a) * 17f, VillageY + (float)Math.Sin(a) * 17f); }   // 광장 가로등(길 방향은 피한다)
        foreach ((float X, float Y) h in new[] { (66f, 72f), (112f, 58f), (60f, 120f), (148f, 68f), (72f, 152f), (140f, 130f) }) Obj("barrel", h.X + 8.4f, h.Y + 0.5f);       // 집 옆 통
        Obj("fence_h", 36, 142); Obj("fence_h", 41.5f, 142); Obj("fence_h", 36, 131.5f); Obj("flowers_a", 38, 136); Obj("flowers_b", 42, 138);                        // 서쪽 텃밭 울타리
        // 야영지: 모닥불 둘레에 통나무와 통. 길과 물에서 떨어진 곳에만 놓는다.
        foreach ((float X, float Y) c in new[] { (208f, 262f), (705f, 706f), (383f, 596f), (850f, 650f), (300f, 350f) })
        {
            bool ok = m.TileAt((int)(c.X / ts), (int)(c.Y / ts)) != Water;
            foreach (var r in roads) if (DistTo(r, c.X, c.Y) < 9f) ok = false;
            if (!ok) continue;
            Obj("campfire", c.X, c.Y); Obj("log", c.X - 4.6f, c.Y + 1.6f); Obj("log", c.X + 4.4f, c.Y + 1.2f, 6f, true); Obj("barrel", c.X + 3.2f, c.Y - 3.2f); Obj("crate", c.X - 3.4f, c.Y - 3.6f, 10f);
        }

        // ---- 식생 (구역마다 다른 식물을 채운다)
        List<(float X, float Y)> keep = new List<(float, float)>();
        foreach (MapObject o in m.Objects) keep.Add((o.X, o.Y));
        bool Near(float x, float y, float cx, float cy, float r) { return (x - cx) * (x - cx) + (y - cy) * (y - cy) < r * r; }
        Func<float, float, bool> reject = (x, y) =>
        {
            foreach (var r in roads) if (DistTo(r, x, y) < RoadHalf + 2.2f) return true;                               // 길가는 비운다
            if (Near(x, y, VillageX, VillageY, 100f) || Near(x, y, BossX, BossY, BossClearing * 1.2f + 3f)) return true;      // 마을 빈터, 보스 공터
            if (Near(x, y, 500f, 14f, 26f) || Near(x, y, 986f, 500f, 26f)) return true;  // 관문 도착 지점
            foreach ((float X, float Y) k in keep) if (Math.Abs(k.X - x) < 9f && Math.Abs(k.Y - y) < 8f) return true; // 집/상자 둘레
            foreach (var sp in SpawnPlan) if (Near(x, y, sp.X, sp.Y, sp.R * 0.85f)) return true;                       // 스폰 중심은 비운다
            return false;
        };
        string[] trees = { "tree_a", "tree_b", "tree_c", "pine_a", "pine_b", "bush_a", "bush_b" };
        // 북쪽 숲: 짙게
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 250, Density = 1.25f, Seed = seed * 11 + 1, Reject = reject, Only = new[] { "tree_a", "tree_b", "pine_a", "pine_b", "bush_a" } }));
        // 가장자리 띠: 갇힌 느낌의 숲 울타리(관문 도착 지점은 reject 가 비운다)
        for (int side = 0; side < 4; ++side)
        {
            FillRules edge = side switch
            {
                0 => new FillRules { MinX = 0, MinY = 250, MaxX = 26, MaxY = 1000 },
                1 => new FillRules { MinX = 974, MinY = 250, MaxX = 1000, MaxY = 1000 },
                2 => new FillRules { MinX = 26, MinY = 974, MaxX = 974, MaxY = 1000 },
                _ => new FillRules { MinX = 26, MinY = 0, MaxX = 974, MaxY = 24 },
            };
            edge.Density = 1.9f; edge.Seed = seed * 11 + 2 + side; edge.Reject = reject; edge.Only = new[] { "tree_a", "tree_b", "pine_a", "pine_b", "bush_a" };
            m.Objects.AddRange(ForestFill.Fill(m, edge));
        }
        // 중앙 평원/남쪽: 큰 숲 군락(촘촘) + 군락 사이의 빈터(꽃과 덤불, 나무 드문드문). 군락은 큰 잡음(셀 22칸)이 높은 곳이다.
        Func<float, float, float> groveAt = (x, y) => MapNoise.ValueNoise((int)(x / ts), (int)(y / ts), 22, seed + 21) + 0.18f * (MapNoise.ValueNoise((int)(x / ts), (int)(y / ts), 7, seed + 22) - 0.5f);
        Func<float, float, bool> plateau = (x, y) => x > 700 && x < 980 && y > 230 && y < 520;
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 250, MaxX = 1000, MaxY = 1000, Density = 1.2f, Seed = seed * 11 + 7,
            Reject = (x, y) => reject(x, y) || plateau(x, y) || groveAt(x, y) < 0.72f, Only = new[] { "tree_a", "tree_b", "tree_c", "pine_a", "pine_b", "bush_a" } }));
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 250, MaxX = 1000, MaxY = 1000, Density = 0.22f, Seed = seed * 11 + 13,
            Reject = (x, y) => reject(x, y) || plateau(x, y) || groveAt(x, y) >= 0.72f, Only = new[] { "tree_a", "tree_c", "bush_a", "bush_b" } }));           // 빈터의 외딴 나무와 덤불
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 250, MaxX = 1000, MaxY = 1000, Density = 0.5f, Seed = seed * 11 + 14,
            Reject = (x, y) => reject(x, y) || plateau(x, y) || groveAt(x, y) >= 0.66f, Only = new[] { "flowers_a", "flowers_b" } }));                          // 빈터의 꽃

        // 동쪽 고원: 바위와 소나무
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 700, MinY = 230, MaxX = 980, MaxY = 520, Density = 0.7f, Seed = seed * 11 + 8, Reject = reject, Only = new[] { "rock_a", "rock_b", "rock_c", "pine_a", "pine_b" } }));
        // 서쪽 초원: 꽃(걸리지 않는 장식)
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 20, MinY = 20, MaxX = 340, MaxY = 560, Density = 1.2f, Seed = seed * 11 + 9, Reject = (x, y) => reject(x, y) || m.TileAt((int)(x / ts), (int)(y / ts)) != Meadow, Only = new[] { "flowers_a", "flowers_b" }, Spacing = 1.6f }));

        // 땅 장식: 풀숲(어디나, 촘촘히)과 숲 속 버섯/그루터기/통나무. 걸리지 않거나 아주 작은 충돌만 있다.
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000, Density = 0.3f, Seed = seed * 11 + 15, Spacing = 0.9f,
            Reject = (x, y) => reject(x, y) || plateau(x, y), Only = new[] { "tuft" } }));
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000, Density = 0.12f, Seed = seed * 11 + 16,
            Reject = (x, y) => reject(x, y) || plateau(x, y) || (y > 250f && groveAt(x, y) < 0.7f), Only = new[] { "mushrooms" } }));
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000, Density = 0.05f, Seed = seed * 11 + 17,
            Reject = (x, y) => reject(x, y) || plateau(x, y) || (y > 250f && groveAt(x, y) < 0.7f), Only = new[] { "stump", "log" } }));

        // 마을 둘레: 집들 사이를 덤불, 꽃, 나무 몇 그루로 채워 휑하지 않게(길과 집 둘레는 비운다)
        m.Objects.AddRange(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 200, MaxY = 200, Density = 0.55f, Seed = seed * 11 + 12,
            Reject = (x, y) => { if (!Near(x, y, VillageX, VillageY, 96f) || Near(x, y, VillageX, VillageY, 30f)) return true; foreach (var r in roads) if (DistTo(r, x, y) < RoadHalf + 2.2f) return true; foreach ((float X, float Y) k in keep) if (Math.Abs(k.X - x) < 11f && Math.Abs(k.Y - y) < 9f) return true; return false; },
            Only = new[] { "bush_a", "bush_b", "flowers_a", "flowers_b", "tree_c", "tree_a" } }));

        AddBambooGrove(m, seed);

        // ---- 스폰
        foreach (var sp in SpawnPlan) m.Spawns.Add(new SpawnArea { MonsterId = sp.Monster, Count = sp.Count, X = sp.X, Y = sp.Y, Radius = sp.R });
        return m;
    }

    /// <summary>
    /// 존 1 맵을 만들어 dataDir 에 설치한다: Maps/zone1.map.json 저장, 기획 원본 World.xlsx 의 Block/Spawn 시트와 Block.json/Spawn.json 의 존 1 행을 바꿔 쓴다.
    /// Maps/Atlas.json 이 있으면 스프라이트 크기를 그것에서 읽는다. World.xlsx 가 없으면 json 만 쓴다. 다른 존의 행은 건드리지 않는다.
    /// </summary>
    public static bool Install(string dataDir, out string error, out MapFile? map, int seed = 1)
    {
        error = ""; map = null;
        string mapsDir = System.IO.Path.Combine(dataDir, "Maps");
        AtlasFile? atlas = null;
        string atlasPath = System.IO.Path.Combine(mapsDir, "Atlas.json");
        if (System.IO.File.Exists(atlasPath)) atlas = AtlasFile.Load(atlasPath, out _);
        MapFile m = Build(atlas, seed);
        System.IO.Directory.CreateDirectory(mapsDir);
        if (!MapIo.Save(System.IO.Path.Combine(mapsDir, "zone1.map.json"), m, out error)) return false;
        string xlsx = System.IO.Path.Combine(dataDir, "World.xlsx");
        if (System.IO.File.Exists(xlsx) && !BlockExport.ExportToXlsx(m, xlsx, out error)) return false;
        if (!BlockExport.ExportToDirectory(m, dataDir, out error)) return false;
        map = m;
        return true;
    }
}
