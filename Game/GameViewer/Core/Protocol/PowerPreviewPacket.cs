//***************************************************************************
// PowerPreviewPacket.cs : 전투력 미리보기 패킷. 서버의 PowerPreviewPackets.cs 와 같은 레이아웃이다(번호 2073~2074).
// "이걸 바꾸면 전투력이 얼마나 달라지는가"를 묻는다. 읽기 전용이고 관리 명령이 아니라 서버 설정과 상관없이 항상 답한다.
// 지금은 판다만 있다: 가진 판다마다 장착하면, 한 레벨 오르면 달라지는 전투력(지금 값과의 차이)을 한 번에 받는다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    public enum PowerPreviewKind : byte { Pets = 1 }

    /// <summary>전투력 미리보기 요청(Client -> Zone, 2073). [헤더 4][kind u8][pad 3]</summary>
    public static class ZcPowerPreviewReq
    {
        public const ushort Type = 2073;
        public const int Size = 8;

        public static byte[] ToBytes(PowerPreviewKind kind)
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8((byte)kind); w.U8(0); w.U16(0);
            return w.Finish();
        }
    }

    /// <summary>한 판다의 미리보기. EquipDelta = 지금 장착하면, LevelDelta = 장착한 채 한 레벨 오르면 달라지는 전투력(음수 가능).</summary>
    public struct PowerPreviewPet
    {
        public const byte FlagMaxLevel = 1;
        public byte Tier, Flags;
        public int EquipDelta, LevelDelta;
        public bool MaxLevel { get { return (Flags & FlagMaxLevel) != 0; } }
    }

    /// <summary>
    /// 전투력 미리보기 결과(Zone -> Client, 2074). 실패(Result != 0)면 나머지는 0.
    /// [헤더 4][result u8][kind u8][count u8][pad 1][current u32][(tier u8, flags u8, pad 2, equipDelta i32, levelDelta i32) x 5]
    /// </summary>
    public sealed class ZcPowerPreviewRes
    {
        public const ushort Type = 2074;
        public const int MaxEntries = 5;
        public const int Size = 12 + MaxEntries * 12;

        public byte Result, Kind;
        public uint Current;
        public PowerPreviewPet[] Pets = new PowerPreviewPet[0];

        public static ZcPowerPreviewRes Parse(byte[] d)
        {
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcPowerPreviewRes v = new ZcPowerPreviewRes { Result = r.U8(), Kind = r.U8() };
            int n = Math.Min((int)r.U8(), MaxEntries); r.U8();
            v.Current = r.U32();
            v.Pets = new PowerPreviewPet[n];
            for (int i = 0; i < n; ++i)
            {
                PowerPreviewPet e = new PowerPreviewPet { Tier = r.U8(), Flags = r.U8() };
                r.U16();
                e.EquipDelta = r.I32(); e.LevelDelta = r.I32();
                v.Pets[i] = e;
            }
            return v;
        }

        /// <summary>tier 의 미리보기, 없으면 false.</summary>
        public bool TryGet(byte tier, out PowerPreviewPet e)
        {
            for (int i = 0; i < Pets.Length; ++i) if (Pets[i].Tier == tier) { e = Pets[i]; return true; }
            e = default(PowerPreviewPet);
            return false;
        }
    }
}
