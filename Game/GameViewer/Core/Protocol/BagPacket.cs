//***************************************************************************
// BagPacket.cs : 가방 확장 요청/결과(2089~2090)와 확장 규칙. 서버의 BagPackets.cs 와 같은 값(와이어 계약)이다.
// 가방은 처음 Base 칸이고, 재화(CurrencyId)를 내고 한 번에 ExpandSlots 칸씩 Max 칸까지 늘린다. n 번째 확장의 비용은 CostBase x n 이다.
// 서버가 모두 판정하고, 여기 값은 비용과 칸 수를 미리 보여 주기 위한 것이다(GameData 의 Const 표 BaseInventorySlots/MaxInventorySlots/BagExpand* 와 맞춘다).
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    public enum BagExpandResult : byte
    {
        Ok = 0, MaxStep = 1, NotEnough = 2, Dead = 3, Unknown = 4,
    }

    /// <summary>가방 확장 규칙. 단계 0 이 처음 상태이고, 단계 n 의 칸 수는 Base + n x ExpandSlots 이다.</summary>
    public static class BagRules
    {
        public const int Base = 24;
        public const int Max = 42;
        public const int ExpandSlots = 6;
        public const uint CurrencyId = 3;           // 레드 다이아
        public const uint CostBase = 50;

        public static int MaxStep { get { return (Max - Base) / ExpandSlots; } }
        public static int Clamp(int step) { return Math.Max(0, Math.Min(MaxStep, step)); }
        public static int SlotsAt(int step) { return Base + Clamp(step) * ExpandSlots; }

        /// <summary>지금 step 에서 한 단계 더 늘리는 데 드는 재화(끝까지 늘렸으면 0).</summary>
        public static uint CostToNext(int step) { return step >= MaxStep ? 0u : CostBase * (uint)(Clamp(step) + 1); }
    }

    /// <summary>가방 확장 요청(Client -> Zone, 2089). 내용 없음.</summary>
    public static class ZcBagExpandReq
    {
        public const ushort Type = 2089;
        public const int Size = 4;

        public static byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); return w.Finish(); }
    }

    /// <summary>가방 확장 결과(Zone -> Client, 2090). [헤더 4][result u8][step u8][slots u8][pad 1][nextCost u32]</summary>
    public sealed class ZcBagExpandRes
    {
        public const ushort Type = 2090;
        public const int Size = 12;

        public byte Result, Step, Slots;
        public uint NextCost;

        public static ZcBagExpandRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcBagExpandRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcBagExpandRes p = new ZcBagExpandRes();
            p.Result = r.U8(); p.Step = r.U8(); p.Slots = r.U8(); r.U8(); p.NextCost = r.U32();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Result); w.U8(Step); w.U8(Slots); w.U8(0); w.U32(NextCost); return w.Finish(); }

        public static string Text(byte result, int slots)
        {
            switch (result)
            {
                case (byte)BagExpandResult.Ok: return "가방이 " + slots + "칸이 되었습니다";
                case (byte)BagExpandResult.MaxStep: return "더 늘릴 수 없습니다";
                case (byte)BagExpandResult.NotEnough: return "재화가 부족합니다";
                case (byte)BagExpandResult.Dead: return "사망 중에는 할 수 없습니다";
                default: return "가방을 늘릴 수 없습니다";
            }
        }
    }
}
