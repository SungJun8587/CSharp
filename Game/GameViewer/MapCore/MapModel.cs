// MapModel.cs : 맵 데이터. 지면 타일 층 + 오브젝트 층 + 충돌 층(타일 차단 + 오브젝트 충돌 모양) + 스폰 영역.
// 좌표계: 월드 X = 열 * TileSize, 월드 Y = 행 * TileSize. 서버의 Block.json/Spawn.json 과 같은 월드 좌표를 쓴다.
using System;
using System.Collections.Generic;

namespace Game.MapCore;

/// <summary>충돌 모양 하나. 오브젝트 템플릿 안에서 오브젝트 위치(발밑) 기준으로 정의한다. 서버 Block.json 의 Circle/Rect 와 같은 뜻이다.</summary>
public sealed class Collider
{
    public const string Circle = "Circle";
    public const string Rect = "Rect";

    public string Type { get; set; } = Circle;
    /// <summary>Circle: 중심 오프셋. Rect: 왼쪽 아래(최소) 모서리 오프셋.</summary>
    public float X { get; set; }
    public float Y { get; set; }
    /// <summary>Rect 의 너비/높이 (Circle 은 0).</summary>
    public float W { get; set; }
    public float H { get; set; }
    /// <summary>Circle 의 반경 (Rect 는 0).</summary>
    public float R { get; set; }
}

/// <summary>오브젝트 템플릿(나무, 바위, 집 …). 그림 위치(아틀라스 칸)와 충돌 모양을 한 번만 정의하고 배치할 때 복사해 쓴다.</summary>
public sealed class ObjectTemplate
{
    public string Name { get; set; } = "";
    /// <summary>아틀라스 안의 스프라이트 이름(없으면 단색 표시).</summary>
    public string Sprite { get; set; } = "";
    /// <summary>월드 단위의 그림 크기(Scale 1 기준).</summary>
    public float Width { get; set; } = 1f;
    public float Height { get; set; } = 1f;
    /// <summary>그림 안의 발밑 기준점(0..1, 왼쪽 위 원점). Y정렬과 충돌 모양의 기준이 되는 지점이다.</summary>
    public float PivotX { get; set; } = 0.5f;
    public float PivotY { get; set; } = 1f;
    /// <summary>영웅이 뒤에 있을 때 그림을 반투명하게 할지(나무 수관 등).</summary>
    public bool FadeWhenBehind { get; set; }
    /// <summary>숲 채우기에서 뽑힐 가중치(0 이면 채우기에 쓰지 않는다).</summary>
    public float ScatterWeight { get; set; }
    /// <summary>숲 채우기에서 이 오브젝트가 차지하는 반경(Scale 1 기준). 0 이면 너비의 0.3배.</summary>
    public float ScatterRadius { get; set; }
    /// <summary>숲 채우기에서 무작위 배율의 범위.</summary>
    public float ScatterScaleMin { get; set; } = 0.85f;
    public float ScatterScaleMax { get; set; } = 1.15f;
    public float FootRadius { get { return ScatterRadius > 0f ? ScatterRadius : Width * 0.3f; } }
    public List<Collider> Colliders { get; set; } = new();
}

/// <summary>배치된 오브젝트 하나. (X, Y)는 발밑 기준점의 월드 좌표다.</summary>
public sealed class MapObject
{
    public string Template { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float Scale { get; set; } = 1f;
    /// <summary>시계 방향 회전(도), 발밑 기준점 둘레. 그림과 충돌 모양이 같이 돈다.</summary>
    public float Rotation { get; set; }
    /// <summary>true 면 좌우를 뒤집어 그린다(충돌 모양은 그대로).</summary>
    public bool Flip { get; set; }
}

/// <summary>지면 타일 종류. Blocked 면 이 타일 위는 걸을 수 없다(물 등).</summary>
public sealed class TileDef
{
    public ushort Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>아틀라스 안의 칸 이름(없으면 Color 로 표시).</summary>
    public string Sprite { get; set; } = "";
    /// <summary>스프라이트가 없을 때 쓰는 색(0xRRGGBB).</summary>
    public int Color { get; set; } = 0x4a8a3a;
    public bool Blocked { get; set; }
    /// <summary>경계 블렌딩 우선순위. 이웃 타일이 이 타일보다 높으면 그 타일이 이쪽으로 번져 들어온다(같으면 번지지 않는다).</summary>
    public int Priority { get; set; }
    /// <summary>false 면 이 타일은 이웃으로 번져 나가지 않는다(딱 떨어지는 경계).</summary>
    public bool Blend { get; set; } = true;
}

/// <summary>타일 종류 목록. 항목이 들어오고 나가고 바뀔 때마다 Version 이 올라서 MapFile 의 번호 조회 배열이 자동으로 다시 만들어진다.</summary>
public sealed class TileDefList : System.Collections.ObjectModel.Collection<TileDef>
{
    internal int Version;
    protected override void InsertItem(int index, TileDef item) { base.InsertItem(index, item); ++Version; }
    protected override void RemoveItem(int index) { base.RemoveItem(index); ++Version; }
    protected override void SetItem(int index, TileDef item) { base.SetItem(index, item); ++Version; }
    protected override void ClearItems() { base.ClearItems(); ++Version; }
}

/// <summary>몬스터 스폰 영역(Spawn.json 한 줄과 같다).</summary>
public sealed class SpawnArea
{
    public uint MonsterId { get; set; }
    public uint Count { get; set; } = 1;
    public float X { get; set; }
    public float Y { get; set; }
    public float Radius { get; set; } = 10f;
}

/// <summary>이름 붙은 지역(대나무 군락 등): 월드 좌표의 타원. 미니맵/월드맵에 영역과 이름을 그리고, 영웅이 들어서면 이름 알림을 띄운다.</summary>
public sealed class MapRegion
{
    public string Name { get; set; } = "";
    /// <summary>아이콘 종류(예: "bamboo"). 모르는 종류는 아이콘 없이 영역만 그린다.</summary>
    public string Icon { get; set; } = "";
    public string Desc { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float Rx { get; set; }
    public float Ry { get; set; }

    /// <summary>(x, y)가 타원 안인가. scale 은 반지름 배율(1 = 그대로).</summary>
    public bool Contains(float x, float y, float scale = 1f)
    {
        if (!(Rx > 0f) || !(Ry > 0f)) return false;
        float dx = (x - X) / (Rx * scale), dy = (y - Y) / (Ry * scale);
        return dx * dx + dy * dy <= 1f;
    }
}

public sealed class MapFile
{
    public const int CurrentVersion = 1;
    public const int MaxCells = 4096 * 4096;

    public int Version { get; set; } = CurrentVersion;
    public uint ZoneId { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>타일 한 변의 월드 길이.</summary>
    public float TileSize { get; set; } = 2f;

    public TileDefList TileDefs { get; set; } = new();
    public Dictionary<string, ObjectTemplate> Templates { get; set; } = new();
    public List<MapObject> Objects { get; set; } = new();
    public List<SpawnArea> Spawns { get; set; } = new();
    /// <summary>이름 붙은 지역들(없을 수 있다).</summary>
    public List<MapRegion> Regions { get; set; } = new();

    /// <summary>지면 타일 ID (행 우선, Width*Height).</summary>
    public ushort[] Tiles { get; set; } = Array.Empty<ushort>();
    /// <summary>칸별 추가 차단(0/1, Width*Height). 타일 종류의 Blocked 와 합쳐서 충돌이 된다.</summary>
    public byte[] Blocked { get; set; } = Array.Empty<byte>();

    public float WorldWidth => Width * TileSize;
    public float WorldHeight => Height * TileSize;

    public static MapFile Create(uint zoneId, int width, int height, float tileSize, ushort fill = 0)
    {
        MapFile m = new MapFile { ZoneId = zoneId, Width = width, Height = height, TileSize = tileSize };
        m.Tiles = new ushort[checked(width * height)];
        if (fill != 0) Array.Fill(m.Tiles, fill);
        m.Blocked = new byte[m.Tiles.Length];
        return m;
    }

    public bool InBounds(int cx, int cy) { return cx >= 0 && cy >= 0 && cx < Width && cy < Height; }
    public ushort TileAt(int cx, int cy) { return InBounds(cx, cy) ? Tiles[cy * Width + cx] : (ushort)0; }

    private TileDef?[]? _defById;
    private int _defVersion = -1;
    private TileDefList? _defList;
    private bool _defStale;

    /// <summary>타일 종류를 번호로 찾는다(조회 배열을 캐시한다. 목록이 바뀌면 자동으로 다시 만든다).</summary>
    public TileDef? FindTileDef(ushort id)
    {
        TileDefList defs = TileDefs;
        if (_defById == null || _defStale || !ReferenceEquals(_defList, defs) || _defVersion != defs.Version) RebuildDefs();
        TileDef?[] t = _defById!;
        if (id >= t.Length) return null;
        TileDef? hit = t[id];
        if (hit != null && hit.Id != id) { RebuildDefs(); t = _defById!; return id < t.Length ? t[id] : null; }      // 항목의 번호만 바뀐 경우
        return hit;
    }

    /// <summary>이미 목록에 있는 TileDef 의 Id 를 바꾼 뒤 부르면 조회 배열이 다시 만들어진다(목록을 고치는 것은 자동으로 반영된다).</summary>
    public void InvalidateTileDefs() { _defStale = true; }

    private void RebuildDefs()
    {
        int max = 0;
        foreach (TileDef d in TileDefs) if (d.Id > max) max = d.Id;
        TileDef?[] t = new TileDef?[max + 1];                          // 가장 큰 번호까지만(작은 맵/시험마다 64K 칸을 잡지 않는다)
        for (int i = TileDefs.Count - 1; i >= 0; --i) t[TileDefs[i].Id] = TileDefs[i];       // 번호가 겹치면 먼저 나온 것이 이긴다
        _defById = t; _defList = TileDefs; _defVersion = TileDefs.Version; _defStale = false;
    }

    /// <summary>칸이 걸을 수 없는가(추가 차단 또는 차단 타일).</summary>
    public bool IsCellBlocked(int cx, int cy)
    {
        if (!InBounds(cx, cy)) return true;
        int i = cy * Width + cx;
        if (Blocked[i] != 0) return true;
        TileDef? d = FindTileDef(Tiles[i]);
        return d != null && d.Blocked;
    }

    /// <summary>구조 검증. 문제가 있으면 사람이 읽을 메시지를 돌려주고, 없으면 null.</summary>
    public string? Validate()
    {
        if (TileDefs == null || Templates == null || Objects == null || Spawns == null || Tiles == null || Blocked == null) return "map has a missing section (null)";
        if (Regions == null) Regions = new List<MapRegion>();                                        // 지역이 없는 옛 맵 파일(또는 null)
        foreach (MapRegion r in Regions) if (r == null || r.Name.Length == 0 || !(r.Rx > 0f) || !(r.Ry > 0f) || !float.IsFinite(r.X) || !float.IsFinite(r.Y)) return "region needs a name and positive radii";
        if (Width <= 0 || Height <= 0) return "Width/Height must be positive";
        if ((long)Width * Height > MaxCells) return "map is too large";
        if (!(TileSize > 0f) || !float.IsFinite(TileSize)) return "TileSize must be positive and finite";
        if (Tiles.Length != Width * Height) return "Tiles length does not match Width*Height";
        if (Blocked.Length != Width * Height) return "Blocked length does not match Width*Height";
        bool[] known = new bool[65536];
        foreach (TileDef d in TileDefs)
        {
            if (d == null) return "tile definition is null";
            if (known[d.Id]) return "duplicate tile id " + d.Id;
            known[d.Id] = true;
        }
        for (int i = 0; i < Tiles.Length; ++i)
            if (Tiles[i] != 0 && !known[Tiles[i]]) return "tile (" + (i % Width) + "," + (i / Width) + ") uses unknown tile id " + Tiles[i];
        foreach (KeyValuePair<string, ObjectTemplate> kv in Templates)
        {
            ObjectTemplate t = kv.Value;
            if (t == null || string.IsNullOrEmpty(t.Name)) return "template without a name";
            if (t.Name != kv.Key) return "template key '" + kv.Key + "' does not match its name '" + t.Name + "'";
            if (t.Colliders == null) return "template '" + t.Name + "' has no collider list";
            foreach (Collider c in t.Colliders)
            {
                if (c.Type == Collider.Circle) { if (!(c.R > 0f)) return "circle collider needs R > 0 (" + t.Name + ")"; }
                else if (c.Type == Collider.Rect) { if (!(c.W > 0f) || !(c.H > 0f)) return "rect collider needs W,H > 0 (" + t.Name + ")"; }
                else return "unknown collider type '" + c.Type + "' (" + t.Name + ")";
            }
        }
        for (int i = 0; i < Objects.Count; ++i)
        {
            MapObject o = Objects[i];
            if (o == null) return "object " + i + " is null";
            if (!Templates.ContainsKey(o.Template)) return "object " + i + " uses unknown template '" + o.Template + "'";
            if (!float.IsFinite(o.X) || !float.IsFinite(o.Y) || !(o.Scale > 0f) || !float.IsFinite(o.Scale) || !float.IsFinite(o.Rotation)) return "object " + i + " has a bad position or scale";
        }
        for (int i = 0; i < Spawns.Count; ++i)
        {
            SpawnArea s = Spawns[i];
            if (s == null || s.MonsterId == 0 || s.Count == 0 || !(s.Radius >= 0f) || !float.IsFinite(s.X) || !float.IsFinite(s.Y)) return "spawn " + i + " is invalid";
            if (s.X < 0f || s.Y < 0f || s.X > WorldWidth || s.Y > WorldHeight) return "spawn " + i + " is outside the map";
        }
        return null;
    }
}
