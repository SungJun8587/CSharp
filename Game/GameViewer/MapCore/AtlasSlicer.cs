// AtlasSlicer.cs : 스프라이트 시트 그림에서 개별 스프라이트의 상자를 자동으로 찾아 Atlas.json 을 만든다.
// 투명하지 않은(또는 배경색과 다른) 픽셀을 8방향으로 이어 붙인 덩어리마다 상자 하나. gap 이 0보다 크면 그만큼 떨어진 덩어리도 하나로 합친다
// (나무 줄기와 수관처럼 떨어진 조각이 한 스프라이트일 때). 읽는 순서(위에서 아래, 같은 줄은 왼쪽에서 오른쪽)로 번호를 매긴다.
// 이미지 파일을 읽는 일은 호출하는 쪽이 하고 여기는 픽셀 배열만 다루므로 GL/이미지 라이브러리 없이 시험할 수 있다.
using System;
using System.Collections.Generic;

namespace Game.MapCore;

public static class AtlasSlicer
{
    /// <summary>알파가 threshold 보다 큰 픽셀이 내용이다(ARGB).</summary>
    public static bool[] MaskFromAlpha(int[] argb, int alphaThreshold)
    {
        bool[] m = new bool[argb.Length];
        for (int i = 0; i < argb.Length; ++i) m[i] = ((argb[i] >> 24) & 255) > alphaThreshold;
        return m;
    }

    /// <summary>배경색과 채널마다 tolerance 이상 다른 픽셀이 내용이다(배경이 불투명한 시트용). 투명한 픽셀은 내용이 아니다.</summary>
    public static bool[] MaskFromBackground(int[] argb, int background, int tolerance)
    {
        bool[] m = new bool[argb.Length];
        int br = (background >> 16) & 255, bg = (background >> 8) & 255, bb = background & 255;
        for (int i = 0; i < argb.Length; ++i)
        {
            int c = argb[i];
            if (((c >> 24) & 255) <= 16) continue;
            m[i] = Math.Abs(((c >> 16) & 255) - br) > tolerance || Math.Abs(((c >> 8) & 255) - bg) > tolerance || Math.Abs((c & 255) - bb) > tolerance;
        }
        return m;
    }

    /// <summary>가로세로로 gap 만큼 부풀린 마스크(떨어진 조각을 한 덩어리로 묶는 데만 쓴다).</summary>
    private static bool[] Dilate(bool[] mask, int w, int h, int gap)
    {
        if (gap <= 0) return mask;
        bool[] horizontal = new bool[mask.Length];
        for (int y = 0; y < h; ++y)
        {
            int last = int.MinValue;
            for (int x = 0; x < w; ++x) { if (mask[y * w + x]) last = x; if (last != int.MinValue && x - last <= gap) horizontal[y * w + x] = true; }
            last = int.MinValue;
            for (int x = w - 1; x >= 0; --x) { if (mask[y * w + x]) last = x; if (last != int.MinValue && last - x <= gap) horizontal[y * w + x] = true; }
        }
        bool[] result = new bool[mask.Length];
        for (int x = 0; x < w; ++x)
        {
            int last = int.MinValue;
            for (int y = 0; y < h; ++y) { if (horizontal[y * w + x]) last = y; if (last != int.MinValue && y - last <= gap) result[y * w + x] = true; }
            last = int.MinValue;
            for (int y = h - 1; y >= 0; --y) { if (horizontal[y * w + x]) last = y; if (last != int.MinValue && last - y <= gap) result[y * w + x] = true; }
        }
        return result;
    }

    /// <summary>
    /// 마스크에서 덩어리의 상자를 찾는다. 상자는 원래 내용 픽셀만 감싼다(부풀린 부분은 넣지 않는다).
    /// minPixels 보다 내용 픽셀이 적은 덩어리(먼지)는 버린다.
    /// </summary>
    public static List<AtlasRect> Slice(bool[] mask, int w, int h, int gap = 0, int minPixels = 16)
    {
        List<AtlasRect> rects = new List<AtlasRect>();
        if (w <= 0 || h <= 0 || mask.Length != w * h) return rects;
        bool[] grown = Dilate(mask, w, h, gap);
        int[] label = new int[w * h];
        Stack<int> stack = new Stack<int>();
        int next = 0;
        List<(int X0, int Y0, int X1, int Y1, int Count)> boxes = new List<(int, int, int, int, int)>();
        for (int start = 0; start < label.Length; ++start)
        {
            if (!grown[start] || label[start] != 0) continue;
            ++next;
            int minX = w, minY = h, maxX = -1, maxY = -1, count = 0;
            stack.Push(start); label[start] = next;
            while (stack.Count > 0)
            {
                int p = stack.Pop(); int px = p % w, py = p / w;
                if (mask[p]) { ++count; if (px < minX) minX = px; if (px > maxX) maxX = px; if (py < minY) minY = py; if (py > maxY) maxY = py; }
                for (int dy = -1; dy <= 1; ++dy)
                    for (int dx = -1; dx <= 1; ++dx)
                    {
                        int nx = px + dx, ny = py + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int q = ny * w + nx;
                        if (grown[q] && label[q] == 0) { label[q] = next; stack.Push(q); }
                    }
            }
            if (count >= minPixels && maxX >= minX) boxes.Add((minX, minY, maxX, maxY, count));
        }
        // 읽는 순서: 위쪽 줄부터, 같은 줄은 왼쪽부터. 줄은 위에서부터 훑으며 "줄의 첫 상자와 위쪽이 상자 높이의 절반 안에 있는 것"끼리 묶는다
        // (상자끼리 직접 비교하면 어긋나게 놓인 상자들에서 순서가 일관되지 않으므로 줄의 기준 상자와만 비교한다).
        boxes.Sort((a, b) => { int c = a.Y0.CompareTo(b.Y0); return c != 0 ? c : a.X0.CompareTo(b.X0); });
        List<(int X0, int Y0, int X1, int Y1, int Count)> ordered = new List<(int, int, int, int, int)>();
        for (int i = 0; i < boxes.Count;)
        {
            int refY = boxes[i].Y0, band = Math.Max(1, (boxes[i].Y1 - boxes[i].Y0 + 1) / 2), end = i + 1;
            while (end < boxes.Count && boxes[end].Y0 - refY <= band) ++end;
            List<(int X0, int Y0, int X1, int Y1, int Count)> row = boxes.GetRange(i, end - i);
            row.Sort((a, b) => { int c = a.X0.CompareTo(b.X0); return c != 0 ? c : a.Y0.CompareTo(b.Y0); });
            ordered.AddRange(row);
            i = end;
        }
        boxes = ordered;
        foreach ((int X0, int Y0, int X1, int Y1, int Count) b in boxes) rects.Add(new AtlasRect { X = b.X0, Y = b.Y0, W = b.X1 - b.X0 + 1, H = b.Y1 - b.Y0 + 1 });
        return rects;
    }

    /// <summary>상자 목록을 prefix + 번호(001..)로 이름 붙인 Atlas 로 만든다.</summary>
    public static AtlasFile Build(string imageName, List<AtlasRect> rects, string prefix = "sprite_")
    {
        AtlasFile a = new AtlasFile { Image = imageName };
        for (int i = 0; i < rects.Count; ++i) a.Sprites[prefix + (i + 1).ToString("000", System.Globalization.CultureInfo.InvariantCulture)] = rects[i];
        return a;
    }
}
