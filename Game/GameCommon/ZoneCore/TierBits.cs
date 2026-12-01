// TierBits.cs : 장비/장신구 보유 비트 마스크(단계 t 를 가지면 비트 t 가 켜진다). 서버의 장비, 장신구, 승급이 같은 규칙을 쓰도록 한 곳에 둔다.
namespace Game.ZoneCore;

public static class TierBits
{
    public static bool Has(byte owned, uint tier) => tier < 8 && (owned & (1 << (int)tier)) != 0;

    public static byte With(byte owned, uint tier) => tier < 8 ? (byte)(owned | (1 << (int)tier)) : owned;

    /// <summary>갖고 있는 가장 높은 단계(1..maxTier). 하나도 없으면 0.</summary>
    public static int Highest(byte owned, int maxTier)
    {
        for (int t = maxTier; t >= 1; --t)
            if ((owned & (1 << t)) != 0)
                return t;
        return 0;
    }
}
