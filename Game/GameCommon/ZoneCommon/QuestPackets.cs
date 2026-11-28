// QuestPackets.cs : 퀘스트(임무) 요청/결과/현황 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 장신구(2081~2084) 다음인 2085~2088이다. Gateway는 2000 이상을 해석하지 않고 중계한다.
// 진행은 모두 서버가 판정한다: 클라이언트는 "무엇을 하고 싶다"만 보내고(받기/완료/포기/건너뛰기, NPC 와 대화, 창 열기), 현황은 서버가 알려 주는 대로만 보인다.
using System;
using System.Buffers.Binary;
using Game.Generated;

namespace Game.ZoneCommon;

public static class QuestPacketType
{
    /// <summary>Client -> Zone: 퀘스트 요청(받기, 완료, 포기, 건너뛰기, NPC 와 대화했다, 창을 열었다, 현황 다시 받기).</summary>
    public const ushort Req = 2085;

    /// <summary>Zone -> Client: 요청 결과, 또는 서버가 스스로 알리는 일(자동 시작, 자동 완료, 일일 초기화 ...).</summary>
    public const ushort Res = 2086;

    /// <summary>Zone -> Client: 퀘스트 현황 전체(진행 중인 것의 진행과 끝낸 것). 입장 때와 퀘스트 목록이 바뀔 때 보낸다.</summary>
    public const ushort Notify = 2087;

    /// <summary>Zone -> Client: 진행 한 줄이 바뀌었다(몬스터 처치처럼 잦은 변화는 이것만 보낸다).</summary>
    public const ushort Progress = 2088;
}

public enum QuestOp : byte
{
    // ---- Client -> Zone 요청 종류
    Accept = 1,         // 퀘스트를 받는다(Arg = 받을 NPC ID. NPC 없이 자동으로 시작하는 퀘스트는 서버가 알아서 시작하니 요청할 수 없다)
    Complete = 2,       // 보상을 받고 끝낸다(Arg = 완료할 NPC ID)
    Abandon = 3,        // 포기한다(서브/일일만)
    Skip = 4,           // 첫 걸음을 건너뛴다(보상 없음, QuestId 는 쓰지 않는다)
    Talk = 5,           // NPC 와 대화했다(Arg = NPC ID). 대화 목표를 채운다
    Window = 6,         // 창을 열었다(Arg = QuestData.Windows 의 순번). 창 열기 목표를 채운다
    Sync = 7,           // 현황을 다시 보내 달라

    // ---- Zone -> Client 알림 종류(서버가 스스로 보낸다)
    Started = 20,       // 퀘스트가 시작됐다(자동 시작)
    Completed = 21,     // 퀘스트가 완료됐다(보상 지급까지 끝났다). Extra 비트 1 = 보상 일부를 우편으로 보냈다
    Skipped = 22,       // 건너뛰기로 Extra 개를 완료 처리했다
    Expired = 23,       // 날이 바뀌어 일일 진행이 사라졌다(Extra = 정리한 수: 사라진 일일 진행 + 다시 받을 수 있게 된 일일 완료)
    Ready = 24,         // 목표를 모두 채웠다(완료 NPC 에게 가면 된다)
}

public enum QuestResult : byte
{
    Ok = 0,
    Unknown = 1,            // 없는 퀘스트/NPC/창이거나 알 수 없는 요청 종류
    AlreadyActive = 2,
    AlreadyDone = 3,
    PrereqMissing = 4,
    LevelLow = 5,
    TooMany = 6,            // 동시에 진행할 수 있는 수를 넘는다
    NotActive = 7,
    NotFinished = 8,
    NotAllowed = 9,         // 할 수 없는 종류(자동 시작 퀘스트를 요청, 본편 포기 ...)
    Dead = 10,              // 사망 중에는 할 수 없다
    TooFar = 11,            // 그 NPC 와 거리가 멀다
    WrongNpc = 12,          // 이 퀘스트를 받는/완료하는 NPC 가 아니다
    NothingToSkip = 13,     // 건너뛸 첫 걸음이 없다
    BagFull = 14,           // 보상 아이템을 둘 가방 자리도 우편함 자리도 없다(보상을 받지 않았다)
}

/// <summary>퀘스트 요청. [헤더 4][op u8][pad 3][questId u32][arg u32]</summary>
public struct ZcQuestReq : IPacket
{
    public const int Size = 16;

    public byte Op;             // QuestOp(요청 종류)
    public uint QuestId;
    public uint Arg;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, QuestPacketType.Req);
        p.Slice(4, Size - 4).Clear();
        p[4] = Op;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), QuestId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Arg);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcQuestReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcQuestReq { Op = p[4], QuestId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), Arg = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)) };
        return true;
    }
}

/// <summary>퀘스트 결과/알림. [헤더 4][op u8][result u8][pad 2][questId u32][extra u32]</summary>
public struct ZcQuestRes : IPacket
{
    public const int Size = 16;

    public byte Op;             // 요청에 답할 때는 요청한 QuestOp, 서버가 스스로 알릴 때는 알림 종류(Started ...)
    public byte Result;         // QuestResult
    public uint QuestId;
    public uint Extra;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, QuestPacketType.Res);
        p.Slice(4, Size - 4).Clear();
        p[4] = Op;
        p[5] = Result;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), QuestId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Extra);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcQuestRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcQuestRes { Op = p[4], Result = p[5], QuestId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), Extra = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)) };
        return true;
    }
}

/// <summary>
/// 퀘스트 현황 전체. 진행 중인 퀘스트(받은 순)의 목표별 진행과, 끝낸 퀘스트 ID 를 담는다. 끝낸 목록은 일일이 오늘 끝낸 것만 남아 있다.
/// 클라이언트는 이 목록과 퀘스트 표(선행/레벨)로 "지금 받을 수 있는 퀘스트"를 계산한다.
/// [헤더 4][activeCount u8][doneCount u8][pad 2][active 16 x (questId u16, pad u16, progress u16 x 8)][done 128 x questId u16]
/// </summary>
public struct ZcQuestNotify : IPacket
{
    public const int ActiveSize = 4 + PlayerState.MaxQuestObjectives * 2;
    public const int Size = 8 + PlayerState.MaxQuestActive * ActiveSize + PlayerState.MaxQuestDone * 2;       // 8 + 16 x 20 + 128 x 2 = 584

    public int ActiveCount;
    public ushort[] ActiveIds;              // PlayerState.MaxQuestActive 칸
    public ushort[][] Progress;             // 칸마다 PlayerState.MaxQuestObjectives 개
    public int DoneCount;
    public ushort[] DoneIds;                // PlayerState.MaxQuestDone 칸

    public static int PacketSize => Size;

    public static ZcQuestNotify Create()
    {
        ZcQuestNotify n = new ZcQuestNotify { ActiveIds = new ushort[PlayerState.MaxQuestActive], Progress = new ushort[PlayerState.MaxQuestActive][], DoneIds = new ushort[PlayerState.MaxQuestDone] };
        for (int i = 0; i < n.Progress.Length; ++i)
            n.Progress[i] = new ushort[PlayerState.MaxQuestObjectives];
        return n;
    }

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, QuestPacketType.Notify);
        p.Slice(4, Size - 4).Clear();
        int an = Math.Clamp(ActiveCount, 0, PlayerState.MaxQuestActive);
        int dn = Math.Clamp(DoneCount, 0, PlayerState.MaxQuestDone);
        p[4] = (byte)an;
        p[5] = (byte)dn;
        for (int i = 0; i < an; ++i)
        {
            int o = 8 + i * ActiveSize;
            BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(o), ActiveIds[i]);
            for (int k = 0; k < PlayerState.MaxQuestObjectives; ++k)
                BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(o + 4 + k * 2), Progress[i][k]);
        }
        int doneOffset = 8 + PlayerState.MaxQuestActive * ActiveSize;
        for (int i = 0; i < dn; ++i)
            BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(doneOffset + i * 2), DoneIds[i]);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcQuestNotify v)
    {
        v = default;
        if (p.Length < Size || p[4] > PlayerState.MaxQuestActive || p[5] > PlayerState.MaxQuestDone)
            return false;
        v = Create();
        v.ActiveCount = p[4];
        v.DoneCount = p[5];
        for (int i = 0; i < v.ActiveCount; ++i)
        {
            int o = 8 + i * ActiveSize;
            v.ActiveIds[i] = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(o));
            for (int k = 0; k < PlayerState.MaxQuestObjectives; ++k)
                v.Progress[i][k] = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(o + 4 + k * 2));
        }
        int doneOffset = 8 + PlayerState.MaxQuestActive * ActiveSize;
        for (int i = 0; i < v.DoneCount; ++i)
            v.DoneIds[i] = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(doneOffset + i * 2));
        return true;
    }
}

/// <summary>진행 한 줄의 변화. [헤더 4][questId u32][objectiveNo u8][pad u8][value u16]</summary>
public struct ZcQuestProgress : IPacket
{
    public const int Size = 12;

    public uint QuestId;
    public byte ObjectiveNo;        // 1..
    public ushort Value;            // 바뀐 뒤의 진행(목표 수량을 넘지 않는다)

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, QuestPacketType.Progress);
        p.Slice(4, Size - 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), QuestId);
        p[8] = ObjectiveNo;
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(10), Value);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcQuestProgress v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcQuestProgress { QuestId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(4)), ObjectiveNo = p[8], Value = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(10)) };
        return true;
    }
}
