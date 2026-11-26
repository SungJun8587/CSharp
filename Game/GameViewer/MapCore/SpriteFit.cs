// SpriteFit.cs : 스프라이트를 템플릿/타일에 지정할 때 쓰는 계산. 크기 맞춤과 대표색.
using System;

namespace Game.MapCore;

public static class SpriteFit
{
    /// <summary>높이를 그대로 두고 스프라이트의 가로세로 비율에 맞는 너비(월드 단위). 높이가 0 이하이면 너비를 그대로 돌려준다.</summary>
    public static float WidthForHeight(AtlasRect r, float height, float currentWidth)
    {
        if (r.W <= 0 || r.H <= 0 || !(height > 0f)) return currentWidth;
        return (float)Math.Round(height * r.W / r.H, 2);
    }

    /// <summary>스프라이트 칸의 평균 색(0xRRGGBB). 알파로 가중해서 투명한 부분은 셈에 넣지 않는다. 불투명한 픽셀이 없으면 -1.</summary>
    public static int AverageColor(int[] argb, int texW, int texH, AtlasRect r)
    {
        long sr = 0, sg = 0, sb = 0, sa = 0;
        for (int y = Math.Max(0, r.Y); y < Math.Min(texH, r.Y + r.H); ++y)
            for (int x = Math.Max(0, r.X); x < Math.Min(texW, r.X + r.W); ++x)
            {
                int c = argb[y * texW + x], a = (c >> 24) & 255;
                if (a == 0) continue;
                sr += ((c >> 16) & 255) * a; sg += ((c >> 8) & 255) * a; sb += (c & 255) * a; sa += a;
            }
        if (sa == 0) return -1;
        return (int)(sr / sa) << 16 | (int)(sg / sa) << 8 | (int)(sb / sa);
    }
}
