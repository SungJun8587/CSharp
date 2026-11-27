//***************************************************************************
// EquipPacket.cs : 장비 패킷(2077~2080: 현황, 장착 요청/결과, 처치 보상 획득). 서버의 GameCommon/ZoneCommon/EquipPackets.cs 와 같은 레이아웃이다.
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

    /// <summary>서버 EquipWearResult 와 같은 값(와이어 계약).</summary>
    public enum EquipWearResult : byte { Ok = 0, Unknown = 1, NotOwned = 2, Dead = 3, AlreadyWorn = 4 }

    /// <summary>갖고 있는 장비 장착 요청(Client -> Zone, 2078). [헤더 4][slot u8][tier u8][pad 2]</summary>
    public static class ZcEquipWearReq
    {
        public const ushort Type = 2078;
        public const int Size = 8;
        public static byte[] ToBytes(byte slot, byte tier) { PacketWriter w = new PacketWriter(Type, Size); w.U8(slot); w.U8(tier); w.U16(0); return w.Finish(); }
    }

    /// <summary>장비 장착 결과(Zone -> Client, 2079). 성공하면 ZcEquipNotify 가 따로 온다. [헤더 4][result u8][slot u8][tier u8][pad 1]</summary>
    public sealed class ZcEquipWearRes
    {
        public const ushort Type = 2079;
        public const int Size = 8;
        public byte Result, Slot, Tier;

        public static ZcEquipWearRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcEquipWearRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcEquipWearRes p = new ZcEquipWearRes();
            p.Result = r.U8(); p.Slot = r.U8(); p.Tier = r.U8();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Result); w.U8(Slot); w.U8(Tier); w.U8(0); return w.Finish(); }

        public static string Text(byte result)
        {
            switch (result)
            {
                case (byte)EquipWearResult.Ok: return "";
                case (byte)EquipWearResult.Unknown: return "입을 수 없는 장비입니다";
                case (byte)EquipWearResult.NotOwned: return "갖고 있지 않은 장비입니다";
                case (byte)EquipWearResult.Dead: return "사망 중에는 장비를 바꿀 수 없습니다";
                case (byte)EquipWearResult.AlreadyWorn: return "이미 입고 있는 장비입니다";
                default: return "처리하지 못했습니다(" + result + ")";
            }
        }
    }

    /// <summary>처치 보상으로 장비를 얻었다(Zone -> Client, 2080). 장비 현황(ZcEquipNotify)이 먼저 온다. [헤더 4][slot u8][tier u8][pad 2]</summary>
    public sealed class ZcEquipGainNotify
    {
        public const ushort Type = 2080;
        public const int Size = 8;
        public byte Slot, Tier;

        public static ZcEquipGainNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcEquipGainNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcEquipGainNotify p = new ZcEquipGainNotify();
            p.Slot = r.U8(); p.Tier = r.U8();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Slot); w.U8(Tier); w.U16(0); return w.Finish(); }
    }
}
