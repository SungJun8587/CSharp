// Program.cs : 맵 에디터 시작점.
//   MapEditor <맵.json> [GameData 폴더] [존 ID]
// 맵 파일이 없으면 존 ID 로 400x500 빈 맵을 새로 만든다(저장할 때 파일이 생긴다). Atlas.json 이 맵 파일 옆에 있으면 스프라이트를 쓴다.
using System;
using System.IO;
using Game.MapCore;

namespace Game.MapEditor;

public static class Program
{
    private static int Zone2(string[] args)
    {
        if (args.Length < 2 || !Directory.Exists(args[1])) { Console.WriteLine("usage: MapEditor --zone2 <GameData folder>"); return 2; }
        if (!Zone2Map.Install(args[1], out string err, out MapFile? m) || m == null) { Console.WriteLine("zone 2 install failed: " + err); return 1; }
        Console.WriteLine("zone 2 written to " + Path.Combine(args[1], "Maps", "zone2.map.json") + " (" + m.Objects.Count + " objects, " + m.Spawns.Count + " spawn areas)");
        Console.WriteLine("World.xlsx and Block.json/Spawn.json updated for zone 2. Run XlsxConverter if you want the generated tables rebuilt from World.xlsx.");
        return 0;
    }

    private static int Zone1(string[] args)
    {
        if (args.Length < 2 || !Directory.Exists(args[1])) { Console.WriteLine("usage: MapEditor --zone1 <GameData folder>"); return 2; }
        if (!Zone1Map.Install(args[1], out string err, out MapFile? m) || m == null) { Console.WriteLine("zone 1 install failed: " + err); return 1; }
        Console.WriteLine("zone 1 written to " + Path.Combine(args[1], "Maps", "zone1.map.json") + " (" + m.Objects.Count + " objects, " + m.Spawns.Count + " spawn areas)");
        Console.WriteLine("World.xlsx and Block.json/Spawn.json updated for zone 1. Run XlsxConverter if you want the generated tables rebuilt from World.xlsx.");
        return 0;
    }

    private static int Sample(string[] args)
    {
        if (args.Length < 3 || !uint.TryParse(args[1], out uint zone) || zone == 0) { Console.WriteLine("usage: MapEditor --sample <zone id> <out.map.json> [width height]"); return 2; }
        int w = 120, h = 150;
        if (args.Length >= 5 && (!int.TryParse(args[3], out w) || !int.TryParse(args[4], out h) || w < 16 || h < 16 || (long)w * h > MapFile.MaxCells)) { Console.WriteLine("width and height must be numbers between 16 and the map size limit"); return 2; }
        MapFile m = SampleMap.Build(zone, w, h);
        string dir = Path.GetDirectoryName(Path.GetFullPath(args[2])) ?? ".";
        Directory.CreateDirectory(dir);
        if (!MapIo.Save(args[2], m, out string err)) { Console.WriteLine("cannot write: " + err); return 1; }
        Console.WriteLine("sample map for zone " + zone + " (" + w + "x" + h + " tiles, world " + m.WorldWidth + "x" + m.WorldHeight + ", " + m.Objects.Count + " objects) written to " + args[2]);
        return 0;
    }

    public static int Main(string[] args)
    {
        if (args.Length >= 1 && args[0] == "--atlas") return AtlasTool.Run(args);
        if (args.Length >= 1 && args[0] == "--sample") return Sample(args);
        if (args.Length >= 1 && args[0] == "--zone1") return Zone1(args);
        if (args.Length >= 1 && args[0] == "--zone2") return Zone2(args);
        if (args.Length < 1)
        {
            Console.WriteLine("usage: MapEditor <map.json> [GameData folder] [zone id]");
            Console.WriteLine("       MapEditor --zone1 <GameData folder>   (builds zone 1: Maps/zone1.map.json + World.xlsx/Block.json/Spawn.json rows)");
            Console.WriteLine("       MapEditor --zone2 <GameData folder>   (builds zone 2: Maps/zone2.map.json + World.xlsx/Block.json/Spawn.json rows)");
            Console.WriteLine("       MapEditor --sample <zone id> <out.map.json> [width height]   (test map: pond, path, plaza, forest)");
            Console.WriteLine("       MapEditor --atlas <sheet.png> [--out <folder>] [--gap N] [--min N] [--bg auto|RRGGBB] [--tol N] [--prefix name_]");
            return 2;
        }
        string path = Path.GetFullPath(args[0]);
        string? dataDir = args.Length >= 2 ? Path.GetFullPath(args[1]) : null;
        MapFile? map;
        if (File.Exists(path))
        {
            map = MapIo.Load(path, out string err);
            if (map == null) { Console.WriteLine("cannot open " + path + ": " + err); return 1; }
        }
        else
        {
            uint zone = 0;
            if (args.Length >= 3 && !uint.TryParse(args[2], out zone)) { Console.WriteLine("zone id must be a number"); return 2; }
            if (zone == 0) { Console.WriteLine("map file not found; pass a zone id as the 3rd argument to create a new map"); return 2; }
            map = DefaultMap.Create(zone);
            Console.WriteLine("new map for zone " + zone + " (" + map.Width + "x" + map.Height + ", tile " + map.TileSize + ")");
        }
        string atlas = Path.Combine(Path.GetDirectoryName(path) ?? ".", "Atlas.json");
        using (EditorWindow w = new EditorWindow(map, path, dataDir, atlas)) w.Run();
        return 0;
    }
}
