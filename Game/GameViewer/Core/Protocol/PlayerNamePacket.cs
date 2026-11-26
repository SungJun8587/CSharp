//***************************************************************************
// PlayerNamePacket.cs : 플레이어 이름(닉네임) 통지. 서버의 PlayerNamePackets.cs 와 같은 레이아웃이다(번호 2055).
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>플레이어 엔티티의 이름(Zone -> Client, 2055). 그 플레이어의 스폰 통지 바로 뒤에 온다. [헤더 4][entityId u64][name 32][rank u8][pad 3]</summary>
    public sealed class ZcPlayerNameNotify
    {
        public const ushort Type = 2055;
        public const int NameBytes = AccountLimits.NameBytes;
        public const int Size = 12 + NameBytes + 4;
        public ulong EntityId;
        public string Name = "";
        public byte Rank;                       // 계급 번호(0 = 훈련병)

        public static ZcPlayerNameNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcPlayerNameNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcPlayerNameNotify p = new ZcPlayerNameNotify();
            p.EntityId = r.U64();
            p.Name = r.Str(NameBytes);
            p.Rank = r.U8();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U64(EntityId); w.Str(Name, NameBytes); w.U8(Rank); w.U8(0); w.U16(0); return w.Finish(); }
    }
}
