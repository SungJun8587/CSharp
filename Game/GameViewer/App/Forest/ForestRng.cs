//***************************************************************************
// ForestRng.cs : 숲 장면용 작은 xorshift 난수(시드가 같으면 같은 수열이어야 숲 배치가 실행마다 같다).
//***************************************************************************
using System;

namespace GameViewer.App.Forest
{

    /// <summary>작은 난수 생성기(xorshift32). 같은 씨앗이면 같은 수열.</summary>
    public sealed class Rng
    {
        private uint _s;
        public Rng(uint seed) { _s = seed == 0 ? 0x9E3779B9u : seed; Next(); Next(); }
        public uint Next() { unchecked { _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5; return _s; } }
        public float Float() { return (Next() & 0xFFFFFF) / 16777216f; }
        public float Range(float a, float b) { return a + (b - a) * Float(); }
        public int Int(int n) { return (int)(Next() % (uint)n); }
    }
}
