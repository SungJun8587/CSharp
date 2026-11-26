// ChunkRenderer.cs : 지면 타일을 32x32 칸 덩어리(청크)로 묶어 한 번에 그린다. 덩어리는 처음 보일 때 만들고, 타일이 바뀌면 그 덩어리만 다시 만든다.
using System;
using System.Collections.Generic;
using Game.MapCore;
using OpenTK.Graphics.OpenGL4;

namespace Game.MapEditor;

public sealed class ChunkRenderer : IDisposable
{
    public const int Size = 32;
    private const int QuadsPerChunk = Size * Size;
    private const int MaxQuadsPerCell = 9;                 // 바닥 1 + 변 번짐 4 + 모서리 번짐 4
    private const int MaxQuads = QuadsPerChunk * MaxQuadsPerCell;

    private sealed class Chunk
    {
        public int Vao, Vbo, Quads;
        public bool Dirty = true;
    }

    private readonly Dictionary<int, Chunk> _chunks = new Dictionary<int, Chunk>();
    private readonly int _ebo;
    private readonly float[] _scratch = new float[MaxQuads * 4 * Batch.FloatsPerVertex];
    private readonly Dictionary<ushort, TileDef> _defs = new Dictionary<ushort, TileDef>();

    public ChunkRenderer()
    {
        uint[] idx = new uint[MaxQuads * 6];
        for (int i = 0; i < MaxQuads; ++i)
        {
            uint b = (uint)(i * 4);
            idx[i * 6] = b; idx[i * 6 + 1] = b + 1; idx[i * 6 + 2] = b + 2; idx[i * 6 + 3] = b; idx[i * 6 + 4] = b + 2; idx[i * 6 + 5] = b + 3;
        }
        _ebo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
        GL.BufferData(BufferTarget.ElementArrayBuffer, idx.Length * sizeof(uint), idx, BufferUsageHint.StaticDraw);
    }

    private static int Key(int chunkX, int chunkY) { return chunkY * 4096 + chunkX; }

    public void MarkDirty(int cellX, int cellY)
    {
        // 경계 번짐은 이웃 칸을 보므로 청크 가장자리 칸이 바뀌면 옆 청크도 다시 만든다.
        for (int dy = -1; dy <= 1; ++dy)
            for (int dx = -1; dx <= 1; ++dx)
            {
                int nx = cellX + dx, ny = cellY + dy;
                if (nx < 0 || ny < 0) continue;
                if (_chunks.TryGetValue(Key(nx / Size, ny / Size), out Chunk? c)) c.Dirty = true;
            }
    }

    /// <summary>타일 종류 목록이나 맵이 통째로 바뀐 뒤(불러오기 등) 모든 덩어리를 다시 만들게 한다.</summary>
    public void MarkAllDirty() { foreach (Chunk c in _chunks.Values) c.Dirty = true; }



    private static readonly int[] SideDx = { 0, 1, 0, -1 }, SideDy = { -1, 0, 1, 0 };
    private static readonly int[] CornerDx = { -1, 1, 1, -1 }, CornerDy = { -1, -1, 1, 1 };
    private readonly List<BlendEdge> _edges = new List<BlendEdge>();
    private readonly List<BlendCorner> _corners = new List<BlendCorner>();

    /// <summary>한 정점을 쓴다. 텍스처 좌표는 칸 안의 위치 비율로 정해서(스프라이트가 칸 전체에 펼쳐진다) 번짐이 이웃 칸의 그림과 이어진다.</summary>
    private void Vtx(ref int o, float px, float py, float cellX, float cellY, float cell, bool tex, float u0, float v0, float u1, float v1, float k, TileDef? d, float alpha)
    {
        float u = -1f, v = -1f, r = 0.3f, g = 0.3f, b = 0.3f;
        if (d != null)
        {
            if (tex) { u = u0 + (px - cellX) / cell * (u1 - u0); v = v0 + (py - cellY) / cell * (v1 - v0); r = g = b = k; }
            else { r = ((d.Color >> 16) & 255) / 255f * k; g = ((d.Color >> 8) & 255) / 255f * k; b = (d.Color & 255) / 255f * k; }
        }
        _scratch[o++] = px; _scratch[o++] = py; _scratch[o++] = u; _scratch[o++] = v; _scratch[o++] = r; _scratch[o++] = g; _scratch[o++] = b; _scratch[o++] = alpha;
    }

    private void Build(Chunk c, MapFile map, AtlasInfo? atlas, int chunkX, int chunkY)
    {
        _defs.Clear();
        foreach (TileDef d in map.TileDefs) _defs[d.Id] = d;
        int n = 0, o = 0;
        int x0 = chunkX * Size, y0 = chunkY * Size;
        float s = map.TileSize, depth = s * TileLook.BlendDepth;
        for (int y = y0; y < Math.Min(y0 + Size, map.Height); ++y)
        {
            for (int x = x0; x < Math.Min(x0 + Size, map.Width); ++x)
            {
                float wx = x * s, wy = y * s;
                _defs.TryGetValue(map.Tiles[y * map.Width + x], out TileDef? d);
                bool tex = false; float u0 = 0, v0 = 0, u1 = 0, v1 = 0;
                if (d != null && atlas != null && d.Sprite.Length > 0) tex = atlas.TryGetUv(d.Sprite, out u0, out v0, out u1, out v1);
                float k = TileLook.Noise(x, y);
                Vtx(ref o, wx, wy, wx, wy, s, tex, u0, v0, u1, v1, k, d, 1f);
                Vtx(ref o, wx + s, wy, wx, wy, s, tex, u0, v0, u1, v1, k, d, 1f);
                Vtx(ref o, wx + s, wy + s, wx, wy, s, tex, u0, v0, u1, v1, k, d, 1f);
                Vtx(ref o, wx, wy + s, wx, wy, s, tex, u0, v0, u1, v1, k, d, 1f);
                ++n;

                TileBlend.Compute(map, x, y, _edges, _corners);
                foreach (BlendEdge e in _edges)
                {
                    int nx = x + SideDx[e.Side], ny = y + SideDy[e.Side];
                    _defs.TryGetValue(e.Tile, out TileDef? nd);
                    bool ntex = false; float a0 = 0, b0 = 0, a1 = 0, b1 = 0;
                    if (nd != null && atlas != null && nd.Sprite.Length > 0) ntex = atlas.TryGetUv(nd.Sprite, out a0, out b0, out a1, out b1);
                    float nk = TileLook.Noise(nx, ny);
                    // 변의 두 끝(밖)과 안쪽 두 점. 안쪽 깊이는 격자 점의 값으로 정해서 이웃 칸과 이어진다.
                    float ax, ay, bx, by, dx, dy; int ia, ja, ib, jb;
                    switch (e.Side)
                    {
                        case 0: ax = wx; ay = wy; bx = wx + s; by = wy; dx = 0; dy = 1; ia = x; ja = y; ib = x + 1; jb = y; break;
                        case 1: ax = wx + s; ay = wy; bx = wx + s; by = wy + s; dx = -1; dy = 0; ia = x + 1; ja = y; ib = x + 1; jb = y + 1; break;
                        case 2: ax = wx; ay = wy + s; bx = wx + s; by = wy + s; dx = 0; dy = -1; ia = x; ja = y + 1; ib = x + 1; jb = y + 1; break;
                        default: ax = wx; ay = wy; bx = wx; by = wy + s; dx = 1; dy = 0; ia = x; ja = y; ib = x; jb = y + 1; break;
                    }
                    float da = depth * TileLook.Wobble(ia, ja), db = depth * TileLook.Wobble(ib, jb);
                    Vtx(ref o, ax, ay, wx, wy, s, ntex, a0, b0, a1, b1, nk, nd, 1f);
                    Vtx(ref o, bx, by, wx, wy, s, ntex, a0, b0, a1, b1, nk, nd, 1f);
                    Vtx(ref o, bx + dx * db, by + dy * db, wx, wy, s, ntex, a0, b0, a1, b1, nk, nd, 0f);
                    Vtx(ref o, ax + dx * da, ay + dy * da, wx, wy, s, ntex, a0, b0, a1, b1, nk, nd, 0f);
                    ++n;
                }
                foreach (BlendCorner cn in _corners)
                {
                    int nx = x + CornerDx[cn.Corner], ny = y + CornerDy[cn.Corner];
                    _defs.TryGetValue(cn.Tile, out TileDef? nd);
                    bool ntex = false; float a0 = 0, b0 = 0, a1 = 0, b1 = 0;
                    if (nd != null && atlas != null && nd.Sprite.Length > 0) ntex = atlas.TryGetUv(nd.Sprite, out a0, out b0, out a1, out b1);
                    float nk = TileLook.Noise(nx, ny);
                    float cx = (cn.Corner == 1 || cn.Corner == 2) ? wx + s : wx, cy = (cn.Corner >= 2) ? wy + s : wy;
                    float sx = (cn.Corner == 1 || cn.Corner == 2) ? -1f : 1f, sy = (cn.Corner >= 2) ? -1f : 1f;
                    float dd = depth * TileLook.CornerDepth * TileLook.Wobble((int)Math.Round(cx / s), (int)Math.Round(cy / s));
                    Vtx(ref o, cx, cy, wx, wy, s, ntex, a0, b0, a1, b1, nk, nd, 1f);
                    Vtx(ref o, cx + sx * dd, cy, wx, wy, s, ntex, a0, b0, a1, b1, nk, nd, 0f);
                    Vtx(ref o, cx + sx * dd, cy + sy * dd, wx, wy, s, ntex, a0, b0, a1, b1, nk, nd, 0f);
                    Vtx(ref o, cx, cy + sy * dd, wx, wy, s, ntex, a0, b0, a1, b1, nk, nd, 0f);
                    ++n;
                }
            }
        }
        if (c.Vao == 0)
        {
            c.Vao = GL.GenVertexArray(); c.Vbo = GL.GenBuffer();
            GL.BindVertexArray(c.Vao);
            GL.BindBuffer(BufferTarget.ArrayBuffer, c.Vbo);
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
            Batch.Layout();
        }
        GL.BindVertexArray(c.Vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, c.Vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, Math.Max(1, n) * 4 * Batch.FloatsPerVertex * sizeof(float), _scratch, BufferUsageHint.DynamicDraw);
        c.Quads = n; c.Dirty = false;
    }

    /// <summary>카메라에 보이는 덩어리만 그린다. 셰이더 변환(월드)은 미리 정해 두어야 한다.</summary>
    public void Draw(MapFile map, AtlasInfo? atlas, Camera cam)
    {
        cam.Bounds(out float minX, out float minY, out float maxX, out float maxY);
        float cs = Size * map.TileSize;
        int cx0 = Math.Max(0, (int)MathF.Floor(minX / cs)), cx1 = Math.Min((map.Width - 1) / Size, (int)MathF.Floor(maxX / cs));
        int cy0 = Math.Max(0, (int)MathF.Floor(minY / cs)), cy1 = Math.Min((map.Height - 1) / Size, (int)MathF.Floor(maxY / cs));
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, atlas != null ? atlas.Tex.Id : 0);
        for (int cy = cy0; cy <= cy1; ++cy)
        {
            for (int cx = cx0; cx <= cx1; ++cx)
            {
                int key = Key(cx, cy);
                if (!_chunks.TryGetValue(key, out Chunk? c)) { c = new Chunk(); _chunks[key] = c; }
                if (c.Dirty) Build(c, map, atlas, cx, cy);
                if (c.Quads == 0) continue;
                GL.BindVertexArray(c.Vao);
                GL.DrawElements(PrimitiveType.Triangles, c.Quads * 6, DrawElementsType.UnsignedInt, 0);
            }
        }
    }

    public void Dispose()
    {
        foreach (Chunk c in _chunks.Values) { if (c.Vbo != 0) GL.DeleteBuffer(c.Vbo); if (c.Vao != 0) GL.DeleteVertexArray(c.Vao); }
        _chunks.Clear();
        GL.DeleteBuffer(_ebo);
    }
}

/// <summary>아틀라스 그림과 칸 목록.</summary>
public sealed class AtlasInfo
{
    public readonly Texture Tex;
    public readonly AtlasFile File;
    public AtlasInfo(Texture tex, AtlasFile file) { Tex = tex; File = file; }

    public bool TryGetUv(string name, out float u0, out float v0, out float u1, out float v1)
    {
        return File.TryGetUv(name, Tex.Width, Tex.Height, out u0, out v0, out u1, out v1);
    }

    /// <summary>Atlas.json 과 그 옆의 그림을 읽는다. 없거나 틀리면 null 과 사유(에디터는 색 표시로 계속 동작한다).</summary>
    public static AtlasInfo? Load(string jsonPath, out string error)
    {
        AtlasFile? f = AtlasFile.Load(jsonPath, out error);
        if (f == null) return null;
        string img = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(jsonPath)) ?? ".", f.Image);
        Texture? t = Texture.Load(img, out error);
        if (t == null) return null;
        string? bad = f.Validate(t.Width, t.Height);
        if (bad != null) { error = bad; t.Dispose(); return null; }
        return new AtlasInfo(t, f);
    }
}
