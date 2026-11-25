//***************************************************************************
// ShopPacket.cs : 상점 구매(2051~2052), 패키지 요청/결과, 상점 상태(2056~2059) 패킷. 서버의 ShopPackets.cs / PackagePackets.cs 와 같은 레이아웃이다.
//***************************************************************************
using System;
using System.Collections.Generic;

namespace GameViewer.Core.Protocol
{
    /// <summary>서버 ShopBuyResult 와 같은 값(와이어 계약).</summary>
    public enum ShopBuyResult : byte
    {
        Ok = 0, Unknown = 1, BadQuantity = 2, Dead = 3, NotEnough = 4, LimitReached = 5, BagFull = 6,
    }

    /// <summary>서버 PackageOp 와 같은 값.</summary>
    public enum PackageOp : byte
    {
        Buy = 1, Claim = 2, ClaimAll = 3,
    }

    /// <summary>서버 PackageResult 와 같은 값.</summary>
    public enum PackageResult : byte
    {
        Ok = 0, Unknown = 1, Dead = 2, AlreadyOwned = 3, NotOwned = 4, LevelLow = 5, NotEnough = 6, BagFull = 7, BadReward = 8, AlreadyClaimed = 9, NothingToClaim = 10,
    }

    /// <summary>상품 구매 요청(Client -> Zone, 2051). [헤더 4][productId u32][quantity u16][pad 2]</summary>
    public static class ZcShopBuyReq
    {
        public const ushort Type = 2051;
        public const int Size = 12;

        public static byte[] ToBytes(uint productId, ushort quantity)
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U32(productId); w.U16(quantity); w.U16(0);
            return w.Finish();
        }
    }

    /// <summary>구매 결과(Zone -> Client, 2052). Quantity 는 실제로 산 묶음 수(실패하면 0), DailyLeft 는 오늘 더 살 수 있는 묶음 수(한도가 없으면 uint.MaxValue). [헤더 4][result u8][pad 3][productId u32][quantity u32][dailyLeft u32]</summary>
    public sealed class ZcShopBuyRes
    {
        public const ushort Type = 2052;
        public const int Size = 20;

        public byte Result;
        public uint ProductId, Quantity, DailyLeft;

        public static ZcShopBuyRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcShopBuyRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcShopBuyRes p = new ZcShopBuyRes();
            p.Result = r.U8(); r.U8(); r.U16(); p.ProductId = r.U32(); p.Quantity = r.U32(); p.DailyLeft = r.U32();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Result); w.U8(0); w.U16(0); w.U32(ProductId); w.U32(Quantity); w.U32(DailyLeft); return w.Finish(); }

        public static string Text(byte result)
        {
            switch (result)
            {
                case (byte)ShopBuyResult.Ok: return "구매했습니다";
                case (byte)ShopBuyResult.Unknown: return "판매하지 않는 상품입니다";
                case (byte)ShopBuyResult.BadQuantity: return "수량이 맞지 않습니다";
                case (byte)ShopBuyResult.Dead: return "사망 중에는 살 수 없습니다";
                case (byte)ShopBuyResult.NotEnough: return "재화가 부족합니다";
                case (byte)ShopBuyResult.LimitReached: return "오늘 살 수 있는 수량을 넘었습니다";
                case (byte)ShopBuyResult.BagFull: return "가방에 공간이 부족합니다";
                default: return "구매하지 못했습니다(" + result + ")";
            }
        }
    }

    /// <summary>패키지 요청(Client -> Zone, 2056). 보상 하나는 Claim + No, 받을 수 있는 보상 전부는 ClaimAll. [헤더 4][op u8][pad 3][packageId u32][no u32]</summary>
    public static class ZcPackageReq
    {
        public const ushort Type = 2056;
        public const int Size = 16;

        public static byte[] ToBytes(PackageOp op, uint packageId, uint no)
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8((byte)op); w.U8(0); w.U16(0); w.U32(packageId); w.U32(no);
            return w.Finish();
        }
    }

    /// <summary>패키지 결과(Zone -> Client, 2057). ClaimedMask 는 처리 뒤 받은 보상 마스크(보상 번호 n 은 n-1 번 비트), Granted 는 이번에 받은 보상 수. [헤더 4][op u8][result u8][pad 2][packageId u32][claimedMask u32][granted u32]</summary>
    public sealed class ZcPackageRes
    {
        public const ushort Type = 2057;
        public const int Size = 20;

        public byte Op, Result;
        public uint PackageId, ClaimedMask, Granted;

        public static ZcPackageRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcPackageRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcPackageRes p = new ZcPackageRes();
            p.Op = r.U8(); p.Result = r.U8(); r.U16(); p.PackageId = r.U32(); p.ClaimedMask = r.U32(); p.Granted = r.U32();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Op); w.U8(Result); w.U16(0); w.U32(PackageId); w.U32(ClaimedMask); w.U32(Granted); return w.Finish(); }

        public static string Text(byte result)
        {
            switch (result)
            {
                case (byte)PackageResult.Ok: return "";
                case (byte)PackageResult.Unknown: return "없는 패키지입니다";
                case (byte)PackageResult.Dead: return "사망 중에는 할 수 없습니다";
                case (byte)PackageResult.AlreadyOwned: return "이미 구매한 패키지입니다";
                case (byte)PackageResult.NotOwned: return "구매하지 않은 패키지입니다";
                case (byte)PackageResult.LevelLow: return "레벨이 부족합니다";
                case (byte)PackageResult.NotEnough: return "재화가 부족합니다";
                case (byte)PackageResult.BagFull: return "가방에 공간이 부족합니다";
                case (byte)PackageResult.BadReward: return "받을 수 없는 보상입니다";
                case (byte)PackageResult.AlreadyClaimed: return "이미 받은 보상입니다";
                case (byte)PackageResult.NothingToClaim: return "지금 받을 수 있는 보상이 없습니다";
                default: return "처리하지 못했습니다(" + result + ")";
            }
        }
    }

    /// <summary>상점 상태 요청(Client -> Zone, 2058). 상점 창을 열 때 보낸다. [헤더 4][pad 4]</summary>
    public static class ZcShopStateReq
    {
        public const ushort Type = 2058;
        public const int Size = 8;

        public static byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U32(0); return w.Finish(); }
    }

    /// <summary>
    /// 상점 상태(Zone -> Client, 2059). 일일 한도가 있는 상품의 오늘 남은 구매 수와, 산 패키지의 받은 보상 마스크.
    /// 목록에 없는 한도 상품은 한도가 없고, 목록에 없는 패키지는 아직 사지 않았다.
    /// [헤더 4][limitCount u8][packageCount u8][pad 2][limits 8 x (productId u32, left u32)][packages 8 x (packageId u32, claimedMask u32)]
    /// </summary>
    public sealed class ZcShopStateNotify
    {
        public const ushort Type = 2059;
        public const int Size = 136;
        public const int MaxLimits = 8, MaxPackages = 8;

        public readonly List<KeyValuePair<uint, uint>> Limits = new List<KeyValuePair<uint, uint>>();        // (상품 ID, 남은 묶음 수)
        public readonly List<KeyValuePair<uint, uint>> Packages = new List<KeyValuePair<uint, uint>>();      // (패키지 ID, 받은 보상 마스크)

        public static ZcShopStateNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcShopStateNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            int ln = r.U8(), pn = r.U8(); r.U16();
            if (ln > MaxLimits || pn > MaxPackages) throw new PacketFormatException("ZcShopStateNotify bad count");
            ZcShopStateNotify p = new ZcShopStateNotify();
            for (int i = 0; i < MaxLimits; ++i) { uint id = r.U32(), left = r.U32(); if (i < ln) p.Limits.Add(new KeyValuePair<uint, uint>(id, left)); }
            for (int i = 0; i < MaxPackages; ++i) { uint id = r.U32(), mask = r.U32(); if (i < pn) p.Packages.Add(new KeyValuePair<uint, uint>(id, mask)); }
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8((byte)Limits.Count); w.U8((byte)Packages.Count); w.U16(0);
            for (int i = 0; i < MaxLimits; ++i) { if (i < Limits.Count) { w.U32(Limits[i].Key); w.U32(Limits[i].Value); } else { w.U32(0); w.U32(0); } }
            for (int i = 0; i < MaxPackages; ++i) { if (i < Packages.Count) { w.U32(Packages[i].Key); w.U32(Packages[i].Value); } else { w.U32(0); w.U32(0); } }
            return w.Finish();
        }
    }
}
