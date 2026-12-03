using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Core.Util;
using Game.MapCore;
using Game.MapEditor;
using Game.ZoneCore;

namespace Game.MapCore.Tests;

public static class Program
{
    private static int _pass, _fail;
    /// <summary>집과 훈련소는 장애물이다: 투명해지지 않고(FadeWhenBehind 가 없다), 충돌이 그림 전체(위쪽 끝 근처까지)를 덮어 뒤로 돌아 들어갈 수 없다.</summary>
    private static void CheckSolidBuildings(MapFile m, string zone, string[] names)
    {
        foreach (string n in names)
        {
            ObjectTemplate t = m.Templates[n]; Collider c = t.Colliders[0];
            float top = t.Height * t.PivotY;
            Check(!t.FadeWhenBehind, zone + " " + n + " does not fade");
            Check(c.Type == Collider.Rect && c.Y <= -(top - 1.5f) && c.Y + c.H >= -0.5f && c.Y + c.H <= 0f && c.W >= t.Width * 0.5f, zone + " " + n + " collider covers the whole picture (" + c.Y + " + " + c.H + " of " + top + ")");
        }
    }

    private static void Check(bool ok, string name) { if (ok) ++_pass; else { ++_fail; Console.WriteLine("  FAIL: " + name); } }

    private static MapFile Sample()
    {
        MapFile m = MapFile.Create(7, 20, 10, 2f, 1);
        m.TileDefs.Add(new TileDef { Id = 1, Name = "grass", Color = 0x4a8a3a });
        m.TileDefs.Add(new TileDef { Id = 2, Name = "water", Color = 0x3a6ac0, Blocked = true });
        m.Templates["tree"] = new ObjectTemplate { Name = "tree", Sprite = "tree1", Width = 6, Height = 8, FadeWhenBehind = true, Colliders = { new Collider { Type = Collider.Circle, X = 0, Y = -0.5f, R = 1.0f } } };
        m.Templates["house"] = new ObjectTemplate { Name = "house", Width = 12, Height = 10, Colliders = { new Collider { Type = Collider.Rect, X = -5, Y = -3, W = 10, H = 3 } } };
        m.Objects.Add(new MapObject { Template = "tree", X = 10, Y = 10, Scale = 2f });
        m.Objects.Add(new MapObject { Template = "house", X = 30, Y = 14 });
        m.Spawns.Add(new SpawnArea { MonsterId = 3, Count = 4, X = 20, Y = 8, Radius = 5 });
        return m;
    }

    private static void RoundTrip()
    {
        MapFile m = Sample();
        for (int x = 3; x < 8; ++x) for (int y = 2; y < 4; ++y) m.Tiles[y * m.Width + x] = 2;   // 물 5x2
        m.Blocked[0] = 1;
        string json = MapIo.ToJson(m);
        MapFile? r = MapIo.FromJson(json, out string err);
        Check(r != null && err == "", "map round-trips through JSON (" + err + ")");
        if (r == null) return;
        Check(r.Width == 20 && r.Height == 10 && r.TileSize == 2f && r.ZoneId == 7, "header fields survive");
        bool same = r.Tiles.Length == m.Tiles.Length; for (int i = 0; same && i < m.Tiles.Length; ++i) same = r.Tiles[i] == m.Tiles[i];
        Check(same, "tile data survives base64");
        Check(r.Blocked[0] == 1 && r.Blocked[1] == 0, "blocked cells survive");
        Check(r.Templates["tree"].FadeWhenBehind && r.Templates["tree"].Colliders[0].R == 1.0f, "templates and colliders survive");
        Check(r.Objects.Count == 2 && r.Objects[0].Scale == 2f && r.Spawns[0].MonsterId == 3, "objects and spawns survive");

        Check(MapIo.FromJson("{\"Version\":9}", out err) == null && err.Contains("version"), "unknown version is rejected");
        Check(MapIo.FromJson("not json", out err) == null && err.Length > 0, "garbage is rejected with a message");
        MapFile bad = Sample(); bad.Objects.Add(new MapObject { Template = "nope" });
        Check(bad.Validate() != null && MapIo.FromJson(MapIo.ToJson(bad), out err) == null, "unknown template fails validation on load");
        MapFile bad2 = Sample(); bad2.Tiles = new ushort[3];
        Check(bad2.Validate() != null, "wrong tile array size fails validation");

        string dir = Path.Combine(Path.GetTempPath(), "mapcore_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string p = Path.Combine(dir, "z7.map.json");
        Check(MapIo.Save(p, m, out err) && File.Exists(p) && !File.Exists(p + ".tmp"), "save writes the file and leaves no temp file");
        MapFile? l = MapIo.Load(p, out err); Check(l != null && l.Objects.Count == 2, "load reads it back");
        Check(MapIo.Load(Path.Combine(dir, "missing.json"), out err) == null && err.Length > 0, "missing file reports an error");
        Directory.Delete(dir, true);
    }

    private static void Export()
    {
        MapFile m = Sample();
        List<BlockOut> tiles = BlockExport.BuildTileRects(m);
        Check(tiles.Count == 0, "no blocked tiles -> no tile rects");
        for (int x = 3; x < 8; ++x) for (int y = 2; y < 4; ++y) m.Tiles[y * m.Width + x] = 2;     // 5x2 물 -> Rect 하나
        tiles = BlockExport.BuildTileRects(m);
        Check(tiles.Count == 1 && tiles[0].X == 6 && tiles[0].Y == 4 && tiles[0].W == 10 && tiles[0].H == 4, "a solid 5x2 block merges into one rect");
        // L 자 모양: 위 가로 3칸, 아래 1칸 -> 2개
        MapFile l = MapFile.Create(1, 6, 6, 1f, 1); l.TileDefs.Add(new TileDef { Id = 1, Name = "g" });
        l.Blocked[1 * 6 + 1] = l.Blocked[1 * 6 + 2] = l.Blocked[1 * 6 + 3] = 1; l.Blocked[2 * 6 + 1] = 1;
        List<BlockOut> lr = BlockExport.BuildTileRects(l);
        Check(lr.Count == 2, "an L shape needs two rects (" + lr.Count + ")");
        double area = 0; foreach (BlockOut b in lr) area += b.W * b.H; Check(area == 4, "merged rects cover exactly the blocked cells");
        // 격자 가장자리 (맨 아래 줄)에서도 닫힌다
        MapFile e = MapFile.Create(1, 4, 3, 1f, 1); e.TileDefs.Add(new TileDef { Id = 1, Name = "g" });
        for (int x = 0; x < 4; ++x) e.Blocked[2 * 4 + x] = 1;
        List<BlockOut> er = BlockExport.BuildTileRects(e);
        Check(er.Count == 1 && er[0].Y == 2 && er[0].H == 1 && er[0].W == 4, "blocked cells on the last row are flushed");

        List<BlockOut> all = BlockExport.BuildBlocks(m);
        BlockOut tree = all[0], house = all[1];
        Check(tree.Type == "Circle" && tree.X == 10 && tree.Y == 9 && tree.R == 2, "circle collider is offset and scaled by the object");
        Check(house.Type == "Rect" && house.X == 25 && house.Y == 11 && house.W == 10 && house.H == 3, "rect collider uses the min corner and the object position");
        Check(all.Count == 3, "objects then tiles");
    }

    private static string ReadAll(string p) { return File.ReadAllText(p, new UTF8Encoding(true)); }

    private static void Files()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mapcore_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string block = Path.Combine(dir, "Block.json"), spawn = Path.Combine(dir, "Spawn.json");
        // 기존 파일: BOM + 존 1, 존 7, 존 3 행 (존 7 이 가운데)
        string orig = "{\n  \"Block\": [\n    {\n      \"ZoneId\": 1,\n      \"Type\": \"Circle\",\n      \"X\": 220.0,\n      \"Y\": 180.0,\n      \"W\": 0.0,\n      \"H\": 0.0,\n      \"R\": 5.0\n    },\n" +
            "    {\n      \"ZoneId\": 7,\n      \"Type\": \"Circle\",\n      \"X\": 1.0,\n      \"Y\": 1.0,\n      \"W\": 0.0,\n      \"H\": 0.0,\n      \"R\": 1.0\n    },\n" +
            "    {\n      \"ZoneId\": 3,\n      \"Type\": \"Rect\",\n      \"X\": 690.0,\n      \"Y\": 340.0,\n      \"W\": 44.0,\n      \"H\": 28.0,\n      \"R\": 0.0\n    }\n  ]\n}\n";
        File.WriteAllText(block, orig, new UTF8Encoding(true));
        File.WriteAllText(spawn, "{\n  \"Spawn\": [\n    {\n      \"ZoneId\": 1,\n      \"MonsterId\": 1,\n      \"Count\": 6,\n      \"X\": 650.0,\n      \"Y\": 180.0,\n      \"Radius\": 35.0\n    }\n  ]\n}", new UTF8Encoding(false));

        MapFile m = Sample();
        Check(BlockExport.ExportToDirectory(m, dir, out string err), "export succeeds (" + err + ")");
        string b = ReadAll(block);
        byte[] raw = File.ReadAllBytes(block);
        Check(raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF, "BOM of the existing Block.json is kept");
        Check(b.EndsWith("}\n") && !b.Contains("\r"), "trailing newline kept and LF only");
        Check(b.Contains("\"X\": 220.0") && b.Contains("\"X\": 690.0"), "other zones' rows keep their values");
        Check(b.IndexOf("\"ZoneId\": 1,") < b.IndexOf("\"ZoneId\": 7,") && b.IndexOf("\"ZoneId\": 7,") < b.IndexOf("\"ZoneId\": 3,"), "new rows take the old zone's place");
        Check(!b.Contains("\"X\": 1.0,\n      \"Y\": 1.0"), "the zone's old rows are gone");
        Check(b.Contains("\"X\": 10.0") && b.Contains("\"R\": 2.0") && b.Contains("\"X\": 25.0"), "new collider rows are written");
        string s = ReadAll(spawn);
        byte[] sraw = File.ReadAllBytes(spawn);
        Check(sraw[0] == (byte)'{' && !s.EndsWith("\n"), "a BOM-less Spawn.json without trailing newline stays that way");
        Check(s.Contains("\"MonsterId\": 3") && s.Contains("\"Count\": 4") && s.Contains("\"MonsterId\": 1,"), "spawn rows replaced for the zone, others kept");

        // 두 번 내보내도 같은 결과 (멱등)
        string before = ReadAll(block);
        BlockExport.ExportToDirectory(m, dir, out err);
        Check(ReadAll(block) == before, "exporting twice gives the same file");

        // 서버가 읽을 수 있고 ZoneId 7 의 판정이 맵의 의도와 같다
        Check(JsonTableLoader.TryLoadFile(block, out Game.Generated.BlockTable? table, out string lerr) && table != null, "server loader reads the exported Block.json (" + lerr + ")");
        if (table != null)
        {
            Check(BlockMapFile.Build(table, "test", 7, 0, 0, m.WorldWidth, m.WorldHeight, 1f, out BlockMap? bm, 0f) && bm != null, "server builds a BlockMap from it");
            if (bm != null)
            {
                Check(bm.IsBlocked(new Vec2(10f, 9f)), "tree trunk is blocked on the server");
                Check(!bm.IsBlocked(new Vec2(10f, 5f)), "open ground is walkable on the server");
                Check(bm.IsBlocked(new Vec2(30f, 12f)), "house footprint is blocked on the server");
                Check(!bm.IsBlocked(new Vec2(30f, 6f)), "behind the house footprint is walkable");
            }
        }

        // 존 0 은 내보낼 수 없다, 잘못된 맵은 파일을 건드리지 않는다
        MapFile z0 = Sample(); z0.ZoneId = 0;
        Check(!BlockExport.ExportToDirectory(z0, dir, out err) && ReadAll(block) == before, "zone 0 is refused and the file is untouched");
        MapFile badm = Sample(); badm.Objects.Add(new MapObject { Template = "x" });
        Check(!BlockExport.ExportToDirectory(badm, dir, out err) && ReadAll(block) == before, "an invalid map is refused and the file is untouched");
        // 파일이 없으면 새로 만든다
        string d2 = Path.Combine(dir, "new"); Directory.CreateDirectory(d2);
        Check(BlockExport.ExportToDirectory(m, d2, out err) && File.Exists(Path.Combine(d2, "Block.json")), "missing files are created");
        Directory.Delete(dir, true);
    }

    private static void Atlas()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mapcore_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string p = Path.Combine(dir, "Atlas.json");
        File.WriteAllText(p, "{\"Image\":\"Atlas.png\",\"Sprites\":{\"tree1\":{\"X\":64,\"Y\":0,\"W\":64,\"H\":96},\"bad\":{\"X\":200,\"Y\":0,\"W\":64,\"H\":64}}}");
        AtlasFile? a = AtlasFile.Load(p, out string err);
        Check(a != null && a.Sprites.Count == 2, "atlas file loads (" + err + ")");
        if (a == null) return;
        Check(a.TryGetUv("tree1", 256, 128, out float u0, out float v0, out float u1, out float v1) && u0 == 0.25f && v0 == 0f && u1 == 0.5f && v1 == 0.75f, "uv is the pixel rect over the image size");
        Check(!a.TryGetUv("none", 256, 128, out _, out _, out _, out _), "unknown sprite name has no uv");
        Check(a.Validate(256, 128) != null && a.Validate(512, 128) == null, "a sprite outside the image is reported");
        Check(AtlasFile.Load(Path.Combine(dir, "nope.json"), out err) == null && err.Length > 0, "missing atlas reports an error");
        Directory.Delete(dir, true);
    }

    private static string Str(object? v) { return v is string s ? s : v == null ? "" : ((double)v).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }
    private static string Row(object?[] r) { return string.Join("|", Array.ConvertAll(r, Str)); }

    private static void Xlsx()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mapcore_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string f = Path.Combine(dir, "World.xlsx");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "World_sample.xlsx"), f);

        List<object?[]>? before = XlsxRows.ReadRows(f, "Block", out string err);
        Check(before != null && before.Count == 7 && Str(before[0][0]) == "ZoneId:uint" && Str(before[1][0]) == "#", "reads header, comment row and data rows (" + err + ")");
        Check(XlsxRows.ReadRows(f, "Nope", out err) == null && err.Contains("not found"), "unknown sheet is reported");

        MapFile m = Sample();                                       // 존 7: 나무 원 하나, 집 사각형 하나, 스폰 하나
        Check(BlockExport.ExportToXlsx(m, f, out err), "export to xlsx succeeds (" + err + ")");
        Check(File.Exists(f + ".bak") && !File.Exists(f + ".tmp"), "a backup is kept and no temp file is left");
        List<object?[]> after = XlsxRows.ReadRows(f, "Block", out err)!;
        string[] rows = after.ConvertAll(Row).ToArray();
        Check(rows[0] == "ZoneId:uint|Type:string|X:float|Y:float|W:float|H:float|R:float" && rows[1].StartsWith("#|"), "header and comment rows are untouched");
        Check(rows[2] == "1|Circle|220|180|0|0|5", "zone 1 row before ours is untouched");
        Check(rows[3] == "7|Circle|10|9|0|0|2" && rows[4] == "7|Rect|25|11|10|3|0", "our rows replace zone 7's at the same position (" + rows[3] + " / " + rows[4] + ")");
        Check(rows[5] == "3|Rect|690|340|44|28|0" && rows[6] == "1|Circle|379.8|516.1|0|0|3.4", "rows after ours keep order and values");
        Check(rows.Length == 7, "row count is old - 2 + 2");
        List<object?[]> sp = XlsxRows.ReadRows(f, "Spawn", out err)!;
        string[] srows = sp.ConvertAll(Row).ToArray();
        Check(srows.Length == 6 && srows[3] == "7|3|4|20|8|5" && srows[2] == "1|1|6|650|180|35" && srows[5] == "3|2|6|480|780|35", "Spawn sheet: only zone 7 replaced (" + string.Join(" ; ", srows) + ")");
        Check(XlsxRows.ReadRows(f, "ZoneRule", out err)!.Count == 2, "untouched sheets keep their rows");

        // 두 번 내보내도 같다 / 새 존은 맨 끝에 붙는다 / 행이 줄어도 번호가 이어진다
        string once = string.Join("\n", XlsxRows.ReadRows(f, "Block", out err)!.ConvertAll(Row));
        BlockExport.ExportToXlsx(m, f, out err);
        Check(string.Join("\n", XlsxRows.ReadRows(f, "Block", out err)!.ConvertAll(Row)) == once, "exporting twice gives the same sheet");
        MapFile n = Sample(); n.ZoneId = 9; n.Objects.Clear(); n.Spawns.Clear();
        n.Tiles[0] = 2;          // Sample() 의 2 번 타일(물)은 차단
        Check(BlockExport.ExportToXlsx(n, f, out err), "a new zone exports (" + err + ")");
        string[] r9 = XlsxRows.ReadRows(f, "Block", out err)!.ConvertAll(Row).ToArray();
        Check(r9[r9.Length - 1] == "9|Rect|0|0|2|2|0" && r9.Length == 8, "a zone with no rows yet is appended at the end (" + r9[r9.Length - 1] + ")");
        MapFile empty = Sample(); empty.ZoneId = 7; empty.Objects.Clear(); empty.Spawns.Clear();
        Check(BlockExport.ExportToXlsx(empty, f, out err), "a zone can be emptied");
        string[] re = XlsxRows.ReadRows(f, "Block", out err)!.ConvertAll(Row).ToArray();
        Check(re.Length == 6 && re[3] == "3|Rect|690|340|44|28|0", "emptying removes only that zone's rows");

        // 거절: 존 0, 잘못된 맵, 시트/열 불일치 -> 파일은 그대로
        byte[] bytes = File.ReadAllBytes(f);
        MapFile z0 = Sample(); z0.ZoneId = 0;
        Check(!BlockExport.ExportToXlsx(z0, f, out err), "zone 0 is refused");
        Check(!XlsxRows.ReplaceZoneRows(f, 7, new[] { new SheetEdit { Sheet = "Block", Columns = 5 } }, out err) && err.Contains("columns"), "a column count mismatch is refused (" + err + ")");
        Check(!XlsxRows.ReplaceZoneRows(f, 7, new[] { new SheetEdit { Sheet = "Missing", Columns = 7 } }, out err), "a missing sheet is refused");
        Check(!XlsxRows.ReplaceZoneRows(f, 7, new[] { new SheetEdit { Sheet = "ZoneRule", Columns = 7 } }, out err), "a wrong-shape sheet is refused");
        Check(File.ReadAllBytes(f).AsSpan().SequenceEqual(bytes), "refused edits leave the file byte-identical");
        File.WriteAllText(Path.Combine(dir, "bad.xlsx"), "not a zip");
        Check(!XlsxRows.ReplaceZoneRows(Path.Combine(dir, "bad.xlsx"), 7, new[] { new SheetEdit { Sheet = "Block", Columns = 7 } }, out err) && err.Length > 0, "a non-xlsx file is refused");
        Directory.Delete(dir, true);
    }

    private static void Rotation()
    {
        Collider circle = new Collider { Type = Collider.Circle, X = 2, Y = 0, R = 1 };
        MapObject o = new MapObject { Template = "t", X = 10, Y = 10, Scale = 2f, Rotation = 90 };
        BlockOut c = ColliderMath.Place(circle, o);
        Check(Math.Abs(c.X - 10) < 1e-3 && Math.Abs(c.Y - 14) < 1e-3 && c.R == 2, "a circle's offset turns with the object (" + c.X + "," + c.Y + ")");
        Collider rect = new Collider { Type = Collider.Rect, X = -1, Y = -2, W = 4, H = 2 };
        BlockOut r0 = ColliderMath.Place(rect, new MapObject { X = 0, Y = 0, Rotation = 0 });
        Check(r0.X == -1 && r0.Y == -2 && r0.W == 4 && r0.H == 2, "no rotation leaves the rect as defined");
        BlockOut r90 = ColliderMath.Place(rect, new MapObject { X = 0, Y = 0, Rotation = 90 });
        Check(Math.Abs(r90.X - 0) < 1e-3 && Math.Abs(r90.Y - (-1)) < 1e-3 && Math.Abs(r90.W - 2) < 1e-3 && Math.Abs(r90.H - 4) < 1e-3, "a quarter turn swaps width and height exactly (" + r90.X + "," + r90.Y + "," + r90.W + "," + r90.H + ")");
        BlockOut r45 = ColliderMath.Place(new Collider { Type = Collider.Rect, X = -1, Y = -1, W = 2, H = 2 }, new MapObject { Rotation = 45 });
        Check(Math.Abs(r45.W - 2 * Math.Sqrt(2)) < 1e-2 && r45.W == r45.H, "an arbitrary angle exports the enclosing axis-aligned rect");
        Check(ColliderMath.IsQuarterTurn(270) && ColliderMath.IsQuarterTurn(-90) && !ColliderMath.IsQuarterTurn(45), "quarter turn detection");

        MapFile m = Sample(); m.Objects[1].Rotation = 90;                 // 집 (사각형 -5,-3,10,3) 을 돌린다
        List<BlockOut> all = BlockExport.BuildBlocks(m);
        Check(all[1].Type == "Rect" && Math.Abs(all[1].W - 3) < 1e-3 && Math.Abs(all[1].H - 10) < 1e-3, "export uses the rotated collider");
        MapFile back = MapIo.FromJson(MapIo.ToJson(m), out string err)!;
        Check(back.Objects[1].Rotation == 90 && back.Objects[0].Rotation == 0, "rotation survives save/load (" + err + ")");
        float x0, y0, x1, y1;
        Check(ColliderMath.Bounds(m, m.Objects[1], out x0, out y0, out x1, out y1) && Math.Abs((x1 - x0) - 10) < 1e-3 && Math.Abs((y1 - y0) - 12) < 1e-3, "picture bounds are rotated too (" + (x1 - x0) + "x" + (y1 - y0) + ")");
    }

    private static MapFile ForestMap()
    {
        MapFile m = MapFile.Create(5, 100, 100, 2f, 1);
        m.TileDefs.Add(new TileDef { Id = 1, Name = "grass" }); m.TileDefs.Add(new TileDef { Id = 2, Name = "water", Blocked = true });
        m.Templates["tree"] = new ObjectTemplate { Name = "tree", Width = 6, Height = 8, ScatterWeight = 3, ScatterRadius = 2 };
        m.Templates["rock"] = new ObjectTemplate { Name = "rock", Width = 3, Height = 3, ScatterWeight = 1, ScatterRadius = 1 };
        m.Templates["house"] = new ObjectTemplate { Name = "house", Width = 14, Height = 12 };       // 채우기에는 쓰이지 않는다
        return m;
    }

    private static void Forest()
    {
        MapFile m = ForestMap();
        FillRules r = new FillRules { MinX = 20, MinY = 20, MaxX = 120, MaxY = 120, Density = 3f, Seed = 42 };
        List<MapObject> a = ForestFill.Fill(m, r), b = ForestFill.Fill(m, r);
        Check(a.Count > 100 && a.Count <= 300, "a 100x100 area at density 3 gets about 300 at most (" + a.Count + ")");
        bool same = a.Count == b.Count; for (int i = 0; same && i < a.Count; ++i) same = a[i].X == b[i].X && a[i].Y == b[i].Y && a[i].Template == b[i].Template && a[i].Scale == b[i].Scale;
        Check(same, "the same seed gives the same forest");
        FillRules r2 = new FillRules { MinX = 20, MinY = 20, MaxX = 120, MaxY = 120, Density = 3f, Seed = 43 };
        Check(ForestFill.Fill(m, r2)[0].X != a[0].X || ForestFill.Fill(m, r2)[0].Y != a[0].Y, "a different seed gives a different forest");
        bool inside = true; foreach (MapObject o in a) inside &= o.X >= 20 && o.X <= 120 && o.Y >= 20 && o.Y <= 120;
        Check(inside, "everything is inside the region");
        bool onlyScatter = true, hasTree = false, hasRock = false; foreach (MapObject o in a) { onlyScatter &= o.Template != "house"; hasTree |= o.Template == "tree"; hasRock |= o.Template == "rock"; }
        Check(onlyScatter && hasTree && hasRock, "only templates with a scatter weight are used, by weight");
        int trees = 0; foreach (MapObject o in a) if (o.Template == "tree") ++trees;
        Check(trees > a.Count / 2, "weights are honored (trees " + trees + " of " + a.Count + ")");
        bool spaced = true;
        for (int i = 0; i < a.Count && spaced; ++i)
            for (int j = i + 1; j < a.Count; ++j)
            {
                ObjectTemplate ti = m.Templates[a[i].Template], tj = m.Templates[a[j].Template];
                float d = (float)Math.Sqrt((a[i].X - a[j].X) * (a[i].X - a[j].X) + (a[i].Y - a[j].Y) * (a[i].Y - a[j].Y));
                if (d < ti.FootRadius * a[i].Scale + tj.FootRadius * a[j].Scale - 0.02f) { spaced = false; break; }
            }
        Check(spaced, "no two objects overlap");

        // 물 위에는 놓지 않는다
        for (int x = 20; x < 60; ++x) for (int y = 20; y < 60; ++y) m.Tiles[y * m.Width + x] = 2;       // 월드 (40..120, 40..120) 이 물
        List<MapObject> dry = ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 200, MaxY = 200, Density = 3f, Seed = 7 });
        bool noWater = true; foreach (MapObject o in dry) noWater &= !m.IsCellBlocked((int)(o.X / m.TileSize), (int)(o.Y / m.TileSize));
        Check(dry.Count > 0 && noWater, "nothing is placed on blocked cells");
        List<MapObject> wet = ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 200, MaxY = 200, Density = 3f, Seed = 7, AvoidBlocked = false });
        bool anyWet = false; foreach (MapObject o in wet) anyWet |= m.IsCellBlocked((int)(o.X / m.TileSize), (int)(o.Y / m.TileSize));
        Check(anyWet, "without AvoidBlocked the water gets trees too");

        // 이미 있는 오브젝트는 피한다
        MapFile e = ForestMap(); e.Objects.Add(new MapObject { Template = "house", X = 100, Y = 100 });
        List<MapObject> around = ForestFill.Fill(e, new FillRules { MinX = 80, MinY = 80, MaxX = 120, MaxY = 120, Density = 6f, Seed = 3 });
        float closest = float.MaxValue; foreach (MapObject o in around) closest = Math.Min(closest, (float)Math.Sqrt((o.X - 100) * (o.X - 100) + (o.Y - 100) * (o.Y - 100)));
        Check(around.Count > 0 && closest >= e.Templates["house"].FootRadius - 0.1f, "existing objects keep their space (closest " + closest + ")");

        // 못 채우는 경우
        Check(ForestFill.Fill(m, new FillRules { MinX = 50, MinY = 50, MaxX = 50, MaxY = 80 }).Count == 0, "an empty region gives nothing");
        Check(ForestFill.Fill(m, new FillRules { MinX = 0, MinY = 0, MaxX = 50, MaxY = 50, Density = 0 }).Count == 0, "density 0 gives nothing");
        MapFile none = ForestMap(); none.Templates["tree"].ScatterWeight = 0; none.Templates["rock"].ScatterWeight = 0;
        Check(ForestFill.Candidates(none).Count == 0 && ForestFill.Fill(none, new FillRules { MinX = 0, MinY = 0, MaxX = 50, MaxY = 50 }).Count == 0, "no scatter templates gives nothing");
        List<MapObject> clipped = ForestFill.Fill(ForestMap(), new FillRules { MinX = -50, MinY = -50, MaxX = 10, MaxY = 10, Density = 5f, Seed = 1 });
        bool inMap = true; foreach (MapObject o in clipped) inMap &= o.X >= 0 && o.Y >= 0; Check(clipped.Count > 0 && inMap, "a region past the map edge is clipped");
    }

    private static void Blend()
    {
        MapFile m = MapFile.Create(1, 5, 5, 1f, 1);
        m.TileDefs.Add(new TileDef { Id = 1, Name = "water", Priority = 0 });
        m.TileDefs.Add(new TileDef { Id = 2, Name = "grass", Priority = 5 });
        m.TileDefs.Add(new TileDef { Id = 3, Name = "rock", Priority = 5 });
        m.TileDefs.Add(new TileDef { Id = 4, Name = "hard", Priority = 9, Blend = false });
        m.Tiles[2 * 5 + 2] = 2;                                      // 가운데 한 칸 풀
        List<BlendEdge> e = new List<BlendEdge>(); List<BlendCorner> c = new List<BlendCorner>();
        TileBlend.Compute(m, 2, 1, e, c);                            // 풀 위쪽의 물 칸: 아래(S)에서 풀이 번진다
        Check(e.Count == 1 && e[0].Side == 2 && e[0].Tile == 2, "the lower-priority cell gets the higher one's edge from its side");
        TileBlend.Compute(m, 1, 1, e, c);                            // 대각선 칸: 모서리 SE 로 번진다
        Check(e.Count == 0 && c.Count == 1 && c[0].Corner == 2 && c[0].Tile == 2, "a diagonal neighbor blends into the corner");
        TileBlend.Compute(m, 2, 2, e, c);
        Check(e.Count == 0 && c.Count == 0, "the higher-priority cell does not receive from lower ones");
        TileBlend.Compute(m, 0, 0, e, c);
        Check(e.Count == 0 && c.Count == 0, "far cells get nothing");
        m.Tiles[2 * 5 + 3] = 2;                                      // 풀 두 칸이 이어지면: 위 칸은 변으로만 받고 모서리는 중복하지 않는다
        TileBlend.Compute(m, 2, 1, e, c);
        Check(e.Count == 1 && c.Count == 0, "an edge that already reaches a corner suppresses that corner");
        m.Tiles[2 * 5 + 1] = 2;
        TileBlend.Compute(m, 2, 1, e, c);
        Check(e.Count == 1 && c.Count == 0, "three grass cells below still give one edge and no corners");
        m.Tiles[2 * 5 + 2] = 3;                                      // 같은 우선순위끼리는 번지지 않는다
        m.Tiles[1 * 5 + 2] = 2;
        TileBlend.Compute(m, 2, 1, e, c);
        Check(!e.Exists(x => x.Tile == 3), "equal priority is a hard edge");
        m.Tiles[2 * 5 + 2] = 4;                                      // Blend 가 꺼진 타일은 번지지 않는다
        TileBlend.Compute(m, 2, 1, e, c);
        Check(!e.Exists(x => x.Tile == 4) && !c.Exists(x => x.Tile == 4), "a tile with Blend off never bleeds out");
        TileBlend.Compute(m, -1, 3, e, c); Check(e.Count == 0 && c.Count == 0, "out of range cells are ignored");
    }

    private static void Slicer()
    {
        const int w = 40, h = 30;
        bool[] mask = new bool[w * h];
        void Fill(int x0, int y0, int x1, int y1) { for (int y = y0; y <= y1; ++y) for (int x = x0; x <= x1; ++x) mask[y * w + x] = true; }
        Fill(2, 2, 9, 9);          // A: 위 줄 왼쪽
        Fill(20, 3, 29, 11);       // B: 위 줄 오른쪽(조금 낮게 시작)
        Fill(5, 18, 12, 26);       // C: 아래 줄
        Fill(30, 20, 34, 22);      // D: 두 조각(2칸 간격)
        Fill(30, 25, 34, 27);
        mask[2 * w + 38] = true;   // 먼지 한 점(다른 것과 멀리)
        List<AtlasRect> r = AtlasSlicer.Slice(mask, w, h, 0, 4);
        Check(r.Count == 5, "five blobs without a gap (" + r.Count + ")");
        Check(r[0].X == 2 && r[0].Y == 2 && r[0].W == 8 && r[0].H == 8, "boxes wrap the content exactly");
        Check(r[1].X == 20 && r[1].W == 10 && r[1].H == 9, "reading order: same row left to right");
        Check(r[2].X == 5 && r[2].Y == 18, "then the next row");
        List<AtlasRect> merged = AtlasSlicer.Slice(mask, w, h, 3, 4);
        Check(merged.Count == 4, "a gap of 3 joins the two parts of D (" + merged.Count + ")");
        AtlasRect d = merged[3];
        Check(d.X == 30 && d.Y == 20 && d.W == 5 && d.H == 8, "the joined box covers both parts but not the grown border (" + d.X + "," + d.Y + " " + d.W + "x" + d.H + ")");
        Check(AtlasSlicer.Slice(mask, w, h, 0, 1).Count == 6, "minPixels 1 keeps the dust");
        Check(AtlasSlicer.Slice(new bool[3], w, h).Count == 0, "a mask of the wrong size gives nothing");
        // 8방향 연결: 대각선으로만 닿은 칸도 한 덩어리
        bool[] diag = new bool[16]; diag[0] = true; diag[5] = true; diag[10] = true; diag[15] = true;
        Check(AtlasSlicer.Slice(diag, 4, 4, 0, 1).Count == 1, "diagonal neighbours are connected");

        int[] argb = new int[4 * 2];
        for (int i = 0; i < argb.Length; ++i) argb[i] = unchecked((int)0xFF203040);        // 불투명 배경
        argb[1] = unchecked((int)0xFFFF0000); argb[5] = unchecked((int)0x00000000);        // 내용 한 점, 투명 한 점
        bool[] byBg = AtlasSlicer.MaskFromBackground(argb, 0x203040, 10);
        Check(byBg[1] && !byBg[0] && !byBg[5], "background keying: differing opaque pixels are content, transparent ones are not");
        bool[] byAlpha = AtlasSlicer.MaskFromAlpha(argb, 16);
        Check(byAlpha[0] && !byAlpha[5], "alpha masking");

        AtlasFile a = AtlasSlicer.Build("sheet.png", r, "tile_");
        Check(a.Sprites.Count == 5 && a.Sprites.ContainsKey("tile_001") && a.Sprites.ContainsKey("tile_005") && a.Validate(w, h) == null, "built atlas names sprites in order and is valid");
        string dir = Path.Combine(Path.GetTempPath(), "mapcore_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string p = Path.Combine(dir, "Atlas.json");
        Check(a.Save(p, out string err) && !File.Exists(p + ".tmp"), "atlas saves (" + err + ")");
        AtlasFile? back = AtlasFile.Load(p, out err);
        Check(back != null && back.Image == "sheet.png" && back.Sprites["tile_002"].X == 20, "saved atlas loads back");
        Directory.Delete(dir, true);
    }

    private static void SampleMapTest()
    {
        MapFile a = SampleMap.Build(3), b = SampleMap.Build(3);
        Check(MapIo.ToJson(a) == MapIo.ToJson(b), "the same arguments give the same sample map");
        Check(a.Validate() == null && a.Width == 120 && a.Height == 150, "the sample map is valid");
        Check(a.Objects.Count > 150 && a.Spawns.Count == 3, "it has a forest and spawns (" + a.Objects.Count + " objects)");
        int water = 0, sand = 0, dirt = 0, stone = 0; foreach (ushort t in a.Tiles) { if (t == 6) ++water; else if (t == 5) ++sand; else if (t == 3) ++dirt; else if (t == 4) ++stone; }
        Check(water > 100 && sand > 50 && dirt > 100 && stone > 20, "pond, shore, path and plaza exist (" + water + "/" + sand + "/" + dirt + "/" + stone + ")");
        bool treeOnPath = false, treeInWater = false;
        foreach (MapObject o in a.Objects)
        {
            if (o.Template != "tree" && o.Template != "pine" && o.Template != "bush") continue;
            ushort t = a.TileAt((int)(o.X / a.TileSize), (int)(o.Y / a.TileSize));
            treeOnPath |= t == 3 || t == 4; treeInWater |= t == 6;
        }
        Check(!treeOnPath && !treeInWater, "the forest keeps off the path, the plaza and the water");
        List<BlockOut> rows = BlockExport.BuildBlocks(a);
        Check(rows.Count > a.Objects.Count / 2, "the sample exports collision rows (" + rows.Count + ")");
        // 서버와 같은 판정: 연못 한가운데는 막혀 있고 길은 걸을 수 있다
        string dir = Path.Combine(Path.GetTempPath(), "mapcore_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        Check(BlockExport.ExportToDirectory(a, dir, out string err), "the sample exports (" + err + ")");
        Check(JsonTableLoader.TryLoadFile(Path.Combine(dir, "Block.json"), out Game.Generated.BlockTable? table, out err) && table != null, "server loader reads it");
        if (table != null && BlockMapFile.Build(table, "t", 3, 0, 0, a.WorldWidth, a.WorldHeight, 1f, out BlockMap? bm, 0f) && bm != null)
        {
            Check(bm.IsBlocked(new Vec2(a.WorldWidth * 0.78f, a.WorldHeight * 0.28f)), "the pond centre is blocked");
            Check(!bm.IsBlocked(new Vec2(a.WorldWidth * 0.5f, a.WorldHeight * 0.52f)), "the plaza is walkable");
        }
        Directory.Delete(dir, true);

        // 표준 존 크기(1000x1000)도 금방 만든다
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        MapFile big = SampleMap.Build(1, 500, 500);
        Check(big.WorldWidth == 1000 && big.Validate() == null && sw.ElapsedMilliseconds < 5000, "a 500x500 sample builds quickly (" + sw.ElapsedMilliseconds + " ms, " + big.Objects.Count + " objects)");

        // Reject 가 지켜진다
        MapFile f = ForestMap();
        List<MapObject> left = ForestFill.Fill(f, new FillRules { MinX = 0, MinY = 0, MaxX = 200, MaxY = 200, Density = 3f, Seed = 2, Reject = (x, y) => x > 100 });
        bool all = true; foreach (MapObject o in left) all &= o.X <= 100;
        Check(left.Count > 50 && all, "Reject keeps objects out of vetoed places");
    }

    private static void Fit()
    {
        AtlasRect r = new AtlasRect { X = 0, Y = 0, W = 64, H = 96 };
        Check(SpriteFit.WidthForHeight(r, 9f, 7f) == 6f, "width follows the sprite's aspect at the same height");
        Check(SpriteFit.WidthForHeight(new AtlasRect { W = 0, H = 10 }, 9f, 7f) == 7f && SpriteFit.WidthForHeight(r, 0f, 7f) == 7f, "bad input keeps the current width");
        int[] px = new int[4 * 2];
        px[0] = unchecked((int)0xFFFF0000); px[1] = unchecked((int)0xFF0000FF); px[2] = 0; px[3] = 0;
        px[4] = unchecked((int)0xFF00FF00); px[5] = unchecked((int)0xFF00FF00); px[6] = 0; px[7] = 0;
        int avg = SpriteFit.AverageColor(px, 4, 2, new AtlasRect { X = 0, Y = 0, W = 2, H = 2 });
        Check(avg == ((63 << 16) | (127 << 8) | 63) || avg == ((64 << 16) | (128 << 8) | 64) || (((avg >> 16) & 255) is >= 62 and <= 65 && ((avg >> 8) & 255) is >= 126 and <= 129), "average colour of opaque pixels (" + avg.ToString("X6") + ")");
        Check(SpriteFit.AverageColor(px, 4, 2, new AtlasRect { X = 2, Y = 0, W = 2, H = 2 }) == -1, "a fully transparent region has no colour");
    }

    private static void Paint()
    {
        MapFile m = MapFile.Create(1, 10, 8, 1f, 1);
        List<int> line = TilePaint.Line(m, 1, 1, 6, 1);
        Check(line.Count == 6 && line[0] == 1 * 10 + 1 && line[5] == 1 * 10 + 6, "a horizontal line covers each cell once");
        List<int> diag = TilePaint.Line(m, 0, 0, 5, 5);
        Check(diag.Count == 6 && diag.Contains(5 * 10 + 5) && diag.Contains(0), "a diagonal line has one cell per step");
        Check(TilePaint.Line(m, 2, 2, 2, 2).Count == 1, "a one-cell line is a single cell");
        Check(TilePaint.Line(m, 1, 3, 6, 3, 3).Count == 8 * 3, "thickness 3 widens the line to three rows and one extra cell at each end");
        Check(TilePaint.Line(m, -5, 1, 3, 1).Count == 4, "cells outside the map are dropped");
        List<int> steep = TilePaint.Line(m, 2, 0, 3, 7);
        bool rowsOnce = true; for (int y = 0; y < 8; ++y) { int n = 0; foreach (int c in steep) if (c / 10 == y) ++n; rowsOnce &= n >= 1; }
        Check(rowsOnce, "a steep line leaves no gap in rows");

        Check(TilePaint.Rect(m, 2, 2, 5, 4, true).Count == 4 * 3, "a filled 4x3 rectangle");
        Check(TilePaint.Rect(m, 5, 4, 2, 2, true).Count == 12, "corner order does not matter");
        Check(TilePaint.Rect(m, 2, 2, 5, 4, false).Count == 4 * 3 - 2, "an outline leaves the inner 2x1 empty");
        Check(TilePaint.Rect(m, 8, 6, 14, 12, true).Count == 2 * 2, "a rectangle past the edge is clipped");

        List<int> disc = TilePaint.Ellipse(m, 1, 1, 6, 6, true);
        Check(disc.Contains(3 * 10 + 3) && !disc.Contains(1 * 10 + 1) && !disc.Contains(6 * 10 + 6), "a filled ellipse has the centre and not the corners");
        Check(disc.Count > 20 && disc.Count < 36, "a 6x6 disc covers about pi/4 of the box (" + disc.Count + ")");
        List<int> ring = TilePaint.Ellipse(m, 0, 0, 7, 7, false);
        Check(!ring.Contains(3 * 10 + 3) && ring.Contains(0 * 10 + 3) && ring.Count < TilePaint.Ellipse(m, 0, 0, 7, 7, true).Count, "an ellipse outline is hollow");
        Check(TilePaint.Ellipse(m, 3, 3, 3, 3, true).Count == 1, "a one-cell ellipse is one cell");

        // 채우기: 가운데 벽을 사이에 둔 두 영역
        MapFile f = MapFile.Create(1, 6, 4, 1f, 1);
        for (int y = 0; y < 4; ++y) f.Tiles[y * 6 + 3] = 2;
        Check(TilePaint.Flood(f, 0, 0, false).Count == 3 * 4, "flood fill stays on its side of the wall");
        Check(TilePaint.Flood(f, 3, 2, false).Count == 4, "flood fill follows the wall itself");
        f.Tiles[1 * 6 + 3] = 1;                                          // 벽에 구멍
        Check(TilePaint.Flood(f, 0, 0, false).Count == 3 * 4 + 1 + 2 * 4, "a gap in the wall lets the fill through (" + TilePaint.Flood(f, 0, 0, false).Count + ")");
        f.Blocked[0] = 1;
        Check(TilePaint.Flood(f, 0, 0, true).Count == 1 && TilePaint.Flood(f, 1, 0, true).Count == 6 * 4 - 1, "the block layer is filled by its own values");
        Check(TilePaint.Flood(f, -1, 0, false).Count == 0, "a start outside the map fills nothing");
        List<int> all = TilePaint.Flood(MapFile.Create(1, 50, 50, 1f, 1), 10, 10, false);
        Check(all.Count == 2500, "an empty map fills completely without overflowing the stack");
    }

    private static BlockMap BuildBlockMap(MapFile m, float margin = 0.5f)
    {
        BlockMap bm = new BlockMap();
        bm.Init(0, 0, m.WorldWidth, m.WorldHeight, 1f);
        foreach (BlockOut b in BlockExport.BuildBlocks(m))
        {
            if (b.Type == "Rect") bm.AddRect((float)(b.X - margin), (float)(b.Y - margin), (float)(b.W + 2 * margin), (float)(b.H + 2 * margin));
            else bm.AddCircle((float)b.X, (float)b.Y, (float)(b.R + margin));
        }
        return bm;
    }

    private static void Zone2()
    {
        MapFile m = Zone2Map.Build();
        Check(m.Validate() == null && m.ZoneId == 2 && m.Width == 500 && m.Height == 500 && m.TileSize == 2f, "zone 2 is a valid 1000x1000 map");
        Check(MapIo.ToJson(Zone2Map.Build()) == MapIo.ToJson(Zone2Map.Build(null, 1)), "zone 2 is deterministic");
        Check(m.Objects.Count > 3000 && m.Objects.Count < 40000, "zone 2 object count is in the intended range (" + m.Objects.Count + ")");
        foreach (MapObject o in m.Objects) if (!m.Templates.ContainsKey(o.Template)) { Check(false, "unknown template " + o.Template); break; }
        // 존 2 식생은 시트에서 잘라 온 그림(pine_k/tree_u/bush_u/rock_k)이고, 존 1 의 나무/바위 그림(tree_a.. pine_a.. rock_a..)은 쓰지 않는다
        HashSet<string> used = new HashSet<string>(); foreach (MapObject o in m.Objects) used.Add(o.Template);
        int summerTrees = 0, summerBushes = 0, autumn = 0; foreach (string n in used) { if (n.StartsWith("tree_u")) ++summerTrees; if (n.StartsWith("bush_u")) ++summerBushes; if (n.StartsWith("tree_k") || n == "bush_k1" || n == "bush_k2") ++autumn; }
        Check(used.Contains("pine_k1") && used.Contains("rock_k2") && summerTrees >= 8 && summerBushes >= 6, "zone 2 plants its own pines, summer broadleaf trees, rocks and shrubs (" + summerTrees + " tree kinds, " + summerBushes + " bush kinds)");
        bool autumnTpl = false; foreach (string n in m.Templates.Keys) if (n.StartsWith("tree_k") || n == "bush_k1" || n == "bush_k2") autumnTpl = true;
        bool blossom = used.Contains("tree_u7") || used.Contains("tree_u8") || m.Templates.ContainsKey("tree_u7") || m.Templates.ContainsKey("tree_u8");
        Check(!blossom, "zone 2 has no flowering (pink/white blossom) trees");
        Check(autumn == 0 && !autumnTpl, "zone 2 has no autumn maples or yellow shrubs (objects or templates)");
        Check(used.Contains("house_k5") && used.Contains("shop_alchemy") && used.Contains("jar_k9") && used.Contains("jar_k5"), "zone 2 has its alchemy stall and jars");
        Check(!used.Contains("shop_general") && !used.Contains("stall_k1"), "zone 2 keeps only its own stall type, and the old stalls are gone");
        // 집은 이끼 지붕 집(house_k5) 두 채뿐이고, 집마다 문 앞(아래쪽 3 단위)에 NPC 가 선다: 판다 돌보미 담 (534, 502), 대나무 장인 죽봉 (289, 860)
        List<MapObject> houses2 = new List<MapObject>(); foreach (MapObject o in m.Objects) if (o.Template.StartsWith("house_")) houses2.Add(o);
        Check(houses2.Count == 2 && houses2[0].Template == "house_k5" && houses2[1].Template == "house_k5", "zone 2 has exactly two houses of the moss-roof kind (" + houses2.Count + ")");
        bool front2 = false, front2b = false; foreach (MapObject o in houses2) { if (Math.Abs(o.X - 534f) < 1f && Math.Abs(502f - o.Y - 3f) < 0.5f) front2 = true; if (Math.Abs(o.X - 289f) < 1f && Math.Abs(860f - o.Y - 3f) < 0.5f) front2b = true; }
        Check(front2 && front2b, "each zone 2 house has its NPC standing in front, below its anchor");
        CheckSolidBuildings(m, "zone 2", new[] { "house_k5", "training_camp" });
        // 야전 훈련교관(70, 526) 뒤에 훈련소가 서고, 그 바닥은 흙이며, 그림 자리에는 다른 소품이 없다
        MapObject? camp = null; foreach (MapObject o in m.Objects) if (o.Template == "training_camp") camp = o;
        Check(camp != null && Math.Abs(camp.X - 70f) < 2f && camp.Y < 526f && 526f - camp.Y < 2f, "zone 2 training camp anchor is just north of the field instructor, so the instructor is drawn in front of it");
        Check(camp != null && m.TileAt((int)(camp.X / m.TileSize), (int)((camp.Y - 5f) / m.TileSize)) == (ushort)3, "zone 2 training camp floor is dirt");
        int campClutter = 0; foreach (MapObject o in m.Objects) if (o != camp && camp != null && Math.Abs(o.X - camp.X) < 12.5f && o.Y > camp.Y - 18.5f && o.Y < camp.Y + 2f) ++campClutter;
        Check(campClutter == 0, "nothing else is placed on the training camp picture (" + campClutter + ")");
        bool groundArt = true; foreach (TileDef d in m.TileDefs) if (!d.Sprite.StartsWith("tile_u_") && d.Sprite != "tile_k_water" && d.Sprite != "tile_k_bridge") groundArt = false;
        Check(groundArt, "zone 2 ground uses the summer tile art (tile_u_*; water and bridge keep tile_k_*), none of zone 1's tiles");
        Check(!used.Contains("tree_a") && !used.Contains("tree_b") && !used.Contains("tree_c") && !used.Contains("pine_a") && !used.Contains("pine_b") && !used.Contains("rock_a") && !used.Contains("rock_b") && !used.Contains("rock_c") && !used.Contains("bush_a") && !used.Contains("bush_b"), "zone 2 leaves zone 1's tree/rock sprites alone");
        int[] counts = new int[9]; foreach (ushort t in m.Tiles) if (t < counts.Length) ++counts[t];
        for (int id = 1; id <= 8; ++id) Check(counts[id] > 30, "zone 2 tile " + m.FindTileDef((ushort)id)?.Name + " is used (" + counts[id] + ")");

        BlockMap bm = BuildBlockMap(m);
        Vec2 gate = new Vec2(Zone2Map.GateX, Zone2Map.GateY);
        Check(!bm.IsBlocked(gate) && !bm.IsBlocked(new Vec2(0.5f, 500f)) && !bm.IsBlocked(new Vec2(26f, 506f)), "the west gate arrival point, the opening and the herbalist's spot are walkable");
        (string Name, float X, float Y)[] goals = { ("boss clearing", Zone2Map.BossX, Zone2Map.BossY), ("east hill", 931f, 500f), ("mushroom marsh", 880f, 800f), ("mushroom forest", 850f, 300f), ("north lookout", 840f, 120f), ("south west", 150f, 800f), ("south end", 500f, 931f), ("north west across the creek", 114f, 164f) };
        foreach ((string Name, float X, float Y) g in goals)
        {
            List<Vec2> path = new List<Vec2>();
            Check(bm.FindPath(gate, new Vec2(g.X, g.Y), path, 4_000_000) && path.Count > 1, "a path exists from the west gate to the " + g.Name);
        }
        MapRegion? grove = m.Regions.Find(r => r.Name == Zone2Map.BambooRegionName);
        Check(grove != null && grove.Contains(Zone2Map.BambooNpcX, Zone2Map.BambooNpcY) && !bm.IsBlocked(new Vec2(Zone2Map.BambooNpcX, Zone2Map.BambooNpcY)), "the zone 2 bamboo grove holds a walkable spot for its keeper");
        Check(m.Objects.FindAll(o => o.Template.StartsWith("bamboo_")).Count > 200 && m.Objects.FindAll(o => o.Template.StartsWith("bamboo_") && (o.X - Zone2Map.BambooNpcX) * (o.X - Zone2Map.BambooNpcX) + (o.Y - Zone2Map.BambooNpcY) * (o.Y - Zone2Map.BambooNpcY) < 36f).Count == 0, "the grove is full of bamboo but the keeper's clearing is empty");
        Check(Zone2Map.BambooX != Zone1Map.BambooX || Zone2Map.BambooY != Zone1Map.BambooY, "the zone 2 grove is not where zone 1's is");
        Check(m.Spawns.Count == 19, "19 spawn areas: 10 packs, 8 edge packs, the boss (" + m.Spawns.Count + ")");
        foreach (SpawnArea sp in m.Spawns)
        {
            Check(!bm.IsBlocked(new Vec2(sp.X, sp.Y)), "zone 2 spawn " + sp.MonsterId + " at " + sp.X + "," + sp.Y + " has a walkable centre");
            int free = 0; const int n = 12;
            for (int i = 0; i < n; ++i) { double a = i * Math.PI * 2 / n; if (!bm.IsBlocked(new Vec2(sp.X + (float)Math.Cos(a) * sp.Radius * 0.7f, sp.Y + (float)Math.Sin(a) * sp.Radius * 0.7f))) ++free; }
            Check(free >= 8, "zone 2 spawn " + sp.MonsterId + " at " + sp.X + "," + sp.Y + " has room around it (" + free + "/12)");
        }
        Check(m.Regions.Count == 5 && m.Regions.Exists(r => r.Name == Zone2Map.BambooRegionName) && m.Regions.Exists(r => r.Name == "버섯 늪") && m.Regions.Exists(r => r.Name == "약초 들판"), "zone 2 names five regions (the bamboo grove included)");

        string dir = Path.Combine(Path.GetTempPath(), "mapcore_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string err;
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "World_sample.xlsx"), Path.Combine(dir, "World.xlsx"));
        Check(Zone2Map.Install(dir, out err, out MapFile? installed) && installed != null, "zone 2 installs (" + err + ")");
        Check(File.Exists(Path.Combine(dir, "Maps", "zone2.map.json")) && MapIo.Load(Path.Combine(dir, "Maps", "zone2.map.json"), out err) != null, "the zone 2 map file is saved and loads back");
        List<object?[]> rows = XlsxRows.ReadRows(Path.Combine(dir, "World.xlsx"), "Block", out err)!;
        int z2 = 0, z7 = 0; foreach (object?[] r in rows) { if (r.Length > 0 && r[0] is double z) { if (z == 2) ++z2; if (z == 7) ++z7; } }
        Check(z2 == BlockExport.BuildBlocks(Zone2Map.Build()).Count && z7 == 2, "World.xlsx Block: zone 2 written, zone 7 untouched (" + z2 + " / " + z7 + ")");
        Directory.Delete(dir, true);
    }

    private static void Zone1()
    {
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        MapFile m = Zone1Map.Build();
        long buildMs = sw.ElapsedMilliseconds;
        Check(m.Validate() == null && m.ZoneId == 1 && m.Width == 500 && m.Height == 500 && m.TileSize == 2f && m.WorldWidth == 1000f, "zone 1 is a valid 1000x1000 map");
        Check(MapIo.ToJson(Zone1Map.Build()) == MapIo.ToJson(Zone1Map.Build(null, 1)), "zone 1 is deterministic");
        Check(buildMs < 20000, "zone 1 builds in reasonable time (" + buildMs + " ms)");
        Console.WriteLine("  zone1: " + m.Objects.Count + " objects, " + BlockExport.BuildBlocks(m).Count + " block rows, build " + buildMs + " ms");
        Check(m.Objects.Count > 3000 && m.Objects.Count < 26000, "object count is in the intended range (" + m.Objects.Count + ")");
        foreach (MapObject o in m.Objects) if (!m.Templates.ContainsKey(o.Template)) { Check(false, "unknown template " + o.Template); break; }

        // 타일 종류가 모두 쓰이고 다리가 있다
        int[] counts = new int[9]; foreach (ushort t in m.Tiles) if (t < counts.Length) ++counts[t];
        for (int id = 1; id <= 8; ++id) Check(counts[id] > 30, "tile " + m.FindTileDef((ushort)id)?.Name + " is used (" + counts[id] + ")");
        // 스프라이트 이름이 모든 타일/템플릿에 있다(아틀라스가 같은 이름을 갖는다)
        foreach (TileDef d in m.TileDefs) Check(d.Sprite.StartsWith("tile_"), "tile " + d.Name + " names a sprite");
        foreach (ObjectTemplate t in m.Templates.Values) Check(t.Sprite.Length > 0, "template " + t.Name + " names a sprite");

        // 집은 이끼 지붕 집(house_k5) 두 채와 잡화 상인 도의 붉은 지붕 집(house_k1) 한 채이고, 집마다 문 앞(아래쪽 3.4 단위)에 NPC 가 선다: 죽림 노인 하오 (150, 65.4), 대나무 숲지기 린 (606, 219), 잡화 상인 도 (140, 134.5)
        List<MapObject> houses1 = new List<MapObject>(); foreach (MapObject o in m.Objects) if (o.Template.StartsWith("house_")) houses1.Add(o);
        Check(houses1.Count == 3 && houses1[0].Template == "house_k5" && houses1[1].Template == "house_k5" && houses1[2].Template == "house_k1", "zone 1 has two moss-roof houses and the merchant house (" + houses1.Count + ")");
        bool front1 = false, front1b = false, front1c = false; foreach (MapObject o in houses1) { if (Math.Abs(o.X - 150f) < 1f && Math.Abs(65.4f - o.Y - 3.4f) < 0.5f) front1 = true; if (Math.Abs(o.X - 606f) < 1f && Math.Abs(219f - o.Y - 3.4f) < 0.5f) front1b = true; if (Math.Abs(o.X - 140f) < 1f && Math.Abs(134.5f - o.Y - 3.4f) < 0.5f) front1c = true; }
        Check(front1 && front1b && front1c, "each zone 1 house has its NPC standing in front, below its anchor");
        CheckSolidBuildings(m, "zone 1", new[] { "house_k5", "house_k1", "training_yard" });

        // 존 1 은 봄 그림(tile_s_*, tree_s*, bush_s*)을 쓰고, 예전 둥근 나무/소나무/덤불/바위/바닥 그림은 템플릿에도 타일에도 없다
        HashSet<string> used1 = new HashSet<string>(); foreach (MapObject o in m.Objects) used1.Add(o.Template);
        string[] oldArt = { "tree_a", "tree_b", "tree_c", "pine_a", "pine_b", "bush_a", "bush_b", "rock_a", "rock_b", "rock_c" };
        int pineKinds = 0, pineCount = 0; foreach (string n in used1) if (n.StartsWith("pine_k")) ++pineKinds; foreach (MapObject o in m.Objects) if (o.Template.StartsWith("pine_k")) ++pineCount;
        Check(pineKinds >= 5 && pineCount > 300 && pineCount * 4 < m.Objects.Count, "zone 1 mixes pines into its forests (" + pineKinds + " kinds, " + pineCount + " of " + m.Objects.Count + " objects)");
        bool oldGone = true; foreach (string n in oldArt) if (m.Templates.ContainsKey(n) || used1.Contains(n)) oldGone = false;
        foreach (TileDef d in m.TileDefs) if (d.Sprite == "tile_grass" || d.Sprite == "tile_meadow" || d.Sprite == "tile_forest" || d.Sprite == "tile_dirt" || d.Sprite == "tile_stone" || d.Sprite == "tile_sand" || d.Sprite == "tile_water" || d.Sprite == "tile_bridge") oldGone = false;
        Check(oldGone, "zone 1 no longer uses the old round trees, pines, bushes, rocks and ground tiles");
        Check(used1.Contains("tree_s1") && used1.Contains("tree_s3") && used1.Contains("tree_s6") && used1.Contains("bush_s1") && used1.Contains("bush_s6") && used1.Contains("rock_k1"), "zone 1 plants its spring trees (leafy and blossom), flowering shrubs and rocks");
        Check(m.FindTileDef((ushort)1)?.Sprite == "tile_s_grass" && m.FindTileDef((ushort)9)?.Sprite == "tile_s_petal", "zone 1 ground uses the spring tiles");
        int petal = 0; foreach (ushort t in m.Tiles) if (t == 9) ++petal;
        Check(petal > 1000, "petal floor covers parts of the northern forest (" + petal + ")");

        BlockMap bm = BuildBlockMap(m);
        Vec2 start = new Vec2(Zone1Map.VillageX, Zone1Map.VillageY);
        Check(!bm.IsBlocked(start), "the server start point is walkable");
        Check(!bm.IsBlocked(new Vec2(500f, 14f)) && !bm.IsBlocked(new Vec2(986f, 500f)), "both gate arrival points are walkable");
        Check(!bm.IsBlocked(new Vec2(500f, 0.5f)) && !bm.IsBlocked(new Vec2(999.5f, 500f)), "the gate openings themselves are walkable");

        // 길찾기: 시작점에서 모든 중요한 곳으로 갈 수 있다
        (string Name, float X, float Y)[] goals = { ("north gate", 500f, 14f), ("east gate", 986f, 500f), ("boss clearing", Zone1Map.BossX, Zone1Map.BossY), ("south of the river", 640f, 880f), ("south west land", 260f, 900f), ("lake shore", 240f, 580f) };
        foreach ((string Name, float X, float Y) g in goals)
        {
            List<Vec2> path = new List<Vec2>();
            bool ok = bm.FindPath(start, new Vec2(g.X, g.Y), path, 4_000_000);
            Check(ok && path.Count > 1, "a path exists from the village to the " + g.Name);
        }
        // 강은 건널 수 없지만 다리로는 건넌다: 강 가운데(다리 밖)는 막혀 있다
        Check(bm.IsBlocked(new Vec2(450f, 760f)) && bm.IsBlocked(new Vec2(750f, 740f)), "the river is not walkable away from the bridges");
        Check(!bm.IsBlocked(new Vec2(582f, 780f)) && !bm.IsBlocked(new Vec2(322f, 790f)), "both bridges are walkable");

        // 스폰: 마을과 시작점에서 떨어져 있고, 중심은 걸을 수 있고, 둘레 대부분이 걸을 수 있다
        Check(m.Spawns.Count == 18, "18 spawn areas: 15 packs, 2 gate packs, the boss (" + m.Spawns.Count + ")");
        int boss = 0, mons = 0;
        foreach (SpawnArea sp in m.Spawns)
        {
            if (sp.MonsterId == 101) ++boss; mons += (int)sp.Count;
            float dv = (float)Math.Sqrt((sp.X - Zone1Map.VillageX) * (sp.X - Zone1Map.VillageX) + (sp.Y - Zone1Map.VillageY) * (sp.Y - Zone1Map.VillageY));
            Check(dv > 90f + sp.Radius, "spawn " + sp.MonsterId + " at " + sp.X + "," + sp.Y + " keeps away from the village");
            Check(!bm.IsBlocked(new Vec2(sp.X, sp.Y)), "spawn " + sp.MonsterId + " at " + sp.X + "," + sp.Y + " has a walkable centre");
            int free = 0; const int n = 12;
            for (int i = 0; i < n; ++i) { double a = i * Math.PI * 2 / n; if (!bm.IsBlocked(new Vec2(sp.X + (float)Math.Cos(a) * sp.Radius * 0.7f, sp.Y + (float)Math.Sin(a) * sp.Radius * 0.7f))) ++free; }
            Check(free >= n * 0.7, "spawn " + sp.MonsterId + " at " + sp.X + "," + sp.Y + " is mostly walkable (" + free + "/" + n + ")");
            float dn = Math.Min((float)Math.Sqrt((sp.X - 500) * (sp.X - 500) + sp.Y * sp.Y), (float)Math.Sqrt((sp.X - 1000) * (sp.X - 1000) + (sp.Y - 500) * (sp.Y - 500)));
            if (sp.MonsterId != 101) Check(dn > 70f, "spawn " + sp.MonsterId + " keeps away from the gate arrival");
        }
        Check(boss == 1 && mons >= 90 && mons <= 110, "one boss and about the old number of monsters (" + mons + ")");
        // 난이도는 마을에서 멀수록 올라간다: 몬스터 번호 순서 1 -> 25 -> 26 -> 3 -> 2 의 평균 거리가 늘어난다
        uint[] order = { 1, 25, 26, 3, 2 }; double prev = -1; bool rising = true;
        foreach (uint id in order)
        {
            double sum = 0; int c = 0;
            foreach (SpawnArea sp in m.Spawns) if (sp.MonsterId == id && sp.Radius > 25f) { sum += Math.Sqrt((sp.X - 100) * (sp.X - 100) + (sp.Y - 100) * (sp.Y - 100)); ++c; }
            double avg = sum / Math.Max(1, c); rising &= avg > prev; prev = avg;
        }
        Check(rising, "stronger monsters spawn farther from the village");

        // 광장 둘레와 보스 공터에는 나무가 없다
        bool clear = true;
        foreach (MapObject o in m.Objects)
        {
            string n2 = o.Template;
            bool tree = n2.StartsWith("tree") || n2.StartsWith("pine") || n2.StartsWith("bush");
            if (tree && ((o.X - 100) * (o.X - 100) + (o.Y - 100) * (o.Y - 100) < 30 * 30 || (o.X - 560) * (o.X - 560) + (o.Y - 600) * (o.Y - 600) < 46 * 46)) clear = false;
        }
        Check(clear, "no trees inside the plaza or the boss clearing");

        // 내보낸 Block 행을 서버가 읽는다
        string dir = Path.Combine(Path.GetTempPath(), "mapcore_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        Check(BlockExport.ExportToDirectory(m, dir, out string err), "zone 1 exports (" + err + ")");
        Check(JsonTableLoader.TryLoadFile(Path.Combine(dir, "Block.json"), out Game.Generated.BlockTable? table, out err) && table != null && table.Block.Count == BlockExport.BuildBlocks(m).Count, "server loader reads every exported row");
        Directory.Delete(dir, true);

        // 설치: Maps/zone1.map.json, World.xlsx 와 json 의 존 1 행(다른 존은 그대로)
        string data = Path.Combine(Path.GetTempPath(), "mapcore_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(data);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "World_sample.xlsx"), Path.Combine(data, "World.xlsx"));
        Check(Zone1Map.Install(data, out err, out MapFile? installed) && installed != null, "zone 1 installs (" + err + ")");
        MapObject? yard = null; bool oldHouse = false; foreach (MapObject o in installed!.Objects) { if (o.Template == "training_yard") yard = o; if (o.Template == "house_k3" && o.X == 60f && o.Y == 120f) oldHouse = true; }
        Check(yard != null && Math.Abs(yard.X - 60f) < 2f && yard.Y < 124.5f && 124.5f - yard.Y < 2f && !oldHouse, "zone 1 training yard replaces the house and its anchor is just north of the instructor, so the instructor is drawn in front of it");
        Check(yard != null && installed.TileAt((int)(yard.X / installed.TileSize), (int)((yard.Y - 5f) / installed.TileSize)) == (ushort)3, "zone 1 training yard floor is dirt");
        Check(File.Exists(Path.Combine(data, "Maps", "zone1.map.json")) && MapIo.Load(Path.Combine(data, "Maps", "zone1.map.json"), out err) != null, "the map file is saved and loads back");
        List<object?[]> rows = XlsxRows.ReadRows(Path.Combine(data, "World.xlsx"), "Block", out err)!;
        int zone1Rows = 0, zone7Rows = 0; foreach (object?[] r in rows) { if (r.Length > 0 && r[0] is double z) { if (z == 1) ++zone1Rows; if (z == 7) ++zone7Rows; } }
        Check(zone1Rows == BlockExport.BuildBlocks(Zone1Map.Build()).Count && zone7Rows == 2, "World.xlsx Block: zone 1 replaced, zone 7 untouched (" + zone1Rows + " / " + zone7Rows + ")");
        List<object?[]> spawnRows = XlsxRows.ReadRows(Path.Combine(data, "World.xlsx"), "Spawn", out err)!;
        int spawn1 = 0; foreach (object?[] r in spawnRows) if (r.Length > 0 && r[0] is double z && z == 1) ++spawn1;
        Check(spawn1 == 18, "World.xlsx Spawn has the 18 zone 1 rows (" + spawn1 + ")");
        Directory.Delete(data, true);
    }

    private static void EditorLogic()
    {
        Camera c = new Camera { Width = 800, Height = 600, X = 100, Y = 50 }; c.SetZoom(4f);
        c.ScreenToWorld(400, 300, out float wx, out float wy);
        Check(wx == 100 && wy == 50, "screen center is the camera position");
        c.ScreenToWorld(0, 0, out wx, out wy);
        Check(wx == 0 && wy == -25, "screen corner maps by zoom (" + wx + "," + wy + ")");
        c.ScreenToWorld(650, 120, out float bx, out float by);
        c.ZoomAt(650, 120, 2f);
        c.ScreenToWorld(650, 120, out float ax, out float ay);
        Check(c.Zoom == 8f && Math.Abs(ax - bx) < 1e-3f && Math.Abs(ay - by) < 1e-3f, "zooming at the cursor keeps the world point under it");
        c.SetZoom(1000f); Check(c.Zoom == Camera.MaxZoom, "zoom is clamped at the top");
        c.SetZoom(0.0001f); Check(c.Zoom == Camera.MinZoom, "zoom is clamped at the bottom");

        EditHistory h = new EditHistory(); int v = 0;
        Check(!h.CanUndo && !h.Undo() && !h.Redo(), "empty history does nothing");
        v = 1; h.Push(() => v = 0, () => v = 1);
        v = 2; h.Push(() => v = 1, () => v = 2);
        h.Undo(); Check(v == 1, "undo restores the previous value");
        h.Undo(); Check(v == 0 && !h.CanUndo, "undo all the way");
        h.Redo(); h.Redo(); Check(v == 2 && !h.CanRedo, "redo replays in order");
        h.Undo(); v = 7; h.Push(() => v = 1, () => v = 7);
        Check(!h.CanRedo, "a new edit after undo drops the redo branch");
        for (int i = 0; i < EditHistory.Max + 50; ++i) h.Push(() => { }, () => { });
        int steps = 0; while (h.Undo()) ++steps;
        Check(steps == EditHistory.Max, "history keeps at most Max edits (" + steps + ")");
    }

    private static void Hardening()
    {
        // MapIo: null 구역이 와도 예외 없이 사유를 돌려준다
        foreach (string j in new[] { "{\"Version\":1,\"Width\":2,\"Height\":2,\"Templates\":null,\"Tiles\":\"AAAAAAAAAAA=\",\"Blocked\":\"AAAAAA==\"}", "{\"Version\":1,\"Width\":2,\"Height\":2,\"Objects\":null,\"Tiles\":\"AAAAAAAAAAA=\",\"Blocked\":\"AAAAAA==\"}" })
        {
            MapFile? r = null; bool threw = false;
            try { r = MapIo.FromJson(j, out string e); Check(e.Length > 0, "null section gives a reason"); } catch (Exception) { threw = true; }
            Check(!threw && r == null, "null section in JSON does not throw");
        }
        // Validate: 정의 없는 타일, 중복 타일 번호, 키와 이름 불일치, 맵 밖 스폰
        MapFile m = MapFile.Create(1, 4, 4, 2f, 9);
        Check(m.Validate() != null, "unknown tile id is rejected");
        m.TileDefs.Add(new TileDef { Id = 9 });
        Check(m.Validate() == null, "known tile id passes");
        m.TileDefs.Add(new TileDef { Id = 9 });
        Check(m.Validate() != null, "duplicate tile id is rejected");
        m.TileDefs.RemoveAt(1);
        m.Templates["a"] = new ObjectTemplate { Name = "b" };
        Check(m.Validate() != null, "template key/name mismatch is rejected");
        m.Templates.Clear();
        m.Spawns.Add(new SpawnArea { MonsterId = 1, X = 100, Y = 1 });
        Check(m.Validate() != null, "spawn outside the map is rejected");
        // FindTileDef 캐시: 종류를 늘리면 바로 찾는다
        MapFile c = MapFile.Create(1, 2, 2, 2f, 1);
        c.TileDefs.Add(new TileDef { Id = 1, Name = "a" });
        Check(c.FindTileDef(1)?.Name == "a" && c.FindTileDef(2) == null, "tile def lookup");
        c.TileDefs.Add(new TileDef { Id = 2, Name = "b" });
        Check(c.FindTileDef(2)?.Name == "b", "tile def lookup sees a def added later");
        // 충돌 반경에 float 잡음이 없다
        MapFile z = Zone1Map.Build(null, 1); bool clean = true;
        foreach (BlockOut r in BlockExport.BuildBlocks(z)) if (r.Type == Collider.Circle && Math.Abs(r.R - Math.Round(r.R, 4)) > 1e-12) { clean = false; break; }
        Check(clean, "circle radius is rounded to 4 decimals");
        // 타일 종류를 갈아 끼워도(개수 그대로) 조회가 맞다
        MapFile sw = MapFile.Create(1, 2, 2, 2f, 1);
        sw.TileDefs.Add(new TileDef { Id = 1, Name = "a" });
        Check(sw.FindTileDef(1)?.Name == "a", "lookup before swap");
        sw.TileDefs.RemoveAt(0); sw.TileDefs.Add(new TileDef { Id = 2, Name = "b", Blocked = true });
        Check(sw.FindTileDef(1) == null && sw.FindTileDef(2)?.Name == "b" && sw.FindTileDef(60000) == null, "lookup after a same-count swap");
        // 숲 채우기: 이미 있는 큰 오브젝트(집 등) 발자국 안에는 작은 것을 놓지 않는다
        MapFile big = MapFile.Create(1, 100, 100, 2f, 1); big.TileDefs.Add(new TileDef { Id = 1 });
        big.Templates["big"] = new ObjectTemplate { Name = "big", Width = 20, Height = 10, ScatterRadius = 6f };
        big.Templates["small"] = new ObjectTemplate { Name = "small", Width = 2, Height = 2, ScatterWeight = 1, ScatterRadius = 1f, ScatterScaleMin = 1f, ScatterScaleMax = 1f };
        big.Objects.Add(new MapObject { Template = "big", X = 100, Y = 100 });
        List<MapObject> placed = ForestFill.Fill(big, new FillRules { MinX = 60, MinY = 60, MaxX = 140, MaxY = 140, Density = 40f, Seed = 5 });
        int inside = 0; foreach (MapObject s in placed) if (Math.Sqrt((s.X - 100) * (s.X - 100) + (s.Y - 100) * (s.Y - 100)) < 6.99) ++inside;
        Check(placed.Count > 100 && inside == 0, "fill keeps clear of a larger existing object (" + inside + " inside)");
        // 아틀라스 자르기: 어긋나게 놓인 상자도 줄 단위로 일관되게 읽는다
        bool[] mask = new bool[60 * 40];
        void Box(int x, int y, int bw, int bh) { for (int j = y; j < y + bh; ++j) for (int i = x; i < x + bw; ++i) mask[j * 60 + i] = true; }
        Box(30, 0, 10, 10); Box(20, 4, 8, 10); Box(5, 9, 10, 10); Box(5, 28, 10, 10);
        List<AtlasRect> rs = AtlasSlicer.Slice(mask, 60, 40, 0, 4);
        Check(rs.Count == 4 && rs[0].X == 20 && rs[1].X == 30 && rs[2].X == 5 && rs[2].Y == 9 && rs[3].Y == 28, "slicer reads staggered boxes row by row");
        // 채우기: 큰 영역 결과가 바로 계산한 값과 같고 번호 순이다
        MapFile f = MapFile.Create(1, 300, 300, 2f, 1);
        f.TileDefs.Add(new TileDef { Id = 1 }); f.TileDefs.Add(new TileDef { Id = 2 });
        for (int y = 100; y < 200; ++y) for (int x = 50; x < 250; ++x) f.Tiles[y * 300 + x] = 2;
        List<int> fl = TilePaint.Flood(f, 60, 110, false);
        Check(fl.Count == 100 * 200, "flood fill covers the 200x100 region (" + fl.Count + ")");
        bool sorted = true; for (int i = 1; i < fl.Count; ++i) if (fl[i] <= fl[i - 1]) { sorted = false; break; }
        Check(sorted, "flood fill result is in cell order");
        Check(TilePaint.Flood(f, 5, 5, false).Count == 300 * 300 - 100 * 200, "flood fill of the outside region");
        // 차단 칸 합치기: 큰 차단 영역도 같은 Rect 수
        MapFile q = MapFile.Create(1, 64, 64, 2f, 1); q.TileDefs.Add(new TileDef { Id = 1 });
        for (int y = 8; y < 40; ++y) for (int x = 8; x < 40; ++x) q.Blocked[y * 64 + x] = 1;
        List<BlockOut> rects = BlockExport.BuildTileRects(q);
        Check(rects.Count == 1 && rects[0].W == 64 && rects[0].H == 64, "blocked square merges into one rect");
    }

    public static int Main()
    {
        RoundTrip(); Hardening(); Export(); Files(); Atlas(); Xlsx(); Rotation(); Forest(); Blend(); Slicer(); SampleMapTest(); Fit(); Paint(); Zone1(); Zone2(); EditorLogic();
        Console.WriteLine("passed " + _pass + ", failed " + _fail);
        return _fail == 0 ? 0 : 1;
    }
}
