// AtlasFile.cs : 스프라이트 아틀라스 목록(Atlas.json). 그림 파일 하나 안의 칸(픽셀 사각형)에 이름을 붙인다.
// 형식: {"Image": "Atlas.png", "Sprites": {"tree1": {"X":0,"Y":0,"W":64,"H":96}, ...}}  (좌표는 그림의 왼쪽 위 기준 픽셀)
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Game.MapCore;

public sealed class AtlasRect
{
    public int Page { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
}

public sealed class AtlasFile
{
    public string Image { get; set; } = "";
    // Page 0 is Image; page 1..N indexes AdditionalImages.
    public List<string> AdditionalImages { get; set; } = new();
    public Dictionary<string, AtlasRect> Sprites { get; set; } = new();

    /// <summary>스프라이트의 텍스처 좌표(0..1, 왼쪽 위 원점). 없는 이름이면 false.</summary>
    public bool TryGetUv(string name, int texW, int texH, out float u0, out float v0, out float u1, out float v1)
    {
        u0 = v0 = u1 = v1 = 0f;
        if (texW <= 0 || texH <= 0 || !Sprites.TryGetValue(name, out AtlasRect? r) || r == null || r.Page != 0) return false;
        u0 = (float)r.X / texW; v0 = (float)r.Y / texH; u1 = (float)(r.X + r.W) / texW; v1 = (float)(r.Y + r.H) / texH;
        return true;
    }

    /// <summary>그림 안에 들어가지 않는 칸이나 크기 0 칸이 있으면 사유를 돌려준다.</summary>
    public string? Validate(int texW, int texH)
    {
        if (AdditionalImages == null || AdditionalImages.Count != 0) return "Multi-page atlas requires a page-aware reader";
        return ValidatePages(new[] { (texW, texH) });
    }

    public string? ValidatePages(IReadOnlyList<(int W, int H)> sizes)
    {
        if (string.IsNullOrWhiteSpace(Image) || AdditionalImages == null || Sprites == null) return "Invalid atlas metadata";
        if (sizes.Count != 1 + AdditionalImages.Count) return "Atlas page count mismatch";
        foreach (var kv in Sprites)
        {
            AtlasRect r = kv.Value;
            if (r == null || r.Page < 0 || r.Page >= sizes.Count) return "Invalid page: " + kv.Key;
            var size = sizes[r.Page];
            if (r.W <= 0 || r.H <= 0 || r.X < 0 || r.Y < 0 || (long)r.X + r.W > size.W || (long)r.Y + r.H > size.H) return "Invalid sprite bounds: " + kv.Key;
        }
        return null;
    }

    /// <summary>Atlas.json 으로 저장한다(임시 파일을 거쳐 교체).</summary>
    public bool Save(string path, out string error)
    {
        error = "";
        try
        {
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { error = e.Message; return false; }
    }

    public static AtlasFile? Load(string path, out string error)
    {
        error = "";
        try
        {
            AtlasFile? a = JsonSerializer.Deserialize<AtlasFile>(File.ReadAllText(path, Encoding.UTF8));
            if (a == null) { error = "empty atlas file"; return null; }
            return a;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException)
        {
            error = e.Message;
            return null;
        }
    }
}
