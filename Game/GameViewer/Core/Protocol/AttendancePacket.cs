//***************************************************************************
// AttendancePacket.cs : 출석 이벤트 요청/결과/현황(2091~2094). 서버의 AttendancePackets.cs 와 같은 레이아웃(와이어 계약)이다.
// 이벤트마다 하루(KST 자정 기준)에 한 번 출석하고 누적 일수째의 보상을 받는다. 서버가 모두 판정한다.
//***************************************************************************
using System;
using System.Collections.Generic;

namespace GameViewer.Core.Protocol
{
    public enum AttendanceResult : byte
    {
        Ok = 0, Unknown = 1, Dead = 2, AlreadyToday = 3, Finished = 4, MailFull = 5,
    }

    /// <summary>출석 기록 하나(현황 통지의 한 줄).</summary>
    public struct AttendanceEntry
    {
        public uint EventId, DaysDone, LastDay;
    }

    /// <summary>출석 현황 요청(Client -> Zone, 2091). 내용 없음.</summary>
    public static class ZcAttendanceStateReq
    {
        public const ushort Type = 2091;
        public const int Size = 4;
        public static byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); return w.Finish(); }
    }

    /// <summary>출석 요청(Client -> Zone, 2093). [헤더 4][pad 4][eventId u32]. eventId 0 = 오늘 출석할 수 있는 이벤트 전부.</summary>
    public static class ZcAttendanceReq
    {
        public const ushort Type = 2093;
        public const int Size = 12;
        public static byte[] ToBytes(uint eventId) { PacketWriter w = new PacketWriter(Type, Size); w.U32(0); w.U32(eventId); return w.Finish(); }
    }

    /// <summary>출석 결과(Zone -> Client, 2094). [헤더 4][result u8][mailed u8][pad 2][eventId u32][advanced u32]</summary>
    public sealed class ZcAttendanceRes
    {
        public const ushort Type = 2094;
        public const int Size = 16;

        public byte Result, Mailed;
        public uint EventId, Advanced;

        public static ZcAttendanceRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcAttendanceRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcAttendanceRes p = new ZcAttendanceRes();
            p.Result = r.U8(); p.Mailed = r.U8(); r.U8(); r.U8(); p.EventId = r.U32(); p.Advanced = r.U32();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Result); w.U8(Mailed); w.U8(0); w.U8(0); w.U32(EventId); w.U32(Advanced); return w.Finish(); }

        public static string Text(ZcAttendanceRes r)
        {
            switch (r.Result)
            {
                case (byte)AttendanceResult.Ok: return (r.Advanced > 1 ? r.Advanced + "개 이벤트에 " : "") + "출석했습니다" + (r.Mailed != 0 ? " (가방이 가득 차 아이템은 우편으로 보냈습니다)" : "");
                case (byte)AttendanceResult.AlreadyToday: return "오늘은 이미 출석했습니다";
                case (byte)AttendanceResult.Finished: return "이미 모든 보상을 받았습니다";
                case (byte)AttendanceResult.Dead: return "사망 중에는 할 수 없습니다";
                case (byte)AttendanceResult.MailFull: return "가방과 우편함이 가득 차서 출석할 수 없습니다";
                default: return "출석할 수 없습니다";
            }
        }
    }

    /// <summary>출석 현황(Zone -> Client, 2092). [헤더 4][count u32][today u32][entries x6: eventId u32, daysDone u32, lastDay u32]</summary>
    public sealed class ZcAttendanceNotify
    {
        public const ushort Type = 2092;
        public const int MaxEntries = 6;
        public const int Size = 12 + MaxEntries * 12;

        public uint Today;
        public readonly List<AttendanceEntry> Entries = new List<AttendanceEntry>();

        public static ZcAttendanceNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcAttendanceNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcAttendanceNotify p = new ZcAttendanceNotify();
            uint n = r.U32(); p.Today = r.U32();
            if (n > MaxEntries) throw new PacketFormatException("ZcAttendanceNotify count");
            for (int i = 0; i < MaxEntries; ++i)
            {
                AttendanceEntry e = new AttendanceEntry { EventId = r.U32(), DaysDone = r.U32(), LastDay = r.U32() };
                if (i < n) p.Entries.Add(e);
            }
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U32((uint)Math.Min(Entries.Count, MaxEntries)); w.U32(Today);
            for (int i = 0; i < MaxEntries; ++i)
            {
                AttendanceEntry e = i < Entries.Count ? Entries[i] : new AttendanceEntry();
                w.U32(e.EventId); w.U32(e.DaysDone); w.U32(e.LastDay);
            }
            return w.Finish();
        }
    }
}
