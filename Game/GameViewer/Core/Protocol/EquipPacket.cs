//***************************************************************************
// EquipPacket.cs : 장비 현황 패킷(2077). 서버의 GameCommon/ZoneCommon/EquipPackets.cs 와 같은 레이아웃이다.
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>내 장비 현황(Zone -> Client, 2077). 입장 때와 지급/장착/해제 때 온다. [헤더 4][입은 단계 u8 x 5][pad 3][갖고 있는 단계 비트 u8 x 5][pad 3]</summary>
    public sealed class ZcEquipNotify
    {
        public const ushort Type = 2077;
        public const int Size = 20;
        public const int Slots = 5;
        public readonly byte[] Worn = new byte[Slots];         // 부위별 입은 단계(0 = 비어 있음)
        public readonly byte[] Owned = new byte[Slots];        // 부위별 갖고 있는 단계(비트 1 << 단계)

        public static ZcEquipNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcEquipNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcEquipNotify p = new ZcEquipNotify();
            for (int i = 0; i < Slots; ++i) p.Worn[i] = r.U8();
            r.U8(); r.U16();
            for (int i = 0; i < Slots; ++i) p.Owned[i] = r.U8();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            for (int i = 0; i < Slots; ++i) w.U8(Worn[i]);
            w.U8(0); w.U16(0);
            for (int i = 0; i < Slots; ++i) w.U8(Owned[i]);
            w.U8(0); w.U16(0);
            return w.Finish();
        }
    }
}
