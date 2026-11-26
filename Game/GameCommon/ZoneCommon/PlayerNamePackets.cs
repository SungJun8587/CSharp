// PlayerNamePackets.cs : 캐릭터 이름(닉네임) 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
//   - Gateway -> Zone(1102): 입장하는 캐릭터의 이름. 입장 요청(ZoneEnterReq) 바로 앞에 보낸다(상태 복원 패킷과 같은 순서 규칙).
//     이름은 계정 저장소가 정한 값이라 클라이언트가 속일 수 없다. Zone 은 이름을 ZonePlayer 에 담아 두기만 한다.
//   - Zone -> Client(2055): 시야에 들어온 플레이어의 이름과 계급(계급이 바뀌면 다시 온다). 그 플레이어의 스폰 통지 바로 뒤에 온다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class PlayerNamePacketType
{
    /// <summary>Gateway -> Zone: 입장할 캐릭터의 이름.</summary>
    public const ushort CharName = 1102;

    /// <summary>Zone -> Client: 플레이어 엔티티의 이름.</summary>
    public const ushort Notify = 2055;
}

public static class PlayerNameLimits
{
    /// <summary>이름 필드 바이트 수(UTF-8, NUL 포함). 계정 서버의 캐릭터 이름 필드와 같다.</summary>
    public const int Bytes = AccountLimits.NameBytes;
}

/// <summary>Gateway -> Zone 입장 캐릭터 이름. [헤더 4][charId u64][name 32]</summary>
public struct ZoneCharName : IPacket
{
    public const int Size = 12 + PlayerNameLimits.Bytes;

    public ulong CharId;
    public string Name;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PlayerNamePacketType.CharName);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), CharId);
        PacketIO.WriteString(p.Slice(12, PlayerNameLimits.Bytes), Name);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZoneCharName v)
    {
        if (p.Length < Size)
        {
            v = default;
            return false;
        }
        v = new ZoneCharName { CharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)), Name = PacketIO.ReadString(p.Slice(12, PlayerNameLimits.Bytes)) };
        return true;
    }
}

/// <summary>Zone -> Client 플레이어 이름과 계급. [헤더 4][entityId u64][name 32][rank u8][pad 3]</summary>
public struct ZcPlayerNameNotify : IPacket
{
    public const int Size = 12 + PlayerNameLimits.Bytes + 4;

    public ulong EntityId;
    public string Name;
    public byte Rank;                   // 계급(0 = 훈련병). 닉네임 앞에 계급 아이콘으로 보인다

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PlayerNamePacketType.Notify);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(4), EntityId);
        PacketIO.WriteString(p.Slice(12, PlayerNameLimits.Bytes), Name);
        p.Slice(12 + PlayerNameLimits.Bytes, 4).Clear();
        p[12 + PlayerNameLimits.Bytes] = Rank;
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPlayerNameNotify v)
    {
        if (p.Length < Size)
        {
            v = default;
            return false;
        }
        v = new ZcPlayerNameNotify { EntityId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(4)), Name = PacketIO.ReadString(p.Slice(12, PlayerNameLimits.Bytes)), Rank = p[12 + PlayerNameLimits.Bytes] };
        return true;
    }
}
