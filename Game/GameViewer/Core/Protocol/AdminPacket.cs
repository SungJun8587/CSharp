//***************************************************************************
// AdminPacket.cs : 운영/시험용 관리(치트) 패킷. 서버의 AdminPackets.cs 와 같은 레이아웃이다(번호 2053~2054).
// 서버의 AdminCommands 설정이 꺼져 있으면 요청은 Disabled 로 거절된다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>서버 AdminOp 와 같은 값(와이어 계약). 서버 시험과 뷰어 시험이 같은 값을 고정한다.</summary>
    public enum AdminOp : byte
    {
        Currency = 1, Item = 2, HeroLevel = 3, HeroExp = 4, PetGive = 5, PetLevel = 6, PetExp = 7, ShopReset = 8, Rank = 9, Merit = 10, Equip = 11, EquipGive = 12,
    }

    /// <summary>서버 AdminResult 와 같은 값.</summary>
    public enum AdminResult : byte
    {
        Ok = 0, Disabled = 1, BadArg = 2, Unknown = 3, Full = 4, NoEffect = 5, Dead = 6, NoData = 7,
    }

    /// <summary>관리 명령 요청(Client -> Zone, 2053). set 이면 value 로 지정하고 아니면 value 를 더한다(음수 가능). [헤더 4][op u8][set u8][pad 2][arg u32][value i64]</summary>
    public static class ZcAdminReq
    {
        public const ushort Type = 2053;
        public const int Size = 20;

        public static byte[] ToBytes(AdminOp op, bool set, uint arg, long value)
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8((byte)op); w.U8((byte)(set ? 1 : 0)); w.U16(0); w.U32(arg); w.U64(unchecked((ulong)value));
            return w.Finish();
        }
    }

    /// <summary>관리 명령 결과(Zone -> Client, 2054). Value 는 바뀐 뒤의 값. [헤더 4][op u8][result u8][pad 2][value i64]</summary>
    public sealed class ZcAdminRes
    {
        public const ushort Type = 2054;
        public const int Size = 16;

        public byte Op, Result;
        public long Value;

        public static ZcAdminRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcAdminRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcAdminRes p = new ZcAdminRes();
            p.Op = r.U8(); p.Result = r.U8(); r.U16(); p.Value = unchecked((long)r.U64());
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Op); w.U8(Result); w.U16(0); w.U64(unchecked((ulong)Value)); return w.Finish(); }

        /// <summary>결과 코드를 사람이 읽는 글로.</summary>
        public static string Text(byte result)
        {
            switch (result)
            {
                case (byte)AdminResult.Ok: return "적용했습니다";
                case (byte)AdminResult.Disabled: return "이 서버는 관리 명령을 받지 않습니다(AdminCommands)";
                case (byte)AdminResult.BadArg: return "값이 맞지 않습니다";
                case (byte)AdminResult.Unknown: return "없는 ID 이거나 갖고 있지 않습니다";
                case (byte)AdminResult.Full: return "지갑/가방에 자리가 없습니다";
                case (byte)AdminResult.NoEffect: return "효과가 없습니다(최대 레벨, 이미 보유 등)";
                case (byte)AdminResult.Dead: return "사망 중에는 쓸 수 없습니다";
                case (byte)AdminResult.NoData: return "서버에 그 데이터 표가 없습니다(장비는 서버 GameData 의 Equip.json)";
                default: return "처리하지 못했습니다(" + result + ")";
            }
        }
    }
}
