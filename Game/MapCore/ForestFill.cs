// ForestFill.cs : 영역을 숲으로 자동으로 채운다. 템플릿(ScatterWeight > 0)을 가중치대로 뽑아 무작위로 놓되
//   - 서로 겹치지 않게 반경(ScatterRadius x 배율 x Spacing)만큼 띄우고,
//   - 이미 있는 오브젝트와도 띄우며,
//   - 걸을 수 없는 칸(물, 차단) 위에는 놓지 않고,
//   - 같은 Seed 면 항상 같은 결과다(다시 채워도 안 바뀌고, 되돌리기/다시 하기와 맞는다).
using System;
using System.Collections.Generic;

namespace Game.MapCore;

public sealed class FillRules
{
    /// <summary>채울 영역(월드 좌표 사각형). 맵 밖은 자동으로 잘린다.</summary>
    public float MinX, MinY, MaxX, MaxY;
    /// <summary>100 제곱 월드 단위 넓이에 놓을 개수(목표). 간격 때문에 더 못 놓으면 그만큼만 놓는다.</summary>
    public float Density = 2f;
    /// <summary>반경의 몇 배만큼 띄울지(1 이면 반경끼리 닿을 정도).</summary>
    public float Spacing = 1f;
    public int Seed = 1;
    /// <summary>걸을 수 없는 칸 위에는 놓지 않는다.</summary>
    public bool AvoidBlocked = true;
    /// <summary>true 를 돌려주는 월드 좌표에는 놓지 않는다(길, 광장 등 비워 둘 곳).</summary>
    public Func<float, float, bool>? Reject;
    /// <summary>비어 있지 않으면 이 이름의 템플릿만 쓴다(구역마다 다른 식생을 채울 때).</summary>
    public string[]? Only;
}

public static class ForestFill
{
    private sealed class Grid
    {
        private readonly Dictionary<long, List<(float X, float Y, float R)>> _cells = new Dictionary<long, List<(float, float, float)>>();
        private readonly float _size;
        public Grid(float size) { _size = Math.Max(0.5f, size); }
        private long Key(int x, int y) { return ((long)x << 32) | (uint)y; }

        public void Add(float x, float y, float r)
        {
            long k = Key((int)Math.Floor(x / _size), (int)Math.Floor(y / _size));
            if (!_cells.TryGetValue(k, out List<(float, float, float)>? l)) { l = new List<(float, float, float)>(); _cells[k] = l; }
            l.Add((x, y, r));
        }

        /// <summary>(x, y) 반경 r 의 동그라미가 이미 있는 것과 spacing 배 간격 안에서 겹치는가.</summary>
        public bool Hits(float x, float y, float r, float spacing, float maxR)
        {
            int reach = (int)Math.Ceiling((r + maxR) * spacing / _size);
            int cx = (int)Math.Floor(x / _size), cy = (int)Math.Floor(y / _size);
            for (int dy = -reach; dy <= reach; ++dy)
                for (int dx = -reach; dx <= reach; ++dx)
                    if (_cells.TryGetValue(Key(cx + dx, cy + dy), out List<(float X, float Y, float R)>? l))
                        foreach ((float X, float Y, float R) o in l)
                        {
                            float ddx = o.X - x, ddy = o.Y - y, min = (r + o.R) * spacing;
                            if (ddx * ddx + ddy * ddy < min * min) return true;
                        }
            return false;
        }
    }

    /// <summary>채울 수 있는 템플릿 이름과 가중치 목록(이름 순). 비었으면 채울 수 없다.</summary>
    public static List<(string Name, float Weight)> Candidates(MapFile map)
    {
        List<(string, float)> list = new List<(string, float)>();
        foreach (KeyValuePair<string, ObjectTemplate> kv in map.Templates)
            if (kv.Value.ScatterWeight > 0f) list.Add((kv.Key, kv.Value.ScatterWeight));
        list.Sort((a, b) => string.CompareOrdinal(a.Item1, b.Item1));
        return list;
    }

    public static List<MapObject> Fill(MapFile map, FillRules rules)
    {
        List<MapObject> result = new List<MapObject>();
        List<(string Name, float Weight)> cands = Candidates(map);
        if (rules.Only != null && rules.Only.Length > 0) cands.RemoveAll(c => Array.IndexOf(rules.Only, c.Name) < 0);
        if (cands.Count == 0 || !(rules.Density > 0f)) return result;

        float x0 = Math.Max(0f, Math.Min(rules.MinX, rules.MaxX)), x1 = Math.Min(map.WorldWidth, Math.Max(rules.MinX, rules.MaxX));
        float y0 = Math.Max(0f, Math.Min(rules.MinY, rules.MaxY)), y1 = Math.Min(map.WorldHeight, Math.Max(rules.MinY, rules.MaxY));
        if (x1 <= x0 || y1 <= y0) return result;

        float total = 0f, maxR = 0f;
        foreach ((string Name, float Weight) c in cands) { total += c.Weight; maxR = Math.Max(maxR, map.Templates[c.Name].FootRadius * map.Templates[c.Name].ScatterScaleMax); }
        // 이미 있는 오브젝트가 새로 놓을 것보다 클 수 있으므로(집 등) 최대 반경은 그것도 포함해야 겹침을 빠뜨리지 않는다
        foreach (MapObject o in map.Objects)
            if (map.Templates.TryGetValue(o.Template, out ObjectTemplate? et)) maxR = Math.Max(maxR, et.FootRadius * o.Scale);
        Grid grid = new Grid(Math.Max(1f, maxR * 2f));
        foreach (MapObject o in map.Objects)
            if (map.Templates.TryGetValue(o.Template, out ObjectTemplate? t)) grid.Add(o.X, o.Y, t.FootRadius * o.Scale);

        Random rng = new Random(rules.Seed);
        float area = (x1 - x0) * (y1 - y0);
        int target = (int)Math.Min(200000, Math.Round(area / 100f * rules.Density));
        int attempts = target * 12 + 16;
        for (int i = 0; i < attempts && result.Count < target; ++i)
        {
            float x = x0 + (float)rng.NextDouble() * (x1 - x0), y = y0 + (float)rng.NextDouble() * (y1 - y0);
            double pick = rng.NextDouble() * total; string name = cands[cands.Count - 1].Name;
            foreach ((string Name, float Weight) c in cands) { if (pick < c.Weight) { name = c.Name; break; } pick -= c.Weight; }
            ObjectTemplate t = map.Templates[name];
            float scale = t.ScatterScaleMin + (float)rng.NextDouble() * Math.Max(0f, t.ScatterScaleMax - t.ScatterScaleMin);
            float r = t.FootRadius * scale;
            if (rules.AvoidBlocked && Blocked(map, x, y, r * 0.6f)) continue;
            if (grid.Hits(x, y, r, rules.Spacing, maxR)) continue;                       // 싼 검사를 먼저(결과는 순서와 무관하다)
            if (rules.Reject != null && rules.Reject(x, y)) continue;
            grid.Add(x, y, r);
            result.Add(new MapObject { Template = name, X = (float)Math.Round(x, 2), Y = (float)Math.Round(y, 2), Scale = (float)Math.Round(scale, 2), Flip = rng.Next(2) == 1 });
        }
        return result;
    }

    /// <summary>(x, y) 중심 반경 r 안에 걸을 수 없는 칸이 있는가(중심과 네 방향 점을 본다).</summary>
    private static bool Blocked(MapFile map, float x, float y, float r)
    {
        float s = map.TileSize;
        return map.IsCellBlocked((int)Math.Floor(x / s), (int)Math.Floor(y / s))
            || map.IsCellBlocked((int)Math.Floor((x + r) / s), (int)Math.Floor(y / s))
            || map.IsCellBlocked((int)Math.Floor((x - r) / s), (int)Math.Floor(y / s))
            || map.IsCellBlocked((int)Math.Floor(x / s), (int)Math.Floor((y + r) / s))
            || map.IsCellBlocked((int)Math.Floor(x / s), (int)Math.Floor((y - r) / s));
    }
}
