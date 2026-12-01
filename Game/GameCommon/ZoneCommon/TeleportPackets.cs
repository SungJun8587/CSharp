// TeleportPackets.cs : 순간이동 캡슐 사용 요청/결과 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 가방 확장(2089~2090)과 출석(2091~2094) 다음인 2095~2096이다. Gateway는 2000 이상을 해석하지 않고 중계한다.
// 캡슐은 NPC/보스에게 자동 이동하는 중에만 쓴다. 목적지는 서버가 정하고(NPC 는 표의 자리, 보스는 출현 위치) 클라이언트가 보낸 좌표는 "어느 보스인지" 고르는 데만 쓴다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class TeleportPacketType
{
    /// <summary>Client -> Zone: 캡슐을 써서 NPC/보스 곁으로 순간이동하겠다는 요청.</summary>
    public const ushort Req = 2095;

    /// <summary>Zone -> Client: 결과(본인에게). 성공하면 위치 보정(ZcCorrectPosNotify, Teleported)이 따로 온다.</summary>
    public const ushort Res = 2096;
}

public enum TeleportKind : byte
{
    Npc = 1,        // TargetId = NPC 번호. 그 NPC 앞(대화 거리 안)으로
    Boss = 2,       // X, Y = 가려는 보스의 위치. 이 존에서 가장 가까운 보스 출현 위치 곁으로
}

public enum TeleportResult : byte
{
    Ok = 0,
    NotOwned = 1,       // 캡슐이 없다
    Dead = 2,           // 사망 중에는 쓸 수 없다
    NoTarget = 3,       // 목적지를 찾을 수 없다(다른 존의 NPC, 모르는 NPC, 이 존에 보스 출현 위치가 없다)
    Cooldown = 4,       // 재사용 대기 중
    Blocked = 5,        // 목적지 둘레에 설 자리가 없다
    NotUsable = 6,      // 순간이동 캡슐이 아니다
    Disabled = 7,       // 기절/속박 중에는 쓸 수 없다(군중 제어를 순간이동으로 풀 수 없다)
    InCombat = 8,       // 전투 중(때리거나 맞은 뒤 AccessoryData.CombatLockMs)에는 쓸 수 없다(전투를 피하는 수단이 되지 않게)
    TooClose = 9,       // 목적지가 가까우면(TeleportMinDistance 안) 쓸 수 없다. 걸어가면 된다
}

/// <summary>순간이동 요청. [헤더 4][kind u8][pad 3][itemId u32][targetId u32][x f32][y f32]</summary>
public struct ZcTeleportReq : IPacket
{
    public const int Size = 24;
    static int IPacket.PacketSize => Size;
    public byte Kind;
    public uint ItemId;
    public uint TargetId;
    public float X, Y;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, TeleportPacketType.Req);
        p[4] = Kind; p[5] = 0; p[6] = 0; p[7] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), ItemId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), TargetId);
        BinaryPrimitives.WriteSingleLittleEndian(p.Slice(16), X);
        BinaryPrimitives.WriteSingleLittleEndian(p.Slice(20), Y);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcTeleportReq v)
    {
        if (p.Length < Size) { v = default; return false; }
        v = new ZcTeleportReq
        {
            Kind = p[4],
            ItemId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)),
            TargetId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
            X = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(16)),
            Y = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(20)),
        };
        return true;
    }
}

/// <summary>순간이동 결과. [헤더 4][result u8][pad 3][itemId u32][remaining u32][cooldownMs u32]</summary>
public struct ZcTeleportRes : IPacket
{
    public const int Size = 20;
    static int IPacket.PacketSize => Size;
    public byte Result;
    public uint ItemId;
    public uint Remaining;      // 쓴 뒤 남은 캡슐 수
    public uint CooldownMs;     // Cooldown 이면 남은 시간

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, TeleportPacketType.Res);
        p[4] = Result; p[5] = 0; p[6] = 0; p[7] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), ItemId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Remaining);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16), CooldownMs);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcTeleportRes v)
    {
        if (p.Length < Size) { v = default; return false; }
        v = new ZcTeleportRes
        {
            Result = p[4],
            ItemId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)),
            Remaining = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
            CooldownMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)),
        };
        return true;
    }
}
