// ZoneRandom.cs : 존 규칙에서 쓰는 난수 도우미.
using System;

namespace Game.ZoneCore;

internal static class ZoneRandom
{
    /// <summary>원 안에서 균등하게 분포한 무작위 지점을 고른다(반경 sqrt 보정). 반경이 0 이하이면 중심 그대로이며 난수를 소비하지 않는다.</summary>
    public static Vec2 PointInDisc(Random rng, Vec2 center, float radius)
    {
        if (!(radius > 0.0f))
            return center;

        const double TwoPi = 6.283185307179586;
        double r = (double)radius * Math.Sqrt(rng.NextDouble());
        double theta = TwoPi * rng.NextDouble();

        return new Vec2
        {
            X = center.X + (float)(r * Math.Cos(theta)),
            Y = center.Y + (float)(r * Math.Sin(theta)),
        };
    }
}
