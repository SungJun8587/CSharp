// PackagePackets.cs : 패키지 상품 요청/결과와 상점 상태 통지. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 플레이어 이름(2055) 다음인 2056~2059를 쓴다. Gateway는 2000 이상을 해석하지 않고 중계한다.
// 클라이언트의 GameViewer/Core/Protocol/ShopPacket.cs 가 같은 레이아웃을 쓴다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class PackagePacketType
{
    /// <summary>Client -> Zone: 패키지 구매/보상 받기 요청.</summary>
    public const ushort Req = 2056;

    /// <summary>Zone -> Client: 요청 결과(본인에게).</summary>
    public const ushort Res = 2057;

    /// <summary>Client -> Zone: 상점 상태(남은 일일 한도, 산 패키지) 요청. 상점 창을 열 때 보낸다.</summary>
    public const ushort StateReq = 2058;

    /// <summary>Zone -> Client: 상점 상태. 입장 때와 상태 요청에 답해 보낸다.</summary>
    public const ushort StateNotify = 2059;
}

public enum PackageOp : byte
{
    Buy = 1,        // 패키지를 산다(No 는 쓰지 않는다)
    Claim = 2,      // 보상 하나를 받는다(No)
    ClaimAll = 3,   // 지금 받을 수 있는 보상을 모두 받는다
}

public enum PackageResult : byte
{
    Ok = 0,
    Unknown = 1,            // 없는 패키지이거나 알 수 없는 요청 종류
    Dead = 2,               // 사망 중에는 할 수 없다
    AlreadyOwned = 3,       // 이미 산 패키지다
    NotOwned = 4,           // 사지 않은 패키지의 보상은 받을 수 없다
    LevelLow = 5,           // 영웅 레벨이 모자란다(구매 최소 레벨 또는 보상 레벨)
    NotEnough = 6,          // 재화가 모자란다
    BagFull = 7,            // 가방 칸이 없거나 한 종류의 최대 수량을 넘는다(아무것도 받지 않는다)
    BadReward = 8,          // 없는 보상 번호이거나 구매 즉시 지급 보상이다
    AlreadyClaimed = 9,     // 이미 받은 보상이다
    NothingToClaim = 10,    // 모두 받기에서 지금 받을 보상이 없다
}

/// <summary>패키지 요청. [헤더 4][op u8][pad 3][packageId u32][no u32]</summary>
public struct ZcPackageReq : IPacket
{
    public const int Size = 16;

    public byte Op;             // PackageOp
    public uint PackageId;
    public uint No;             // Claim 일 때 보상 번호

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PackagePacketType.Req);
        p.Slice(4, Size - 4).Clear();
        p[4] = Op;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), PackageId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), No);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPackageReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcPackageReq { Op = p[4], PackageId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), No = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)) };
        return true;
    }
}

/// <summary>패키지 결과. ClaimedMask 는 처리 뒤 이 패키지에서 받은 보상의 마스크(사지 않았으면 0), Granted 는 이번에 받은 보상 수. [헤더 4][op u8][result u8][pad 2][packageId u32][claimedMask u32][granted u32]</summary>
public struct ZcPackageRes : IPacket
{
    public const int Size = 20;

    public byte Op;             // 요청한 PackageOp
    public byte Result;         // PackageResult
    public uint PackageId;
    public uint ClaimedMask;
    public uint Granted;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PackagePacketType.Res);
        p.Slice(4, Size - 4).Clear();
        p[4] = Op;
        p[5] = Result;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), PackageId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), ClaimedMask);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16), Granted);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcPackageRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcPackageRes
        {
            Op = p[4],
            Result = p[5],
            PackageId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)),
            ClaimedMask = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
            Granted = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)),
        };
        return true;
    }
}

/// <summary>상점 상태 요청. [헤더 4][pad 4]</summary>
public struct ZcShopStateReq : IPacket
{
    public const int Size = 8;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PackagePacketType.StateReq);
        p.Slice(4, Size - 4).Clear();
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcShopStateReq v)
    {
        v = default;
        return p.Length >= Size;
    }
}

/// <summary>
/// 상점 상태. 일일 한도가 있는 상품의 오늘 남은 구매 수(상품 ID, 남은 묶음 수)와, 산 패키지(패키지 ID, 받은 보상 마스크)를 알린다.
/// 목록에 없는 한도 상품은 한도가 없는 상품이고, 목록에 없는 패키지는 아직 사지 않은 패키지다. 배열은 LimitCount/PackageCount 개까지만 뜻이 있다.
/// [헤더 4][limitCount u8][packageCount u8][pad 2][limits 8 x (productId u32, left u32)][packages 8 x (packageId u32, claimedMask u32)]
/// </summary>
public struct ZcShopStateNotify : IPacket
{
    public const int Size = 4 + 4 + PlayerState.MaxShopLimits * 8 + PlayerState.MaxPackages * 8;      // 136

    public int LimitCount;
    public uint[] ProductIds;           // PlayerState.MaxShopLimits 칸
    public uint[] Left;
    public int PackageCount;
    public uint[] PackageIds;           // PlayerState.MaxPackages 칸
    public uint[] ClaimedMasks;

    public static int PacketSize => Size;

    public static ZcShopStateNotify Create() => new ZcShopStateNotify
    {
        ProductIds = new uint[PlayerState.MaxShopLimits],
        Left = new uint[PlayerState.MaxShopLimits],
        PackageIds = new uint[PlayerState.MaxPackages],
        ClaimedMasks = new uint[PlayerState.MaxPackages],
    };

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, PackagePacketType.StateNotify);
        p.Slice(4, Size - 4).Clear();
        int ln = Math.Clamp(LimitCount, 0, PlayerState.MaxShopLimits);
        int pn = Math.Clamp(PackageCount, 0, PlayerState.MaxPackages);
        p[4] = (byte)ln;
        p[5] = (byte)pn;
        for (int i = 0; i < ln; ++i)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8 + i * 8), ProductIds[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12 + i * 8), Left[i]);
        }
        int po = 8 + PlayerState.MaxShopLimits * 8;
        for (int i = 0; i < pn; ++i)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(po + i * 8), PackageIds[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(po + 4 + i * 8), ClaimedMasks[i]);
        }
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcShopStateNotify v)
    {
        v = default;
        if (p.Length < Size || p[4] > PlayerState.MaxShopLimits || p[5] > PlayerState.MaxPackages)
            return false;
        v = Create();
        v.LimitCount = p[4];
        v.PackageCount = p[5];
        for (int i = 0; i < v.LimitCount; ++i)
        {
            v.ProductIds[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8 + i * 8));
            v.Left[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12 + i * 8));
        }
        int po = 8 + PlayerState.MaxShopLimits * 8;
        for (int i = 0; i < v.PackageCount; ++i)
        {
            v.PackageIds[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(po + i * 8));
            v.ClaimedMasks[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(po + 4 + i * 8));
        }
        return true;
    }
}
