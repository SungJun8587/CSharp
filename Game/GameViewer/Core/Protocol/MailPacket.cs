//***************************************************************************
// MailPacket.cs : 우편(2060~2065) 패킷. 서버의 GameCommon/ZoneCommon/MailPackets.cs 와 같은 레이아웃이다.
// 우편함 통지(ZcMailNotify)는 우편함 전체를 담고, 입장 때와 우편이 바뀔 때와 목록 요청에 답해 온다.
//***************************************************************************
using System;
using System.Collections.Generic;
using System.Text;

namespace GameViewer.Core.Protocol
{
    /// <summary>서버 MailKind 와 같은 값(와이어 계약).</summary>
    public enum MailKind : byte { Package = 1, Item = 2 }

    /// <summary>서버 MailOp 와 같은 값.</summary>
    public enum MailOp : byte { Read = 1, Claim = 2, ClaimAll = 3, DeleteRead = 4 }

    /// <summary>서버 MailResult 와 같은 값.</summary>
    public enum MailResult : byte
    {
        Ok = 0, Unknown = 1, NotFound = 2, AlreadyClaimed = 3, Expired = 4, BagFull = 5, AlreadyOwned = 6, SlotFull = 7, NothingToClaim = 8, Leaving = 9,
    }

    /// <summary>서버 MailSendResult 와 같은 값.</summary>
    public enum MailSendResult : byte { Ok = 0, Disabled = 1, BadArg = 2, NoPackage = 3, NotFound = 4, MailboxFull = 5 }

    /// <summary>우편 한 통(서버 MailRecord). 시각은 유닉스 초(UTC)이고 ExpireAt/ClaimedAt 이 0 이면 각각 무제한/아직 안 받음이다.</summary>
    public sealed class MailEntry
    {
        public const uint MaxStack = 9999;      // 단품 보상 한 종류의 최대 수량(서버 GameConsts.MaxItemStack)
        public const uint CurrencyFlag = 0x80000000u;        // 단품 우편의 보상 번호에 이 비트가 켜져 있으면 아이템이 아니라 재화다(나머지가 재화 번호, 수량이 금액). 서버 MailRecord.CurrencyFlag
        public static bool IsCurrencyKey(uint key) { return (key & CurrencyFlag) != 0; }
        public static uint CurrencyOf(uint key) { return key & ~CurrencyFlag; }
        public static uint CurrencyKey(uint currencyId) { return currencyId | CurrencyFlag; }
        public const int MaxMails = 10, MaxRewards = 8, TitleBytes = 48, BodyBytes = 192, WireSize = 24 + TitleBytes + BodyBytes + MaxRewards * 8;

        public uint MailId;
        public MailKind Kind;
        public bool Read;
        public uint ReceivedAt, ExpireAt, ClaimedAt;
        public string Title = "", Body = "";
        public readonly List<KeyValuePair<uint, uint>> Rewards = new List<KeyValuePair<uint, uint>>();      // 패키지 우편은 (패키지 번호, 1)

        public bool Claimed { get { return ClaimedAt != 0; } }
    }

    /// <summary>우편 글 도우미: 보상을 "패키지번호;패키지번호" / "아이템번호,수량;..." 글로 만들고, 결과 코드를 안내 글로 바꾼다.</summary>
    public static class MailText
    {
        public static string Rewards(MailKind kind, IList<KeyValuePair<uint, uint>> rewards)
        {
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < rewards.Count; ++i)
            {
                if (i > 0) b.Append(';');
                b.Append(rewards[i].Key);
                if (kind == MailKind.Item) b.Append(',').Append(rewards[i].Value);
            }
            return b.ToString();
        }

        public static string ResultText(byte r)
        {
            switch ((MailResult)r)
            {
                case MailResult.Ok: return "";
                case MailResult.NotFound: return "우편을 찾을 수 없습니다(기한이 지났을 수 있습니다)";
                case MailResult.AlreadyClaimed: return "이미 받은 우편입니다";
                case MailResult.Expired: return "받을 수 있는 기한이 지났습니다";
                case MailResult.BagFull: return "가방에 공간이 부족합니다";
                case MailResult.AlreadyOwned: return "이미 가진 패키지입니다";
                case MailResult.SlotFull: return "더 이상 패키지를 가질 수 없습니다";
                case MailResult.NothingToClaim: return "처리할 우편이 없습니다";
                case MailResult.Leaving: return "잠시 후 다시 시도하세요";
                default: return "요청을 처리하지 못했습니다";
            }
        }

        public static string SendResultText(byte r)
        {
            switch ((MailSendResult)r)
            {
                case MailSendResult.Ok: return "";
                case MailSendResult.Disabled: return "이 서버는 관리 명령을 받지 않습니다";
                case MailSendResult.BadArg: return "종류/기한/제목/보상이 맞지 않습니다";
                case MailSendResult.NoPackage: return "없는 패키지 번호가 있습니다";
                case MailSendResult.NotFound: return "받을 캐릭터가 이 존에 없습니다";
                case MailSendResult.MailboxFull: return "받는 쪽 우편함이 가득 찼습니다(" + MailEntry.MaxMails + "통)";
                default: return "우편을 보내지 못했습니다";
            }
        }
    }

    /// <summary>우편함 전체(Zone -> Client, 2060). Now 는 서버의 지금 시각(남은 기간 계산 기준). [헤더 4][now u32][count u8][pad 3][우편 10 x 328]</summary>
    public sealed class ZcMailNotify
    {
        public const ushort Type = 2060;
        public const int Size = 12 + MailEntry.MaxMails * MailEntry.WireSize;

        public uint Now;
        public readonly List<MailEntry> Mails = new List<MailEntry>();

        public static ZcMailNotify Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcMailNotify too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcMailNotify p = new ZcMailNotify();
            p.Now = r.U32();
            int n = r.U8(); r.U8(); r.U16();
            if (n > MailEntry.MaxMails) throw new PacketFormatException("ZcMailNotify bad count");
            for (int i = 0; i < MailEntry.MaxMails; ++i)
            {
                MailEntry m = ReadEntry(r);
                if (i < n) p.Mails.Add(m);
            }
            return p;
        }

        private static MailEntry ReadEntry(PacketReader r)
        {
            MailEntry m = new MailEntry();
            m.MailId = r.U32();
            byte kind = r.U8(), flags = r.U8(), rn = r.U8(); r.U8();
            m.ReceivedAt = r.U32(); m.ExpireAt = r.U32(); m.ClaimedAt = r.U32();
            r.U16(); r.U16();
            m.Title = r.Str(MailEntry.TitleBytes); m.Body = r.Str(MailEntry.BodyBytes);
            m.Kind = (MailKind)kind; m.Read = (flags & 1) != 0;
            for (int i = 0; i < MailEntry.MaxRewards; ++i)
            {
                uint id = r.U32(), c = r.U32();
                if (i < rn) m.Rewards.Add(new KeyValuePair<uint, uint>(id, c));
            }
            return m;
        }

        public byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U32(Now); w.U8((byte)Mails.Count); w.U8(0); w.U16(0);
            for (int i = 0; i < MailEntry.MaxMails; ++i)
            {
                MailEntry m = i < Mails.Count ? Mails[i] : new MailEntry { Kind = MailKind.Item };
                w.U32(m.MailId); w.U8((byte)m.Kind); w.U8((byte)(m.Read ? 1 : 0)); w.U8((byte)Math.Min(m.Rewards.Count, MailEntry.MaxRewards));
                int lenAt = w.Position; w.U8(0);
                w.U32(m.ReceivedAt); w.U32(m.ExpireAt); w.U32(m.ClaimedAt);
                int bodyLenAt = w.Position; w.U16(0); w.U16(0);
                int tl = w.Utf8Full(m.Title, MailEntry.TitleBytes), bl = w.Utf8Full(m.Body, MailEntry.BodyBytes);
                w.PutU8(lenAt, (byte)tl); w.PutU16(bodyLenAt, (ushort)bl);
                for (int k = 0; k < MailEntry.MaxRewards; ++k)
                {
                    if (k < m.Rewards.Count) { w.U32(m.Rewards[k].Key); w.U32(m.Rewards[k].Value); } else { w.U32(0); w.U32(0); }
                }
            }
            return w.Finish();
        }
    }

    /// <summary>우편함 다시 받기 요청(Client -> Zone, 2061). [헤더 4][pad 4]</summary>
    public static class ZcMailListReq
    {
        public const ushort Type = 2061;
        public const int Size = 8;

        public static byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U32(0); return w.Finish(); }
    }

    /// <summary>우편 요청(Client -> Zone, 2062). [헤더 4][op u8][pad 3][mailId u32]</summary>
    public static class ZcMailReq
    {
        public const ushort Type = 2062;
        public const int Size = 12;

        public static byte[] ToBytes(MailOp op, uint mailId)
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U8((byte)op); w.U8(0); w.U16(0); w.U32(mailId);
            return w.Finish();
        }
    }

    /// <summary>우편 결과(Zone -> Client, 2063). Count 는 이번에 받거나 지운 우편 수. [헤더 4][op u8][result u8][pad 2][mailId u32][count u32]</summary>
    public sealed class ZcMailRes
    {
        public const ushort Type = 2063;
        public const int Size = 16;

        public byte Op, Result;
        public uint MailId, Count;

        public static ZcMailRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcMailRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcMailRes p = new ZcMailRes();
            p.Op = r.U8(); p.Result = r.U8(); r.U16(); p.MailId = r.U32(); p.Count = r.U32();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Op); w.U8(Result); w.U16(0); w.U32(MailId); w.U32(Count); return w.Finish(); }
    }

    /// <summary>
    /// 우편 보내기 요청(관리, Client -> Zone, 2064). days 는 0(무제한), 7, 10, 15, 30. targetCharId 0 이면 본인에게.
    /// [헤더 4][kind u8][days u8][rewardCount u8][titleLen u8][bodyLen u16][pad 2][targetCharId u64][title 48][body 192][rewards 8 x (id u32, count u32)]
    /// </summary>
    public static class ZcMailSendReq
    {
        public const ushort Type = 2064;
        public const int Size = 20 + MailEntry.TitleBytes + MailEntry.BodyBytes + MailEntry.MaxRewards * 8;

        public static byte[] ToBytes(MailKind kind, byte days, ulong targetCharId, string title, string body, IList<KeyValuePair<uint, uint>> rewards)
        {
            PacketWriter w = new PacketWriter(Type, Size);
            int rn = Math.Min(rewards.Count, MailEntry.MaxRewards);
            w.U8((byte)kind); w.U8(days); w.U8((byte)rn);
            int lenAt = w.Position; w.U8(0);
            int bodyLenAt = w.Position; w.U16(0); w.U16(0); w.U64(targetCharId);
            int tl = w.Utf8Full(title, MailEntry.TitleBytes), bl = w.Utf8Full(body, MailEntry.BodyBytes);
            w.PutU8(lenAt, (byte)tl); w.PutU16(bodyLenAt, (ushort)bl);
            for (int i = 0; i < MailEntry.MaxRewards; ++i)
            {
                if (i < rn) { w.U32(rewards[i].Key); w.U32(rewards[i].Value); } else { w.U32(0); w.U32(0); }
            }
            return w.Finish();
        }
    }

    /// <summary>우편 보내기 결과(Zone -> Client, 2065). [헤더 4][result u8][pad 3][mailId u32]</summary>
    public sealed class ZcMailSendRes
    {
        public const ushort Type = 2065;
        public const int Size = 12;

        public byte Result;
        public uint MailId;

        public static ZcMailSendRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcMailSendRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcMailSendRes p = new ZcMailSendRes();
            p.Result = r.U8(); r.U8(); r.U16(); p.MailId = r.U32();
            return p;
        }

        public byte[] ToBytes() { PacketWriter w = new PacketWriter(Type, Size); w.U8(Result); w.U8(0); w.U16(0); w.U32(MailId); return w.Finish(); }
    }
}
