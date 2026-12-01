//***************************************************************************
// EnhancePacket.cs : 장비 강화/승급 현황 요청/현황/강화 요청/결과/승급 요청/결과(2103~2108). 서버의 EnhancePackets.cs 와 같은 레이아웃(와이어 계약)이다.
// 부위 6칸(0~4 장비, 5 장신구 묶음)의 강화 레벨과 연속 실패 횟수를 받고, 서버가 비용과 확률을 모두 판정한다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    public enum EnhanceResult : byte { Ok = 0, Unknown = 1, Dead = 2, MaxLevel = 3, NoStone = 4, NoGold = 5, NoProtect = 6, NotOwned = 7 }
    public enum UpgradeResult : byte { Ok = 0, Unknown = 1, Dead = 2, NeedLower = 3, AlreadyOwned = 4, NoPiece = 5, NoGold = 6 }

    /// <summary>현황 요청(Client -> Zone, 2103). 내용 없음.</summary>
    public static class ZcEnhanceStateReq
    {
        public const ushort Type = 2103;
        public const int Size = 4;
        public static byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); return w.Finish(); }
    }

    /// <summary>강화 요청(Client -> Zone, 2105). [헤더 4][slot u8][protect u8][pad 2]</summary>
    public static class ZcEnhanceReq
    {
        public const ushort Type = 2105;
        public const int Size = 8;
        public static byte[] ToBytes(byte slot, bool protect) { PacketWriter w = new PacketWriter(Type, Size); w.U8(slot); w.U8(protect ? (byte)1 : (byte)0); w.U8(0); w.U8(0); return w.Finish(); }
    }

    /// <summary>승급 요청(Client -> Zone, 2107). [헤더 4][category u8][index u8][pad 2]. category 1 = 장비 부위, 2 = 장신구 종류.</summary>
    public static class ZcUpgradeReq
    {
        public const ushort Type = 2107;
        public const int Size = 8;
        public static byte[] ToBytes(byte category, byte index) { PacketWriter w = new PacketWriter(Type, Size); w.U8(category); w.U8(index); w.U8(0); w.U8(0); return w.Finish(); }
    }

    /// <summary>강화 현황(Zone -> Client, 2104). [헤더 4][levels u8 x6][streaks u8 x6][pad 4]</summary>
    public sealed class ZcEnhanceNotify
    {
        public const ushort Type = 2104;
        public const int Slots = 6;
        public const int Size = 20;

        public readonly byte[] Levels = new byte[Slots], Streaks = new byte[Slots];

        public static ZcEnhanceNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcEnhanceNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcEnhanceNotify p = new ZcEnhanceNotify();
            for (int i = 0; i < Slots; ++i) p.Levels[i] = r.U8();
            for (int i = 0; i < Slots; ++i) p.Streaks[i] = r.U8();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            for (int i = 0; i < Slots; ++i) w.U8(Levels[i]);
            for (int i = 0; i < Slots; ++i) w.U8(Streaks[i]);
            for (int i = 0; i < Size - ProtocolConst.HeaderSize - 2 * Slots; ++i) w.U8(0);       // 끝의 빈 칸(서버 패킷은 20바이트)
            return w.Finish();
        }
    }

    /// <summary>강화 결과(Zone -> Client, 2106). [헤더 4][result][success][slot][level][streak][fell][protectUsed] 각 u8 [pad 1][rate u16][pad 2]. rate 는 이번 시도의 성공률(천분율).</summary>
    public sealed class ZcEnhanceRes
    {
        public const ushort Type = 2106;
        public const int Size = 16;

        public byte Result, Success, Slot, Level, Streak, Fell, ProtectUsed;
        public ushort Rate;

        public static ZcEnhanceRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcEnhanceRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcEnhanceRes p = new ZcEnhanceRes();
            p.Result = r.U8(); p.Success = r.U8(); p.Slot = r.U8(); p.Level = r.U8(); p.Streak = r.U8(); p.Fell = r.U8(); p.ProtectUsed = r.U8(); r.U8();
            p.Rate = r.U16();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8(Result); w.U8(Success); w.U8(Slot); w.U8(Level); w.U8(Streak); w.U8(Fell); w.U8(ProtectUsed); w.U8(0); w.U16(Rate); w.U8(0); w.U8(0);
            return w.Finish();
        }

        public static string Text(ZcEnhanceRes r)
        {
            switch (r.Result)
            {
                case (byte)EnhanceResult.Ok:
                    if (r.Success != 0) return "강화 성공! +" + r.Level;
                    if (r.Fell != 0) return "강화 실패... +" + r.Level + " 로 떨어졌습니다";
                    return r.ProtectUsed != 0 ? "강화 실패. 보호권으로 레벨을 지켰습니다" : "강화 실패. 레벨은 그대로입니다";
                case (byte)EnhanceResult.MaxLevel: return "이미 최대 강화입니다";
                case (byte)EnhanceResult.NoStone: return "강화석이 부족합니다";
                case (byte)EnhanceResult.NoGold: return "골드가 부족합니다";
                case (byte)EnhanceResult.NoProtect: return "보호권을 쓸 수 없습니다";
                case (byte)EnhanceResult.NotOwned: return "그 부위의 장비가 없습니다";
                case (byte)EnhanceResult.Dead: return "사망 중에는 할 수 없습니다";
                default: return "강화할 수 없습니다";
            }
        }
    }

    /// <summary>승급 결과(Zone -> Client, 2108). [헤더 4][result][category][index][tier] 각 u8. tier 는 얻은(얻으려던) 단계.</summary>
    public sealed class ZcUpgradeRes
    {
        public const ushort Type = 2108;
        public const int Size = 8;

        public byte Result, Category, Index, Tier;

        public static ZcUpgradeRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcUpgradeRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcUpgradeRes p = new ZcUpgradeRes();
            p.Result = r.U8(); p.Category = r.U8(); p.Index = r.U8(); p.Tier = r.U8();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Result); w.U8(Category); w.U8(Index); w.U8(Tier); return w.Finish(); }

        public static string Text(ZcUpgradeRes r)
        {
            switch (r.Result)
            {
                case (byte)UpgradeResult.Ok: return "승급했습니다";
                case (byte)UpgradeResult.NeedLower: return "승급할 장비가 없습니다";
                case (byte)UpgradeResult.AlreadyOwned: return "이미 최고 단계입니다";
                case (byte)UpgradeResult.NoPiece: return "조각이 부족합니다";
                case (byte)UpgradeResult.NoGold: return "골드가 부족합니다";
                case (byte)UpgradeResult.Dead: return "사망 중에는 할 수 없습니다";
                default: return "승급할 수 없습니다";
            }
        }
    }
}
