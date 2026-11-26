// AtlasTool.cs : 스프라이트 시트 그림에서 스프라이트 상자를 자동으로 찾아 Atlas.json 을 만든다(명령줄, GL 창 없음).
//   MapEditor --atlas <sheet.png> [--out <폴더>] [--gap N] [--min N] [--bg auto|RRGGBB] [--tol N] [--prefix 이름_]
//   --out    Atlas.json 과 그림을 둘 폴더(기본: 시트가 있는 폴더). 그림은 Atlas.png 로 복사한다.
//   --gap    이만큼(픽셀) 떨어진 조각은 한 스프라이트로 합친다(기본 0)
//   --min    내용 픽셀이 이보다 적은 덩어리는 버린다(기본 16)
//   --bg     배경이 불투명한 시트: auto 는 왼쪽 위 픽셀의 색, 또는 RRGGBB. --tol 은 배경과의 허용 차이(기본 24)
// 결과 이름은 sprite_001.. 이고 읽는 순서(위에서 아래, 같은 줄은 왼쪽부터)다. 템플릿/타일의 Sprite 에 쓸 이름으로 json 을 고쳐 쓰면 된다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Game.MapCore;
using StbImageSharp;

namespace Game.MapEditor;

public static class AtlasTool
{
    public static int Run(string[] args)
    {
        string? sheet = null, outDir = null, prefix = "sprite_", bg = null;
        int gap = 0, min = 16, tol = 24;
        for (int i = 1; i < args.Length; ++i)
        {
            string a = args[i];
            bool hasNext = i + 1 < args.Length;
            if (a == "--out" && hasNext) outDir = args[++i];
            else if (a == "--gap" && hasNext && int.TryParse(args[i + 1], out gap)) ++i;
            else if (a == "--min" && hasNext && int.TryParse(args[i + 1], out min)) ++i;
            else if (a == "--tol" && hasNext && int.TryParse(args[i + 1], out tol)) ++i;
            else if (a == "--bg" && hasNext) bg = args[++i];
            else if (a == "--prefix" && hasNext) prefix = args[++i];
            else if (!a.StartsWith("--") && sheet == null) sheet = a;
            else { Console.WriteLine("unknown or incomplete option: " + a); return 2; }
        }
        if (sheet == null || !File.Exists(sheet)) { Console.WriteLine("sheet image not found: " + sheet); return 2; }
        if (gap < 0 || min < 1 || tol < 0) { Console.WriteLine("gap must be >= 0, min >= 1, tol >= 0"); return 2; }

        ImageResult img;
        try { using FileStream fs = File.OpenRead(sheet); img = ImageResult.FromStream(fs, ColorComponents.RedGreenBlueAlpha); }
        catch (Exception e) when (e is IOException || e is InvalidOperationException) { Console.WriteLine("cannot read image: " + e.Message); return 1; }

        int[] argb = new int[img.Width * img.Height];
        for (int i = 0; i < argb.Length; ++i)
            argb[i] = (img.Data[i * 4 + 3] << 24) | (img.Data[i * 4] << 16) | (img.Data[i * 4 + 1] << 8) | img.Data[i * 4 + 2];

        bool[] mask;
        if (bg != null)
        {
            int color;
            if (bg == "auto") color = argb[0] & 0xFFFFFF;
            else if (!int.TryParse(bg, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out color)) { Console.WriteLine("--bg must be auto or RRGGBB"); return 2; }
            mask = AtlasSlicer.MaskFromBackground(argb, color, tol);
        }
        else mask = AtlasSlicer.MaskFromAlpha(argb, 16);

        List<AtlasRect> rects = AtlasSlicer.Slice(mask, img.Width, img.Height, gap, min);
        string dir = outDir ?? (Path.GetDirectoryName(Path.GetFullPath(sheet)) ?? ".");
        Directory.CreateDirectory(dir);
        string imageName = Path.GetFileName(sheet);
        if (outDir != null)
        {
            imageName = "Atlas" + Path.GetExtension(sheet);
            File.Copy(sheet, Path.Combine(dir, imageName), true);
        }
        AtlasFile atlas = AtlasSlicer.Build(imageName, rects, prefix);
        string? bad = atlas.Validate(img.Width, img.Height);
        if (bad != null) { Console.WriteLine("internal error: " + bad); return 1; }
        string json = Path.Combine(dir, "Atlas.json");
        if (!atlas.Save(json, out string err)) { Console.WriteLine("cannot write " + json + ": " + err); return 1; }
        foreach (KeyValuePair<string, AtlasRect> kv in atlas.Sprites)
            Console.WriteLine(kv.Key + "  x=" + kv.Value.X + " y=" + kv.Value.Y + " " + kv.Value.W + "x" + kv.Value.H);
        Console.WriteLine(rects.Count + " sprites written to " + json);
        return 0;
    }
}
