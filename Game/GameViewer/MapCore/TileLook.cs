// TileLook.cs : 타일이 보이는 모양을 정하는 공용 함수. 에디터(GL)와 뷰어(굽기)가 같은 값을 써야 같은 맵이 같게 보인다.
using System;

namespace Game.MapCore;

public static class TileLook
{
    /// <summary>경계 번짐이 칸 안으로 들어오는 깊이(칸 크기의 비율).</summary>
    public const float BlendDepth = 0.55f;
    /// <summary>모서리 번짐 깊이는 변 번짐 깊이의 이 비율이다(에디터 GL 과 뷰어 굽기가 같이 쓴다).</summary>
    public const float CornerDepth = 0.9f;

    /// <summary>칸마다 아주 조금 다른 밝기(0.94..1.06)를 줘서 같은 타일이 이어질 때 판판해 보이지 않게 한다. 같은 칸은 늘 같은 값이다.</summary>
    public static float Noise(int x, int y)
    {
        uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663);
        h ^= h >> 13; h *= 1274126177u; h ^= h >> 16;
        return 0.94f + (h & 255) / 255f * 0.12f;
    }

    /// <summary>격자 점(lx, ly)의 번짐 깊이 배율(0.6..1.25). 점마다 정해서 이웃 칸이 같은 점을 공유하므로 경계가 끊기지 않고 자연스럽게 흔들린다.</summary>
    public static float Wobble(int lx, int ly)
    {
        uint h = (uint)(lx * 668265263) ^ (uint)(ly * 374761393);
        h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
        return 0.6f + (h & 255) / 255f * 0.65f;
    }
}
