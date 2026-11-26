//***************************************************************************
// MapTests.cs : 맵 지면 굽기(MapBaker)와 GameData 의 맵 파일 읽기.
//***************************************************************************
using System;
using System.IO;
using Game.MapCore;
using GameViewer.Core.Data;
using GameViewer.Core.Maps;

namespace GameViewer.Tests
{
    public static class MapTests
    {
        private static MapFile Small()
        {
            MapFile m = MapFile.Create(1, 4, 4, 2f, 2);          // 전부 물(2)
            m.TileDefs.Add(new TileDef { Id = 1, Name = "grass", Color = 0x408020, Priority = 4 });
            m.TileDefs.Add(new TileDef { Id = 2, Name = "water", Color = 0x2040C0, Priority = 0 });
            m.Tiles[1 * 4 + 1] = 1;                              // 가운데 근처 한 칸만 풀
            return m;
        }

        private static int R(int argb) { return (argb >> 16) & 255; }
        private static int G(int argb) { return (argb >> 8) & 255; }
        private static int B(int argb) { return argb & 255; }

        public static void Baking()
        {
            MapFile m = Small();
            const int tp = 8, ct = 4, side = 32;
            int[] px = MapBaker.BakeChunk(m, 0, 0, null, tp, ct);
            T.Eq(side * side, px.Length, "a chunk is (chunkTiles * tilePx) squared");

            // 풀 칸 한가운데: 풀색 x 그 칸의 밝기
            float k = TileLook.Noise(1, 1);
            int c = px[(1 * tp + 4) * side + 1 * tp + 4];
            T.Near(Math.Min(255, 0x40 * k), R(c), 1.01, "grass cell centre is the grass colour times its noise (R)");
            T.Near(Math.Min(255, 0x80 * k), G(c), 1.01, "grass cell centre (G)");
            T.Eq(255, (c >> 24) & 255, "baked pixels are opaque");

            // 높은 우선순위(풀)는 낮은 우선순위(물)의 칸 안으로 번진다: 풀 바로 위 물 칸의 아래쪽 줄은 풀에 가깝고, 위쪽 줄은 물이다
            float kw = TileLook.Noise(1, 0);
            int nearGrass = px[(0 * tp + 7) * side + 1 * tp + 4], farFromGrass = px[(0 * tp + 0) * side + 1 * tp + 4];
            T.Check(Math.Abs(R(nearGrass) - 0x40 * k) < Math.Abs(R(nearGrass) - 0x20 * kw), "water next to grass is mostly grass at the shared edge");
            T.Near(Math.Min(255, 0x20 * kw), R(farFromGrass), 1.01, "the far side of the water cell is plain water");

            // 풀 칸은 낮은 우선순위의 물을 받지 않는다: 풀 칸의 가장자리 줄도 가운데와 같은 색
            T.Eq(c, px[(1 * tp + 0) * side + 1 * tp + 4], "the higher-priority cell does not receive blending");

            // 맵 밖 청크는 투명
            int[] outside = MapBaker.BakeChunk(m, 1, 0, null, tp, ct);
            bool allClear = true; foreach (int v in outside) allClear &= v == MapBaker.Outside;
            T.Check(allClear, "a chunk outside the map is transparent");

            // 같은 입력은 같은 출력
            int[] again = MapBaker.BakeChunk(m, 0, 0, null, tp, ct);
            T.Check(again.AsSpan().SequenceEqual(px), "baking twice gives the same pixels");

            // 타일 픽셀을 주면 그것을 쓴다(그림 타일)
            int[] red = new int[tp * tp]; Array.Fill(red, unchecked((int)0xFFFF0000));
            int[] custom = MapBaker.BakeChunk(m, 0, 0, id => id == 2 ? red : null, tp, ct);
            int far = custom[(3 * tp + 4) * side + 3 * tp + 4];                    // 풀에서 먼 물 칸
            T.Near(Math.Min(255, 255 * TileLook.Noise(3, 3)), R(far), 1.01, "a provided tile image is used (R)");
            T.Eq(0, G(far), "a provided tile image is used (G)");
            T.Check(R(custom[(1 * tp + 4) * side + 1 * tp + 4]) < 100, "other tiles still use their colour");
            // 크기가 틀린 픽셀은 무시하고 색으로
            int[] wrong = new int[5];
            int[] fallback = MapBaker.BakeChunk(m, 0, 0, id => wrong, tp, ct);
            T.Eq(px[(3 * tp + 4) * side + 3 * tp + 4], fallback[(3 * tp + 4) * side + 3 * tp + 4], "wrongly sized tile pixels fall back to the colour");
        }

        public static void Overview()
        {
            MapFile m = Small();
            int[] px = MapBaker.Overview(m);
            T.Eq(16, px.Length, "one pixel per tile");
            float k = TileLook.Noise(1, 1);
            int c = px[1 * 4 + 1];
            T.Near(Math.Min(255, 0x40 * k), R(c), 1.01, "a grass tile is its colour times its noise");
            T.Check(R(px[0]) < R(c) && B(px[0]) > B(c), "water is bluer and darker than grass");
            T.Eq(255, (c >> 24) & 255, "overview pixels are opaque");
            MapFile noDef = MapFile.Create(1, 2, 1, 1f, 9);          // 타일 종류 목록에 없는 ID
            T.Check(MapBaker.Overview(noDef).Length == 2, "an unknown tile id still gives a pixel");
        }

        public static void Seams()
        {
            // 무작위 타일 8x8 을 한 덩어리로 굽는 것과 4x4 덩어리 네 개로 굽는 것이 픽셀까지 같다(청크 경계에서 끊기지 않는다)
            MapFile m = MapFile.Create(1, 8, 8, 2f, 1);
            string[] names = { "water", "sand", "dirt", "stone", "grass", "meadow" };
            for (int i = 0; i < names.Length; ++i) m.TileDefs.Add(new TileDef { Id = (ushort)(i + 1), Name = names[i], Color = 0x203040 + i * 0x181410, Priority = i });
            Random r = new Random(5);
            for (int i = 0; i < m.Tiles.Length; ++i) m.Tiles[i] = (ushort)(1 + r.Next(names.Length));
            const int tp = 8;
            int[] whole = MapBaker.BakeChunk(m, 0, 0, null, tp, 8);
            bool same = true;
            for (int cy = 0; cy < 2; ++cy)
                for (int cx = 0; cx < 2; ++cx)
                {
                    int[] part = MapBaker.BakeChunk(m, cx, cy, null, tp, 4);
                    for (int y = 0; y < 4 * tp && same; ++y)
                        for (int x = 0; x < 4 * tp; ++x)
                            if (part[y * 4 * tp + x] != whole[(cy * 4 * tp + y) * 8 * tp + cx * 4 * tp + x]) { same = false; break; }
                }
            T.Check(same, "chunks bake identically to one big bake, so there are no seams");
            int cx2, cy2; MapBaker.ChunkCount(m, 3, out cx2, out cy2);
            T.Check(cx2 == 3 && cy2 == 3, "chunk count rounds up");
        }

        public static void Attach()
        {
            string dir = Path.Combine(Path.GetTempPath(), "gvmap_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            GameData none = GameData.Load(dir, 1);
            T.Check(none.Map == null && none.Warnings.Count == 0 || none.Map == null, "no map file: the old terrain is used");
            int before = none.Warnings.Count;

            Directory.CreateDirectory(Path.Combine(dir, "Maps"));
            MapFile m = Small();
            File.WriteAllText(GameData.MapPath(dir, 1), MapIo.ToJson(m));
            GameData d = GameData.Load(dir, 1);
            T.Check(d.Map != null && d.Map.Width == 4 && d.MapDir.EndsWith("Maps"), "the zone's map file is read");
            bool mismatch = false; foreach (string w in d.Warnings) mismatch |= w.Contains("world units"); T.Check(mismatch, "a map whose size differs from the zone is reported");

            MapFile withTree = Small();
            withTree.Templates["t"] = new ObjectTemplate { Name = "t", Colliders = { new Collider { Type = Collider.Circle, R = 1f } } };
            withTree.Objects.Add(new MapObject { Template = "t", X = 4, Y = 4 });
            File.WriteAllText(GameData.MapPath(dir, 1), MapIo.ToJson(withTree));
            bool rowsWarn = false; foreach (string w in GameData.Load(dir, 1).Warnings) rowsWarn |= w.Contains("export the map again");
            T.Check(rowsWarn, "a map whose colliders are not in Block.json is reported");
            Game.MapCore.BlockExport.ExportToDirectory(withTree, dir, out string exportError);
            bool stillWarn = false; foreach (string w in GameData.Load(dir, 1).Warnings) stillWarn |= w.Contains("export the map again");
            T.Check(exportError == "" && !stillWarn, "after exporting the map to Block.json the collider warning is gone (" + exportError + ")");

            // 표 파싱 결과를 재사용해도 파일이 바뀌면 새로 읽는다
            int rowsBefore = GameData.Load(dir, 1).Blocks.Count;
            T.Check(GameData.Load(dir, 1).Blocks.Count == rowsBefore, "a second load of the same tables gives the same rows");
            string blockPath = Path.Combine(dir, "Block.json");
            File.WriteAllText(blockPath, "{\"Block\": [ {\"ZoneId\": 1, \"Type\": \"Circle\", \"X\": 1, \"Y\": 1, \"W\": 0, \"H\": 0, \"R\": 2} ]}");
            T.Check(GameData.Load(dir, 1).Blocks.Count == 1, "a changed table file is read again, not served from the parse cache");

            GameData other = GameData.Load(dir, 2);
            T.Check(other.Map == null, "another zone does not get this zone's map");

            File.WriteAllText(GameData.MapPath(dir, 1), "{ broken");
            GameData bad = GameData.Load(dir, 1);
            bool warned = false; foreach (string w in bad.Warnings) warned |= w.Contains("not used");
            T.Check(bad.Map == null && warned, "a broken map file is reported and the old terrain is used");
            Directory.Delete(dir, true);
        }
    }
}
