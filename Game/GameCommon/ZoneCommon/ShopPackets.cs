// ShopPackets.cs : 상점 구매 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 판다 펫(2045~2050) 다음인 2051~2052를 쓴다. Gateway는 2000 이상을 해석하지 않고 중계한다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class ShopPacketType
{
    /// <summary>Client -> Zone: 상품 구매 요청.</summary>
    public const ushort BuyReq = 2051;

    /// <summary>Zone -> Client: 구매 결과(본인에게).</summary>
    public const ushort BuyRes = 2052;
}

public enum ShopBuyResult : byte
{
    Ok = 0,
    Unknown = 1,        // 없는 상품이다
    BadQuantity = 2,    // 수량이 1~ShopData.MaxQuantity 가 아니다
    Dead = 3,           // 사망 중에는 살 수 없다
    NotEnough = 4,      // 재화가 모자란다
    LimitReached = 5,   // 오늘 살 수 있는 수량을 넘는다
    BagFull = 6,        // 가방 칸이 없거나 한 종류의 최대 수량을 넘는다
}

/// <summary>상품 구매 요청. [헤더 4][productId u32][quantity u16][pad 2] (quantity 개 묶음을 산다)</summary>
public struct ZcShopBuyReq : IPacket
{
    public const int Size = 12;

    public uint ProductId;
    public ushort Quantity;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, ShopPacketType.BuyReq);
        p.Slice(4, Size - 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), ProductId);
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(8), Quantity);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcShopBuyReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcShopBuyReq { ProductId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(4)), Quantity = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(8)) };
        return true;
    }
}

/// <summary>구매 결과. DailyLeft 는 오늘 더 살 수 있는 묶음 수(일일 한도가 없는 상품이면 uint.MaxValue). [헤더 4][result u8][pad 3][productId u32][quantity u32][dailyLeft u32]</summary>
public struct ZcShopBuyRes : IPacket
{
    public const int Size = 20;

    public byte Result;         // ShopBuyResult
    public uint ProductId;
    public uint Quantity;       // 실제로 산 묶음 수(실패하면 0)
    public uint DailyLeft;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, ShopPacketType.BuyRes);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), ProductId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Quantity);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16), DailyLeft);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcShopBuyRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcShopBuyRes
        {
            Result = p[4],
            ProductId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)),
            Quantity = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
            DailyLeft = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)),
        };
        return true;
    }
}
