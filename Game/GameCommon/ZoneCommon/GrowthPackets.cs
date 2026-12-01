// GrowthPackets.cs : 성장 이벤트(누적 접속일/레벨 목표) 요청/결과/현황 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 2099~2102(우편 2097~2098 다음). Gateway는 2000 이상을 해석하지 않고 중계한다. 클라이언트의 GameViewer/Core/Protocol/GrowthPacket.cs 가 같은 레이아웃을 쓴다.
// 서버가 모두 판정하고 보상을 준다. 클라이언트는 "이 이벤트의 이 보상(0 이면 지금 받을 수 있는 전부)을 받겠다"만 보낸다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class GrowthPacketType
{
    /// <summary>Client -> Zone: 현황 요청(내용 없음). 창을 열 때 보낸다.</summary>
    public const ushort StateReq = 2099;

    /// <summary>Zone -> Client: 현황. 입장 때, 요청에 답해, 받은 뒤에, 레벨이 오른 뒤에 보낸다.</summary>
    public const ushort StateNotify = 2100;

    /// <summary>Client -> Zone: 보상 받기(이벤트 ID, 보상 번호. 번호 0 이면 지금 받을 수 있는 전부).</summary>
    public const ushort Req = 2101;

    /// <summary>Zone -> Client: 결과(본인에게). 성공하면 재화/가방/우편/현황 통지가 따로 온다.</summary>
    public const ushort Res = 2102;
}

public enum GrowthResult : byte
{
    Ok = 0,
    Unknown = 1,        // 없는 이벤트이거나 이벤트가 하나도 없다
    Dead = 2,           // 사망 중에는 받을 수 없다
    BadReward = 3,      // 없는 보상 번호
    AlreadyClaimed = 4, // 이미 받았다
    NotYet = 5,         // 아직 목표를 채우지 못했다
    Closed = 6,         // 기간이 끝났다
    Nothing = 7,        // 지금 받을 수 있는 것이 없다(전부 요청일 때)
    MailFull = 8,       // 아이템 보상이 가방에 안 들어가는데 우편함도 가득이다(아무것도 바꾸지 않는다)
}

/// <summary>성장 이벤트 규칙(서버, 뷰어, 시험이 같이 쓴다). 일 번호는 서버의 KST 일 번호다.</summary>
public static class GrowthRules
{

    /// <summary>접속일 수가 오를 수 있는 값의 상한(기록이 무한히 커지지 않게).</summary>
    public const uint MaxDaysDone = 9999;

    /// <summary>기간이 끝났는가(days 0 이면 기간 없음이라 끝나지 않는다). 시작한 날을 1일째로 센다.</summary>
    public static bool IsClosed(uint days, uint startDay, uint today) => days != 0 && today >= startDay && today - startDay >= days;

    /// <summary>남은 일수(오늘 포함, 기간 없음이면 -1, 끝났으면 0).</summary>
    public static int DaysLeft(uint days, uint startDay, uint today)
    {
        if (days == 0)
            return -1;
        if (IsClosed(days, startDay, today))
            return 0;
        return (int)(days - (today >= startDay ? today - startDay : 0));
    }

    /// <summary>오늘 접속일을 하루 올릴 수 있는가(기간 안이고 오늘 아직 안 올렸다).</summary>
    public static bool CanCountToday(uint days, uint startDay, uint lastDay, uint today) => lastDay != today && !IsClosed(days, startDay, today);

    /// <summary>보상 목표의 종류(표의 Cond). ZoneCore 의 GrowthData 와 같은 값이며, 같은지는 존 서버(BattleZone.Growth)가 컴파일 때 확인한다.</summary>
    public const byte CondDay = 1;          // 누적 접속일이 Target 이상
    public const byte CondLevel = 2;        // 레벨이 Target 이상

    /// <summary>그 보상의 목표를 채웠는가.</summary>
    public static bool IsReached(byte cond, uint target, uint daysDone, uint level) => cond == CondDay ? daysDone >= target : cond == CondLevel && level >= target;
}

/// <summary>받기 요청. [헤더 4][pad 4][eventId u32][no u32]. no 0 = 지금 받을 수 있는 보상 전부.</summary>
public struct ZcGrowthReq : IPacket
{
    public const int Size = 16;

    public uint EventId;
    public uint No;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, GrowthPacketType.Req);
        p.Slice(4, Size - 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), EventId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), No);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcGrowthReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcGrowthReq { EventId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), No = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)) };
        return true;
    }
}

/// <summary>결과. [헤더 4][result u8][mailed u8][pad 2][eventId u32][granted u32].</summary>
public struct ZcGrowthRes : IPacket
{
    public const int Size = 16;

    public byte Result;
    public byte Mailed;         // 1 이면 아이템 보상 일부가 가방 대신 우편으로 갔다
    public uint EventId;
    public uint Granted;        // 이번에 받은 보상 수

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, GrowthPacketType.Res);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result; p[5] = Mailed;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), EventId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Granted);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcGrowthRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcGrowthRes { Result = p[4], Mailed = p[5], EventId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), Granted = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)) };
        return true;
    }
}

/// <summary>현황 요청(내용 없음). [헤더 4]</summary>
public struct ZcGrowthStateReq : IPacket
{
    public const int Size = 4;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, GrowthPacketType.StateReq);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcGrowthStateReq v)
    {
        v = default;
        return p.Length >= Size;
    }
}

/// <summary>
/// 현황. [헤더 4][count u8][pad 3][today u32][(eventId, startDay, daysDone, lastDay, claimedMask 각 u32) x MaxGrowth].
/// today 는 서버의 KST 일 번호다. 레벨은 따로 보내지 않는다(클라이언트가 이미 알고 있다). 이벤트마다 기록이 없으면 목록에 없다.
/// </summary>
public struct ZcGrowthNotify : IPacket
{
    public const int Size = 4 + 4 + 4 + PlayerState.MaxGrowth * 20;      // 132

    public int Count;
    public uint Today;
    public uint[] EventIds;             // PlayerState.MaxGrowth 칸
    public uint[] StartDays;
    public uint[] DaysDone;
    public uint[] LastDays;
    public uint[] Masks;

    public static int PacketSize => Size;

    public static ZcGrowthNotify Create() => new ZcGrowthNotify
    {
        EventIds = new uint[PlayerState.MaxGrowth],
        StartDays = new uint[PlayerState.MaxGrowth],
        DaysDone = new uint[PlayerState.MaxGrowth],
        LastDays = new uint[PlayerState.MaxGrowth],
        Masks = new uint[PlayerState.MaxGrowth],
    };

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, GrowthPacketType.StateNotify);
        p.Slice(4, Size - 4).Clear();
        int n = Math.Clamp(Count, 0, PlayerState.MaxGrowth);
        p[4] = (byte)n;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), Today);
        for (int i = 0; i < n; ++i)
        {
            int o = 12 + i * 20;
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o), EventIds[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 4), StartDays[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 8), DaysDone[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 12), LastDays[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(o + 16), Masks[i]);
        }
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcGrowthNotify v)
    {
        v = default;
        if (p.Length < Size || p[4] > PlayerState.MaxGrowth)
            return false;
        v = Create();
        v.Count = p[4];
        v.Today = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8));
        for (int i = 0; i < v.Count; ++i)
        {
            int o = 12 + i * 20;
            v.EventIds[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o));
            v.StartDays[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 4));
            v.DaysDone[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 8));
            v.LastDays[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 12));
            v.Masks[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 16));
        }
        return true;
    }
}
