//***************************************************************************
// QuestPacket.cs : 퀘스트(임무) 패킷(2085~2088: 요청, 결과/알림, 현황 전체, 진행 한 줄). 서버의 GameCommon/ZoneCommon/QuestPackets.cs 와 같은 레이아웃이다.
// 생성 코드(Packet.xlsx)가 아니라 손으로 쓴 패킷이라 ZonePacketType 열거형에는 없다. 진행은 모두 서버가 판정하고, 클라이언트는 알려 주는 대로만 보인다.
//***************************************************************************
using System;
using System.Collections.Generic;

namespace GameViewer.Core.Protocol
{
    /// <summary>서버 QuestOp 와 같은 값(와이어 계약). 20 이상은 서버가 스스로 알리는 일이다.</summary>
    public enum QuestOp : byte
    {
        Accept = 1, Complete = 2, Abandon = 3, Skip = 4, Talk = 5, Window = 6, Sync = 7,
        Started = 20, Completed = 21, Skipped = 22, Expired = 23, Ready = 24,
    }

    /// <summary>서버 QuestResult 와 같은 값.</summary>
    public enum QuestResult : byte
    {
        Ok = 0, Unknown = 1, AlreadyActive = 2, AlreadyDone = 3, PrereqMissing = 4, LevelLow = 5, TooMany = 6, NotActive = 7, NotFinished = 8,
        NotAllowed = 9, Dead = 10, TooFar = 11, WrongNpc = 12, NothingToSkip = 13, BagFull = 14,
    }

    public static class QuestLimits
    {
        public const int MaxActive = 16, MaxObjectives = 8, MaxDone = 128;
    }

    public static class QuestText
    {
        public static string ResultText(byte r)
        {
            switch ((QuestResult)r)
            {
                case QuestResult.Ok: return "";
                case QuestResult.Unknown: return "알 수 없는 퀘스트입니다";
                case QuestResult.AlreadyActive: return "이미 진행 중인 퀘스트입니다";
                case QuestResult.AlreadyDone: return "이미 끝낸 퀘스트입니다";
                case QuestResult.PrereqMissing: return "먼저 끝내야 하는 퀘스트가 있습니다";
                case QuestResult.LevelLow: return "레벨이 부족합니다";
                case QuestResult.TooMany: return "동시에 진행할 수 있는 퀘스트 수를 넘었습니다";
                case QuestResult.NotActive: return "진행 중인 퀘스트가 아닙니다";
                case QuestResult.NotFinished: return "아직 목표를 다 채우지 못했습니다";
                case QuestResult.NotAllowed: return "할 수 없는 일입니다";
                case QuestResult.Dead: return "쓰러진 상태에서는 할 수 없습니다";
                case QuestResult.TooFar: return "NPC 와 너무 멉니다";
                case QuestResult.WrongNpc: return "이 퀘스트를 다루는 NPC 가 아닙니다";
                case QuestResult.NothingToSkip: return "건너뛸 첫 걸음이 없습니다";
                case QuestResult.BagFull: return "가방과 우편함이 가득 차 보상을 받을 수 없습니다";
                default: return "퀘스트를 처리하지 못했습니다(" + r + ")";
            }
        }
    }

    /// <summary>퀘스트 요청(Client -> Zone, 2085). [헤더 4][op u8][pad 3][questId u32][arg u32]</summary>
    public static class ZcQuestReq
    {
        public const ushort Type = 2085;
        public const int Size = 16;
        public static byte[] ToBytes(QuestOp op, uint questId, uint arg)
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8((byte)op); w.U8(0); w.U16(0); w.U32(questId); w.U32(arg);
            return w.Finish();
        }
    }

    /// <summary>퀘스트 결과/알림(Zone -> Client, 2086). [헤더 4][op u8][result u8][pad 2][questId u32][extra u32]</summary>
    public sealed class ZcQuestRes
    {
        public const ushort Type = 2086;
        public const int Size = 16;
        public byte Op, Result;
        public uint QuestId, Extra;

        public static ZcQuestRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcQuestRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcQuestRes p = new ZcQuestRes();
            p.Op = r.U8(); p.Result = r.U8(); r.U16(); p.QuestId = r.U32(); p.Extra = r.U32();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8(Op); w.U8(Result); w.U16(0); w.U32(QuestId); w.U32(Extra);
            return w.Finish();
        }
    }

    /// <summary>진행 중인 퀘스트 한 건과 목표별 진행(번호 순).</summary>
    public sealed class QuestEntry
    {
        public ushort QuestId;
        public readonly ushort[] Value = new ushort[QuestLimits.MaxObjectives];
    }

    /// <summary>
    /// 퀘스트 현황 전체(Zone -> Client, 2087). 진행 중인 퀘스트(받은 순)의 목표별 진행과 끝낸 퀘스트 ID(일일은 오늘 끝낸 것만).
    /// [헤더 4][activeCount u8][doneCount u8][pad 2][active 16 x (questId u16, pad u16, progress u16 x 8)][done 128 x questId u16]
    /// </summary>
    public sealed class ZcQuestNotify
    {
        public const ushort Type = 2087;
        public const int ActiveSize = 4 + QuestLimits.MaxObjectives * 2;
        public const int Size = 8 + QuestLimits.MaxActive * ActiveSize + QuestLimits.MaxDone * 2;      // 584
        public readonly List<QuestEntry> Active = new List<QuestEntry>();
        public readonly List<ushort> Done = new List<ushort>();

        public static ZcQuestNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcQuestNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            int an = r.U8(), dn = r.U8(); r.U16();
            if (an > QuestLimits.MaxActive || dn > QuestLimits.MaxDone) throw new PacketFormatException("ZcQuestNotify bad count");
            ZcQuestNotify p = new ZcQuestNotify();
            for (int i = 0; i < QuestLimits.MaxActive; ++i)
            {
                QuestEntry e = new QuestEntry();
                e.QuestId = r.U16(); r.U16();
                for (int k = 0; k < QuestLimits.MaxObjectives; ++k) e.Value[k] = r.U16();
                if (i < an) p.Active.Add(e);
            }
            for (int i = 0; i < QuestLimits.MaxDone; ++i)
            {
                ushort id = r.U16();
                if (i < dn) p.Done.Add(id);
            }
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8((byte)Active.Count); w.U8((byte)Done.Count); w.U16(0);
            for (int i = 0; i < QuestLimits.MaxActive; ++i)
            {
                QuestEntry e = i < Active.Count ? Active[i] : new QuestEntry();
                w.U16(e.QuestId); w.U16(0);
                for (int k = 0; k < QuestLimits.MaxObjectives; ++k) w.U16(e.Value[k]);
            }
            for (int i = 0; i < QuestLimits.MaxDone; ++i) w.U16(i < Done.Count ? Done[i] : (ushort)0);
            return w.Finish();
        }
    }

    /// <summary>진행 한 줄의 변화(Zone -> Client, 2088). [헤더 4][questId u32][objectiveNo u8][pad u8][value u16]</summary>
    public sealed class ZcQuestProgress
    {
        public const ushort Type = 2088;
        public const int Size = 12;
        public uint QuestId;
        public byte ObjectiveNo;        // 1..
        public ushort Value;

        public static ZcQuestProgress Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcQuestProgress too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcQuestProgress p = new ZcQuestProgress();
            p.QuestId = r.U32(); p.ObjectiveNo = r.U8(); r.U8(); p.Value = r.U16();
            return p;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U32(QuestId); w.U8(ObjectiveNo); w.U8(0); w.U16(Value);
            return w.Finish();
        }
    }
}
