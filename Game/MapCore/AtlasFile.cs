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
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
}

public sealed class AtlasFile
{
    public string Image { get; set; } = "";
    public Dictionary<string, AtlasRect> Sprites { get; set; } = new();

    /// <summary>스프라이트의 텍스처 좌표(0..1, 왼쪽 위 원점). 없는 이름이면 false.</summary>
    public bool TryGetUv(string name, int texW, int texH, out float u0, out float v0, out float u1, out float v1)
    {
        u0 = v0 = u1 = v1 = 0f;
        if (texW <= 0 || texH <= 0 || !Sprites.TryGetValue(name, out AtlasRect? r)) return false;
        u0 = (float)r.X / texW; v0 = (float)r.Y / texH; u1 = (float)(r.X + r.W) / texW; v1 = (float)(r.Y + r.H) / texH;
        return true;
    }

    /// <summary>그림 안에 들어가지 않는 칸이나 크기 0 칸이 있으면 사유를 돌려준다.</summary>
    public string? Validate(int texW, int texH)
    {
        if (string.IsNullOrEmpty(Image)) return "Image is empty";
        foreach (KeyValuePair<string, AtlasRect> kv in Sprites)
        {
            AtlasRect r = kv.Value;
            if (r.W <= 0 || r.H <= 0) return "sprite '" + kv.Key + "' has no size";
            if (r.X < 0 || r.Y < 0 || r.X + r.W > texW || r.Y + r.H > texH) return "sprite '" + kv.Key + "' is outside the image";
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
