// TilePaint.cs : 타일/차단 칠하기 도형 — 선, 사각형, 타원, 채우기가 건드리는 칸을 구한다. 격자 계산만 하므로 GL 없이 시험할 수 있다.
// 돌려주는 값은 칸 번호(y * Width + x)이고 맵 안의 칸만, 중복 없이, 번호 순이다.
using System;
using System.Collections.Generic;

namespace Game.MapCore;

public static class TilePaint
{
    private static List<int> Finish(MapFile map, HashSet<int> cells)
    {
        List<int> list = new List<int>(cells);
        list.Sort();
        return list;
    }

    private static void Add(MapFile map, HashSet<int> cells, int x, int y)
    {
        if (map.InBounds(x, y)) cells.Add(y * map.Width + x);
    }

    /// <summary>(x0,y0)-(x1,y1) 를 잇는 선. thickness 칸 너비의 정사각 붓으로 긋는다(1 = 한 칸).</summary>
    public static List<int> Line(MapFile map, int x0, int y0, int x1, int y1, int thickness = 1)
    {
        HashSet<int> cells = new HashSet<int>();
        int t = Math.Max(1, thickness), half = t / 2;
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        int x = x0, y = y0;
        while (true)
        {
            for (int by = 0; by < t; ++by) for (int bx = 0; bx < t; ++bx) Add(map, cells, x - half + bx, y - half + by);
            if (x == x1 && y == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x += sx; }
            if (e2 <= dx) { err += dx; y += sy; }
        }
        return Finish(map, cells);
    }

    /// <summary>두 모서리(양 끝 칸 포함)로 정한 사각형. filled 가 false 면 테두리 한 칸 두께.</summary>
    public static List<int> Rect(MapFile map, int x0, int y0, int x1, int y1, bool filled)
    {
        HashSet<int> cells = new HashSet<int>();
        int ax = Math.Min(x0, x1), bx = Math.Max(x0, x1), ay = Math.Min(y0, y1), by = Math.Max(y0, y1);
        for (int y = Math.Max(0, ay); y <= Math.Min(map.Height - 1, by); ++y)
            for (int x = Math.Max(0, ax); x <= Math.Min(map.Width - 1, bx); ++x)
                if (filled || x == ax || x == bx || y == ay || y == by) cells.Add(y * map.Width + x);
        return Finish(map, cells);
    }

    private static bool InEllipse(float px, float py, float cx, float cy, float rx, float ry)
    {
        if (rx <= 0f || ry <= 0f) return false;
        float dx = (px - cx) / rx, dy = (py - cy) / ry;
        return dx * dx + dy * dy <= 1f;
    }

    /// <summary>두 모서리 칸으로 정한 상자에 내접하는 타원. 칸 중심이 타원 안이면 칠한다. filled 가 false 면 안쪽 한 칸을 뺀 고리.</summary>
    public static List<int> Ellipse(MapFile map, int x0, int y0, int x1, int y1, bool filled)
    {
        HashSet<int> cells = new HashSet<int>();
        int ax = Math.Min(x0, x1), bx = Math.Max(x0, x1), ay = Math.Min(y0, y1), by = Math.Max(y0, y1);
        float cx = (ax + bx + 1) * 0.5f, cy = (ay + by + 1) * 0.5f, rx = (bx - ax + 1) * 0.5f, ry = (by - ay + 1) * 0.5f;
        for (int y = Math.Max(0, ay); y <= Math.Min(map.Height - 1, by); ++y)
            for (int x = Math.Max(0, ax); x <= Math.Min(map.Width - 1, bx); ++x)
            {
                float px = x + 0.5f, py = y + 0.5f;
                if (!InEllipse(px, py, cx, cy, rx, ry)) continue;
                if (filled || !InEllipse(px, py, cx, cy, rx - 1f, ry - 1f)) cells.Add(y * map.Width + x);
            }
        return Finish(map, cells);
    }

    /// <summary>(x, y) 와 같은 값이 상하좌우로 이어진 영역. blockLayer 가 true 면 칸별 차단 값(0/1)을, 아니면 타일 ID 를 본다. 칸 번호 순이다.</summary>
    public static List<int> Flood(MapFile map, int x, int y, bool blockLayer)
    {
        List<int> result = new List<int>();
        if (!map.InBounds(x, y)) return result;
        int w = map.Width, h = map.Height, start = y * w + x;
        ushort[] tiles = map.Tiles; byte[] blocked = map.Blocked;
        int want = blockLayer ? blocked[start] : tiles[start];
        bool[] seen = new bool[w * h];                       // 칸마다 새로 할당하지 않는다(큰 맵에서도 배열 둘과 스택만 쓴다)
        int[] stack = new int[256]; int top = 0;
        seen[start] = true; stack[top++] = start;
        while (top > 0)
        {
            int p = stack[--top]; int px = p % w, py = p / w;
            for (int d = 0; d < 4; ++d)
            {
                int nx = px + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = py + (d == 2 ? 1 : d == 3 ? -1 : 0);
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int q = ny * w + nx;
                if (seen[q] || (blockLayer ? blocked[q] : tiles[q]) != want) continue;
                seen[q] = true;
                if (top == stack.Length) Array.Resize(ref stack, stack.Length * 2);
                stack[top++] = q;
            }
        }
        for (int i = 0; i < seen.Length; ++i) if (seen[i]) result.Add(i);       // 번호 순
        return result;
    }
}
