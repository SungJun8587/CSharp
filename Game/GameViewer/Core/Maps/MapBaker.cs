//***************************************************************************
// MapBaker.cs : 맵의 지면 한 덩어리(청크)를 픽셀로 굽는다. GL/GDI 와 무관한 순수 계산이라 콘솔 테스트로 확인한다.
// 칸마다 바닥 타일(칸별 밝기 변화 포함)을 깔고, TileBlend 가 정한 대로 우선순위가 높은 이웃 타일을 변/모서리에서 안쪽으로 번지게 섞는다.
// 번지는 깊이는 TileLook.Wobble 로 격자 점마다 정하므로 이웃 칸/이웃 청크와 끊김 없이 이어지고, 에디터(GL)와 같은 모양이 나온다.
// 그림 파일에서 읽은 타일 픽셀은 호출하는 쪽(App)이 tilePixels 로 준다. 돌려주지 않으면(null) TileDef.Color 한 가지 색이다.
//***************************************************************************
using System;
using System.Collections.Generic;
using Game.MapCore;

namespace GameViewer.Core.Maps
{
    public static class MapBaker
    {
        public const int TilePx = 32, ChunkTiles = 16;
        public const int Outside = 0;                       // 맵 밖(투명)

        private static int Shade(int argb, float k)
        {
            int r = Math.Min(255, (int)(((argb >> 16) & 255) * k + 0.5f)), g = Math.Min(255, (int)(((argb >> 8) & 255) * k + 0.5f)), b = Math.Min(255, (int)((argb & 255) * k + 0.5f));
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
        }

        private static int Mix(int a, int b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            int ar = (a >> 16) & 255, ag = (a >> 8) & 255, ab = a & 255, br = (b >> 16) & 255, bg = (b >> 8) & 255, bb = b & 255;
            return unchecked((int)0xFF000000) | ((int)(ar + (br - ar) * t + 0.5f) << 16) | ((int)(ag + (bg - ag) * t + 0.5f) << 8) | (int)(ab + (bb - ab) * t + 0.5f);
        }

        private static float Lerp(float a, float b, float t) { return a + (b - a) * t; }

        private static float Smooth(float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return t * t * (3f - 2f * t);
        }

        // Remove baked sprite borders and make opposite edges converge. Work on a
        // private copy so the atlas/provider cache is never mutated.
        private static int[] Seamless(int[] source, int n)
        {
            if (n < 8) return source;
            int[] result = new int[source.Length];
            int inset = Math.Max(1, n / 16), band = Math.Max(2, n / 5);
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int sx = inset + x * (n - 1 - 2 * inset) / (n - 1);
                int sy = inset + y * (n - 1 - 2 * inset) / (n - 1);
                float wx = 0.5f * Smooth(1f - Math.Min(x, n - 1 - x) / (float)band);
                float wy = 0.5f * Smooth(1f - Math.Min(y, n - 1 - y) / (float)band);
                int a = Mix(source[sy*n+sx], source[sy*n+n-1-sx], wx);
                int b = Mix(source[(n-1-sy)*n+sx], source[(n-1-sy)*n+n-1-sx], wx);
                result[y*n+x] = Mix(a, b, wy);
            }
            return result;
        }

        /// <summary>타일 종류의 픽셀(tilePx x tilePx, ARGB). 호출한 쪽이 돌려주면 그것을, 아니면 한 가지 색을 쓴다. 결과는 bake 한 번 동안 보관한다.</summary>
        private static int[] PixelsOf(MapFile map, ushort id, int tilePx, Func<ushort, int[]> provider, Dictionary<ushort, int[]> cache)
        {
            if (cache.TryGetValue(id, out int[] px)) return px;
            px = provider != null ? provider(id) : null;
            if (px == null || px.Length != tilePx * tilePx)
            {
                TileDef d = map.FindTileDef(id);
                int color = d != null ? unchecked((int)0xFF000000) | (d.Color & 0xFFFFFF) : unchecked((int)0xFF4C4C4C);
                px = new int[tilePx * tilePx];
                for (int i = 0; i < px.Length; ++i) px[i] = color;
            }
            TileDef def = map.FindTileDef(id);
            if (def != null && def.Blend) px = Seamless(px, tilePx);
            cache[id] = px;
            return px;
        }

        /// <summary>청크 (chunkX, chunkY)(청크 단위 번호)의 픽셀을 ARGB 로 굽는다. 한 변 = chunkTiles * tilePx. 맵 밖은 Outside(투명).</summary>
        public static int[] BakeChunk(MapFile map, int chunkX, int chunkY, Func<ushort, int[]> tilePixels, int tilePx = TilePx, int chunkTiles = ChunkTiles)
        {
            int side = chunkTiles * tilePx;
            int[] outPx = new int[side * side];
            Dictionary<ushort, int[]> cache = new Dictionary<ushort, int[]>();
            List<BlendEdge> edges = new List<BlendEdge>(); List<BlendCorner> corners = new List<BlendCorner>();
            // Reuse neighbor buffers throughout this bake; only grow when needed.
            int[][] edgePx = new int[4][], cornerPx = new int[4][];
            float[] smoothX = new float[tilePx], smoothY = new float[tilePx];
            int cx0 = chunkX * chunkTiles, cy0 = chunkY * chunkTiles;
            float inv = 1f / tilePx;
            for (int ty = 0; ty < chunkTiles; ++ty)
            {
                for (int tx = 0; tx < chunkTiles; ++tx)
                {
                    int x = cx0 + tx, y = cy0 + ty;
                    if (!map.InBounds(x, y)) continue;
                    int[] basePx = PixelsOf(map, map.Tiles[y * map.Width + x], tilePx, tilePixels, cache);
                    float k00 = TileLook.Noise(x / 4, y / 4);
                    float k10 = TileLook.Noise(x / 4 + 1, y / 4);
                    float k01 = TileLook.Noise(x / 4, y / 4 + 1);
                    float k11 = TileLook.Noise(x / 4 + 1, y / 4 + 1);
                    TileDef ground = map.FindTileDef(map.Tiles[y * map.Width + x]);
                    float blendDepth = ground != null && ground.Name == "dirt"
                        ? 0.90f : Math.Min(0.95f, TileLook.BlendDepth * 1.65f);
                    TileBlend.Compute(map, x, y, edges, corners);
                    bool water = ground != null && ground.Name == "water";

                    // 이웃 타일의 픽셀(밝기는 이웃 칸의 것: 이웃 칸 안쪽과 색이 이어진다)
                    if (edgePx.Length < edges.Count) Array.Resize(ref edgePx, edges.Count);
                    for (int i = 0; i < edges.Count; ++i)
                    {

                        edgePx[i] = PixelsOf(map, edges[i].Tile, tilePx, tilePixels, cache);
                    }
                    if (cornerPx.Length < corners.Count) Array.Resize(ref cornerPx, corners.Count);
                    for (int i = 0; i < corners.Count; ++i)
                    {
                        cornerPx[i] = PixelsOf(map, corners[i].Tile, tilePx, tilePixels, cache);
                    }

                    // Shared world-grid values: compute once per tile, not per pixel.
                    float nw = TileLook.Wobble(x, y), ne = TileLook.Wobble(x + 1, y);
                    float se = TileLook.Wobble(x + 1, y + 1), sw = TileLook.Wobble(x, y + 1);
                    for (int i = 0; i < tilePx; ++i)
                    {
                        float uv = (i + 0.5f) * inv;
                        smoothX[i] = Smooth(((x % 4) + uv) * 0.25f);
                        smoothY[i] = Smooth(((y % 4) + uv) * 0.25f);
                    }
                    for (int py = 0; py < tilePx; ++py)
                    {
                        float v = (py + 0.5f) * inv;
                        int row = (ty * tilePx + py) * side + tx * tilePx;
                        for (int px = 0; px < tilePx; ++px)
                        {
                            float u = (px + 0.5f) * inv;
                            int pi = py * tilePx + px;
                            float fx = smoothX[px];
                            float fy = smoothY[py];
                            float k = 1f + 0.23f * (Lerp(Lerp(k00, k10, fx), Lerp(k01, k11, fx), fy) - 1f);
                            int col = basePx[pi];
                            float shore = 0f;
                            float ripple = water ? 0.06f * (float)Math.Sin((x + u) * 5.1 + Math.Sin((y + v) * 3.7)) : 0f;
                            for (int i = 0; i < edges.Count; ++i)
                            {
                                float dist, depth;
                                switch (edges[i].Side)
                                {
                                    case 0: dist = v; depth = Lerp(nw, ne, u); break;
                                    case 1: dist = 1f - u; depth = Lerp(ne, se, v); break;
                                    case 2: dist = 1f - v; depth = Lerp(sw, se, u); break;
                                    default: dist = u; depth = Lerp(nw, sw, v); break;
                                }
                                float a = 1f - dist / (blendDepth * depth);
                                if (water)
                                {
                                    shore = Math.Max(shore, Smooth(1f - dist / Math.Max(0.01f, 1.15f * depth)));
                                    a = 1f - dist / Math.Max(0.01f, (1.05f + ripple) * depth);
                                }
                                if (a > 0f) col = Mix(col, edgePx[i][pi], Smooth(a));
                            }
                            for (int i = 0; i < corners.Count; ++i)
                            {
                                int c = corners[i].Corner;
                                bool right = c == 1 || c == 2, down = c >= 2;
                                float ddx = right ? 1f - u : u, ddy = down ? 1f - v : v;
                                float dd = blendDepth * TileLook.CornerDepth * (down ? (right ? se : sw) : (right ? ne : nw));
                                if (ddx >= dd || ddy >= dd) continue;
                                col = Mix(col, cornerPx[i][pi], Smooth(1f - (float)Math.Sqrt(ddx * ddx + ddy * ddy) / dd));
                            }
                            if (water && shore > 0f)
                            {
                                // A restrained shallow-water tint, strongest away from the dry edge.
                                float shallow = 0.42f * shore * (1f - shore);
                                col = Mix(col, unchecked((int)0xFF70B5A5), shallow);
                            }
                            outPx[row + px] = Shade(col, k);
                        }
                    }
                }
            }
            return outPx;
        }

        /// <summary>
        /// 맵 전체를 칸당 한 픽셀로 줄인 그림(너비 Width, 높이 Height, ARGB). 칸의 바탕색(TileDef.Color)에 칸별 밝기를 곱한다.
        /// 미니맵/월드맵 바탕으로 쓴다(번짐과 타일 그림은 넣지 않아 빠르다). 그림이 있는 타일도 TileDef.Color 가 대표색이다.
        /// </summary>
        public static int[] Overview(MapFile map)
        {
            int[] px = new int[map.Width * map.Height];
            Dictionary<ushort, int> colors = new Dictionary<ushort, int>();
            for (int y = 0; y < map.Height; ++y)
                for (int x = 0; x < map.Width; ++x)
                {
                    ushort id = map.Tiles[y * map.Width + x];
                    int c;
                    if (!colors.TryGetValue(id, out c)) { TileDef d = map.FindTileDef(id); c = d != null ? unchecked((int)0xFF000000) | (d.Color & 0xFFFFFF) : unchecked((int)0xFF4C4C4C); colors[id] = c; }
                    px[y * map.Width + x] = Shade(c, TileLook.Noise(x, y));
                }
            return px;
        }

        /// <summary>청크 번호 범위(맵 전체).</summary>
        public static void ChunkCount(MapFile map, int chunkTiles, out int cx, out int cy)
        {
            cx = (map.Width + chunkTiles - 1) / chunkTiles; cy = (map.Height + chunkTiles - 1) / chunkTiles;
        }
    }
}
