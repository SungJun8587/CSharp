// ColliderMath.cs : 템플릿의 충돌 모양을 배치된 오브젝트(위치, 배율, 회전)에 맞춰 월드 좌표의 Circle/Rect 로 바꾼다.
// 서버의 Block.json 은 축에 평행한 Rect 와 원만 있으므로 회전한 Rect 는 90도 배수면 그대로(너비/높이가 바뀜), 그 밖의 각도는 회전한 사각형을 감싸는 축 평행 Rect 로 낸다(실제보다 약간 크다).
using System;

namespace Game.MapCore;

public static class ColliderMath
{
    public static void Rotate(float x, float y, float degrees, out float rx, out float ry)
    {
        double a = degrees * Math.PI / 180.0, c = Math.Cos(a), s = Math.Sin(a);
        rx = (float)(x * c - y * s);
        ry = (float)(x * s + y * c);
    }

    /// <summary>회전이 90도의 배수(오차 0.01도)인가.</summary>
    public static bool IsQuarterTurn(float degrees)
    {
        double q = degrees / 90.0;
        return Math.Abs(q - Math.Round(q)) * 90.0 < 0.01;
    }

    public static BlockOut Place(Collider c, MapObject o)
    {
        float s = o.Scale;
        if (c.Type == Collider.Circle)
        {
            Rotate(c.X * s, c.Y * s, o.Rotation, out float cx, out float cy);
            return new BlockOut { Type = Collider.Circle, X = Math.Round(o.X + cx, 4), Y = Math.Round(o.Y + cy, 4), R = Math.Round(c.R * s, 4) };
        }
        float[] px = new float[4], py = new float[4];
        float[,] corner = { { c.X, c.Y }, { c.X + c.W, c.Y }, { c.X + c.W, c.Y + c.H }, { c.X, c.Y + c.H } };
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < 4; ++i)
        {
            Rotate(corner[i, 0] * s, corner[i, 1] * s, o.Rotation, out px[i], out py[i]);
            minX = Math.Min(minX, px[i]); maxX = Math.Max(maxX, px[i]); minY = Math.Min(minY, py[i]); maxY = Math.Max(maxY, py[i]);
        }
        return new BlockOut { Type = Collider.Rect, X = Math.Round(o.X + minX, 4), Y = Math.Round(o.Y + minY, 4), W = Math.Round(maxX - minX, 4), H = Math.Round(maxY - minY, 4) };
    }

    /// <summary>오브젝트 그림(회전 포함)을 감싸는 축 평행 상자. 선택/지우기 판정과 화면 밖 걸러내기에 쓴다.</summary>
    public static bool Bounds(MapFile map, MapObject o, out float x0, out float y0, out float x1, out float y1)
    {
        x0 = y0 = x1 = y1 = 0;
        if (!map.Templates.TryGetValue(o.Template, out ObjectTemplate? t)) return false;
        float w = t.Width * o.Scale, h = t.Height * o.Scale, l = -t.PivotX * w, tp = -t.PivotY * h;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < 4; ++i)
        {
            Rotate(l + ((i == 1 || i == 2) ? w : 0f), tp + (i >= 2 ? h : 0f), o.Rotation, out float rx, out float ry);
            minX = Math.Min(minX, rx); maxX = Math.Max(maxX, rx); minY = Math.Min(minY, ry); maxY = Math.Max(maxY, ry);
        }
        x0 = o.X + minX; y0 = o.Y + minY; x1 = o.X + maxX; y1 = o.Y + maxY;
        return true;
    }
}
