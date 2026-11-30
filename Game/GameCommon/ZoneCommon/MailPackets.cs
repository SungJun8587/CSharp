// MailPackets.cs : 우편(캐릭터마다 받은 우편함)의 저장 기록과 클라이언트 <-> 존 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 패키지(2056~2059) 다음인 2060~2065를 쓴다. Gateway는 2000 이상을 해석하지 않고 중계한다.
// 우편은 제목/내용, 받은 때(ReceivedAt), 받을 수 있는 기한(ExpireAt, 0 이면 무제한), 보상을 받은 때(ClaimedAt, 0 이면 아직)와 보상으로 이루어진다.
// 보상은 패키지(번호만)나 단품(아이템 번호, 수량) 중 하나이며 둘을 섞을 수 없다. 시각은 모두 유닉스 초(UTC)다.
// 클라이언트의 GameViewer/Core/Protocol/MailPacket.cs 가 같은 레이아웃을 쓴다.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using Game.Generated;

namespace Game.ZoneCommon;

public static class MailPacketType
{
    /// <summary>Zone -> Client: 우편함 전체(입장 때, 목록 요청, 우편이 바뀔 때).</summary>
    public const ushort Notify = 2060;

    /// <summary>Client -> Zone: 우편함 다시 받기 요청(우편함 창을 열 때).</summary>
    public const ushort ListReq = 2061;

    /// <summary>Client -> Zone: 읽기/받기/모두 받기/읽은 우편 지우기.</summary>
    public const ushort Req = 2062;

    /// <summary>Zone -> Client: 요청 결과(본인에게).</summary>
    public const ushort Res = 2063;

    /// <summary>Client -> Zone: 우편 보내기(관리 명령. 존의 AdminCommands 가 켜져 있을 때만).</summary>
    public const ushort SendReq = 2064;

    /// <summary>Zone -> Client: 우편 보내기 결과(요청자에게만).</summary>
    public const ushort SendRes = 2065;
}

public enum MailKind : byte
{
    Package = 1,    // 보상 = 패키지 번호들(수량 없음). 받으면 그 패키지를 무료로 얻는다(구매한 것과 같다)
    Item = 2,       // 보상 = (아이템 번호, 수량)들
}

public enum MailOp : byte
{
    Read = 1,       // 읽음으로 표시(MailId)
    Claim = 2,      // 보상 받기(MailId)
    ClaimAll = 3,   // 받을 수 있는 우편의 보상을 모두 받는다
    DeleteRead = 4, // 읽고 보상까지 받은 우편을 지운다
}

public enum MailResult : byte
{
    Ok = 0,
    Unknown = 1,        // 알 수 없는 요청 종류
    NotFound = 2,       // 없는 우편(기한이 지나 지워졌을 수 있다)
    AlreadyClaimed = 3, // 이미 받은 우편
    Expired = 4,        // 받을 수 있는 기한이 지났다(우편은 지워진다)
    BagFull = 5,        // 가방 칸이 없거나 한 종류의 최대 수량을 넘는다(아무것도 받지 않는다)
    AlreadyOwned = 6,   // 보상 패키지를 모두 이미 갖고 있다
    SlotFull = 7,       // 패키지를 더 가질 수 없다
    NothingToClaim = 8, // 모두 받기/지우기에서 처리할 우편이 없다
    Leaving = 9,        // 퇴장 중
}

public enum MailSendResult : byte
{
    Ok = 0,
    Disabled = 1,       // 이 서버는 관리 명령을 받지 않는다
    BadArg = 2,         // 종류/기한/보상/제목이 맞지 않는다
    NoPackage = 3,      // 없는 패키지 번호
    NotFound = 4,       // 받을 캐릭터가 이 존에 접속해 있지 않다
    MailboxFull = 5,    // 받을 캐릭터의 우편함이 가득 찼다
}

/// <summary>우편 한 통. 저장과 전달에 쓴다.</summary>
public sealed class MailRecord
{
    public const int MaxRewards = 8;
    public const int TitleBytes = 48;       // UTF-8. 한글 16자
    public const int BodyBytes = 192;       // UTF-8. 한글 64자
    public const int WireSize = 24 + TitleBytes + BodyBytes + MaxRewards * 8;      // 328

    /// <summary>
    /// 단품 우편의 보상 번호에서 이 비트가 켜져 있으면 아이템이 아니라 재화다(나머지 비트가 재화 번호, 수량이 금액). 아이템 번호는 이 값보다 훨씬 작다.
    /// 저장 형식(번호,수량 글)과 우편 패킷(번호 u32)은 그대로다. 패키지 우편은 쓰지 않는다.
    /// </summary>
    public const uint CurrencyFlag = 0x80000000u;

    public static bool IsCurrencyKey(uint key) => (key & CurrencyFlag) != 0;

    public static uint CurrencyOf(uint key) => key & ~CurrencyFlag;

    public static uint CurrencyKey(uint currencyId) => currencyId | CurrencyFlag;

    /// <summary>받을 수 있는 기한 종류(일). 0 은 무제한.</summary>
    public static readonly uint[] AllowedDays = { 0, 7, 10, 15, 30 };

    public uint MailId;                     // 캐릭터 안에서 겹치지 않는 번호
    public MailKind Kind;
    public bool Read;
    public uint ReceivedAt;                 // 받은 일시
    public uint ExpireAt;                   // 받을 수 있는 마지막 때(이 시각부터 못 받는다). 0 이면 무제한
    public uint ClaimedAt;                  // 보상을 받은 일시. 0 이면 아직
    public string Title = "";
    public string Body = "";
    public readonly List<KeyValuePair<uint, uint>> Rewards = new List<KeyValuePair<uint, uint>>();      // 패키지 우편은 (패키지 번호, 1)

    public bool Claimed => ClaimedAt != 0;
    public bool IsExpired(uint now) => ExpireAt != 0 && now >= ExpireAt;

    public MailRecord Clone()
    {
        MailRecord c = new MailRecord { MailId = MailId, Kind = Kind, Read = Read, ReceivedAt = ReceivedAt, ExpireAt = ExpireAt, ClaimedAt = ClaimedAt, Title = Title, Body = Body };
        c.Rewards.AddRange(Rewards);
        return c;
    }

    /// <summary>UTF-8 로 maxBytes 를 넘지 않게 글자 경계에서 자른다.</summary>
    public static string Fit(string? s, int maxBytes)
    {
        if (string.IsNullOrEmpty(s))
            return "";
        if (Encoding.UTF8.GetByteCount(s) <= maxBytes)
            return s;
        int n = 0;
        StringBuilder b = new StringBuilder();
        for (int i = 0; i < s.Length; ++i)
        {
            int len = char.IsHighSurrogate(s[i]) && i + 1 < s.Length ? 2 : 1;
            int bytes = Encoding.UTF8.GetByteCount(s.AsSpan(i, len));
            if (n + bytes > maxBytes)
                break;
            b.Append(s, i, len);
            n += bytes;
            i += len - 1;
        }
        return b.ToString();
    }

    /// <summary>보상을 "패키지번호;패키지번호" 또는 "아이템번호,수량;아이템번호,수량" 글로 만든다(DB 에 저장하는 모양).</summary>
    public string RewardText()
    {
        StringBuilder b = new StringBuilder();
        foreach (KeyValuePair<uint, uint> r in Rewards)
        {
            if (b.Length != 0)
                b.Append(';');
            b.Append(r.Key);
            if (Kind == MailKind.Item)
                b.Append(',').Append(r.Value);
        }
        return b.ToString();
    }

    /// <summary>RewardText 의 역. 모양이 틀리거나 0 번호/0 수량이 있거나 MaxRewards 를 넘으면 false.</summary>
    public static bool TryParseRewards(MailKind kind, string? text, List<KeyValuePair<uint, uint>> into)
    {
        into.Clear();
        if (string.IsNullOrWhiteSpace(text) || (kind != MailKind.Package && kind != MailKind.Item))
            return false;
        foreach (string part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (into.Count >= MaxRewards)
                return false;
            uint id, count = 1;
            if (kind == MailKind.Package)
            {
                if (!uint.TryParse(part, out id))
                    return false;
            }
            else
            {
                string[] f = part.Split(',', StringSplitOptions.TrimEntries);
                if (f.Length != 2 || !uint.TryParse(f[0], out id) || !uint.TryParse(f[1], out count))
                    return false;
            }
            if (id == 0 || count == 0)
                return false;
            into.Add(new KeyValuePair<uint, uint>(id, count));
        }
        return into.Count != 0;
    }

    /// <summary>[mailId u32][kind u8][flags u8 (1 = 읽음)][rewardCount u8][titleLen u8][receivedAt u32][expireAt u32][claimedAt u32][bodyLen u16][pad 2][title 48][body 192][rewards 8 x (id u32, count u32)]</summary>
    public void Write(Span<byte> p)
    {
        p.Slice(0, WireSize).Clear();
        string title = Fit(Title, TitleBytes), body = Fit(Body, BodyBytes);
        int tl = Encoding.UTF8.GetBytes(title, p.Slice(24, TitleBytes)), bl = Encoding.UTF8.GetBytes(body, p.Slice(24 + TitleBytes, BodyBytes));
        int rn = Math.Min(Rewards.Count, MaxRewards);
        BinaryPrimitives.WriteUInt32LittleEndian(p, MailId);
        p[4] = (byte)Kind;
        p[5] = (byte)(Read ? 1 : 0);
        p[6] = (byte)rn;
        p[7] = (byte)tl;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), ReceivedAt);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), ExpireAt);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(16), ClaimedAt);
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(20), (ushort)bl);
        int ro = 24 + TitleBytes + BodyBytes;
        for (int i = 0; i < rn; ++i)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(ro + i * 8), Rewards[i].Key);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(ro + i * 8 + 4), Rewards[i].Value);
        }
    }

    /// <summary>한 통을 읽는다. 종류/개수/길이가 범위를 벗어나거나 보상이 없으면 false.</summary>
    public static bool TryRead(ReadOnlySpan<byte> p, out MailRecord? m)
    {
        m = null;
        if (p.Length < WireSize)
            return false;
        byte kind = p[4], rn = p[6], tl = p[7];
        int bl = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(20));
        if ((kind != (byte)MailKind.Package && kind != (byte)MailKind.Item) || rn == 0 || rn > MaxRewards || tl > TitleBytes || bl > BodyBytes)
            return false;
        MailRecord v = new MailRecord
        {
            MailId = BinaryPrimitives.ReadUInt32LittleEndian(p), Kind = (MailKind)kind, Read = (p[5] & 1) != 0,
            ReceivedAt = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), ExpireAt = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)), ClaimedAt = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)),
            Title = Encoding.UTF8.GetString(p.Slice(24, tl)), Body = Encoding.UTF8.GetString(p.Slice(24 + TitleBytes, bl)),
        };
        int ro = 24 + TitleBytes + BodyBytes;
        for (int i = 0; i < rn; ++i)
        {
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(ro + i * 8)), count = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(ro + i * 8 + 4));
            if (id == 0 || count == 0)
                return false;
            v.Rewards.Add(new KeyValuePair<uint, uint>(id, count));
        }
        m = v;
        return true;
    }
}

/// <summary>우편함 전체. Now 는 존의 지금 시각(클라이언트가 남은 기간을 계산하는 기준). [헤더 4][now u32][count u8][pad 3][우편 10 x 328]</summary>
public struct ZcMailNotify : IPacket
{
    public const int Size = 12 + PlayerState.MaxMails * MailRecord.WireSize;

    public uint Now;
    public List<MailRecord> Mails;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, MailPacketType.Notify);
        p.Slice(4, Size - 4).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), Now);
        int n = Mails == null ? 0 : Math.Min(Mails.Count, PlayerState.MaxMails);
        p[8] = (byte)n;
        for (int i = 0; i < n; ++i)
            Mails![i].Write(p.Slice(12 + i * MailRecord.WireSize));
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcMailNotify v)
    {
        v = default;
        if (p.Length < Size || p[8] > PlayerState.MaxMails)
            return false;
        List<MailRecord> list = new List<MailRecord>();
        for (int i = 0; i < p[8]; ++i)
        {
            if (!MailRecord.TryRead(p.Slice(12 + i * MailRecord.WireSize), out MailRecord? m))
                return false;
            list.Add(m!);
        }
        v = new ZcMailNotify { Now = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(4)), Mails = list };
        return true;
    }
}

/// <summary>우편함 다시 받기 요청. [헤더 4][pad 4]</summary>
public struct ZcMailListReq : IPacket
{
    public const int Size = 8;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, MailPacketType.ListReq);
        p.Slice(4, Size - 4).Clear();
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcMailListReq v)
    {
        v = default;
        return p.Length >= Size;
    }
}

/// <summary>우편 요청. [헤더 4][op u8][pad 3][mailId u32]</summary>
public struct ZcMailReq : IPacket
{
    public const int Size = 12;

    public byte Op;             // MailOp
    public uint MailId;         // Read, Claim 일 때

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, MailPacketType.Req);
        p.Slice(4, Size - 4).Clear();
        p[4] = Op;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), MailId);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcMailReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcMailReq { Op = p[4], MailId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)) };
        return true;
    }
}

/// <summary>우편 결과. Count 는 이번에 받거나 지운 우편 수. [헤더 4][op u8][result u8][pad 2][mailId u32][count u32]</summary>
public struct ZcMailRes : IPacket
{
    public const int Size = 16;

    public byte Op;
    public byte Result;         // MailResult
    public uint MailId;
    public uint Count;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, MailPacketType.Res);
        p.Slice(4, Size - 4).Clear();
        p[4] = Op;
        p[5] = Result;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), MailId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(12), Count);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcMailRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcMailRes { Op = p[4], Result = p[5], MailId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), Count = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)) };
        return true;
    }
}

/// <summary>
/// 우편 보내기(관리). Days 는 받을 수 있는 기한(0, 7, 10, 15, 30). TargetCharId 가 0 이면 요청자 본인에게 보낸다(아니면 이 존에 접속한 그 캐릭터).
/// [헤더 4][kind u8][days u8][rewardCount u8][titleLen u8][bodyLen u16][pad 2][targetCharId u64][title 48][body 192][rewards 8 x (id u32, count u32)]
/// </summary>
public struct ZcMailSendReq : IPacket
{
    public const int Size = 20 + MailRecord.TitleBytes + MailRecord.BodyBytes + MailRecord.MaxRewards * 8;      // 324

    public byte Kind;           // MailKind
    public byte Days;
    public ulong TargetCharId;
    public string Title;
    public string Body;
    public List<KeyValuePair<uint, uint>> Rewards;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, MailPacketType.SendReq);
        p.Slice(4, Size - 4).Clear();
        string title = MailRecord.Fit(Title, MailRecord.TitleBytes), body = MailRecord.Fit(Body, MailRecord.BodyBytes);
        int tl = Encoding.UTF8.GetBytes(title, p.Slice(20, MailRecord.TitleBytes)), bl = Encoding.UTF8.GetBytes(body, p.Slice(20 + MailRecord.TitleBytes, MailRecord.BodyBytes));
        int rn = Rewards == null ? 0 : Math.Min(Rewards.Count, MailRecord.MaxRewards);
        p[4] = Kind;
        p[5] = Days;
        p[6] = (byte)rn;
        p[7] = (byte)tl;
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(8), (ushort)bl);
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(12), TargetCharId);
        int ro = 20 + MailRecord.TitleBytes + MailRecord.BodyBytes;
        for (int i = 0; i < rn; ++i)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(ro + i * 8), Rewards![i].Key);
            BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(ro + i * 8 + 4), Rewards[i].Value);
        }
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcMailSendReq v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        int rn = p[6], tl = p[7], bl = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(8));
        if (rn > MailRecord.MaxRewards || tl > MailRecord.TitleBytes || bl > MailRecord.BodyBytes)
            return false;
        List<KeyValuePair<uint, uint>> rewards = new List<KeyValuePair<uint, uint>>(rn);
        int ro = 20 + MailRecord.TitleBytes + MailRecord.BodyBytes;
        for (int i = 0; i < rn; ++i)
            rewards.Add(new KeyValuePair<uint, uint>(BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(ro + i * 8)), BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(ro + i * 8 + 4))));
        v = new ZcMailSendReq
        {
            Kind = p[4], Days = p[5], TargetCharId = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(12)),
            Title = Encoding.UTF8.GetString(p.Slice(20, tl)), Body = Encoding.UTF8.GetString(p.Slice(20 + MailRecord.TitleBytes, bl)), Rewards = rewards,
        };
        return true;
    }
}

/// <summary>우편 보내기 결과. MailId 는 만들어진 우편 번호(실패면 0). [헤더 4][result u8][pad 3][mailId u32]</summary>
public struct ZcMailSendRes : IPacket
{
    public const int Size = 12;

    public byte Result;         // MailSendResult
    public uint MailId;

    public static int PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, MailPacketType.SendRes);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result;
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8), MailId);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcMailSendRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        v = new ZcMailSendRes { Result = p[4], MailId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)) };
        return true;
    }
}
