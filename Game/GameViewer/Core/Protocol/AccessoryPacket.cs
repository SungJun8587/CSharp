//***************************************************************************
// AccessoryPacket.cs : 장신구 패킷(2081~2084: 현황, 장착 요청/결과, 처치 보상 획득). 서버의 GameCommon/ZoneCommon/AccessoryPackets.cs 와 같은 레이아웃이다.
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>내 장신구 현황(Zone -> Client, 2081). 입장 때와 획득/장착 때 온다. [헤더 4][낀 종류 u8][낀 단계 u8, 0 = 안 낌][pad 2][종류별 갖고 있는 단계 비트 u8 x 6][pad 2]</summary>
    public sealed class ZcAccessoryNotify
    {
        public const ushort Type = 2081;
        public const int Size = 16;
        public const int Kinds = 6;
        public byte Kind, Tier;
        public readonly byte[] Owned = new byte[Kinds];        // 종류별 갖고 있는 단계(비트 1 << 단계)

        public static ZcAccessoryNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcAccessoryNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcAccessoryNotify p = new ZcAccessoryNotify();
            p.Kind = r.U8(); p.Tier = r.U8(); r.U16();
            for (int i = 0; i < Kinds; ++i) p.Owned[i] = r.U8();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8(Kind); w.U8(Tier); w.U16(0);
            for (int i = 0; i < Kinds; ++i) w.U8(Owned[i]);
            w.U16(0);
            return w.Finish();
        }
    }

    /// <summary>서버 AccessoryWearResult 와 같은 값(와이어 계약).</summary>
    public enum AccessoryWearResult : byte { Ok = 0, Unknown = 1, NotOwned = 2, Dead = 3, AlreadyWorn = 4, InCombat = 5 }

    /// <summary>갖고 있는 장신구 장착 요청(Client -> Zone, 2082). [헤더 4][kind u8][tier u8][pad 2]</summary>
    public static class ZcAccessoryWearReq
    {
        public const ushort Type = 2082;
        public const int Size = 8;
        public static byte[] ToBytes(byte kind, byte tier) { PacketWriter w = new PacketWriter(Type, Size); w.U8(kind); w.U8(tier); w.U16(0); return w.Finish(); }
    }

    /// <summary>장신구 장착 결과(Zone -> Client, 2083). 성공하면 ZcAccessoryNotify 가 따로 온다. [헤더 4][result u8][kind u8][tier u8][pad 1]</summary>
    public sealed class ZcAccessoryWearRes
    {
        public const ushort Type = 2083;
        public const int Size = 8;
        public byte Result, Kind, Tier;

        public static ZcAccessoryWearRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcAccessoryWearRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcAccessoryWearRes p = new ZcAccessoryWearRes();
            p.Result = r.U8(); p.Kind = r.U8(); p.Tier = r.U8();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Result); w.U8(Kind); w.U8(Tier); w.U8(0); return w.Finish(); }

        public static string Text(byte result)
        {
            switch (result)
            {
                case (byte)AccessoryWearResult.Ok: return "";
                case (byte)AccessoryWearResult.Unknown: return "낄 수 없는 장신구입니다";
                case (byte)AccessoryWearResult.NotOwned: return "갖고 있지 않은 장신구입니다";
                case (byte)AccessoryWearResult.Dead: return "사망 중에는 장신구를 바꿀 수 없습니다";
                case (byte)AccessoryWearResult.AlreadyWorn: return "이미 끼고 있는 장신구입니다";
                case (byte)AccessoryWearResult.InCombat: return "전투 중에는 장신구를 바꿀 수 없습니다";
                default: return "처리하지 못했습니다(" + result + ")";
            }
        }
    }

    /// <summary>처치 보상으로 장신구를 얻었다(Zone -> Client, 2084). 장신구 현황(ZcAccessoryNotify)이 먼저 온다. [헤더 4][kind u8][tier u8][pad 2]</summary>
    public sealed class ZcAccessoryGainNotify
    {
        public const ushort Type = 2084;
        public const int Size = 8;
        public byte Kind, Tier;

        public static ZcAccessoryGainNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcAccessoryGainNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcAccessoryGainNotify p = new ZcAccessoryGainNotify();
            p.Kind = r.U8(); p.Tier = r.U8();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Kind); w.U8(Tier); w.U16(0); return w.Finish(); }
    }
}
