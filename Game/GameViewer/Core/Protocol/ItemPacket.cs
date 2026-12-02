//***************************************************************************
// ItemPacket.cs : 가방 현황과 소모품 사용 패킷. 서버의 ItemPackets.cs 와 같은 레이아웃이다(번호 2040~2042).
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>소모품 사용 결과 사유(서버 ItemUseResult 와 같은 값).</summary>
    public static class ItemUseResult
    {
        public const byte Ok = 0, NotUsable = 1, NotOwned = 2, Cooldown = 3, Dead = 4, NoEffect = 5;

        public static string Text(byte r)
        {
            switch (r)
            {
                case Ok: return "";
                case NotUsable: return "사용할 수 없는 아이템입니다";
                case NotOwned: return "가지고 있지 않습니다";
                case Cooldown: return "아직 사용할 수 없습니다";
                case Dead: return "사망 중에는 사용할 수 없습니다";
                case NoEffect: return "지금은 효과가 없습니다";
            }
            return "실패(" + r + ")";
        }
    }

    /// <summary>소모품 사용 요청(Client -> Zone, 2040). [헤더 4][itemId u32]</summary>
    public static class ZcItemUseReq
    {
        public const ushort Type = 2040;
        public const int Size = 8;

        public static byte[] ToBytes(uint itemId)
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U32(itemId);
            return w.Finish();
        }
    }

    /// <summary>
    /// 사용 결과(Zone -> Client, 2041). 성공이면 Remaining 은 사용 뒤 수량, CooldownMs 는 이 아이템이 속한 재사용 대기 시간이다.
    /// Cooldown 거부면 CooldownMs 는 남은 시간이다. [헤더 4][result u8][pad 3][itemId u32][remaining u32][cooldownGroup u32][cooldownMs u32]
    /// </summary>
    public sealed class ZcItemUseResNotify
    {
        public const ushort Type = 2041;
        public const int Size = 24;

        public byte Result;
        public uint ItemId, Remaining, CooldownGroup, CooldownMs;

        public static ZcItemUseResNotify Parse(byte[] d)
        {
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcItemUseResNotify p = new ZcItemUseResNotify();
            p.Result = r.U8(); r.U8(); r.U16();
            p.ItemId = r.U32(); p.Remaining = r.U32(); p.CooldownGroup = r.U32(); p.CooldownMs = r.U32();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8(Result); w.U8(0); w.U16(0);
            w.U32(ItemId); w.U32(Remaining); w.U32(CooldownGroup); w.U32(CooldownMs);
            return w.Finish();
        }
    }

    /// <summary>가방 전체 현황(Zone -> Client, 2042). [헤더 4][count u8][bagStep u8][pad 2][(itemId u32, count u32) x 50]. bagStep 은 가방 확장 단계다.</summary>
    public sealed class ZcInventoryNotify
    {
        public const ushort Type = 2042;
        public const int MaxEntries = 50;           // 가방 칸 끝(42) + 칸 없음 아이템 여유(8)
        public const int Size = 8 + MaxEntries * 8;

        public byte BagStep;
        public uint[] ItemIds = new uint[0];
        public uint[] Counts = new uint[0];

        public static ZcInventoryNotify Parse(byte[] d)
        {
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            int n = r.U8();
            if (n > MaxEntries) throw new PacketFormatException("inventory count " + n);
            byte step = r.U8(); r.U16();
            ZcInventoryNotify p = new ZcInventoryNotify { BagStep = step, ItemIds = new uint[n], Counts = new uint[n] };
            for (int i = 0; i < n; ++i) { p.ItemIds[i] = r.U32(); p.Counts[i] = r.U32(); }
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8((byte)ItemIds.Length); w.U8(BagStep); w.U16(0);
            for (int i = 0; i < MaxEntries; ++i)
            {
                if (i < ItemIds.Length) { w.U32(ItemIds[i]); w.U32(Counts[i]); }
                else { w.U32(0); w.U32(0); }
            }
            return w.Finish();
        }
    }
}
