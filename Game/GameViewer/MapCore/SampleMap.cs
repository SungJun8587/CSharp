// SampleMap.cs : 시험용 샘플 맵. 풀밭과 초원 얼룩, 구불구불한 흙길, 돌 광장, 모래 둑이 있는 연못(물은 차단), 집 한 채와 상자, 숲 채우기, 몬스터 스폰.
// 같은 인자면 항상 같은 맵이다. 에디터 없이 뷰어/서버 연동을 눈으로 확인하거나 에디터의 시작점으로 쓴다.
using System;
using System.Collections.Generic;

namespace Game.MapCore;

public static class SampleMap
{
    private const ushort Grass = 1, Meadow = 2, Dirt = 3, Stone = 4, Sand = 5, Water = 6;

    internal static float Hash01(int x, int y, int seed) { return MapNoise.Hash01(x, y, seed); }
    internal static float ValueNoise(float x, float y, int cell, int seed) { return MapNoise.ValueNoise(x, y, cell, seed); }

    public static MapFile Build(uint zoneId, int width = 120, int height = 150, float tileSize = 2f, int seed = 1)
    {
        MapFile m = DefaultMap.Create(zoneId, width, height, tileSize);
        float w = width, h = height;

        // 바닥: 풀밭 + 초원 얼룩
        for (int y = 0; y < height; ++y)
            for (int x = 0; x < width; ++x)
                m.Tiles[y * width + x] = ValueNoise(x, y, 14, seed) > 0.58f ? Meadow : Grass;

        // 흙길: 왼쪽 아래에서 오른쪽 위로 구불구불(폭 3칸)
        float PathX(float y) { return w * (0.25f + 0.5f * (1f - y / h)) + (float)Math.Sin(y * 0.11f) * 6f; }
        for (int y = 0; y < height; ++y)
        {
            int px = (int)PathX(y);
            for (int dx = -1; dx <= 1; ++dx) { int x = px + dx; if (x >= 0 && x < width) m.Tiles[y * width + x] = Dirt; }
        }

        // 돌 광장(길 가운데 근처 8x8)
        int plazaY = (int)(h * 0.5f), plazaX = (int)PathX(plazaY) - 4;
        for (int y = plazaY - 4; y < plazaY + 4; ++y) for (int x = plazaX; x < plazaX + 8; ++x) if (m.InBounds(x, y)) m.Tiles[y * width + x] = Stone;

        // 연못: 모래 둑이 물을 둘러싼다(물 = 차단 타일)
        float pcx = w * 0.78f, pcy = h * 0.28f, prx = w * 0.12f, pry = h * 0.07f;
        for (int y = 0; y < height; ++y)
            for (int x = 0; x < width; ++x)
            {
                float dx = (x + 0.5f - pcx) / prx, dy = (y + 0.5f - pcy) / pry, d = dx * dx + dy * dy;
                if (d <= 1f) m.Tiles[y * width + x] = Water;
                else if (d <= 1.5f) m.Tiles[y * width + x] = Sand;
            }

        // 집과 상자: 광장 옆
        float ts = tileSize;
        m.Objects.Add(new MapObject { Template = "house", X = (plazaX - 8) * ts, Y = (plazaY + 2) * ts, Scale = 1f });
        m.Objects.Add(new MapObject { Template = "crate", X = (plazaX + 9) * ts, Y = (plazaY + 1) * ts });
        m.Objects.Add(new MapObject { Template = "crate", X = (plazaX + 10) * ts, Y = (plazaY + 2) * ts + 0.5f, Rotation = 15f });
        m.Objects.Add(new MapObject { Template = "rock", X = (plazaX + 3) * ts, Y = (plazaY - 6) * ts });

        // 숲: 길, 광장, 집 둘레는 비운다
        float clear = 3.2f * ts;
        List<(float X, float Y)> keep = new List<(float, float)>();
        foreach (MapObject o in m.Objects) keep.Add((o.X, o.Y));
        FillRules rules = new FillRules
        {
            MinX = 0, MinY = 0, MaxX = m.WorldWidth, MaxY = m.WorldHeight, Density = 2.6f, Seed = seed,
            Reject = (x, y) =>
            {
                int cy = (int)(y / ts);
                if (Math.Abs(x / ts - PathX(cy)) < 3.2f) return true;                                       // 길
                if (x / ts > plazaX - 1 && x / ts < plazaX + 9 && cy > plazaY - 5 && cy < plazaY + 5) return true;      // 광장
                foreach ((float X, float Y) k in keep) if (Math.Abs(k.X - x) < 9f && Math.Abs(k.Y - y) < 8f) return true;   // 집/상자 둘레
                return false;
            },
        };
        m.Objects.AddRange(ForestFill.Fill(m, rules));

        // 스폰: 풀밭 세 곳
        m.Spawns.Add(new SpawnArea { MonsterId = 1, Count = 6, X = w * 0.2f * ts, Y = h * 0.2f * ts, Radius = 14 });
        m.Spawns.Add(new SpawnArea { MonsterId = 1, Count = 6, X = w * 0.85f * ts, Y = h * 0.7f * ts, Radius = 14 });
        m.Spawns.Add(new SpawnArea { MonsterId = 2, Count = 4, X = w * 0.5f * ts, Y = h * 0.85f * ts, Radius = 12 });
        return m;
    }
}
