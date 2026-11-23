//***************************************************************************
// CombatPowerPacket.cs : 내 전투력 통지 패킷. 서버의 CombatPowerPackets.cs 와 같은 레이아웃이다(번호 2043).
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>내 전투력(Zone -> Client, 2043). 입장 때와 레벨 업/스킬 획득으로 값이 바뀔 때 온다. [헤더 4][combatPower u32]</summary>
    public sealed class ZcCombatPowerNotify
    {
        public const ushort Type = 2043;
        public const int Size = 8;

        public uint CombatPower;

        public static ZcCombatPowerNotify Parse(byte[] d)
        {
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            return new ZcCombatPowerNotify { CombatPower = r.U32() };
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U32(CombatPower);
            return w.Finish();
        }
    }
}
