// TileBlend.cs : 타일 경계 블렌딩 계획. 칸마다 "어느 변/모서리로 어느 이웃 타일이 번져 들어오는가"를 정한다.
// 규칙: 이웃 타일의 Priority 가 이 칸보다 높고(같으면 번지지 않는다) 이웃의 Blend 가 켜져 있으면 번진다.
// 모서리는 대각선 이웃만 다르고 그 모서리에 닿은 두 변의 이웃이 둘 다 그 타일이 아닐 때만 넣는다(변 번짐이 이미 덮는 곳은 빼서 겹쳐 진해지지 않게).
// 그림은 렌더러가 한다 — 여기서는 어디에 무엇을 그릴지만 정하므로 GL 없이 시험할 수 있다.
using System;
using System.Collections.Generic;

namespace Game.MapCore;

public struct BlendEdge
{
    /// <summary>번져 들어오는 쪽: 0 위(N), 1 오른쪽(E), 2 아래(S), 3 왼쪽(W).</summary>
    public int Side;
    public ushort Tile;
}

public struct BlendCorner
{
    /// <summary>모서리: 0 왼쪽 위(NW), 1 오른쪽 위(NE), 2 오른쪽 아래(SE), 3 왼쪽 아래(SW).</summary>
    public int Corner;
    public ushort Tile;
}

public static class TileBlend
{
    private static readonly int[] Dx = { 0, 1, 0, -1 }, Dy = { -1, 0, 1, 0 };
    private static readonly int[] Cx = { -1, 1, 1, -1 }, Cy = { -1, -1, 1, 1 };

    private static bool Bleeds(MapFile map, TileDef? mine, ushort neighbor)
    {
        TileDef? n = map.FindTileDef(neighbor);
        if (n == null || !n.Blend) return false;
        int myPriority = mine != null ? mine.Priority : int.MinValue;
        return n.Priority > myPriority;
    }

    /// <summary>한 칸의 번짐을 edges / corners 에 채운다(먼저 비운다). 맵 밖 이웃은 번지지 않는다.</summary>
    public static void Compute(MapFile map, int x, int y, List<BlendEdge> edges, List<BlendCorner> corners)
    {
        edges.Clear(); corners.Clear();
        if (!map.InBounds(x, y)) return;
        ushort me = map.Tiles[y * map.Width + x];
        TileDef? mine = map.FindTileDef(me);
        Span<ushort> side = stackalloc ushort[4]; Span<bool> has = stackalloc bool[4];
        for (int s = 0; s < 4; ++s)
        {
            int nx = x + Dx[s], ny = y + Dy[s];
            if (!map.InBounds(nx, ny)) continue;
            side[s] = map.Tiles[ny * map.Width + nx]; has[s] = true;
            if (side[s] != me && Bleeds(map, mine, side[s])) edges.Add(new BlendEdge { Side = s, Tile = side[s] });
        }
        for (int c = 0; c < 4; ++c)
        {
            int nx = x + Cx[c], ny = y + Cy[c];
            if (!map.InBounds(nx, ny)) continue;
            ushort d = map.Tiles[ny * map.Width + nx];
            if (d == me || !Bleeds(map, mine, d)) continue;
            int a = c, b = (c + 3) % 4;                      // 이 모서리에 닿은 두 변: 위/오른쪽 ... 모서리 c 는 변 c 와 변 c-1 사이
            if ((has[a] && side[a] == d) || (has[b] && side[b] == d)) continue;
            corners.Add(new BlendCorner { Corner = c, Tile = d });
        }
    }
}
