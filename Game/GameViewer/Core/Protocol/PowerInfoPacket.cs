//***************************************************************************
// PowerInfoPacket.cs : 전투력 정보 패킷(전투력 창). 서버의 PowerInfoPackets.cs 와 같은 레이아웃이다(번호 2075~2076).
// 읽기 전용이고 관리 명령이 아니라 서버 설정과 상관없이 항상 답한다.
// 응답은 지금 전투력, 출처별 전투력(단계마다 쌓은 값), 항목별 점수, 전투력이 오르는 길(큰 순서)을 담는다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    public enum PowerPathKind : byte { HeroLevel = 1, PetLevel = 2, PetEquip = 3, Rank = 4 }

    /// <summary>전투력 정보 요청(Client -> Zone, 2075). [헤더 4][pad 4]</summary>
    public static class ZcPowerInfoReq
    {
        public const ushort Type = 2075;
        public const int Size = 8;

        public static byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U32(0);
            return w.Finish();
        }
    }

    /// <summary>전투력이 오르는 길 하나. Arg: 판다 단계(PetLevel/PetEquip), 다음 계급 번호(Rank), 그 밖에는 0. Delta 는 그렇게 했을 때 오르는 전투력(양수).</summary>
    public struct PowerInfoPath
    {
        public byte Kind, Arg;
        public int Delta;
    }

    /// <summary>
    /// 전투력 정보(Zone -> Client, 2076). 실패(Result != 0)면 나머지는 0.
    /// [헤더 4][result u8][count u8][pad 2][current u32][단계별 5 x u32(기본, + 레벨, + 판다, + 장비, + 계급 = 최종. 스킬 점수는 뺀 값)]
    /// [지금 항목 6 x f64 + total u32][길 5 x (kind u8, arg u8, pad 2, delta i32)]
    /// </summary>
    public sealed class ZcPowerInfoRes
    {
        public const ushort Type = 2076;
        public const int Stages = 5, MaxPaths = 5;
        public const int Size = 12 + Stages * 4 + 52 + MaxPaths * 8;

        public byte Result;
        public uint Current;
        public readonly uint[] Stage = new uint[Stages];
        public readonly CombatSimTerms Terms = new CombatSimTerms();
        public PowerInfoPath[] Paths = new PowerInfoPath[0];

        /// <summary>출처별 전투력: 기본, 레벨, 판다, 장비, 계급, 스킬(지금 - 최종 단계). 모두 0 이상이고 합이 Current 와 같다.</summary>
        public long[] Sources()
        {
            long[] s = new long[6];
            long prev = 0;
            for (int i = 0; i < Stages; ++i) { s[i] = Math.Max(0L, (long)Stage[i] - prev); prev += s[i]; }
            s[5] = Math.Max(0L, (long)Current - prev);
            return s;
        }

        public static ZcPowerInfoRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcPowerInfoRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcPowerInfoRes v = new ZcPowerInfoRes { Result = r.U8() };
            int n = Math.Min((int)r.U8(), MaxPaths); r.U16();
            v.Current = r.U32();
            for (int i = 0; i < Stages; ++i) v.Stage[i] = r.U32();
            for (int i = 0; i < 6; ++i) v.Terms.Terms[i] = BitConverter.Int64BitsToDouble(unchecked((long)r.U64()));
            v.Terms.Total = r.U32();
            v.Paths = new PowerInfoPath[n];
            for (int i = 0; i < MaxPaths; ++i)
            {
                PowerInfoPath e = new PowerInfoPath { Kind = r.U8(), Arg = r.U8() };
                r.U16();
                e.Delta = r.I32();
                if (i < n) v.Paths[i] = e;
            }
            return v;
        }
    }
}
