//***************************************************************************
// RankPacket.cs : 계급 패킷(2068~2070). 서버의 GameCommon/ZoneCommon/RankPackets.cs 와 같은 레이아웃이다.
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>서버 RankPromoteResult 와 같은 값(와이어 계약).</summary>
    public enum RankPromoteResult : byte
    {
        Ok = 0, Unknown = 1, TooFar = 2, Dead = 3, LevelTooLow = 4, MeritTooLow = 5, MaxRank = 6,
    }

    /// <summary>내 계급과 공적치(Zone -> Client, 2068). 입장 때와 계급/공적치가 바뀔 때 온다. [헤더 4][rank u8][pad 3][merit u32]</summary>
    public sealed class ZcRankNotify
    {
        public const ushort Type = 2068;
        public const int Size = 12;
        public byte Rank;
        public uint Merit;

        public static ZcRankNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcRankNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcRankNotify p = new ZcRankNotify();
            p.Rank = r.U8(); r.U8(); r.U16(); p.Merit = r.U32();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Rank); w.U8(0); w.U16(0); w.U32(Merit); return w.Finish(); }
    }

    /// <summary>진급 신청(Client -> Zone, 2069). [헤더 4][npcId u32]</summary>
    public static class ZcRankPromoteReq
    {
        public const ushort Type = 2069;
        public const int Size = 8;
        public static byte[] ToBytes(uint npcId) { PacketWriter w = new PacketWriter(Type, Size); w.U32(npcId); return w.Finish(); }
    }

    /// <summary>진급 결과(Zone -> Client, 2070). [헤더 4][npcId u32][result u8][rank u8][pad 2]</summary>
    public sealed class ZcRankPromoteRes
    {
        public const ushort Type = 2070;
        public const int Size = 12;
        public uint NpcId;
        public byte Result, Rank;

        public static ZcRankPromoteRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcRankPromoteRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcRankPromoteRes p = new ZcRankPromoteRes();
            p.NpcId = r.U32(); p.Result = r.U8(); p.Rank = r.U8();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U32(NpcId); w.U8(Result); w.U8(Rank); w.U16(0); return w.Finish(); }

        /// <summary>결과 코드를 사람이 읽는 글로(성공이면 빈 글).</summary>
        public static string Text(byte result)
        {
            switch (result)
            {
                case (byte)RankPromoteResult.Ok: return "";
                case (byte)RankPromoteResult.Unknown: return "진급을 받을 수 없는 곳입니다";
                case (byte)RankPromoteResult.TooFar: return "너무 멀리 있습니다. 가까이 다가가세요";
                case (byte)RankPromoteResult.Dead: return "사망 중에는 진급할 수 없습니다";
                case (byte)RankPromoteResult.LevelTooLow: return "영웅 레벨이 모자랍니다";
                case (byte)RankPromoteResult.MeritTooLow: return "공적치가 모자랍니다";
                case (byte)RankPromoteResult.MaxRank: return "이미 최고 계급입니다";
                default: return "처리하지 못했습니다(" + result + ")";
            }
        }
    }
}
