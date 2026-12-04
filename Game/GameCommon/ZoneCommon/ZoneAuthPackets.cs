// ZoneAuthPackets.cs : 존 서버가 Gateway에 등록하기 전에 하는 인증 패킷(챌린지-응답).
// Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다. 타입 번호는 생성된 ZoneServerPacketType(1001~1010), 상태 패킷(1100번대)과 겹치지 않게 1110번대를 쓴다.
// 흐름: 존 서버 접속 -> Gateway가 Challenge(무작위 16바이트)를 보냄 -> 존 서버가 Auth(HMAC-SHA256(공유 비밀, 도메인 || 챌린지))로 응답 -> 검증되면 등록 요청을 보낼 수 있다.
// 챌린지가 연결마다 달라서 엿본 응답을 다른 연결에 재사용할 수 없다. 비밀은 와이어에 오르지 않는다.
using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Game.Generated;

namespace Game.ZoneCommon;

public static class ZoneAuthPacketType
{
    /// <summary>Gateway -> Zone: 인증 챌린지. 인증을 켠 Gateway가 연결 직후 보낸다.</summary>
    public const ushort Challenge = 1110;

    /// <summary>Zone -> Gateway: 챌린지에 대한 HMAC 응답. 등록 요청보다 먼저 보낸다.</summary>
    public const ushort Auth = 1111;
}

/// <summary>존 서버 연결 인증. 비밀 키 도출, 응답 계산/검증, 패킷 조립/분해.</summary>
public static class ZoneAuth
{
    public const int ChallengeBytes = 16;
    public const int MacBytes = 32;
    public const int MinSecretLength = 16;
    public const int ChallengeSize = PacketIO.HeaderSize + ChallengeBytes;
    public const int AuthSize = PacketIO.HeaderSize + MacBytes;

    private static readonly byte[] Domain = Encoding.ASCII.GetBytes("zone-link-v1");

    /// <summary>설정의 비밀 문자열을 키 바이트로 바꾼다. 비었거나 짧으면 null(인증 안 씀/잘못된 설정은 호출자가 판단).</summary>
    public static byte[]? KeyFrom(string? secret) => string.IsNullOrEmpty(secret) ? null : Encoding.UTF8.GetBytes(secret);

    public static byte[] NewChallenge() => RandomNumberGenerator.GetBytes(ChallengeBytes);

    /// <summary>챌린지에 대한 응답값. 도메인 접두를 붙여 같은 비밀을 다른 용도(계정 토큰 등)에 쓰더라도 값이 섞이지 않게 한다.</summary>
    public static byte[] ComputeMac(byte[] key, ReadOnlySpan<byte> challenge)
    {
        byte[] msg = new byte[Domain.Length + challenge.Length];
        Domain.CopyTo(msg, 0);
        challenge.CopyTo(msg.AsSpan(Domain.Length));
        return HMACSHA256.HashData(key, msg);
    }

    /// <summary>응답이 맞는지 상수 시간으로 비교한다.</summary>
    public static bool Verify(byte[] key, ReadOnlySpan<byte> challenge, ReadOnlySpan<byte> mac)
        => mac.Length == MacBytes && CryptographicOperations.FixedTimeEquals(ComputeMac(key, challenge), mac);

    public static byte[] BuildChallenge(ReadOnlySpan<byte> challenge)
    {
        if (challenge.Length != ChallengeBytes) throw new ArgumentException("Invalid authentication field length.", nameof(challenge));
        byte[] p = new byte[ChallengeSize];
        PacketIO.WriteHeader(p, ChallengeSize, ZoneAuthPacketType.Challenge);
        challenge.CopyTo(p.AsSpan(PacketIO.HeaderSize));
        return p;
    }

    public static bool TryReadChallenge(ReadOnlySpan<byte> packet, out ReadOnlySpan<byte> challenge)
    {
        challenge = default;
        if (packet.Length != ChallengeSize || !PacketIO.HasValidHeader(packet, ZoneAuthPacketType.Challenge))
            return false;
        challenge = packet.Slice(PacketIO.HeaderSize, ChallengeBytes);
        return true;
    }

    public static byte[] BuildAuth(ReadOnlySpan<byte> mac)
    {
        if (mac.Length != MacBytes) throw new ArgumentException("Invalid authentication field length.", nameof(mac));
        byte[] p = new byte[AuthSize];
        PacketIO.WriteHeader(p, AuthSize, ZoneAuthPacketType.Auth);
        mac.CopyTo(p.AsSpan(PacketIO.HeaderSize));
        return p;
    }

    public static bool TryReadAuth(ReadOnlySpan<byte> packet, out ReadOnlySpan<byte> mac)
    {
        mac = default;
        if (packet.Length != AuthSize || !PacketIO.HasValidHeader(packet, ZoneAuthPacketType.Auth))
            return false;
        mac = packet.Slice(PacketIO.HeaderSize, MacBytes);
        return true;
    }
}
