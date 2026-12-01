//***************************************************************************
// TeleportPacket.cs : 순간이동 캡슐 사용 요청/결과(2095~2096). 서버의 TeleportPackets.cs 와 같은 레이아웃이다.
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    public static class TeleportKind
    {
        public const byte Npc = 1, Boss = 2;
    }

    public static class TeleportResult
    {
        public const byte Ok = 0, NotOwned = 1, Dead = 2, NoTarget = 3, Cooldown = 4, Blocked = 5, NotUsable = 6, Disabled = 7, InCombat = 8, TooClose = 9;

        public static string Text(byte r)
        {
            switch (r)
            {
                case Ok: return "";
                case NotOwned: return "순간이동 캡슐이 없습니다";
                case Dead: return "사망 중에는 사용할 수 없습니다";
                case NoTarget: return "이동할 곳을 찾을 수 없습니다";
                case Cooldown: return "아직 사용할 수 없습니다";
                case Blocked: return "목적지 근처에 설 자리가 없습니다";
                case NotUsable: return "사용할 수 없는 아이템입니다";
                case Disabled: return "기절/속박 중에는 사용할 수 없습니다";
                case InCombat: return "전투 중에는 사용할 수 없습니다";
                case TooClose: return "가까운 곳은 걸어서 가세요";
            }
            return "실패(" + r + ")";
        }
    }

    /// <summary>순간이동 요청(Client -> Zone, 2095). [헤더 4][kind u8][pad 3][itemId u32][targetId u32][x f32][y f32]. NPC 는 targetId, 보스는 x/y(가려는 보스 위치)를 쓴다.</summary>
    public static class ZcTeleportReq
    {
        public const ushort Type = 2095;
        public const int Size = 24;

        public static byte[] ToBytes(byte kind, uint itemId, uint targetId, float x, float y)
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8(kind); w.U8(0); w.U8(0); w.U8(0);
            w.U32(itemId); w.U32(targetId); w.F32(x); w.F32(y);
            return w.Finish();
        }
    }

    /// <summary>순간이동 결과(Zone -> Client, 2096). [헤더 4][result u8][pad 3][itemId u32][remaining u32][cooldownMs u32]</summary>
    public sealed class ZcTeleportRes
    {
        public const ushort Type = 2096;
        public const int Size = 20;

        public byte Result;
        public uint ItemId, Remaining, CooldownMs;

        public static ZcTeleportRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcTeleportRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcTeleportRes p = new ZcTeleportRes();
            p.Result = r.U8(); r.U8(); r.U16();
            p.ItemId = r.U32(); p.Remaining = r.U32(); p.CooldownMs = r.U32();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8(Result); w.U8(0); w.U16(0); w.U32(ItemId); w.U32(Remaining); w.U32(CooldownMs);
            return w.Finish();
        }
    }
}
