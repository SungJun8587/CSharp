// EditorWindow.cs : 맵 에디터 창. 도구 4개(타일 칠하기 / 차단 칠하기 / 오브젝트 배치 / 스폰 영역), 카메라, 실행 취소, 저장, 내보내기.
// 글자 그리기 없이 쓰도록 화면 아래 팔레트는 색/그림 칸이고, 상태(도구, 좌표, 개수, 메시지)는 창 제목줄에 보인다.
using System;
using System.Collections.Generic;
using System.Globalization;
using Game.MapCore;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace Game.MapEditor;

public enum Tool { Tile = 0, Block = 1, Object = 2, Spawn = 3, Select = 4, Forest = 5 }

/// <summary>타일/차단 칠하기 방식: 붓, 선, 사각형(테두리/채움), 타원(테두리/채움), 영역 채우기.</summary>
public enum Shape { Brush = 0, Line = 1, Rect = 2, RectFill = 3, Ellipse = 4, EllipseFill = 5, Fill = 6 }

public sealed class EditorWindow : GameWindow
{
    private readonly MapFile _map;
    private readonly string _mapPath;
    private readonly string? _dataDir;
    private readonly string? _atlasPath;
    private readonly Camera _cam = new Camera();
    private readonly EditHistory _history = new EditHistory();
    private readonly List<MapObject> _sorted = new List<MapObject>();
    private readonly List<string> _templateNames = new List<string>();

    private Shader? _shader;
    private Batch? _batch;
    private ChunkRenderer? _chunks;
    private AtlasInfo? _atlas;

    private Tool _tool = Tool.Tile;
    private int _tileIdx, _tplIdx, _brush = 1;
    private uint _monsterId = 1, _spawnCount = 5;
    private float _spawnRadius = 10f;
    private bool _showGrid = true, _showCollision = true, _showObjects = true, _snap;
    private bool _dirtyFile, _sortedStale = true, _panning;
    private string _msg = "";
    private double _msgUntil, _clock, _titleAt;

    // 선택 도구: 선택한 오브젝트, 끌어 옮기는 중의 시작 위치, 상자 선택
    private readonly List<MapObject> _selection = new List<MapObject>();
    private Dictionary<MapObject, (float X, float Y)>? _dragOrigin;
    private float _dragStartX, _dragStartY;
    private bool _marquee, _marqueeAdd;
    private float _marqueeX, _marqueeY;
    // 숲 도구: 사각형을 끌어 채우거나(좌) 지운다(우)
    private bool _forestDrag, _forestErase;
    private float _forestX, _forestY, _forestDensity = 2f;
    private int _forestSeed = 1;
    private float _ghostRot;
    // 칠하기 도형: 끌어서 정하는 모양(놓을 때 한 번에 적용)
    private Shape _shape = Shape.Brush;
    private bool _shapeActive, _shapeBlock;
    private int _shapeValue, _shapeX, _shapeY;
    // 아틀라스 팔레트(F2): 스프라이트를 눌러 타일 종류/오브젝트 템플릿에 지정한다
    private bool _atlasPanel;
    private float _atlasScroll;
    private string _hoverSprite = "";
    private List<string>? _atlasNames;

    // 칠하기 한 획: 바뀐 칸의 (옛 값, 새 값). 마우스를 떼면 되돌리기 한 건으로 묶는다.
    private Dictionary<int, (int Old, int New)>? _stroke;
    private bool _strokeBlock;
    private int _strokeValue;

    public EditorWindow(MapFile map, string mapPath, string? dataDir, string? atlasPath)
        : base(GameWindowSettings.Default, new NativeWindowSettings
        {
            ClientSize = new Vector2i(1400, 900),
            Title = "MapEditor",
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
            Flags = ContextFlags.ForwardCompatible,
        })
    {
        _map = map; _mapPath = mapPath; _dataDir = dataDir; _atlasPath = atlasPath;
        RefreshTemplateNames();
    }

    // ------------------------------------------------------------------ 시작/끝

    protected override void OnLoad()
    {
        base.OnLoad();
        _shader = new Shader(); _batch = new Batch(); _chunks = new ChunkRenderer();
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        if (_atlasPath != null && System.IO.File.Exists(_atlasPath))
        {
            _atlas = AtlasInfo.Load(_atlasPath, out string err);
            if (_atlas == null) Say("atlas not loaded: " + err);
        }
        _cam.Width = Math.Max(1, ClientSize.X); _cam.Height = Math.Max(1, ClientSize.Y);
        Fit();
        Console.WriteLine(Help);
    }

    protected override void OnUnload()
    {
        _chunks?.Dispose(); _batch?.Dispose(); _shader?.Dispose();
        base.OnUnload();
    }

    protected override void OnResize(ResizeEventArgs e)
    {
        base.OnResize(e);
        GL.Viewport(0, 0, e.Width, e.Height);
        _cam.Width = Math.Max(1, e.Width); _cam.Height = Math.Max(1, e.Height);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_dirtyFile) { Console.WriteLine("unsaved changes were discarded (Ctrl+S saves)"); }
        base.OnClosing(e);
    }

    private const string Help =
        "MapEditor keys:\n" +
        "  1 tile  2 block  3 object  4 spawn  5 select  6 forest   | LMB paint/place, RMB erase/delete\n" +
        "  select: click/box (Shift adds), drag moves, R rotate (Shift: back), , . scale, Del delete, Ctrl+D copy, Ctrl+A all, Esc clear\n" +
        "  forest: LMB drag plants templates with a ScatterWeight, RMB drag clears objects in the box, [ ] density\n" +
        "  Middle drag or Space+LMB: pan   Wheel: zoom   WASD/arrows: move   Home: fit map\n" +
        "  T cycles the paint shape for tile/block: brush, line, rect, filled rect, ellipse, filled ellipse, fill (Shift+T back); line width = brush size\n" +
        "  [ ] brush size (spawn: radius)   PageUp/PageDown: previous/next tile, template, monster id   -/=: spawn count\n" +
        "  F2 sprite palette: click a sprite to assign it to the current tile (tool 1) or template (tool 3/5), RMB clears, wheel scrolls\n" +
        "  G grid  B collision  O objects  N snap to half tile\n" +
        "  Ctrl+Z undo  Ctrl+Y redo  Ctrl+S save  Ctrl+E export to World.xlsx (Block, Spawn)  Ctrl+Shift+E write Block.json/Spawn.json directly";

    private void Say(string m) { _msg = m; _msgUntil = _clock + 5; Console.WriteLine(m); }

    private void Fit()
    {
        _cam.X = _map.WorldWidth * 0.5f; _cam.Y = _map.WorldHeight * 0.5f;
        _cam.SetZoom(Math.Min(_cam.Width / Math.Max(1f, _map.WorldWidth), _cam.Height / Math.Max(1f, _map.WorldHeight)) * 0.95f);
    }

    private void RefreshTemplateNames()
    {
        _templateNames.Clear();
        _templateNames.AddRange(_map.Templates.Keys);
        _templateNames.Sort(StringComparer.Ordinal);
        if (_tplIdx >= _templateNames.Count) _tplIdx = 0;
    }

    private TileDef? CurrentTile() { return _tileIdx >= 0 && _tileIdx < _map.TileDefs.Count ? _map.TileDefs[_tileIdx] : null; }
    private ObjectTemplate? CurrentTemplate() { return _tplIdx >= 0 && _tplIdx < _templateNames.Count ? _map.Templates[_templateNames[_tplIdx]] : null; }

    // ------------------------------------------------------------------ 입력

    private (float X, float Y) MouseWorld()
    {
        _cam.ScreenToWorld(MouseState.Position.X, MouseState.Position.Y, out float wx, out float wy);
        if (_snap) { float h = _map.TileSize * 0.5f; wx = MathF.Round(wx / h) * h; wy = MathF.Round(wy / h) * h; }
        return (wx, wy);
    }

    private (int X, int Y) MouseCell()
    {
        _cam.ScreenToWorld(MouseState.Position.X, MouseState.Position.Y, out float wx, out float wy);
        return ((int)MathF.Floor(wx / _map.TileSize), (int)MathF.Floor(wy / _map.TileSize));
    }

    private struct PaletteItem { public float X, Y, W, H; public int Index; }

    private List<PaletteItem> Palette()
    {
        List<PaletteItem> items = new List<PaletteItem>();
        int count = _tool == Tool.Tile ? _map.TileDefs.Count : _tool == Tool.Object ? _templateNames.Count : 0;
        float size = _tool == Tool.Object ? 64f : 30f, gap = 6f, x = 12f, y = _cam.Height - 12f - size;
        for (int i = 0; i < count; ++i)
        {
            if (x + size > _cam.Width - 12f) { x = 12f; y -= size + gap; }
            items.Add(new PaletteItem { X = x, Y = y, W = size, H = size, Index = i });
            x += size + gap;
        }
        return items;
    }

    private bool PaletteClick(float sx, float sy)
    {
        foreach (PaletteItem p in Palette())
        {
            if (sx >= p.X && sx < p.X + p.W && sy >= p.Y && sy < p.Y + p.H)
            {
                if (_tool == Tool.Tile) _tileIdx = p.Index; else _tplIdx = p.Index;
                return true;
            }
        }
        return false;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_atlasPanel && InAtlasPanel(MouseState.Position.X, MouseState.Position.Y)) { _atlasScroll = Math.Max(0f, _atlasScroll - e.OffsetY * 60f); return; }
        _cam.ZoomAt(MouseState.Position.X, MouseState.Position.Y, MathF.Pow(1.18f, e.OffsetY));
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButton.Middle || (e.Button == MouseButton.Left && KeyboardState.IsKeyDown(Keys.Space))) { _panning = true; return; }
        if (_atlasPanel && (e.Button == MouseButton.Left || e.Button == MouseButton.Right) && InAtlasPanel(MouseState.Position.X, MouseState.Position.Y))
        {
            string? hit = SpriteAt(MouseState.Position.X, MouseState.Position.Y);
            if (hit != null) AssignSprite(e.Button == MouseButton.Right ? "" : hit);
            return;
        }
        if (e.Button == MouseButton.Left && PaletteClick(MouseState.Position.X, MouseState.Position.Y)) return;
        bool left = e.Button == MouseButton.Left, right = e.Button == MouseButton.Right;
        if (!left && !right) return;
        switch (_tool)
        {
            case Tool.Tile:
                if (left && CurrentTile() != null) StartPaint(false, CurrentTile()!.Id);
                else if (right) StartPaint(false, _map.TileDefs.Count > 0 ? _map.TileDefs[0].Id : 0);        // 오른쪽: 첫 번째 타일(기본 바닥)로 되돌린다
                break;
            case Tool.Block: StartPaint(true, left ? 1 : 0); break;
            case Tool.Object: if (left) PlaceObject(); else DeleteObject(); break;
            case Tool.Spawn: if (left) PlaceSpawn(); else DeleteSpawn(); break;
            case Tool.Select: if (left) SelectDown(); break;
            case Tool.Forest: ForestDown(right); break;
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButton.Middle || e.Button == MouseButton.Left) _panning = false;
        EndStroke();
        EndShape();
        if (e.Button == MouseButton.Left) SelectUp();
        if (e.Button == MouseButton.Left || e.Button == MouseButton.Right) ForestUp();
    }

    protected override void OnKeyDown(KeyboardKeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Control)
        {
            if (e.Key == Keys.S) Save();
            else if (e.Key == Keys.E) { if (e.Shift) ExportJson(); else ExportXlsx(); }
            else if (e.Key == Keys.Z) { if (_history.Undo()) { _dirtyFile = true; _sortedStale = true; } }
            else if (e.Key == Keys.Y) { if (_history.Redo()) { _dirtyFile = true; _sortedStale = true; } }
            else if (e.Key == Keys.D) Duplicate();
            else if (e.Key == Keys.A) { _selection.Clear(); _selection.AddRange(_map.Objects); _tool = Tool.Select; }
            return;
        }
        switch (e.Key)
        {
            case Keys.F2: ToggleAtlasPanel(); break;
            case Keys.T: _shape = (Shape)(((int)_shape + (e.Shift ? 6 : 1)) % 7); Say("paint shape: " + _shape); break;
            case Keys.D1: _tool = Tool.Tile; break;
            case Keys.D2: _tool = Tool.Block; break;
            case Keys.D3: _tool = Tool.Object; break;
            case Keys.D4: _tool = Tool.Spawn; break;
            case Keys.D5: _tool = Tool.Select; break;
            case Keys.D6: _tool = Tool.Forest; break;
            case Keys.R: Rotate(e.Shift ? -15f : 15f); break;
            case Keys.Comma: ScaleSelection(1f / 1.1f); break;
            case Keys.Period: ScaleSelection(1.1f); break;
            case Keys.Delete: DeleteSelection(); break;
            case Keys.Escape: _selection.Clear(); break;
            case Keys.G: _showGrid = !_showGrid; break;
            case Keys.B: _showCollision = !_showCollision; break;
            case Keys.O: _showObjects = !_showObjects; break;
            case Keys.N: _snap = !_snap; break;
            case Keys.Home: Fit(); break;
            case Keys.LeftBracket: if (_tool == Tool.Spawn) _spawnRadius = Math.Max(1f, _spawnRadius - 1f); else if (_tool == Tool.Forest) _forestDensity = Math.Max(0.25f, _forestDensity / 1.25f); else _brush = Math.Max(1, _brush - 1); break;
            case Keys.RightBracket: if (_tool == Tool.Spawn) _spawnRadius = Math.Min(200f, _spawnRadius + 1f); else if (_tool == Tool.Forest) _forestDensity = Math.Min(12f, _forestDensity * 1.25f); else _brush = Math.Min(32, _brush + 1); break;
            case Keys.PageUp: Cycle(-1); break;
            case Keys.PageDown: Cycle(1); break;
            case Keys.Minus: _spawnCount = Math.Max(1, _spawnCount - 1); break;
            case Keys.Equal: _spawnCount = Math.Min(999, _spawnCount + 1); break;
        }
    }

    private void Cycle(int d)
    {
        if (_tool == Tool.Tile && _map.TileDefs.Count > 0) _tileIdx = (_tileIdx + d + _map.TileDefs.Count) % _map.TileDefs.Count;
        else if (_tool == Tool.Object && _templateNames.Count > 0) _tplIdx = (_tplIdx + d + _templateNames.Count) % _templateNames.Count;
        else if (_tool == Tool.Spawn) _monsterId = (uint)Math.Max(1, (int)_monsterId + d);
    }

    // ------------------------------------------------------------------ 편집

    private void SetCell(bool block, int idx, int value)
    {
        if (block) _map.Blocked[idx] = (byte)value; else _map.Tiles[idx] = (ushort)value;
        _chunks?.MarkDirty(idx % _map.Width, idx / _map.Width);
    }

    private void BeginStroke(bool block, int value)
    {
        _stroke = new Dictionary<int, (int, int)>(); _strokeBlock = block; _strokeValue = value;
        ApplyStroke();
    }

    private void ApplyStroke()
    {
        if (_stroke == null) return;
        (int cx, int cy) = MouseCell();
        int half = _brush / 2;
        for (int dy = 0; dy < _brush; ++dy)
        {
            for (int dx = 0; dx < _brush; ++dx)
            {
                int x = cx - half + dx, y = cy - half + dy;
                if (!_map.InBounds(x, y)) continue;
                int idx = y * _map.Width + x;
                int cur = _strokeBlock ? _map.Blocked[idx] : _map.Tiles[idx];
                if (cur == _strokeValue) continue;
                if (_stroke.TryGetValue(idx, out (int Old, int New) prev)) _stroke[idx] = (prev.Old, _strokeValue); else _stroke[idx] = (cur, _strokeValue);
                SetCell(_strokeBlock, idx, _strokeValue);
            }
        }
    }

    private void EndStroke()
    {
        if (_stroke == null) return;
        Dictionary<int, (int Old, int New)> changes = _stroke; bool block = _strokeBlock; _stroke = null;
        PushChanges(block, changes);
    }

    /// <summary>바뀐 칸(옛 값, 새 값)을 한 번의 되돌리기로 묶어 기록한다.</summary>
    private void PushChanges(bool block, Dictionary<int, (int Old, int New)> changes)
    {
        if (changes.Count == 0) return;
        _history.Push(
            () => { foreach (KeyValuePair<int, (int Old, int New)> kv in changes) SetCell(block, kv.Key, kv.Value.Old); },
            () => { foreach (KeyValuePair<int, (int Old, int New)> kv in changes) SetCell(block, kv.Key, kv.Value.New); });
        _dirtyFile = true;
    }

    /// <summary>칸 목록을 value 로 칠한다(이미 같은 값인 칸은 건너뜀). 한 번의 되돌리기.</summary>
    private void CommitCells(bool block, int value, List<int> cells)
    {
        Dictionary<int, (int Old, int New)> changes = new Dictionary<int, (int, int)>();
        foreach (int idx in cells)
        {
            int cur = block ? _map.Blocked[idx] : _map.Tiles[idx];
            if (cur == value) continue;
            changes[idx] = (cur, value);
            SetCell(block, idx, value);
        }
        PushChanges(block, changes);
    }

    private void StartPaint(bool block, int value)
    {
        (int cx, int cy) = MouseCell();
        if (_shape == Shape.Brush) { BeginStroke(block, value); return; }
        if (_shape == Shape.Fill) { CommitCells(block, value, TilePaint.Flood(_map, cx, cy, block)); return; }
        _shapeActive = true; _shapeBlock = block; _shapeValue = value; _shapeX = cx; _shapeY = cy;
    }

    /// <summary>끌고 있는 도형(시작 칸 -> 지금 칸)이 덮는 칸.</summary>
    private List<int> ShapeCells()
    {
        (int cx, int cy) = MouseCell();
        switch (_shape)
        {
            case Shape.Line: return TilePaint.Line(_map, _shapeX, _shapeY, cx, cy, _brush);
            case Shape.Rect: return TilePaint.Rect(_map, _shapeX, _shapeY, cx, cy, false);
            case Shape.RectFill: return TilePaint.Rect(_map, _shapeX, _shapeY, cx, cy, true);
            case Shape.Ellipse: return TilePaint.Ellipse(_map, _shapeX, _shapeY, cx, cy, false);
            case Shape.EllipseFill: return TilePaint.Ellipse(_map, _shapeX, _shapeY, cx, cy, true);
            default: return new List<int>();
        }
    }

    private void EndShape()
    {
        if (!_shapeActive) return;
        _shapeActive = false;
        CommitCells(_shapeBlock, _shapeValue, ShapeCells());
    }

    private void PlaceObject()
    {
        if (CurrentTemplate() == null) return;
        (float x, float y) = MouseWorld();
        if (x < 0 || y < 0 || x > _map.WorldWidth || y > _map.WorldHeight) return;
        MapObject o = new MapObject { Template = _templateNames[_tplIdx], X = x, Y = y, Rotation = _ghostRot, Flip = KeyboardState.IsKeyDown(Keys.LeftShift) };
        _map.Objects.Add(o); _sortedStale = true; _dirtyFile = true;
        _history.Push(() => { _map.Objects.Remove(o); _sortedStale = true; }, () => { _map.Objects.Add(o); _sortedStale = true; });
    }

    /// <summary>회전을 포함한 그림 상자(축 평행).</summary>
    private bool ObjectBounds(MapObject o, out float x0, out float y0, out float w, out float h)
    {
        w = h = 0;
        bool ok = ColliderMath.Bounds(_map, o, out x0, out y0, out float x1, out float y1);
        if (ok) { w = x1 - x0; h = y1 - y0; }
        return ok;
    }

    /// <summary>화면 앞쪽(Y 가 큰) 순으로 커서 아래의 오브젝트를 고른다.</summary>
    private MapObject? PickObject(float wx, float wy, out int index)
    {
        MapObject? best = null; index = -1;
        for (int i = 0; i < _map.Objects.Count; ++i)
        {
            MapObject o = _map.Objects[i];
            if (!ObjectBounds(o, out float x0, out float y0, out float w, out float h)) continue;
            if (wx < x0 || wx > x0 + w || wy < y0 || wy > y0 + h) continue;
            if (best == null || o.Y >= best.Y) { best = o; index = i; }
        }
        return best;
    }

    private void DeleteObject()
    {
        _cam.ScreenToWorld(MouseState.Position.X, MouseState.Position.Y, out float wx, out float wy);
        MapObject? best = PickObject(wx, wy, out int bestIdx);
        if (best == null) return;
        MapObject victim = best; int at = bestIdx;
        _map.Objects.RemoveAt(at); _selection.Remove(victim); _sortedStale = true; _dirtyFile = true;
        _history.Push(() => { _map.Objects.Insert(Math.Min(at, _map.Objects.Count), victim); _sortedStale = true; }, () => { _map.Objects.Remove(victim); _sortedStale = true; });
    }

    // ------------------------------------------------------------------ 선택/이동/회전/크기/복제

    private (float X, float Y) MouseWorldRaw()
    {
        _cam.ScreenToWorld(MouseState.Position.X, MouseState.Position.Y, out float wx, out float wy);
        return (wx, wy);
    }

    private void SelectDown()
    {
        (float wx, float wy) = MouseWorldRaw();
        MapObject? hit = PickObject(wx, wy, out _);
        bool add = KeyboardState.IsKeyDown(Keys.LeftShift);
        if (hit != null)
        {
            if (!_selection.Contains(hit)) { if (!add) _selection.Clear(); _selection.Add(hit); }
            else if (add) { _selection.Remove(hit); return; }
            _dragOrigin = new Dictionary<MapObject, (float, float)>();
            foreach (MapObject o in _selection) _dragOrigin[o] = (o.X, o.Y);
            _dragStartX = wx; _dragStartY = wy;
        }
        else
        {
            if (!add) _selection.Clear();
            _marquee = true; _marqueeAdd = add; _marqueeX = wx; _marqueeY = wy;
        }
    }

    private void DragSelection()
    {
        if (_dragOrigin == null) return;
        (float wx, float wy) = MouseWorldRaw();
        float dx = wx - _dragStartX, dy = wy - _dragStartY;
        if (_snap) { float h = _map.TileSize * 0.5f; dx = MathF.Round(dx / h) * h; dy = MathF.Round(dy / h) * h; }
        foreach (KeyValuePair<MapObject, (float X, float Y)> kv in _dragOrigin) { kv.Key.X = kv.Value.X + dx; kv.Key.Y = kv.Value.Y + dy; }
        _sortedStale = true;
    }

    private void SelectUp()
    {
        if (_dragOrigin != null)
        {
            Dictionary<MapObject, (float X, float Y)> before = _dragOrigin; _dragOrigin = null;
            Dictionary<MapObject, (float X, float Y)> after = new Dictionary<MapObject, (float, float)>();
            bool moved = false;
            foreach (KeyValuePair<MapObject, (float X, float Y)> kv in before) { after[kv.Key] = (kv.Key.X, kv.Key.Y); moved |= kv.Key.X != kv.Value.X || kv.Key.Y != kv.Value.Y; }
            if (moved)
            {
                _dirtyFile = true;
                _history.Push(() => { foreach (KeyValuePair<MapObject, (float X, float Y)> kv in before) { kv.Key.X = kv.Value.X; kv.Key.Y = kv.Value.Y; } _sortedStale = true; },
                              () => { foreach (KeyValuePair<MapObject, (float X, float Y)> kv in after) { kv.Key.X = kv.Value.X; kv.Key.Y = kv.Value.Y; } _sortedStale = true; });
            }
        }
        if (_marquee)
        {
            _marquee = false;
            (float wx, float wy) = MouseWorldRaw();
            float x0 = Math.Min(_marqueeX, wx), x1 = Math.Max(_marqueeX, wx), y0 = Math.Min(_marqueeY, wy), y1 = Math.Max(_marqueeY, wy);
            if (x1 - x0 < 2f / _cam.Zoom && y1 - y0 < 2f / _cam.Zoom) return;       // 클릭만 한 것은 선택 해제로 이미 처리됨
            foreach (MapObject o in _map.Objects)
                if (o.X >= x0 && o.X <= x1 && o.Y >= y0 && o.Y <= y1 && !_selection.Contains(o)) _selection.Add(o);
        }
    }

    /// <summary>선택한 오브젝트의 값을 한꺼번에 바꾸고 한 번의 되돌리기로 묶는다.</summary>
    private void ChangeSelection(Func<MapObject, (float Rot, float Scale)> next)
    {
        if (_tool == Tool.Object && _selection.Count == 0) return;
        List<(MapObject O, float Rot0, float Scale0, float Rot1, float Scale1)> list = new List<(MapObject, float, float, float, float)>();
        foreach (MapObject o in _selection) { (float r, float sc) = next(o); list.Add((o, o.Rotation, o.Scale, r, sc)); }
        if (list.Count == 0) return;
        foreach (var c in list) { c.O.Rotation = c.Rot1; c.O.Scale = c.Scale1; }
        _sortedStale = true; _dirtyFile = true;
        _history.Push(() => { foreach (var c in list) { c.O.Rotation = c.Rot0; c.O.Scale = c.Scale0; } _sortedStale = true; },
                      () => { foreach (var c in list) { c.O.Rotation = c.Rot1; c.O.Scale = c.Scale1; } _sortedStale = true; });
    }

    private void Rotate(float degrees)
    {
        if (_selection.Count == 0) { _ghostRot = ((_ghostRot + degrees) % 360f + 360f) % 360f; return; }       // 선택이 없으면 놓을 오브젝트를 돌린다
        ChangeSelection(o => ((((o.Rotation + degrees) % 360f) + 360f) % 360f, o.Scale));
    }

    private void ScaleSelection(float factor)
    {
        ChangeSelection(o => (o.Rotation, Math.Clamp(o.Scale * factor, 0.1f, 10f)));
    }

    private void DeleteSelection()
    {
        if (_selection.Count == 0) return;
        List<(MapObject O, int Index)> removed = new List<(MapObject, int)>();
        foreach (MapObject o in _selection) { int i = _map.Objects.IndexOf(o); if (i >= 0) removed.Add((o, i)); }
        removed.Sort((a, b) => a.Index.CompareTo(b.Index));
        for (int k = removed.Count - 1; k >= 0; --k) _map.Objects.RemoveAt(removed[k].Index);
        _selection.Clear(); _sortedStale = true; _dirtyFile = true;
        _history.Push(() => { foreach ((MapObject O, int Index) r in removed) _map.Objects.Insert(Math.Min(r.Index, _map.Objects.Count), r.O); _sortedStale = true; },
                      () => { foreach ((MapObject O, int Index) r in removed) _map.Objects.Remove(r.O); _sortedStale = true; });
    }

    private void Duplicate()
    {
        if (_selection.Count == 0) return;
        List<MapObject> copies = new List<MapObject>();
        foreach (MapObject o in _selection) copies.Add(new MapObject { Template = o.Template, X = o.X + _map.TileSize, Y = o.Y + _map.TileSize, Scale = o.Scale, Rotation = o.Rotation, Flip = o.Flip });
        _map.Objects.AddRange(copies);
        _selection.Clear(); _selection.AddRange(copies);
        _sortedStale = true; _dirtyFile = true;
        _history.Push(() => { foreach (MapObject c in copies) _map.Objects.Remove(c); _sortedStale = true; }, () => { _map.Objects.AddRange(copies); _sortedStale = true; });
    }

    // ------------------------------------------------------------------ 숲 채우기 / 지우기

    private void ForestDown(bool erase)
    {
        (float wx, float wy) = MouseWorldRaw();
        _forestDrag = true; _forestErase = erase; _forestX = wx; _forestY = wy;
    }

    private void ForestUp()
    {
        if (!_forestDrag) return;
        _forestDrag = false;
        (float wx, float wy) = MouseWorldRaw();
        float x0 = Math.Min(_forestX, wx), x1 = Math.Max(_forestX, wx), y0 = Math.Min(_forestY, wy), y1 = Math.Max(_forestY, wy);
        if (x1 - x0 < 1f || y1 - y0 < 1f) return;
        if (_forestErase)
        {
            List<(MapObject O, int Index)> removed = new List<(MapObject, int)>();
            for (int i = 0; i < _map.Objects.Count; ++i) { MapObject o = _map.Objects[i]; if (o.X >= x0 && o.X <= x1 && o.Y >= y0 && o.Y <= y1) removed.Add((o, i)); }
            if (removed.Count == 0) return;
            for (int k = removed.Count - 1; k >= 0; --k) _map.Objects.RemoveAt(removed[k].Index);
            foreach ((MapObject O, int Index) r in removed) _selection.Remove(r.O);
            _sortedStale = true; _dirtyFile = true;
            _history.Push(() => { foreach ((MapObject O, int Index) r in removed) _map.Objects.Insert(Math.Min(r.Index, _map.Objects.Count), r.O); _sortedStale = true; },
                          () => { foreach ((MapObject O, int Index) r in removed) _map.Objects.Remove(r.O); _sortedStale = true; });
            Say("removed " + removed.Count + " objects");
            return;
        }
        if (ForestFill.Candidates(_map).Count == 0) { Say("no template has a ScatterWeight; set one in the map file's Templates"); return; }
        List<MapObject> added = ForestFill.Fill(_map, new FillRules { MinX = x0, MinY = y0, MaxX = x1, MaxY = y1, Density = _forestDensity, Seed = _forestSeed++ });
        if (added.Count == 0) { Say("nothing fits there (blocked, full, or too small)"); return; }
        _map.Objects.AddRange(added); _sortedStale = true; _dirtyFile = true;
        _history.Push(() => { foreach (MapObject a in added) _map.Objects.Remove(a); _sortedStale = true; }, () => { _map.Objects.AddRange(added); _sortedStale = true; });
        Say("planted " + added.Count + " objects (density " + _forestDensity.ToString("0.0", CultureInfo.InvariantCulture) + ", seed " + (_forestSeed - 1) + ")");
    }

    private void PlaceSpawn()
    {
        (float x, float y) = MouseWorld();
        if (x < 0 || y < 0 || x > _map.WorldWidth || y > _map.WorldHeight) return;
        SpawnArea s = new SpawnArea { MonsterId = _monsterId, Count = _spawnCount, X = x, Y = y, Radius = _spawnRadius };
        _map.Spawns.Add(s); _dirtyFile = true;
        _history.Push(() => _map.Spawns.Remove(s), () => _map.Spawns.Add(s));
    }

    private void DeleteSpawn()
    {
        _cam.ScreenToWorld(MouseState.Position.X, MouseState.Position.Y, out float wx, out float wy);
        SpawnArea? best = null; int bestIdx = -1; float bestD = float.MaxValue;
        for (int i = 0; i < _map.Spawns.Count; ++i)
        {
            SpawnArea s = _map.Spawns[i];
            float d = MathF.Sqrt((s.X - wx) * (s.X - wx) + (s.Y - wy) * (s.Y - wy));
            if (d <= Math.Max(s.Radius, 3f) && d < bestD) { best = s; bestIdx = i; bestD = d; }
        }
        if (best == null) return;
        SpawnArea victim = best; int at = bestIdx;
        _map.Spawns.RemoveAt(at); _dirtyFile = true;
        _history.Push(() => _map.Spawns.Insert(Math.Min(at, _map.Spawns.Count), victim), () => _map.Spawns.Remove(victim));
    }

    private void Save()
    {
        if (MapIo.Save(_mapPath, _map, out string err)) { _dirtyFile = false; Say("saved " + _mapPath); }
        else Say("save failed: " + err);
    }

    /// <summary>기획 원본(GameData/World.xlsx 의 Block, Spawn 시트)에 이 존의 행을 써 넣는다. 이어서 XlsxConverter 로 json 을 다시 만든다.</summary>
    private void ExportXlsx()
    {
        if (_dataDir == null) { Say("export needs the GameData folder (2nd argument)"); return; }
        string xlsx = System.IO.Path.Combine(_dataDir, "World.xlsx");
        if (!System.IO.File.Exists(xlsx)) { Say("World.xlsx not found in " + _dataDir); return; }
        if (BlockExport.ExportToXlsx(_map, xlsx, out string err)) Say("zone " + _map.ZoneId + " written to World.xlsx (backup World.xlsx.bak). Run XlsxConverter to rebuild Block.json / Spawn.json");
        else Say("xlsx export failed: " + err);
    }

    /// <summary>xlsx 를 거치지 않고 Block.json / Spawn.json 을 바로 고친다(시험용). XlsxConverter 를 다시 돌리면 xlsx 내용으로 덮어쓰인다.</summary>
    private void ExportJson()
    {
        if (_dataDir == null) { Say("export needs the GameData folder (2nd argument)"); return; }
        if (BlockExport.ExportToDirectory(_map, _dataDir, out string err)) Say("zone " + _map.ZoneId + " written to Block.json / Spawn.json only (not World.xlsx)");
        else Say("json export failed: " + err);
    }

    // ------------------------------------------------------------------ 아틀라스 팔레트

    private const float AtlasPanelW = 340f, AtlasCell = 74f, AtlasGap = 6f, AtlasTop = 12f;

    private void ToggleAtlasPanel()
    {
        if (_atlas == null) { Say("no atlas loaded (put Atlas.json and its image next to the map file)"); return; }
        _atlasPanel = !_atlasPanel;
        if (_atlasNames == null) { _atlasNames = new List<string>(_atlas.File.Sprites.Keys); _atlasNames.Sort(StringComparer.Ordinal); }
    }

    private RectangleLike AtlasPanelRect() { return new RectangleLike(_cam.Width - AtlasPanelW - 12f, AtlasTop, AtlasPanelW, _cam.Height - AtlasTop * 2f); }

    private readonly struct RectangleLike
    {
        public readonly float X, Y, W, H;
        public RectangleLike(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
    }

    private bool InAtlasPanel(float sx, float sy)
    {
        RectangleLike p = AtlasPanelRect();
        return sx >= p.X && sx < p.X + p.W && sy >= p.Y && sy < p.Y + p.H;
    }

    private int AtlasColumns() { return Math.Max(1, (int)((AtlasPanelW - AtlasGap) / (AtlasCell + AtlasGap))); }

    /// <summary>패널 안 i 번째 스프라이트 칸(스크롤 반영).</summary>
    private RectangleLike AtlasCellRect(int i)
    {
        RectangleLike p = AtlasPanelRect();
        int cols = AtlasColumns();
        return new RectangleLike(p.X + AtlasGap + (i % cols) * (AtlasCell + AtlasGap), p.Y + AtlasGap + (i / cols) * (AtlasCell + AtlasGap) - _atlasScroll, AtlasCell, AtlasCell);
    }

    private string? SpriteAt(float sx, float sy)
    {
        if (!_atlasPanel || _atlasNames == null || !InAtlasPanel(sx, sy)) return null;
        for (int i = 0; i < _atlasNames.Count; ++i)
        {
            RectangleLike c = AtlasCellRect(i);
            if (sx >= c.X && sx < c.X + c.W && sy >= c.Y && sy < c.Y + c.H) return _atlasNames[i];
        }
        return null;
    }

    /// <summary>현재 도구가 가리키는 타일 종류/템플릿에 스프라이트를 지정한다(빈 이름이면 해제). 실행 취소로 되돌린다.</summary>
    private void AssignSprite(string name)
    {
        if (_atlas == null) return;
        AtlasRect? rect = null;
        if (name.Length > 0 && !_atlas.File.Sprites.TryGetValue(name, out rect)) return;

        ObjectTemplate? tpl = null;
        if (_tool == Tool.Object) tpl = CurrentTemplate();
        else if (_tool == Tool.Select && _selection.Count > 0 && _map.Templates.TryGetValue(_selection[0].Template, out ObjectTemplate? sel)) tpl = sel;

        if (_tool == Tool.Tile && CurrentTile() != null)
        {
            TileDef d = CurrentTile()!;
            string oldSprite = d.Sprite; int oldColor = d.Color;
            int avg = rect != null ? SpriteFit.AverageColor(_atlas.Tex.Argb, _atlas.Tex.Width, _atlas.Tex.Height, rect) : -1;
            int newColor = avg >= 0 ? avg : oldColor;
            d.Sprite = name; d.Color = newColor;
            _chunks?.MarkAllDirty(); _dirtyFile = true;
            _history.Push(() => { d.Sprite = oldSprite; d.Color = oldColor; _chunks?.MarkAllDirty(); }, () => { d.Sprite = name; d.Color = newColor; _chunks?.MarkAllDirty(); });
            Say("tile " + d.Name + (name.Length > 0 ? " sprite = " + name : " sprite cleared") + (avg >= 0 ? " (colour set to the sprite's average)" : ""));
        }
        else if (tpl != null)
        {
            ObjectTemplate t = tpl;
            string oldSprite = t.Sprite; float oldWidth = t.Width;
            float newWidth = rect != null ? SpriteFit.WidthForHeight(rect, t.Height, t.Width) : oldWidth;
            t.Sprite = name; t.Width = newWidth;
            _sortedStale = true; _dirtyFile = true;
            _history.Push(() => { t.Sprite = oldSprite; t.Width = oldWidth; _sortedStale = true; }, () => { t.Sprite = name; t.Width = newWidth; _sortedStale = true; });
            Say("template " + t.Name + (name.Length > 0 ? " sprite = " + name + " (width " + newWidth.ToString("0.##", CultureInfo.InvariantCulture) + " at height " + t.Height.ToString("0.##", CultureInfo.InvariantCulture) + ")" : " sprite cleared"));
        }
        else Say("pick the tile tool (1) with a tile, or the object tool (3) with a template, before assigning a sprite");
    }

    private void DrawAtlasPanel(Batch b)
    {
        if (!_atlasPanel || _atlas == null || _atlasNames == null) return;
        RectangleLike p = AtlasPanelRect();
        b.Texture(0);
        b.Rect(p.X, p.Y, p.W, p.H, new Color4(0.05f, 0.06f, 0.08f, 0.92f));
        b.RectOutline(p.X, p.Y, p.W, p.H, 2f, new Color4(1f, 1f, 1f, 0.35f));
        string current = "";
        if (_tool == Tool.Tile && CurrentTile() != null) current = CurrentTile()!.Sprite;
        else if (_tool == Tool.Object && CurrentTemplate() != null) current = CurrentTemplate()!.Sprite;
        else if (_tool == Tool.Select && _selection.Count > 0 && _map.Templates.TryGetValue(_selection[0].Template, out ObjectTemplate? st)) current = st.Sprite;

        int cols = AtlasColumns();
        int rows = (_atlasNames.Count + cols - 1) / cols;
        float content = rows * (AtlasCell + AtlasGap) + AtlasGap;
        _atlasScroll = Math.Clamp(_atlasScroll, 0f, Math.Max(0f, content - p.H));
        for (int i = 0; i < _atlasNames.Count; ++i)
        {
            RectangleLike c = AtlasCellRect(i);
            if (c.Y + c.H < p.Y || c.Y > p.Y + p.H) continue;                    // 패널 밖(스크롤)은 건너뛴다
            if (c.Y < p.Y || c.Y + c.H > p.Y + p.H) continue;                    // 걸친 칸은 그리지 않는다(자르기 없이 깔끔하게)
            string name = _atlasNames[i];
            b.Texture(0);
            b.Rect(c.X, c.Y, c.W, c.H, new Color4(0.16f, 0.17f, 0.2f, 1f));
            AtlasRect r = _atlas.File.Sprites[name];
            float s = Math.Min((c.W - 6f) / r.W, (c.H - 6f) / r.H);
            float w = r.W * s, h = r.H * s;
            if (_atlas.TryGetUv(name, out float u0, out float v0, out float u1, out float v1))
            {
                b.Texture(_atlas.Tex.Id);
                b.Sprite(c.X + (c.W - w) * 0.5f, c.Y + (c.H - h) * 0.5f, w, h, u0, v0, u1, v1, Color4.White);
                b.Texture(0);
            }
            bool sel = name == current, hover = name == _hoverSprite;
            b.RectOutline(c.X - 1f, c.Y - 1f, c.W + 2f, c.H + 2f, sel ? 3f : 1f, sel ? new Color4(1f, 0.9f, 0.2f, 1f) : hover ? new Color4(0.4f, 0.9f, 1f, 1f) : new Color4(1f, 1f, 1f, 0.25f));
        }
    }

    // ------------------------------------------------------------------ 갱신

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);
        _clock += args.Time;
        if (!IsFocused) return;

        if (_panning) { _cam.X -= MouseState.Delta.X / _cam.Zoom; _cam.Y -= MouseState.Delta.Y / _cam.Zoom; }
        if (!KeyboardState.IsKeyDown(Keys.LeftControl))
        {
            float v = 700f / _cam.Zoom * (float)args.Time * (KeyboardState.IsKeyDown(Keys.LeftShift) ? 2.5f : 1f);
            if (KeyboardState.IsKeyDown(Keys.A) || KeyboardState.IsKeyDown(Keys.Left)) _cam.X -= v;
            if (KeyboardState.IsKeyDown(Keys.D) || KeyboardState.IsKeyDown(Keys.Right)) _cam.X += v;
            if (KeyboardState.IsKeyDown(Keys.W) || KeyboardState.IsKeyDown(Keys.Up)) _cam.Y -= v;
            if (KeyboardState.IsKeyDown(Keys.S) || KeyboardState.IsKeyDown(Keys.Down)) _cam.Y += v;
        }
        if (_stroke != null && MouseState.IsButtonDown(MouseButton.Left) || _stroke != null && MouseState.IsButtonDown(MouseButton.Right)) ApplyStroke();
        if (_dragOrigin != null) DragSelection();
        _hoverSprite = _atlasPanel ? (SpriteAt(MouseState.Position.X, MouseState.Position.Y) ?? "") : "";

        if (_clock - _titleAt > 0.15) { _titleAt = _clock; UpdateTitle(); }
    }

    private void UpdateTitle()
    {
        (int cx, int cy) = MouseCell();
        string what = _tool switch
        {
            Tool.Tile => "tile " + (CurrentTile()?.Name ?? "-") + " brush " + _brush + " shape " + _shape + " (T)",
            Tool.Block => "block brush " + _brush + " shape " + _shape + " (T) (LMB block, RMB clear)",
            Tool.Object => "object " + (_templateNames.Count > 0 ? _templateNames[_tplIdx] : "-") + " rot " + _ghostRot.ToString("0", CultureInfo.InvariantCulture),
            Tool.Select => "select " + _selection.Count + " (drag move, R rotate, ,/. scale, Del, Ctrl+D copy)",
            Tool.Forest => "forest density " + _forestDensity.ToString("0.0", CultureInfo.InvariantCulture) + " (LMB drag plant, RMB drag clear)",
            _ => "spawn monster " + _monsterId + " x" + _spawnCount + " r" + _spawnRadius.ToString("0", CultureInfo.InvariantCulture),
        };
        string s = "MapEditor - zone " + _map.ZoneId + " " + _map.Width + "x" + _map.Height + " | " + _tool + ": " + what
            + " | cell " + cx + "," + cy + " | zoom " + _cam.Zoom.ToString("0.00", CultureInfo.InvariantCulture)
            + " | objects " + _map.Objects.Count + " spawns " + _map.Spawns.Count + (_snap ? " | snap" : "") + (_dirtyFile ? " | *modified*" : "");
        if (_atlasPanel && _hoverSprite.Length > 0) s += " | sprite " + _hoverSprite;
        if (_clock < _msgUntil) s += " | " + _msg;
        Title = s;
    }

    // ------------------------------------------------------------------ 그리기

    private static Color4 Hash(string s, float a)
    {
        uint h = 2166136261u; foreach (char c in s) h = (h ^ c) * 16777619u;
        return new Color4(0.35f + (h & 255) / 255f * 0.5f, 0.35f + ((h >> 8) & 255) / 255f * 0.5f, 0.35f + ((h >> 16) & 255) / 255f * 0.5f, a);
    }

    private void RebuildSorted()
    {
        _sorted.Clear(); _sorted.AddRange(_map.Objects);
        _sorted.Sort((a, b) => { int c = a.Y.CompareTo(b.Y); return c != 0 ? c : a.X.CompareTo(b.X); });
        _sortedStale = false;
    }

    private void DrawObject(Batch b, MapObject o, float alpha)
    {
        if (!_map.Templates.TryGetValue(o.Template, out ObjectTemplate? t)) return;
        float w = t.Width * o.Scale, h = t.Height * o.Scale, l = -t.PivotX * w, tp = -t.PivotY * h;
        // 발밑 기준점 둘레로 돌린 네 모서리(왼쪽 위, 오른쪽 위, 오른쪽 아래, 왼쪽 아래)
        float[] cx = new float[4], cy = new float[4];
        float[] lx = { l, l + w, l + w, l }, ly = { tp, tp, tp + h, tp + h };
        for (int i = 0; i < 4; ++i) { ColliderMath.Rotate(lx[i], ly[i], o.Rotation, out float rx, out float ry); cx[i] = o.X + rx; cy[i] = o.Y + ry; }
        float u0, v0, u1, v1;
        if (_atlas != null && t.Sprite.Length > 0 && _atlas.TryGetUv(t.Sprite, out u0, out v0, out u1, out v1))
        {
            if (o.Flip) { float tmp = u0; u0 = u1; u1 = tmp; }
            b.Texture(_atlas.Tex.Id);
            b.Quad(cx[0], cy[0], cx[1], cy[1], cx[2], cy[2], cx[3], cy[3], u0, v0, u1, v1, new Color4(1f, 1f, 1f, alpha));
        }
        else
        {
            b.Texture(0);
            b.Quad(cx[0], cy[0], cx[1], cy[1], cx[2], cy[2], cx[3], cy[3], -1f, -1f, -1f, -1f, Hash(o.Template, 0.75f * alpha));
            Color4 oc = new Color4(0f, 0f, 0f, 0.6f * alpha); float th = 1f / _cam.Zoom;
            for (int i = 0; i < 4; ++i) b.Line(cx[i], cy[i], cx[(i + 1) % 4], cy[(i + 1) % 4], th, oc);
        }
    }

    /// <summary>내보내는 충돌과 똑같은 모양(회전/배율 적용)을 그린다.</summary>
    private void DrawColliders(Batch b, MapObject o, Color4 c)
    {
        if (!_map.Templates.TryGetValue(o.Template, out ObjectTemplate? t)) return;
        float th = 1.5f / _cam.Zoom;
        foreach (Collider col in t.Colliders)
        {
            BlockOut p = ColliderMath.Place(col, o);
            if (p.Type == Collider.Circle) b.CircleOutline((float)p.X, (float)p.Y, (float)p.R, 24, th, c);
            else b.RectOutline((float)p.X, (float)p.Y, (float)p.W, (float)p.H, th, c);
        }
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);
        if (_shader == null || _batch == null || _chunks == null) return;
        Batch b = _batch;
        GL.ClearColor(0.09f, 0.10f, 0.12f, 1f);
        GL.Clear(ClearBufferMask.ColorBufferBit);

        _shader.SetWorldView(_cam);
        _chunks.Draw(_map, _atlas, _cam);
        float px = 1f / _cam.Zoom;
        float tilePx = _map.TileSize * _cam.Zoom;
        _cam.Bounds(out float minX, out float minY, out float maxX, out float maxY);

        b.Texture(0);
        b.RectOutline(0, 0, _map.WorldWidth, _map.WorldHeight, 2f * px, new Color4(1f, 1f, 1f, 0.7f));

        if (_showGrid && tilePx >= 14f)
        {
            Color4 gc = new Color4(0f, 0f, 0f, 0.18f);
            int gx0 = Math.Max(0, (int)MathF.Floor(minX / _map.TileSize)), gx1 = Math.Min(_map.Width, (int)MathF.Ceiling(maxX / _map.TileSize));
            int gy0 = Math.Max(0, (int)MathF.Floor(minY / _map.TileSize)), gy1 = Math.Min(_map.Height, (int)MathF.Ceiling(maxY / _map.TileSize));
            for (int x = gx0; x <= gx1; ++x) b.Rect(x * _map.TileSize - px * 0.5f, gy0 * _map.TileSize, px, (gy1 - gy0) * _map.TileSize, gc);
            for (int y = gy0; y <= gy1; ++y) b.Rect(gx0 * _map.TileSize, y * _map.TileSize - px * 0.5f, (gx1 - gx0) * _map.TileSize, px, gc);
        }

        if (_showObjects)
        {
            if (_sortedStale) RebuildSorted();
            foreach (MapObject o in _sorted)
            {
                if (!ObjectBounds(o, out float x0, out float y0, out float w, out float h)) continue;
                if (x0 > maxX || x0 + w < minX || y0 > maxY || y0 + h < minY) continue;
                DrawObject(b, o, 1f);
            }
        }

        if (_showCollision)
        {
            b.Texture(0);
            if (tilePx >= 5f)
            {
                Color4 bc = new Color4(0.9f, 0.15f, 0.15f, 0.38f);
                int x0 = Math.Max(0, (int)MathF.Floor(minX / _map.TileSize)), x1 = Math.Min(_map.Width - 1, (int)MathF.Floor(maxX / _map.TileSize));
                int y0 = Math.Max(0, (int)MathF.Floor(minY / _map.TileSize)), y1 = Math.Min(_map.Height - 1, (int)MathF.Floor(maxY / _map.TileSize));
                for (int y = y0; y <= y1; ++y)
                    for (int x = x0; x <= x1; ++x)
                        if (_map.IsCellBlocked(x, y)) b.Rect(x * _map.TileSize, y * _map.TileSize, _map.TileSize, _map.TileSize, bc);
            }
            Color4 cc = new Color4(1f, 0.25f, 0.2f, 0.95f);
            foreach (MapObject o in _map.Objects) DrawColliders(b, o, cc);
        }

        Color4 sc = new Color4(0.95f, 0.7f, 0.1f, 0.9f);
        foreach (SpawnArea s in _map.Spawns)
        {
            b.CircleFill(s.X, s.Y, Math.Max(s.Radius, 0.5f), 32, new Color4(0.95f, 0.7f, 0.1f, 0.16f));
            b.CircleOutline(s.X, s.Y, Math.Max(s.Radius, 0.5f), 32, 1.5f * px, sc);
            b.Rect(s.X - 3 * px, s.Y - 3 * px, 6 * px, 6 * px, sc);
        }

        b.Texture(0);
        foreach (MapObject o in _selection)
        {
            if (!ObjectBounds(o, out float sx0, out float sy0, out float sw, out float sh)) continue;
            b.RectOutline(sx0, sy0, sw, sh, 2f * px, new Color4(0.2f, 0.9f, 1f, 0.95f));
            b.Rect(o.X - 3 * px, o.Y - 3 * px, 6 * px, 6 * px, new Color4(0.2f, 0.9f, 1f, 1f));
        }
        if (_marquee)
        {
            (float mx, float my) = MouseWorldRaw();
            float rx = Math.Min(_marqueeX, mx), ry = Math.Min(_marqueeY, my), rw = Math.Abs(mx - _marqueeX), rh = Math.Abs(my - _marqueeY);
            b.Rect(rx, ry, rw, rh, new Color4(0.2f, 0.9f, 1f, 0.12f));
            b.RectOutline(rx, ry, rw, rh, 1.5f * px, new Color4(0.2f, 0.9f, 1f, 0.9f));
        }
        if (_forestDrag)
        {
            (float mx, float my) = MouseWorldRaw();
            float rx = Math.Min(_forestX, mx), ry = Math.Min(_forestY, my), rw = Math.Abs(mx - _forestX), rh = Math.Abs(my - _forestY);
            Color4 fc = _forestErase ? new Color4(1f, 0.3f, 0.25f, 1f) : new Color4(0.3f, 1f, 0.4f, 1f);
            b.Rect(rx, ry, rw, rh, new Color4(fc.R, fc.G, fc.B, 0.14f));
            b.RectOutline(rx, ry, rw, rh, 2f * px, fc);
        }
        DrawCursor(b, px);
        b.Flush();

        _shader.SetScreenView(_cam.Width, _cam.Height);
        DrawPalette(b);
        DrawAtlasPanel(b);
        b.Flush();
        SwapBuffers();
    }

    private void DrawCursor(Batch b, float px)
    {
        b.Texture(0);
        if (_shapeActive)
        {
            List<int> cells = ShapeCells();
            Color4 pc = _shapeBlock ? new Color4(1f, 0.3f, 0.3f, 0.45f) : new Color4(1f, 1f, 1f, 0.4f);
            int shown = Math.Min(cells.Count, 40000);
            for (int i = 0; i < shown; ++i) b.Rect((cells[i] % _map.Width) * _map.TileSize, (cells[i] / _map.Width) * _map.TileSize, _map.TileSize, _map.TileSize, pc);
            return;
        }
        if (_tool == Tool.Tile || _tool == Tool.Block)
        {
            (int cx, int cy) = MouseCell();
            int half = _brush / 2;
            Color4 c = _tool == Tool.Block ? new Color4(1f, 0.3f, 0.3f, 0.9f) : new Color4(1f, 1f, 1f, 0.9f);
            b.RectOutline((cx - half) * _map.TileSize, (cy - half) * _map.TileSize, _brush * _map.TileSize, _brush * _map.TileSize, 2f * px, c);
        }
        else if (_tool == Tool.Object && CurrentTemplate() != null)
        {
            (float x, float y) = MouseWorld();
            MapObject ghost = new MapObject { Template = _templateNames[_tplIdx], X = x, Y = y, Rotation = _ghostRot, Flip = KeyboardState.IsKeyDown(Keys.LeftShift) };
            DrawObject(b, ghost, 0.55f);
            b.Texture(0);
            DrawColliders(b, ghost, new Color4(0.3f, 1f, 0.4f, 0.95f));
        }
        else if (_tool == Tool.Spawn)
        {
            (float x, float y) = MouseWorld();
            b.CircleOutline(x, y, _spawnRadius, 32, 2f * px, new Color4(1f, 0.85f, 0.2f, 0.95f));
        }
    }

    private void DrawPalette(Batch b)
    {
        b.Texture(0);
        List<PaletteItem> items = Palette();
        if (items.Count == 0) return;
        float top = float.MaxValue; foreach (PaletteItem p in items) top = Math.Min(top, p.Y);
        b.Rect(0, top - 10f, _cam.Width, _cam.Height - top + 10f, new Color4(0f, 0f, 0f, 0.5f));
        foreach (PaletteItem p in items)
        {
            bool sel = _tool == Tool.Tile ? p.Index == _tileIdx : p.Index == _tplIdx;
            if (_tool == Tool.Tile)
            {
                TileDef d = _map.TileDefs[p.Index];
                float u0, v0, u1, v1;
                if (_atlas != null && d.Sprite.Length > 0 && _atlas.TryGetUv(d.Sprite, out u0, out v0, out u1, out v1)) { b.Texture(_atlas.Tex.Id); b.Sprite(p.X, p.Y, p.W, p.H, u0, v0, u1, v1, Color4.White); b.Texture(0); }
                else b.Rect(p.X, p.Y, p.W, p.H, new Color4(((d.Color >> 16) & 255) / 255f, ((d.Color >> 8) & 255) / 255f, (d.Color & 255) / 255f, 1f));
                if (d.Blocked) b.Rect(p.X, p.Y + p.H - 6, p.W, 6, new Color4(0.9f, 0.15f, 0.15f, 0.9f));       // 차단 타일 표시
            }
            else
            {
                string name = _templateNames[p.Index];
                ObjectTemplate t = _map.Templates[name];
                b.Rect(p.X, p.Y, p.W, p.H, new Color4(0.2f, 0.2f, 0.22f, 1f));
                float u0, v0, u1, v1;
                float s = Math.Min((p.W - 8f) / Math.Max(0.01f, t.Width), (p.H - 8f) / Math.Max(0.01f, t.Height));
                float w = t.Width * s, h = t.Height * s, x = p.X + (p.W - w) * 0.5f, y = p.Y + (p.H - h) * 0.5f;
                if (_atlas != null && t.Sprite.Length > 0 && _atlas.TryGetUv(t.Sprite, out u0, out v0, out u1, out v1)) { b.Texture(_atlas.Tex.Id); b.Sprite(x, y, w, h, u0, v0, u1, v1, Color4.White); b.Texture(0); }
                else b.Rect(x, y, w, h, Hash(name, 0.9f));
            }
            b.RectOutline(p.X - 2, p.Y - 2, p.W + 4, p.H + 4, sel ? 3f : 1f, sel ? new Color4(1f, 0.9f, 0.2f, 1f) : new Color4(1f, 1f, 1f, 0.3f));
        }
    }
}
