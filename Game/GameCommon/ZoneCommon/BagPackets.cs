// BagPackets.cs : 가방 확장 요청/결과 패킷과 규칙. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 퀘스트(2085~2088) 다음인 2089~2090이다. Gateway는 2000 이상을 해석하지 않고 중계한다.
// 가방은 처음 BaseInventorySlots 칸이고, 재화(BagExpandCurrencyId)를 내고 한 번에 BagExpandSlots 칸씩 MaxInventorySlots 까지 늘릴 수 있다.
// 늘린 단계(BagStep)는 캐릭터에 저장되는 영구 상태다. 서버가 모두 판정하고, 클라이언트는 "한 단계 늘리겠다"만 보낸다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class BagPacketType
{
    /// <summary>Client -> Zone: 가방을 한 단계 늘리겠다는 요청(내용 없음).</summary>
    public const ushort ExpandReq = 2089;

    /// <summary>Zone -> Client: 확장 결과. 성공하면 가방 현황(ZcInventoryNotify)과 재화 통지가 따로 온다.</summary>
    public const ushort ExpandRes = 2090;
}

public enum BagExpandResult : byte
{
    Ok = 0,
    MaxStep = 1,        // 더 늘릴 수 없다(이미 끝까지 늘렸다)
    NotEnough = 2,      // 재화가 모자란다
    Dead = 3,           // 사망 중에는 할 수 없다
    Unknown = 4,        // 확장 재화가 표에 없다
}

/// <summary>가방 확장 규칙(서버와 시험이 같이 쓴다). 단계 0 이 처음 상태이고, 단계 n 의 칸 수는 Base + n x ExpandSlots 이다.</summary>
public static class BagRules
{
    // 가방 상수(Definitions.xlsx Const 표)가 어긋나면 컴파일이 멈춘다(상수 나눗셈): 저장 상태가 끝까지 늘린 칸 수를 담을 수 있고(PlayerState.MaxItems),
    // 확장이 한 번에 BagExpandSlots(1 이상)칸씩 정확히 MaxInventorySlots 에 닿는다.
    private const int LimitsMatch = 1 / (PlayerState.MaxItems >= GameConsts.MaxInventorySlots + PlayerState.NoSlotReserve && GameConsts.BagExpandSlots > 0
        && GameConsts.MaxInventorySlots >= GameConsts.BaseInventorySlots && (GameConsts.MaxInventorySlots - GameConsts.BaseInventorySlots) % GameConsts.BagExpandSlots == 0 ? 1 : 0);

    /// <summary>끝까지 늘렸을 때의 단계.</summary>
    public static int MaxStep => (int)((GameConsts.MaxInventorySlots - GameConsts.BaseInventorySlots) / Math.Max(1u, GameConsts.BagExpandSlots));

    /// <summary>범위 안으로 맞춘 단계.</summary>
    public static int Clamp(int step) => Math.Max(0, Math.Min(MaxStep, step));

    /// <summary>그 단계의 가방 칸 수.</summary>
    public static int SlotsAt(int step) => (int)GameConsts.BaseInventorySlots + Clamp(step) * (int)GameConsts.BagExpandSlots;

    /// <summary>지금 step 에서 한 단계 더 늘리는 데 드는 재화(끝까지 늘렸으면 0). n 번째 확장은 기본 비용 x n 이다.</summary>
    public static uint CostToNext(int step) => step >= MaxStep ? 0u : GameConsts.BagExpandCostBase * (uint)(Clamp(step) + 1);
}

/// <summary>가방 확장 결과. [헤더 4][result u8][step u8][slots u8][pad 1][nextCost u32]</summary>
public struct ZcBagExpandRes : IPacket
{
    public const int Size = 12;

    public byte Result;
    public byte Step;           // 결과를 반영한 뒤의 단계
    public byte Slots;          // 결과를 반영한 뒤의 칸 수
    public uint NextCost;       // 다음 단계의 비용(끝까지 늘렸으면 0)

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, BagPacketType.ExpandRes);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result; p[5] = Step; p[6] = Slots;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), NextCost);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcBagExpandRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcBagExpandRes { Result = p[4], Step = p[5], Slots = p[6], NextCost = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)) };
        return true;
    }
}

/// <summary>가방 확장 요청(내용 없음). [헤더 4]</summary>
public struct ZcBagExpandReq : IPacket
{
    public const int Size = 4;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, BagPacketType.ExpandReq);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcBagExpandReq v)
    {
        v = default;
        return p.Length >= Size;
    }
}
