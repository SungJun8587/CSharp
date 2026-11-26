// MapNoise.cs : 맵을 만드는 쪽(샘플 맵, 존 설계)이 같이 쓰는 결정적 해시와 값 잡음. 같은 입력은 항상 같은 값이다.
using System;

namespace Game.MapCore;

public static class MapNoise
{
    public static float Hash01(int x, int y, int seed)
    {
        uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(seed * 83492791);
        h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
        return (h & 0xFFFF) / 65535f;
    }

    /// <summary>격자 점 값을 이중선형으로 섞은 값 잡음(0..1). 한 점이 cell 칸.</summary>
    public static float ValueNoise(float x, float y, int cell, int seed)
    {
        float fx = x / cell, fy = y / cell;
        int ix = (int)Math.Floor(fx), iy = (int)Math.Floor(fy);
        float tx = fx - ix, ty = fy - iy;
        tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
        float a = Hash01(ix, iy, seed), b = Hash01(ix + 1, iy, seed), c = Hash01(ix, iy + 1, seed), d = Hash01(ix + 1, iy + 1, seed);
        return (a + (b - a) * tx) + ((c + (d - c) * tx) - (a + (b - a) * tx)) * ty;
    }
}
