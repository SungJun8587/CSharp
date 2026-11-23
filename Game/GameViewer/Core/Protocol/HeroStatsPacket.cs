//***************************************************************************
// HeroStatsPacket.cs : 내 영웅의 능력치 통지 패킷. 서버의 HeroStatsPackets.cs 와 같은 레이아웃이다(번호 2044).
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>
    /// 내 영웅의 능력치(Zone -> Client, 2044). 레벨 배율이 적용된 기본 능력치이며 상태 효과(버프/디버프)는 들어 있지 않다.
    /// [헤더 4][maxHp i32][maxMp i32][attack i32][defense i32][hpRegen i32][mpRegen i32][attackIntervalMs u32][attackRange f32][speed f32]
    /// </summary>
    public sealed class ZcHeroStatsNotify
    {
        public const ushort Type = 2044;
        public const int Size = 40;

        public int MaxHp, MaxMp, Attack, Defense, HpRegen, MpRegen;
        public uint AttackIntervalMs;
        public float AttackRange, Speed;

        public static ZcHeroStatsNotify Parse(byte[] d)
        {
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcHeroStatsNotify p = new ZcHeroStatsNotify();
            p.MaxHp = r.I32(); p.MaxMp = r.I32(); p.Attack = r.I32(); p.Defense = r.I32(); p.HpRegen = r.I32(); p.MpRegen = r.I32();
            p.AttackIntervalMs = r.U32(); p.AttackRange = r.F32(); p.Speed = r.F32();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U32((uint)MaxHp); w.U32((uint)MaxMp); w.U32((uint)Attack); w.U32((uint)Defense); w.U32((uint)HpRegen); w.U32((uint)MpRegen);
            w.U32(AttackIntervalMs); w.F32(AttackRange); w.F32(Speed);
            return w.Finish();
        }
    }
}
