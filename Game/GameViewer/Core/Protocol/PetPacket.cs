//***************************************************************************
// PetPacket.cs : 판다 펫 통지 패킷. 서버의 PetPackets.cs 와 같은 레이아웃이다(번호 2045~2050).
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>서버 PetOpResult 와 같은 값(와이어 계약). 서버 시험과 뷰어 시험이 같은 값을 고정한다.</summary>
    public enum PetOpResult : byte
    {
        Ok = 0, Unknown = 1, NotOwned = 2, AlreadyOwned = 3, LevelTooLow = 4, NotEnough = 5, NotForSale = 6, PaidOnly = 7, Dead = 8,
    }

    /// <summary>
    /// 내 판다 펫 보유 현황(Zone -> Client, 2045). 입장 때와 얻거나 장착을 바꿀 때 본인에게 온다.
    /// [헤더 4][equipped u8][count u8][pad 2][(tier u8, level u8, pad u16, exp u32, expToNext u32) x 5]
    /// </summary>
    public sealed class ZcPetNotify
    {
        public const ushort Type = 2045;
        public const int MaxEntries = 5;
        public const int Size = 8 + MaxEntries * 12;

        public byte Equipped;                       // 장착한 단계(0이면 없음)
        public int Count;
        public byte[] Tiers = new byte[0], Levels = new byte[0];
        public uint[] Exps = new uint[0], ExpToNexts = new uint[0];

        public static ZcPetNotify Parse(byte[] d)
        {
            if (d.Length < Size) throw new PacketFormatException("pet notify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcPetNotify p = new ZcPetNotify();
            p.Equipped = r.U8();
            int n = r.U8();
            if (n > MaxEntries) throw new PacketFormatException("pet count " + n);
            r.U16();
            p.Count = n; p.Tiers = new byte[n]; p.Levels = new byte[n]; p.Exps = new uint[n]; p.ExpToNexts = new uint[n];
            for (int i = 0; i < n; ++i)
            {
                p.Tiers[i] = r.U8(); p.Levels[i] = r.U8(); r.U16(); p.Exps[i] = r.U32(); p.ExpToNexts[i] = r.U32();
            }
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            int n = Math.Min(Count, MaxEntries);
            w.U8(Equipped); w.U8((byte)n); w.U16(0);
            for (int i = 0; i < MaxEntries; ++i)
            {
                bool has = i < n;
                w.U8(has ? Tiers[i] : (byte)0); w.U8(has ? Levels[i] : (byte)0); w.U16(0); w.U32(has ? Exps[i] : 0u); w.U32(has ? ExpToNexts[i] : 0u);
            }
            return w.Finish();
        }

        /// <summary>장착한 판다의 레벨(없으면 0).</summary>
        /// <summary>장착한 판다의 칸 번호(없으면 -1).</summary>
        public int EquippedIndex { get { if (Equipped == 0) return -1; for (int i = 0; i < Count; ++i) if (Tiers[i] == Equipped) return i; return -1; } }

        public int EquippedLevel
        {
            get { for (int i = 0; i < Count; ++i) if (Tiers[i] == Equipped && Equipped != 0) return Levels[i]; return 0; }
        }
    }

    /// <summary>판다가 몬스터를 공격했다(Zone -> Client, 2050, 주변 플레이어에게). 연출용: 피해는 일반 피해 통지가 따로 온다. [헤더 4][ownerId u64][targetId u64][tier u8][pad 3][damage u32]</summary>
    public sealed class ZcPetAttackNotify
    {
        public const ushort Type = 2050;
        public const int Size = 28;

        public ulong OwnerId, TargetId;
        public byte Tier;
        public uint Damage;

        public static ZcPetAttackNotify Parse(byte[] d)
        {
            if (d.Length < Size) throw new PacketFormatException("pet attack too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcPetAttackNotify p = new ZcPetAttackNotify();
            p.OwnerId = r.U64(); p.TargetId = r.U64(); p.Tier = r.U8(); r.U8(); r.U16(); p.Damage = r.U32();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U64(OwnerId); w.U64(TargetId); w.U8(Tier); w.U8(0); w.U16(0); w.U32(Damage);
            return w.Finish();
        }
    }

    /// <summary>
    /// 판다가 먹이(대나무)를 먹고 경험치를 얻었다(Zone -> Client, 2049, 본인에게).
    /// [헤더 4][foodEntityId u64][itemId u32][tier u8][flags u8][level u16][gained u32][exp u32][expToNext u32][x f32][y f32][arriveMs u32]
    /// </summary>
    public sealed class ZcPetFeedNotify
    {
        public const ushort Type = 2049;
        public const int Size = 44;
        public const byte FlagLevelUp = 1, FlagMaxLevel = 2;

        public ulong FoodEntityId;
        public uint ItemId;
        public byte Tier, Flags;
        public ushort Level;
        public uint Gained, Exp, ExpToNext;
        public float X, Y;
        public uint ArriveMs;

        public bool LevelUp { get { return (Flags & FlagLevelUp) != 0; } }
        public bool MaxLevel { get { return (Flags & FlagMaxLevel) != 0; } }

        public static ZcPetFeedNotify Parse(byte[] d)
        {
            if (d.Length < Size) throw new PacketFormatException("pet feed too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcPetFeedNotify p = new ZcPetFeedNotify();
            p.FoodEntityId = r.U64(); p.ItemId = r.U32(); p.Tier = r.U8(); p.Flags = r.U8(); p.Level = r.U16();
            p.Gained = r.U32(); p.Exp = r.U32(); p.ExpToNext = r.U32(); p.X = r.F32(); p.Y = r.F32(); p.ArriveMs = r.U32();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U64(FoodEntityId); w.U32(ItemId); w.U8(Tier); w.U8(Flags); w.U16(Level);
            w.U32(Gained); w.U32(Exp); w.U32(ExpToNext); w.F32(X); w.F32(Y); w.U32(ArriveMs);
            return w.Finish();
        }
    }

    /// <summary>판다 장착 요청(Client -> Zone, 2046). tier 0 이면 해제. [헤더 4][tier u8][pad 3]</summary>
    public static class ZcPetEquipReq
    {
        public const ushort Type = 2046;
        public const int Size = 8;
        public static byte[] ToBytes(byte tier) { PacketWriter w = new PacketWriter(Type, Size); w.U8(tier); w.U8(0); w.U16(0); return w.Finish(); }
    }

    /// <summary>판다 구매 요청(Client -> Zone, 2047). [헤더 4][tier u8][pad 3]</summary>
    public static class ZcPetBuyReq
    {
        public const ushort Type = 2047;
        public const int Size = 8;
        public static byte[] ToBytes(byte tier) { PacketWriter w = new PacketWriter(Type, Size); w.U8(tier); w.U8(0); w.U16(0); return w.Finish(); }
    }

    /// <summary>구매/장착 결과(Zone -> Client, 2048). [헤더 4][op u8][result u8][tier u8][pad 1]</summary>
    public sealed class ZcPetResNotify
    {
        public const ushort Type = 2048;
        public const int Size = 8;
        public const byte OpBuy = 1, OpEquip = 2;
        public byte Op, Result, Tier;

        public static ZcPetResNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcPetResNotify too short");
            return new ZcPetResNotify { Op = d[4], Result = d[5], Tier = d[6] };
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Op); w.U8(Result); w.U8(Tier); w.U8(0); return w.Finish(); }

        /// <summary>결과 코드(PetOpResult)를 사람이 읽는 글로.</summary>
        public static string Text(byte result)
        {
            switch (result)
            {
                case (byte)PetOpResult.Ok: return "";
                case (byte)PetOpResult.Unknown: return "없는 판다입니다";
                case (byte)PetOpResult.NotOwned: return "갖고 있지 않은 판다입니다";
                case (byte)PetOpResult.AlreadyOwned: return "이미 갖고 있습니다";
                case (byte)PetOpResult.LevelTooLow: return "영웅 레벨이 모자랍니다";
                case (byte)PetOpResult.NotEnough: return "재화가 모자랍니다";
                case (byte)PetOpResult.NotForSale: return "레벨이 되면 자동으로 받는 판다입니다";
                case (byte)PetOpResult.PaidOnly: return "유료 재화 판다는 결제 서버에서 구매합니다";
                case (byte)PetOpResult.Dead: return "사망 중에는 바꿀 수 없습니다";
                default: return "처리하지 못했습니다(" + result + ")";
            }
        }
    }
}
