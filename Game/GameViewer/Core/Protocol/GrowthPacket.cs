//***************************************************************************
// GrowthPacket.cs : 성장 이벤트 현황 요청/현황/받기/결과(2099~2102). 서버의 GrowthPackets.cs 와 같은 레이아웃(와이어 계약)이다.
// 접속일과 레벨 목표를 채운 보상을 직접 받는다. 서버가 모두 판정한다.
//***************************************************************************
using System;
using System.Collections.Generic;

namespace GameViewer.Core.Protocol
{
    public enum GrowthResult : byte
    {
        Ok = 0, Unknown = 1, Dead = 2, BadReward = 3, AlreadyClaimed = 4, NotYet = 5, Closed = 6, Nothing = 7, MailFull = 8,
    }

    /// <summary>성장 이벤트 기록 하나(현황 통지의 한 줄).</summary>
    public struct GrowthEntry
    {
        public uint EventId, StartDay, DaysDone, LastDay, Mask;
    }

    /// <summary>현황 요청(Client -> Zone, 2099). 내용 없음.</summary>
    public static class ZcGrowthStateReq
    {
        public const ushort Type = 2099;
        public const int Size = 4;
        public static byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); return w.Finish(); }
    }

    /// <summary>받기 요청(Client -> Zone, 2101). [헤더 4][pad 4][eventId u32][no u32]. no 0 = 지금 받을 수 있는 보상 전부.</summary>
    public static class ZcGrowthReq
    {
        public const ushort Type = 2101;
        public const int Size = 16;
        public static byte[] ToBytes(uint eventId, uint no) { PacketWriter w = new PacketWriter(Type, Size); w.U32(0); w.U32(eventId); w.U32(no); return w.Finish(); }
    }

    /// <summary>받기 결과(Zone -> Client, 2102). [헤더 4][result u8][mailed u8][pad 2][eventId u32][granted u32]</summary>
    public sealed class ZcGrowthRes
    {
        public const ushort Type = 2102;
        public const int Size = 16;

        public byte Result, Mailed;
        public uint EventId, Granted;

        public static ZcGrowthRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcGrowthRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcGrowthRes p = new ZcGrowthRes();
            p.Result = r.U8(); p.Mailed = r.U8(); r.U8(); r.U8(); p.EventId = r.U32(); p.Granted = r.U32();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Result); w.U8(Mailed); w.U8(0); w.U8(0); w.U32(EventId); w.U32(Granted); return w.Finish(); }

        public static string Text(ZcGrowthRes r)
        {
            switch (r.Result)
            {
                case (byte)GrowthResult.Ok: return (r.Granted > 1 ? r.Granted + "개 보상을 " : "보상을 ") + "받았습니다" + (r.Mailed != 0 ? " (가방이 가득 차 아이템은 우편으로 보냈습니다)" : "");
                case (byte)GrowthResult.AlreadyClaimed: return "이미 받은 보상입니다";
                case (byte)GrowthResult.NotYet: return "아직 목표를 채우지 못했습니다";
                case (byte)GrowthResult.Closed: return "기간이 끝난 이벤트입니다";
                case (byte)GrowthResult.Nothing: return "지금 받을 수 있는 보상이 없습니다";
                case (byte)GrowthResult.Dead: return "사망 중에는 할 수 없습니다";
                case (byte)GrowthResult.MailFull: return "가방과 우편함이 가득 차서 받을 수 없습니다";
                default: return "받을 수 없습니다";
            }
        }
    }

    /// <summary>성장 현황(Zone -> Client, 2100). [헤더 4][count u8][pad 3][today u32][entries x6: eventId, startDay, daysDone, lastDay, claimedMask 각 u32]</summary>
    public sealed class ZcGrowthNotify
    {
        public const ushort Type = 2100;
        public const int MaxEntries = 6;
        public const int Size = 12 + MaxEntries * 20;

        public uint Today;
        public readonly List<GrowthEntry> Entries = new List<GrowthEntry>();

        public static ZcGrowthNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcGrowthNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcGrowthNotify p = new ZcGrowthNotify();
            byte n = r.U8(); r.U8(); r.U8(); r.U8(); p.Today = r.U32();
            if (n > MaxEntries) throw new PacketFormatException("ZcGrowthNotify count");
            for (int i = 0; i < MaxEntries; ++i)
            {
                GrowthEntry e = new GrowthEntry { EventId = r.U32(), StartDay = r.U32(), DaysDone = r.U32(), LastDay = r.U32(), Mask = r.U32() };
                if (i < n) p.Entries.Add(e);
            }
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8((byte)Math.Min(Entries.Count, MaxEntries)); w.U8(0); w.U8(0); w.U8(0); w.U32(Today);
            for (int i = 0; i < MaxEntries; ++i)
            {
                GrowthEntry e = i < Entries.Count ? Entries[i] : new GrowthEntry();
                w.U32(e.EventId); w.U32(e.StartDay); w.U32(e.DaysDone); w.U32(e.LastDay); w.U32(e.Mask);
            }
            return w.Finish();
        }
    }
}
