// ServerListPackets.cs : 관리 도구의 서버 목록 보기 패킷(클라이언트 <-> Gateway). Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 Gateway 구간(1~999)의 계정 패킷(20~27) 다음인 28~29를 쓴다. Gateway 가 직접 답하며 존 서버로 중계하지 않는다.
// Gateway 의 설정(AdminCommands, 기본 꺼짐)이 꺼져 있으면 Disabled 로 거절한다. 주소가 드러나므로 로그인을 마친 연결에만 답한다(비밀값인 AuthSecret 은 담지 않는다).
// 존 서버의 주소는 존 서버가 Gateway 로 맺은 연결에서 Gateway 가 본 주소(IP와 보낸 쪽 포트)다. 존 서버는 직접 접속을 받지 않는다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class ServerListPacketType
{
    /// <summary>Client -> Gateway: 서버 목록 요청.</summary>
    public const ushort Req = 28;

    /// <summary>Gateway -> Client: Gateway 와 연결된 존 서버들의 주소와 상태.</summary>
    public const ushort Res = 29;
}

public enum ServerListResult : byte
{
    Ok = 0,
    Disabled = 1,           // 이 Gateway 는 관리 명령을 받지 않는다(AdminCommands 꺼짐)
    NotLoggedIn = 2,        // 로그인(캐릭터 선택)을 마치지 않은 연결
}

/// <summary>존 서버 한 곳. [zoneId u32][kind u8][flags u8][port u16][active u32][capacity u32][reported u32][lastTickUs u32][maxTickUs u32][heartbeatAgeMs u32][name 32][ip 48]</summary>
public struct GwServerListEntry
{
    public const int NameBytes = 32, IpBytes = 48;
    public const int Size = 4 + 4 + 6 * 4 + NameBytes + IpBytes;
    public uint ZoneId;
    public byte Kind;
    public ushort Port;
    public uint Active, Capacity, Reported, LastTickUs, MaxTickUs, HeartbeatAgeMs;
    public string Name, Ip;

    public readonly void Write(Span<byte> p)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(p, ZoneId);
        p[4] = Kind; p[5] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(6), Port);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), Active);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Capacity);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16), Reported);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(20), LastTickUs);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(24), MaxTickUs);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(28), HeartbeatAgeMs);
        PacketIO.WriteString(p.Slice(32, NameBytes), Name);
        PacketIO.WriteString(p.Slice(32 + NameBytes, IpBytes), Ip);
    }

    public static GwServerListEntry Read(ReadOnlySpan<byte> p) => new GwServerListEntry
    {
        ZoneId = BinaryPrimitives.ReadUInt32LittleEndian(p), Kind = p[4], Port = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(6)),
        Active = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), Capacity = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
        Reported = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)), LastTickUs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(20)),
        MaxTickUs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(24)), HeartbeatAgeMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(28)),
        Name = PacketIO.ReadString(p.Slice(32, NameBytes)), Ip = PacketIO.ReadString(p.Slice(32 + NameBytes, IpBytes)),
    };
}

/// <summary>서버 목록 요청. [헤더 4]</summary>
public struct GwServerListReq : IPacket
{
    public const int Size = 4;
    static int IPacket.PacketSize => Size;
    public readonly int Write(Span<byte> p) { PacketIO.WriteHeader(p, Size, ServerListPacketType.Req); return Size; }
}

/// <summary>
/// Gateway 의 설정/상태와 존 서버 목록. 실패(Result != Ok)면 나머지는 0 이다.
/// [헤더 4][result u8][count u8][flags u8][pad 1](flags: 1 = 계정 인증, 2 = 존 서버 인증, 4 = 목록이 넘쳐 일부만 담음)
/// [u32 x 10: clientPort, maxClients, clients, zonePort, maxZoneSessions, zoneSessions, uptimeSec, heartbeatTimeoutMs, clientMaxPacketsPerSec, pad]
/// [서버 시각 u64(UTC 유닉스 초)][이름 32][클라이언트 바인드 IP 48][존 바인드 IP 48][항목 MaxEntries x GwServerListEntry.Size]
/// </summary>
public struct GwServerListRes : IPacket
{
    public const int MaxEntries = 12;
    public const byte FlagAccountAuth = 1, FlagZoneAuth = 2, FlagTruncated = 4;
    public const int NameBytes = 32, IpBytes = 48;
    private const int Head = 4 + 4 + 10 * 4 + 8 + NameBytes + 2 * IpBytes;
    public const int Size = Head + MaxEntries * GwServerListEntry.Size;
    static int IPacket.PacketSize => Size;

    public ServerListResult Result;
    public byte Flags;
    public uint ClientPort, MaxClients, Clients, ZonePort, MaxZoneSessions, ZoneSessions, UptimeSec, HeartbeatTimeoutMs, ClientMaxPacketsPerSec;
    public ulong ServerUnix;
    public string Name, ClientIp, ZoneIp;
    public GwServerListEntry[]? Zones;

    public readonly int Write(Span<byte> p)
    {
        p.Slice(0, Size).Clear();
        PacketIO.WriteHeader(p, Size, ServerListPacketType.Res);
        p[4] = (byte)Result;
        int n = Math.Min(Zones?.Length ?? 0, MaxEntries);
        p[5] = (byte)n; p[6] = Flags;
        uint[] u = { ClientPort, MaxClients, Clients, ZonePort, MaxZoneSessions, ZoneSessions, UptimeSec, HeartbeatTimeoutMs, ClientMaxPacketsPerSec };
        for (int i = 0; i < u.Length; ++i) BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8 + i * 4), u[i]);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(48), ServerUnix);
        PacketIO.WriteString(p.Slice(56, NameBytes), Name);
        PacketIO.WriteString(p.Slice(56 + NameBytes, IpBytes), ClientIp);
        PacketIO.WriteString(p.Slice(56 + NameBytes + IpBytes, IpBytes), ZoneIp);
        for (int i = 0; i < n; ++i) Zones![i].Write(p.Slice(Head + i * GwServerListEntry.Size));
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out GwServerListRes v)
    {
        v = default;
        if (p.Length < Size) return false;
        int n = Math.Min((int)p[5], MaxEntries);
        GwServerListEntry[] zones = new GwServerListEntry[n];
        for (int i = 0; i < n; ++i) zones[i] = GwServerListEntry.Read(p.Slice(Head + i * GwServerListEntry.Size));
        v = new GwServerListRes
        {
            Result = (ServerListResult)p[4], Flags = p[6],
            ClientPort = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), MaxClients = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
            Clients = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)), ZonePort = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(20)),
            MaxZoneSessions = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(24)), ZoneSessions = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(28)),
            UptimeSec = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(32)), HeartbeatTimeoutMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(36)),
            ClientMaxPacketsPerSec = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(40)),
            ServerUnix = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(48)),
            Name = PacketIO.ReadString(p.Slice(56, NameBytes)), ClientIp = PacketIO.ReadString(p.Slice(56 + NameBytes, IpBytes)),
            ZoneIp = PacketIO.ReadString(p.Slice(56 + NameBytes + IpBytes, IpBytes)), Zones = zones,
        };
        return true;
    }
}
