// BlockExport.cs : 맵을 서버가 읽는 Block.json / Spawn.json 의 행으로 바꾸고, 파일에서 이 존의 행만 바꿔 쓴다.
// 충돌 = 오브젝트의 충돌 모양(Circle/Rect, 배치 위치와 배율 적용) + 차단 타일(가로로 이어진 칸을 세로로 다시 합쳐 최소한의 Rect 로).
// 서버 BlockMapFile 이 Rect 는 X,Y = 왼쪽 아래(최소) 모서리, Circle 은 X,Y = 중심으로 읽으므로 같은 뜻으로 내보낸다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Game.MapCore;

public sealed class BlockOut
{
    public string Type = Collider.Circle;
    public double X, Y, W, H, R;
}

public static class BlockExport
{
    /// <summary>맵의 충돌을 Block 행으로 만든다. 오브젝트 -> 차단 타일 순이며 같은 입력은 항상 같은 출력이다.</summary>
    public static List<BlockOut> BuildBlocks(MapFile map)
    {
        List<BlockOut> rows = new List<BlockOut>();
        foreach (MapObject o in map.Objects)
        {
            if (!map.Templates.TryGetValue(o.Template, out ObjectTemplate? t)) continue;
            foreach (Collider c in t.Colliders) rows.Add(ColliderMath.Place(c, o));
        }
        rows.AddRange(BuildTileRects(map));
        return rows;
    }

    /// <summary>차단 칸을 가로 줄로 묶고, 같은 가로 범위가 아래로 이어지면 한 Rect 로 합친다.</summary>
    public static List<BlockOut> BuildTileRects(MapFile map)
    {
        List<BlockOut> rows = new List<BlockOut>();
        int w = map.Width, h = map.Height;
        // 열린 Rect: (x0, x1) -> 시작 행. 매 행마다 같은 (x0,x1) 이면 이어 가고, 이어지지 않으면 닫는다.
        Dictionary<long, int> open = new Dictionary<long, int>();
        List<long> next = new List<long>();
        HashSet<long> nextSet = new HashSet<long>();
        List<long> done = new List<long>();
        for (int y = 0; y <= h; ++y)
        {
            next.Clear(); nextSet.Clear(); done.Clear();
            if (y < h)
            {
                int x = 0;
                while (x < w)
                {
                    if (!map.IsCellBlocked(x, y)) { ++x; continue; }
                    int x0 = x;
                    while (x < w && map.IsCellBlocked(x, y)) ++x;
                    long key = ((long)x0 << 32) | (uint)x;
                    next.Add(key); nextSet.Add(key);
                }
            }
            foreach (KeyValuePair<long, int> kv in open) if (!nextSet.Contains(kv.Key)) done.Add(kv.Key);
            done.Sort();
            foreach (long key in done)
            {
                int y0 = open[key]; open.Remove(key);
                int x0 = (int)(key >> 32), x1 = (int)(key & 0xFFFFFFFF);
                rows.Add(new BlockOut { Type = Collider.Rect, X = x0 * (double)map.TileSize, Y = y0 * (double)map.TileSize, W = (x1 - x0) * (double)map.TileSize, H = (y - y0) * (double)map.TileSize });
            }
            foreach (long key in next) if (!open.ContainsKey(key)) open[key] = y;
        }
        return rows;
    }

    // ------------------------------------------------------------------ 파일 쓰기

    /// <summary>표 파일(json)에 쓰는 숫자 모양. 소수 4자리까지 — xlsx 쪽도 같은 자리수로 쓴다(XlsxRows).</summary>
    internal static string Num(double v) { return v.ToString("0.0###", CultureInfo.InvariantCulture); }

    private static void WriteRow(StringBuilder sb, string indent, List<KeyValuePair<string, string>> fields, bool last)
    {
        sb.Append(indent).Append("{\n");
        for (int i = 0; i < fields.Count; ++i)
            sb.Append(indent).Append("  \"").Append(fields[i].Key).Append("\": ").Append(fields[i].Value).Append(i + 1 < fields.Count ? ",\n" : "\n");
        sb.Append(indent).Append(last ? "}\n" : "},\n");
    }

    public static List<KeyValuePair<string, string>> BlockFields(uint zoneId, BlockOut b)
    {
        return new List<KeyValuePair<string, string>>
        {
            new("ZoneId", zoneId.ToString(CultureInfo.InvariantCulture)), new("Type", "\"" + b.Type + "\""),
            new("X", Num(b.X)), new("Y", Num(b.Y)), new("W", Num(b.W)), new("H", Num(b.H)), new("R", Num(b.R)),
        };
    }

    public static List<KeyValuePair<string, string>> SpawnFields(uint zoneId, SpawnArea s)
    {
        return new List<KeyValuePair<string, string>>
        {
            new("ZoneId", zoneId.ToString(CultureInfo.InvariantCulture)), new("MonsterId", s.MonsterId.ToString(CultureInfo.InvariantCulture)),
            new("Count", s.Count.ToString(CultureInfo.InvariantCulture)), new("X", Num(s.X)), new("Y", Num(s.Y)), new("Radius", Num(s.Radius)),
        };
    }

    /// <summary>
    /// {"Root": [ ... ]} 형식 표 파일에서 zoneId 의 행만 newRows 로 바꿔 쓴다. 다른 존의 행은 값과 순서를 그대로 두고,
    /// 새 행은 이 존의 첫 옛 행 자리(없으면 맨 끝)에 넣는다. 파일의 BOM 유무와 끝 줄바꿈은 그대로 둔다. 파일이 없으면 새로 만든다.
    /// </summary>
    public static bool ReplaceZoneRows(string path, string root, uint zoneId, List<List<KeyValuePair<string, string>>> newRows, out string error)
    {
        error = "";
        try
        {
            bool bom = true, endsWithNewline = true;
            List<List<KeyValuePair<string, string>>> rows = new List<List<KeyValuePair<string, string>>>();
            int insertAt = -1;
            if (File.Exists(path))
            {
                byte[] raw = File.ReadAllBytes(path);
                bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
                endsWithNewline = raw.Length > 0 && raw[raw.Length - 1] == (byte)'\n';
                using JsonDocument doc = JsonDocument.Parse(raw.AsMemory(bom ? 3 : 0));
                if (!doc.RootElement.TryGetProperty(root, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array) { error = "missing array '" + root + "'"; return false; }
                foreach (JsonElement e in arr.EnumerateArray())
                {
                    bool mine = e.TryGetProperty("ZoneId", out JsonElement z) && z.ValueKind == JsonValueKind.Number && z.TryGetUInt32(out uint zid) && zid == zoneId;
                    if (mine) { if (insertAt < 0) insertAt = rows.Count; continue; }
                    List<KeyValuePair<string, string>> f = new List<KeyValuePair<string, string>>();
                    foreach (JsonProperty p in e.EnumerateObject()) f.Add(new KeyValuePair<string, string>(p.Name, p.Value.GetRawText()));
                    rows.Add(f);
                }
            }
            if (insertAt < 0) insertAt = rows.Count;
            rows.InsertRange(insertAt, newRows);

            StringBuilder sb = new StringBuilder();
            sb.Append("{\n  \"").Append(root).Append("\": [\n");
            for (int i = 0; i < rows.Count; ++i) WriteRow(sb, "    ", rows[i], i + 1 == rows.Count);
            sb.Append("  ]\n}");
            if (endsWithNewline) sb.Append('\n');

            AtomicFile.WriteAllText(path, sb.ToString(), new UTF8Encoding(bom));
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException)
        {
            error = e.Message;
            return false;
        }
    }

    /// <summary>맵의 충돌과 스폰을 dataDir 의 Block.json / Spawn.json 에 이 존의 행으로 써 넣는다. 맵을 먼저 검증한다.</summary>
    public static bool ExportToDirectory(MapFile map, string dataDir, out string error)
    {
        string? bad = map.Validate();
        if (bad != null) { error = bad; return false; }
        if (map.ZoneId == 0) { error = "ZoneId must be set before exporting"; return false; }
        List<List<KeyValuePair<string, string>>> blocks = new List<List<KeyValuePair<string, string>>>();
        foreach (BlockOut b in BuildBlocks(map)) blocks.Add(BlockFields(map.ZoneId, b));
        List<List<KeyValuePair<string, string>>> spawns = new List<List<KeyValuePair<string, string>>>();
        foreach (SpawnArea s in map.Spawns) spawns.Add(SpawnFields(map.ZoneId, s));
        if (!ReplaceZoneRows(Path.Combine(dataDir, "Block.json"), "Block", map.ZoneId, blocks, out error)) return false;
        return ReplaceZoneRows(Path.Combine(dataDir, "Spawn.json"), "Spawn", map.ZoneId, spawns, out error);
    }

    /// <summary>
    /// 맵의 충돌과 스폰을 기획 원본 xlsx(보통 World.xlsx 의 Block / Spawn 시트)에 이 존의 행으로 써 넣는다.
    /// 쓴 뒤 XlsxConverter 를 다시 돌리면 Block.json / Spawn.json 이 만들어진다. 두 시트는 한 번에 쓰므로 하나만 바뀐 채 남지 않는다.
    /// </summary>
    public static bool ExportToXlsx(MapFile map, string xlsxPath, out string error)
    {
        string? bad = map.Validate();
        if (bad != null) { error = bad; return false; }
        if (map.ZoneId == 0) { error = "ZoneId must be set before exporting"; return false; }
        SheetEdit block = new SheetEdit { Sheet = "Block", Columns = 7 };
        foreach (BlockOut b in BuildBlocks(map)) block.Rows.Add(new object[] { (double)map.ZoneId, b.Type, b.X, b.Y, b.W, b.H, b.R });
        SheetEdit spawn = new SheetEdit { Sheet = "Spawn", Columns = 6 };
        foreach (SpawnArea s in map.Spawns) spawn.Rows.Add(new object[] { (double)map.ZoneId, (double)s.MonsterId, (double)s.Count, (double)s.X, (double)s.Y, (double)s.Radius });
        return XlsxRows.ReplaceZoneRows(xlsxPath, map.ZoneId, new[] { block, spawn }, out error);
    }
}
