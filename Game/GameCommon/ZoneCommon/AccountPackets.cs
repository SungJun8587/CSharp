// AccountPackets.cs : 계정/캐릭터 패킷(클라이언트 <-> Gateway). Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 Gateway 구간(1~999)의 20번대를 쓴다(생성된 GatewayPacketType 은 1~7).
// 비밀번호가 그대로 실리므로 클라이언트 포트는 TLS(Core.Net.TlsService)로 열거나 안전한 망에서만 열어야 한다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class AccountPacketType
{
    public const ushort RegisterReq = 20;       // Client -> Gateway: 계정 만들기
    public const ushort LoginReq = 21;          // Client -> Gateway: 계정 이름 + 비밀번호로 로그인
    public const ushort TokenLoginReq = 22;     // Client -> Gateway: 발급받은 토큰으로 로그인(재접속)
    public const ushort AuthRes = 23;           // Gateway -> Client: 위 세 요청의 응답
    public const ushort CharListReq = 24;       // Client -> Gateway: 내 캐릭터 목록
    public const ushort CharListRes = 25;       // Gateway -> Client
    public const ushort CharCreateReq = 26;     // Client -> Gateway: 캐릭터 만들기(영웅 선택)
    public const ushort CharCreateRes = 27;     // Gateway -> Client
}

public enum AccountResult : byte
{
    Ok = 0,
    InvalidName = 1,            // 계정 이름 형식 오류
    InvalidPassword = 2,        // 비밀번호 형식 오류(너무 짧거나 김)
    NameTaken = 3,              // 이미 있는 계정 이름
    BadCredentials = 4,         // 이름 또는 비밀번호가 틀림(어느 쪽인지 알려 주지 않는다)
    TooManyAttempts = 5,        // 시도가 너무 잦다. 잠시 뒤에 다시
    InvalidToken = 6,           // 토큰이 깨졌거나 서명이 틀림
    TokenExpired = 7,           // 토큰 만료. 비밀번호로 다시 로그인
    NotAuthenticated = 8,       // 먼저 로그인해야 한다
    CharLimit = 9,              // 계정당 캐릭터 수 초과
    InvalidHero = 10,           // 없는 영웅
    CharNameTaken = 11,         // 이미 있는 캐릭터 이름
    InvalidCharName = 12,       // 캐릭터 이름 형식 오류
    Busy = 13,                  // 앞선 계정 요청을 처리 중
    ServerError = 14,           // 저장소 오류(잠시 뒤 다시)
    Disabled = 15,              // 이 Gateway 는 계정 인증을 쓰지 않는다
    AlreadyAuthenticated = 16,  // 이 연결은 이미 로그인했다
}

/// <summary>계정 이름/비밀번호/캐릭터 이름 필드 크기(UTF-8, NUL 포함)와 토큰 필드 크기.</summary>
public static class AccountLimits
{
    public const int NameBytes = 32;
    public const int PasswordBytes = 80;
    public const int TokenBytes = 200;
    public const int MaxListed = 8;             // 목록 패킷에 실리는 캐릭터 최대 수(계정당 한도는 이 값 이하여야 한다)
}

/// <summary>[헤더 4][name 32][password 80]. 계정 만들기와 로그인이 같은 모양이다.</summary>
public struct GwAccountCredentials
{
    public string Name;
    public string Password;
    public const int Size = 4 + AccountLimits.NameBytes + AccountLimits.PasswordBytes;

    public static bool TryRead(ReadOnlySpan<byte> p, out GwAccountCredentials v)
    {
        if (p.Length < Size) { v = default; return false; }
        v = new GwAccountCredentials
        {
            Name = PacketIO.ReadString(p.Slice(4, AccountLimits.NameBytes)),
            Password = PacketIO.ReadString(p.Slice(4 + AccountLimits.NameBytes, AccountLimits.PasswordBytes)),
        };
        return true;
    }

    public readonly int Write(Span<byte> p, ushort type)
    {
        PacketIO.WriteHeader(p, Size, type);
        PacketIO.WriteString(p.Slice(4, AccountLimits.NameBytes), Name);
        PacketIO.WriteString(p.Slice(4 + AccountLimits.NameBytes, AccountLimits.PasswordBytes), Password);
        return Size;
    }
}

public struct GwRegisterReq : IPacket
{
    public const int Size = GwAccountCredentials.Size;
    static int IPacket.PacketSize => Size;
    public GwAccountCredentials Body;
    public readonly int Write(Span<byte> p) => Body.Write(p, AccountPacketType.RegisterReq);
}

public struct GwAccountLoginReq : IPacket
{
    public const int Size = GwAccountCredentials.Size;
    static int IPacket.PacketSize => Size;
    public GwAccountCredentials Body;
    public readonly int Write(Span<byte> p) => Body.Write(p, AccountPacketType.LoginReq);
}

/// <summary>[헤더 4][token 200]</summary>
public struct GwTokenLoginReq : IPacket
{
    public const int Size = 4 + AccountLimits.TokenBytes;
    static int IPacket.PacketSize => Size;
    public string Token;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AccountPacketType.TokenLoginReq);
        PacketIO.WriteString(p.Slice(4, AccountLimits.TokenBytes), Token);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out GwTokenLoginReq v)
    {
        if (p.Length != Size || !PacketIO.HasValidHeader(p, AccountPacketType.TokenLoginReq)) { v = default; return false; }
        v = new GwTokenLoginReq { Token = PacketIO.ReadString(p.Slice(4, AccountLimits.TokenBytes)) };
        return true;
    }
}

/// <summary>
/// 계정 요청의 응답. 비밀번호 로그인이 성공했을 때만 token 이 채워진다(재접속용, 만료는 expiresInSec 초 뒤).
/// [헤더 4][result u8][pad 3][accountId u64][expiresInSec u32][token 200]
/// </summary>
public struct GwAuthRes : IPacket
{
    public const int Size = 4 + 4 + 8 + 4 + AccountLimits.TokenBytes;
    static int IPacket.PacketSize => Size;
    public AccountResult Result;
    public ulong AccountId;
    public uint ExpiresInSec;
    public string Token;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AccountPacketType.AuthRes);
        p[4] = (byte)Result; p[5] = 0; p[6] = 0; p[7] = 0;
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(8), AccountId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16), ExpiresInSec);
        PacketIO.WriteString(p.Slice(20, AccountLimits.TokenBytes), Token);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out GwAuthRes v)
    {
        if (p.Length < Size) { v = default; return false; }
        v = new GwAuthRes
        {
            Result = (AccountResult)p[4],
            AccountId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(8)),
            ExpiresInSec = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)),
            Token = PacketIO.ReadString(p.Slice(20, AccountLimits.TokenBytes)),
        };
        return true;
    }
}

/// <summary>[헤더 4]</summary>
public struct GwCharListReq : IPacket
{
    public const int Size = 4;
    static int IPacket.PacketSize => Size;
    public readonly int Write(Span<byte> p) { PacketIO.WriteHeader(p, Size, AccountPacketType.CharListReq); return Size; }
}

/// <summary>캐릭터 한 명. [charId u64][heroId u32][level u32][name 32]</summary>
public struct GwCharEntry
{
    public const int Size = 8 + 4 + 4 + AccountLimits.NameBytes;
    public ulong CharId;
    public uint HeroId;
    public uint Level;
    public string Name;

    internal readonly void Write(Span<byte> p)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(p, CharId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), HeroId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Level);
        PacketIO.WriteString(p.Slice(16, AccountLimits.NameBytes), Name);
    }

    internal static GwCharEntry Read(ReadOnlySpan<byte> p) => new GwCharEntry
    {
        CharId = BinaryPrimitives.ReadUInt64LittleEndian(p),
        HeroId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)),
        Level = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
        Name = PacketIO.ReadString(p.Slice(16, AccountLimits.NameBytes)),
    };
}

/// <summary>캐릭터 목록. 크기가 고정이라 빈 칸은 0 으로 채우고 count 만큼만 유효하다. [헤더 4][result u8][count u8][pad 2][entries 8 * 48]</summary>
public struct GwCharListRes : IPacket
{
    public const int Size = 8 + AccountLimits.MaxListed * GwCharEntry.Size;
    static int IPacket.PacketSize => Size;
    public AccountResult Result;
    public GwCharEntry[]? Chars;

    public readonly int Write(Span<byte> p)
    {
        p.Slice(0, Size).Clear();
        PacketIO.WriteHeader(p, Size, AccountPacketType.CharListRes);
        p[4] = (byte)Result;
        int n = Math.Min(Chars?.Length ?? 0, AccountLimits.MaxListed);
        p[5] = (byte)n;
        for (int i = 0; i < n; ++i)
            Chars![i].Write(p.Slice(8 + i * GwCharEntry.Size));
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out GwCharListRes v)
    {
        if (p.Length < Size) { v = default; return false; }
        int n = Math.Min((int)p[5], AccountLimits.MaxListed);
        GwCharEntry[] chars = new GwCharEntry[n];
        for (int i = 0; i < n; ++i)
            chars[i] = GwCharEntry.Read(p.Slice(8 + i * GwCharEntry.Size));
        v = new GwCharListRes { Result = (AccountResult)p[4], Chars = chars };
        return true;
    }
}

/// <summary>[헤더 4][heroId u32][name 32]</summary>
public struct GwCharCreateReq : IPacket
{
    public const int Size = 4 + 4 + AccountLimits.NameBytes;
    static int IPacket.PacketSize => Size;
    public uint HeroId;
    public string Name;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, AccountPacketType.CharCreateReq);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), HeroId);
        PacketIO.WriteString(p.Slice(8, AccountLimits.NameBytes), Name);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out GwCharCreateReq v)
    {
        if (p.Length < Size) { v = default; return false; }
        v = new GwCharCreateReq
        {
            HeroId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(4)),
            Name = PacketIO.ReadString(p.Slice(8, AccountLimits.NameBytes)),
        };
        return true;
    }
}

/// <summary>성공하면 만들어진 캐릭터가 실린다. [헤더 4][result u8][pad 3][entry 48]</summary>
public struct GwCharCreateRes : IPacket
{
    public const int Size = 8 + GwCharEntry.Size;
    static int IPacket.PacketSize => Size;
    public AccountResult Result;
    public GwCharEntry Char;

    public readonly int Write(Span<byte> p)
    {
        p.Slice(0, Size).Clear();
        PacketIO.WriteHeader(p, Size, AccountPacketType.CharCreateRes);
        p[4] = (byte)Result;
        Char.Write(p.Slice(8));
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out GwCharCreateRes v)
    {
        if (p.Length < Size) { v = default; return false; }
        v = new GwCharCreateRes { Result = (AccountResult)p[4], Char = GwCharEntry.Read(p.Slice(8)) };
        return true;
    }
}
