// MapIo.cs : 맵 파일(.map.json) 저장/읽기. 타일과 차단 칸은 base64 로 묶어 파일이 작고 사람이 읽을 수 있는 부분(템플릿, 오브젝트)은 그대로 둔다.
using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Game.MapCore;

public static class MapIo
{
    private sealed class U16Base64 : JsonConverter<ushort[]>
    {
        public override ushort[] Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            byte[] b = r.GetBytesFromBase64();
            if ((b.Length & 1) != 0) throw new JsonException("tile data has an odd byte count");
            ushort[] v = new ushort[b.Length / 2];
            for (int i = 0; i < v.Length; ++i) v[i] = (ushort)(b[i * 2] | (b[i * 2 + 1] << 8));
            return v;
        }
        public override void Write(Utf8JsonWriter w, ushort[] v, JsonSerializerOptions o)
        {
            byte[] b = new byte[v.Length * 2];
            for (int i = 0; i < v.Length; ++i) { b[i * 2] = (byte)(v[i] & 255); b[i * 2 + 1] = (byte)(v[i] >> 8); }
            w.WriteBase64StringValue(b);
        }
    }

    private static readonly JsonSerializerOptions Options = Make();

    private static JsonSerializerOptions Make()
    {
        JsonSerializerOptions o = new JsonSerializerOptions { WriteIndented = true, IncludeFields = false };
        o.Converters.Add(new U16Base64());
        return o;
    }

    public static string ToJson(MapFile map) { return JsonSerializer.Serialize(map, Options); }

    /// <summary>JSON 에서 맵을 읽는다. 형식이 틀리거나 검증에 실패하면 error 에 사유를 담고 null 을 돌려준다.</summary>
    public static MapFile? FromJson(string json, out string error)
    {
        error = "";
        try
        {
            MapFile? m = JsonSerializer.Deserialize<MapFile>(json, Options);
            if (m == null) { error = "empty map file"; return null; }
            if (m.Version != MapFile.CurrentVersion) { error = "unsupported map version " + m.Version; return null; }
            string? bad = m.Validate();
            if (bad != null) { error = bad; return null; }
            return m;
        }
        catch (Exception e) when (e is JsonException || e is FormatException || e is OverflowException || e is NullReferenceException || e is InvalidOperationException)
        {
            error = e.Message;
            return null;
        }
    }

    public static bool Save(string path, MapFile map, out string error)
    {
        error = "";
        string? bad = map.Validate();
        if (bad != null) { error = bad; return false; }
        try
        {
            AtomicFile.WriteAllText(path, ToJson(map), new UTF8Encoding(false));
            return true;
        }
        catch (IOException e) { error = e.Message; return false; }
        catch (UnauthorizedAccessException e) { error = e.Message; return false; }
    }

    public static MapFile? Load(string path, out string error)
    {
        try { return FromJson(File.ReadAllText(path, Encoding.UTF8), out error); }
        catch (IOException e) { error = e.Message; return null; }
        catch (ArgumentException e) { error = e.Message; return null; }
        catch (UnauthorizedAccessException e) { error = e.Message; return null; }
    }
}
