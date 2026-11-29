// AttendancePackets.cs : 출석 이벤트(7/15/30일) 요청/결과/상태 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 가방(2089~2090) 다음인 2091~2094다. Gateway는 2000 이상을 해석하지 않고 중계한다.
// 클라이언트의 GameViewer/Core/Protocol/AttendancePacket.cs 가 같은 레이아웃을 쓴다.
// 출석은 이벤트마다 하루(KST 자정 기준)에 한 번이고, 빠진 날이 있어도 누적 출석 일수는 줄거나 멈추지 않는다.
// 서버가 모두 판정하고 보상을 준다. 클라이언트는 "이 이벤트(또는 모든 이벤트)에 출석하겠다"만 보낸다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class AttendancePacketType
{
    /// <summary>Client -> Zone: 출석 현황 요청(내용 없음). 창을 열 때 보낸다.</summary>
    public const ushort StateReq = 2091;

    /// <summary>Zone -> Client: 출석 현황. 입장 때, 요청에 답해, 출석한 뒤에 보낸다.</summary>
    public const ushort StateNotify = 2092;

    /// <summary>Client -> Zone: 출석 요청(이벤트 ID, 0 이면 오늘 출석할 수 있는 이벤트 전부).</summary>
    public const ushort Req = 2093;

    /// <summary>Zone -> Client: 출석 결과(본인에게). 성공하면 재화/가방/우편/현황 통지가 따로 온다.</summary>
    public const ushort Res = 2094;
}

public enum AttendanceResult : byte
{
    Ok = 0,
    Unknown = 1,        // 없는 이벤트이거나 이벤트가 하나도 없다
    Dead = 2,           // 사망 중에는 할 수 없다
    AlreadyToday = 3,   // 오늘 이미 출석했다(이벤트를 지정했을 때. 전부 요청이면 오늘 할 것이 없을 때 AlreadyToday)
    Finished = 4,       // 이벤트의 모든 날을 이미 받았다
    MailFull = 5,       // 아이템 보상이 가방에 안 들어가는데 우편함도 가득이다(아무것도 바꾸지 않는다)
}

/// <summary>출석 이벤트 규칙(서버와 시험이 같이 쓴다).</summary>
public static class AttendanceRules
{
    /// <summary>이벤트 하나의 최대 일수(7/15/30일 중 가장 긴 것). 받은 일수는 이 값을 넘지 않는다.</summary>
    public const int MaxDays = 30;

    /// <summary>그 날(today)에 이 기록으로 출석할 수 있는가.</summary>
    public static bool CanCheckIn(uint daysDone, uint lastDay, uint eventDays, uint today) => daysDone < eventDays && lastDay != today;
}

/// <summary>출석 요청. [헤더 4][pad 4][eventId u32]. eventId 0 = 오늘 출석할 수 있는 이벤트 전부.</summary>
public struct ZcAttendanceReq : IPacket
{
    public const int Size = 12;

    public uint EventId;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AttendancePacketType.Req);
        p.Slice(4, Size - 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), EventId);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcAttendanceReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcAttendanceReq { EventId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)) };
        return true;
    }
}

/// <summary>출석 결과. [헤더 4][result u8][mailed u8][pad 2][eventId u32][advanced u32].</summary>
public struct ZcAttendanceRes : IPacket
{
    public const int Size = 16;

    public byte Result;
    public byte Mailed;         // 1 이면 아이템 보상 일부가 가방 대신 우편으로 갔다
    public uint EventId;        // 요청한 이벤트(0 = 전부)
    public uint Advanced;       // 이번에 하루 올라간 이벤트 수

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AttendancePacketType.Res);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result; p[5] = Mailed;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), EventId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Advanced);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcAttendanceRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcAttendanceRes { Result = p[4], Mailed = p[5], EventId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), Advanced = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)) };
        return true;
    }
}

/// <summary>출석 현황 요청(내용 없음). [헤더 4]</summary>
public struct ZcAttendanceStateReq : IPacket
{
    public const int Size = 4;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AttendancePacketType.StateReq);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcAttendanceStateReq v)
    {
        v = default;
        return p.Length >= Size;
    }
}

/// <summary>
/// 출석 현황. [헤더 4][count u8][pad 3][today u32][(eventId u32, daysDone u32, lastDay u32) x MaxAttendance].
/// today 는 서버의 KST 일 번호이므로 클라이언트는 lastDay == today 로 "오늘 했다"를 안다. 한 번도 출석하지 않은 이벤트는 기록이 없어 목록에 없다(daysDone 0 으로 본다).
/// </summary>
public struct ZcAttendanceNotify : IPacket
{
    public const int Size = 4 + 4 + 4 + PlayerState.MaxAttendance * 12;      // 84

    public int Count;
    public uint Today;
    public uint[] EventIds;             // PlayerState.MaxAttendance 칸
    public uint[] DaysDone;
    public uint[] LastDays;

    public static int PacketSize => Size;

    public static ZcAttendanceNotify Create() => new ZcAttendanceNotify
    {
        EventIds = new uint[PlayerState.MaxAttendance],
        DaysDone = new uint[PlayerState.MaxAttendance],
        LastDays = new uint[PlayerState.MaxAttendance],
    };

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AttendancePacketType.StateNotify);
        p.Slice(4, Size - 4).Clear();
        int n = Math.Clamp(Count, 0, PlayerState.MaxAttendance);
        p[4] = (byte)n;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), Today);
        for (int i = 0; i < n; ++i)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12 + i * 12), EventIds[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16 + i * 12), DaysDone[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(20 + i * 12), LastDays[i]);
        }
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcAttendanceNotify v)
    {
        v = default;
        if (p.Length < Size || p[4] > PlayerState.MaxAttendance)
            return false;
        v = Create();
        v.Count = p[4];
        v.Today = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8));
        for (int i = 0; i < v.Count; ++i)
        {
            v.EventIds[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12 + i * 12));
            v.DaysDone[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16 + i * 12));
            v.LastDays[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(20 + i * 12));
        }
        return true;
    }
}
