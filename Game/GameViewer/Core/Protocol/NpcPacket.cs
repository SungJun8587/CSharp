//***************************************************************************
// NpcPacket.cs : NPC 선물 받기 패킷(2066~2067). 서버의 GameCommon/ZoneCommon/NpcPackets.cs 와 같은 레이아웃이다.
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>서버 NpcGiftResult 와 같은 값(와이어 계약).</summary>
    public enum NpcGiftResult : byte
    {
        Ok = 0, Unknown = 1, TooFar = 2, Dead = 3, LevelTooLow = 4, AlreadyOwned = 5,
    }

    /// <summary>NPC 선물 받기 요청(Client -> Zone, 2066). [헤더 4][npcId u32]</summary>
    public static class ZcNpcGiftReq
    {
        public const ushort Type = 2066;
        public const int Size = 8;
        public static byte[] ToBytes(uint npcId) { PacketWriter w = new PacketWriter(Type, Size); w.U32(npcId); return w.Finish(); }
    }

    /// <summary>선물 받기 결과(Zone -> Client, 2067). [헤더 4][npcId u32][result u8][tier u8][pad 2]</summary>
    public sealed class ZcNpcGiftRes
    {
        public const ushort Type = 2067;
        public const int Size = 12;
        public uint NpcId;
        public byte Result, Tier;

        public static ZcNpcGiftRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcNpcGiftRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcNpcGiftRes p = new ZcNpcGiftRes();
            p.NpcId = r.U32(); p.Result = r.U8(); p.Tier = r.U8();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U32(NpcId); w.U8(Result); w.U8(Tier); w.U16(0); return w.Finish(); }

        /// <summary>결과 코드를 사람이 읽는 글로(성공이면 빈 글).</summary>
        public static string Text(byte result)
        {
            switch (result)
            {
                case (byte)NpcGiftResult.Ok: return "";
                case (byte)NpcGiftResult.Unknown: return "받을 수 없는 선물입니다";
                case (byte)NpcGiftResult.TooFar: return "너무 멀리 있습니다. 가까이 다가가세요";
                case (byte)NpcGiftResult.Dead: return "사망 중에는 받을 수 없습니다";
                case (byte)NpcGiftResult.LevelTooLow: return "영웅 레벨이 모자랍니다";
                case (byte)NpcGiftResult.AlreadyOwned: return "이미 갖고 있습니다";
                default: return "처리하지 못했습니다(" + result + ")";
            }
        }
    }
}
