// 우편 시험: 기록/패킷/저장 상태 왕복, 보상 글 해석, 존 연동(보내기, 읽기, 받기, 모두 받기, 지우기, 기한, 가방 가득, 패키지 우편, 우편함 가득, 복원).
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Game.Generated;
using Game.Persistence;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;
using Cli = GameViewer.Core.Protocol;

namespace Game.AccountTests;

internal static class MailTests
{
    private sealed class Link : IZoneLink
    {
        public readonly List<(ulong Sid, ushort Type, byte[] Data)> Sent = new List<(ulong, ushort, byte[])>();
        public void SendToGateway(ReadOnlySpan<byte> packet) { }
        public void SendToClient(ulong sid, ReadOnlySpan<byte> packet) => Sent.Add((sid, BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(2)), packet.ToArray()));
        public void SendToClients(ReadOnlySpan<ulong> sids, ReadOnlySpan<byte> packet) { foreach (ulong s in sids) SendToClient(s, packet); }
        public int Count(ulong sid, ushort type) { int n = 0; foreach (var s in Sent) if (s.Sid == sid && s.Type == type) ++n; return n; }
        public ZcMailRes LastRes(ulong sid) { ZcMailRes r = default; foreach (var s in Sent) if (s.Sid == sid && s.Type == MailPacketType.Res) ZcMailRes.TryRead(s.Data, out r); return r; }
        public ZcMailSendRes LastSend(ulong sid) { ZcMailSendRes r = default; foreach (var s in Sent) if (s.Sid == sid && s.Type == MailPacketType.SendRes) ZcMailSendRes.TryRead(s.Data, out r); return r; }
        public ZcMailNotify LastBox(ulong sid) { ZcMailNotify r = default; foreach (var s in Sent) if (s.Sid == sid && s.Type == MailPacketType.Notify) ZcMailNotify.TryRead(s.Data, out r); return r; }
    }

    private static string? FindData()
    {
        for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "GameData");
            if (File.Exists(Path.Combine(p, "Shop.json"))) return p;
        }
        return null;
    }

    public static void Run()
    {
        Wire();
        Cross();
        Zone();
    }

    private static MailRecord Sample(uint id, MailKind kind = MailKind.Item)
    {
        MailRecord m = new MailRecord { MailId = id, Kind = kind, Read = id % 2 == 0, ReceivedAt = 1_700_000_000, ExpireAt = 1_700_000_000 + 7 * 86400, ClaimedAt = id == 3 ? 1_700_000_100u : 0u, Title = "점검 보상 " + id, Body = "불편을 드려 죄송합니다.\n보상을 확인하세요." };
        if (kind == MailKind.Item) { m.Rewards.Add(new KeyValuePair<uint, uint>(1001, 5)); m.Rewards.Add(new KeyValuePair<uint, uint>(1002, 9999)); }
        else { m.Rewards.Add(new KeyValuePair<uint, uint>(1, 1)); m.Rewards.Add(new KeyValuePair<uint, uint>(2, 1)); }
        return m;
    }

    private static void Wire()
    {
        MailRecord a = Sample(2);
        byte[] rb = new byte[MailRecord.WireSize];
        a.Write(rb);
        Program.Check("우편 기록: 왕복(제목/내용/시각/보상/읽음)", MailRecord.TryRead(rb, out MailRecord? b) && b!.MailId == 2 && b.Kind == MailKind.Item && b.Read && b.Title == a.Title && b.Body == a.Body
            && b.ReceivedAt == a.ReceivedAt && b.ExpireAt == a.ExpireAt && b.ClaimedAt == 0 && b.Rewards.Count == 2 && b.Rewards[1].Key == 1002 && b.Rewards[1].Value == 9999);
        Program.Check("우편 기록: 크기 328", MailRecord.WireSize == 328 && PlayerState.MailBlockSize == 4 + 10 * 328);
        rb[4] = 9;
        Program.Check("우편 기록: 알 수 없는 종류는 거부", !MailRecord.TryRead(rb, out _));
        a.Write(rb); rb[6] = 0;
        Program.Check("우편 기록: 보상이 없으면 거부", !MailRecord.TryRead(rb, out _));
        a.Write(rb); rb[7] = 49;
        Program.Check("우편 기록: 제목 길이가 칸을 넘으면 거부", !MailRecord.TryRead(rb, out _));
        a.Write(rb); BinaryPrimitives.WriteUInt32LittleEndian(rb.AsSpan(24 + 48 + 192 + 4), 0);
        Program.Check("우편 기록: 0 수량 보상은 거부", !MailRecord.TryRead(rb, out _));

        string longTitle = new string('가', 40);       // 120 바이트
        string fit = MailRecord.Fit(longTitle, MailRecord.TitleBytes);
        Program.Check("글 자르기: 글자 경계에서 48 바이트 안으로", fit.Length == 16 && System.Text.Encoding.UTF8.GetByteCount(fit) == 48 && MailRecord.Fit("abc", 48) == "abc" && MailRecord.Fit(null, 48) == "");
        MailRecord t = new MailRecord { MailId = 1, Kind = MailKind.Item, Title = longTitle, Body = new string('나', 100) };
        t.Rewards.Add(new KeyValuePair<uint, uint>(1, 1));
        t.Write(rb);
        Program.Check("우편 기록: 긴 제목/내용은 잘려서 저장된다", MailRecord.TryRead(rb, out MailRecord? c) && c!.Title.Length == 16 && c.Body.Length == 64);

        List<KeyValuePair<uint, uint>> parsed = new List<KeyValuePair<uint, uint>>();
        Program.Check("보상 글: 단품 아이템번호,수량;...", MailRecord.TryParseRewards(MailKind.Item, "1001,5; 1002,30", parsed) && parsed.Count == 2 && parsed[0].Key == 1001 && parsed[0].Value == 5 && parsed[1].Value == 30);
        Program.Check("보상 글: 패키지 번호;번호", MailRecord.TryParseRewards(MailKind.Package, "1;3", parsed) && parsed.Count == 2 && parsed[1].Key == 3 && parsed[1].Value == 1);
        Program.Check("보상 글: 모양이 틀리면 거부", !MailRecord.TryParseRewards(MailKind.Item, "1001", parsed) && !MailRecord.TryParseRewards(MailKind.Item, "1001,0", parsed) && !MailRecord.TryParseRewards(MailKind.Item, "0,5", parsed)
            && !MailRecord.TryParseRewards(MailKind.Package, "1,2", parsed) && !MailRecord.TryParseRewards(MailKind.Package, "", parsed) && !MailRecord.TryParseRewards(MailKind.Item, "1,1;2,1;3,1;4,1;5,1;6,1;7,1;8,1;9,1", parsed) && !MailRecord.TryParseRewards(MailKind.Item, "a,b", parsed));
        MailRecord rt = Sample(1);
        List<KeyValuePair<uint, uint>> again = new List<KeyValuePair<uint, uint>>();
        Program.Check("보상 글: RewardText 와 해석이 서로 역", rt.RewardText() == "1001,5;1002,9999" && MailRecord.TryParseRewards(MailKind.Item, rt.RewardText(), again) && again.Count == 2 && Sample(1, MailKind.Package).RewardText() == "1;2");

        PlayerState st = new PlayerState { CharId = 7, HeroId = 1, Level = 3 };
        st.Mails.Add(Sample(1)); st.Mails.Add(Sample(2, MailKind.Package)); st.Mails.Add(Sample(3));
        byte[] buf = new byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = st }.Write(buf);
        bool ok = ZoneStateSave.TryRead(buf, out ZoneStateSave got);
        Program.Check("우편 저장: 상태 패킷 왕복", ok && ZoneStateSave.PacketSize == 760 + PlayerState.NoSlotReserve * 8 + PlayerState.MailBlockSize + (PlayerState.RankBlockSize + PlayerState.QuestBlockSize + PlayerState.AttendanceBlockSize + PlayerState.GrowthBlockSize + PlayerState.EnhanceBlockSize + PlayerState.VersionBlockSize) && ZoneStateSave.PacketSize < ProtocolConst.MaxServerPacketBytes && got.State.Mails.Count == 3
            && got.State.Mails[1].Kind == MailKind.Package && got.State.Mails[2].Claimed && got.State.Mails[0].Rewards[0].Key == 1001);
        buf[buf.Length - (PlayerState.RankBlockSize + PlayerState.QuestBlockSize + PlayerState.AttendanceBlockSize + PlayerState.GrowthBlockSize + PlayerState.EnhanceBlockSize + PlayerState.VersionBlockSize) - PlayerState.MailBlockSize] = (byte)(PlayerState.MaxMails + 1);
        Program.Check("우편 저장: 깨진 개수는 거부", !ZoneStateSave.TryRead(buf, out _));

        PlayerState copy = PlayerStateCopy.Clone(st);
        ulong[] f0 = PlayerStateFingerprint.Compute(st), f1 = PlayerStateFingerprint.Compute(copy);
        Program.Check("우편 저장: 복사는 깊은 복사이고 지문이 같다", copy.Mails.Count == 3 && !ReferenceEquals(copy.Mails[0], st.Mails[0]) && f0[PlayerStateFingerprint.Mails] == f1[PlayerStateFingerprint.Mails] && PlayerStateFingerprint.SectionCount == 13);
        copy.Mails[0].ClaimedAt = 5;
        Program.Check("우편 저장: 받은 때가 바뀌면 지문이 바뀐다(우편 구역만)", PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.Mails] != f0[PlayerStateFingerprint.Mails] && PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.Wallet] == f0[PlayerStateFingerprint.Wallet]);
        copy.Mails[0].ClaimedAt = st.Mails[0].ClaimedAt; copy.Mails[0].Title += "!";
        Program.Check("우편 저장: 제목이 바뀌어도 지문이 바뀐다", PlayerStateFingerprint.Compute(copy)[PlayerStateFingerprint.Mails] != f0[PlayerStateFingerprint.Mails]);

        ZcMailNotify n = new ZcMailNotify { Now = 1_700_000_050, Mails = new List<MailRecord> { Sample(1), Sample(2) } };
        byte[] nb = new byte[ZcMailNotify.Size];
        n.Write(nb);
        Program.Check("우편 패킷: 우편함 왕복(클라이언트 상한 4096 이하)", ZcMailNotify.TryRead(nb, out ZcMailNotify n2) && n2.Now == 1_700_000_050 && n2.Mails.Count == 2 && n2.Mails[1].MailId == 2 && ZcMailNotify.Size <= ProtocolConst.MaxClientPacketBytes && BinaryPrimitives.ReadUInt16LittleEndian(nb) == nb.Length && BinaryPrimitives.ReadUInt16LittleEndian(nb.AsSpan(2)) == MailPacketType.Notify);
        byte[] qb = new byte[ZcMailReq.Size];
        new ZcMailReq { Op = (byte)MailOp.Claim, MailId = 77 }.Write(qb);
        byte[] sb = new byte[ZcMailRes.Size];
        new ZcMailRes { Op = 2, Result = (byte)MailResult.BagFull, MailId = 77, Count = 4 }.Write(sb);
        Program.Check("우편 패킷: 요청/결과 왕복", ZcMailReq.TryRead(qb, out ZcMailReq q) && q.Op == 2 && q.MailId == 77 && ZcMailRes.TryRead(sb, out ZcMailRes s) && s.Result == 5 && s.MailId == 77 && s.Count == 4);
        ZcMailSendReq sr = new ZcMailSendReq { Kind = 2, Days = 15, TargetCharId = 123456789012UL, Title = "제목", Body = "내용", Rewards = new List<KeyValuePair<uint, uint>> { new KeyValuePair<uint, uint>(1001, 3), new KeyValuePair<uint, uint>(1002, 4) } };
        byte[] xb = new byte[ZcMailSendReq.Size];
        sr.Write(xb);
        Program.Check("우편 패킷: 보내기 요청 왕복", ZcMailSendReq.TryRead(xb, out ZcMailSendReq x) && x.Kind == 2 && x.Days == 15 && x.TargetCharId == 123456789012UL && x.Title == "제목" && x.Body == "내용" && x.Rewards.Count == 2 && x.Rewards[1].Value == 4);
        xb[6] = 9;
        Program.Check("우편 패킷: 보상 개수가 넘치면 거부", !ZcMailSendReq.TryRead(xb, out _));
        byte[] yb = new byte[ZcMailSendRes.Size];
        new ZcMailSendRes { Result = 5, MailId = 12 }.Write(yb);
        Program.Check("우편 패킷: 보내기 결과 왕복, 타입 번호 고정", ZcMailSendRes.TryRead(yb, out ZcMailSendRes y) && y.Result == 5 && y.MailId == 12
            && MailPacketType.Notify == 2060 && MailPacketType.ListReq == 2061 && MailPacketType.Req == 2062 && MailPacketType.Res == 2063 && MailPacketType.SendReq == 2064 && MailPacketType.SendRes == 2065
            && (int)MailOp.Read == 1 && (int)MailOp.Claim == 2 && (int)MailOp.ClaimAll == 3 && (int)MailOp.DeleteRead == 4 && (int)MailResult.BagFull == 5 && (int)MailSendResult.MailboxFull == 5);
    }


    /// <summary>뷰어의 우편 패킷(GameViewer/Core/Protocol/MailPacket.cs)이 서버와 같은 레이아웃인지 서로 읽어 확인한다.</summary>
    private static void Cross()
    {
        ZcMailNotify sn = new ZcMailNotify { Now = 1_700_000_050, Mails = new List<MailRecord> { Sample(2), Sample(3, MailKind.Package) } };
        byte[] nb = new byte[ZcMailNotify.Size];
        sn.Write(nb);
        Cli.ZcMailNotify cn = Cli.ZcMailNotify.Parse(nb);
        Program.Check("뷰어 호환: 서버 우편함 통지를 뷰어가 읽는다", cn.Now == 1_700_000_050 && cn.Mails.Count == 2 && cn.Mails[0].MailId == 2 && cn.Mails[0].Read && cn.Mails[0].Title == "점검 보상 2" && cn.Mails[0].Body.Contains("보상을 확인하세요")
            && cn.Mails[0].Kind == Cli.MailKind.Item && cn.Mails[0].Rewards.Count == 2 && cn.Mails[0].Rewards[1].Key == 1002 && cn.Mails[0].Rewards[1].Value == 9999 && cn.Mails[0].ExpireAt == 1_700_000_000u + 7 * 86400
            && cn.Mails[1].Kind == Cli.MailKind.Package && cn.Mails[1].Claimed && cn.Mails[1].ClaimedAt == 1_700_000_100u && Cli.ZcMailNotify.Size == ZcMailNotify.Size);
        byte[] back = cn.ToBytes();
        Program.Check("뷰어 호환: 뷰어가 만든 우편함 통지를 서버가 읽는다", ZcMailNotify.TryRead(back, out ZcMailNotify sb) && sb.Mails.Count == 2 && sb.Mails[0].Title == "점검 보상 2" && sb.Mails[1].Rewards[1].Key == 2 && sb.Mails[1].Claimed);

        Program.Check("뷰어 호환: 요청 두 가지", ZcMailReq.TryRead(Cli.ZcMailReq.ToBytes(Cli.MailOp.Claim, 77), out ZcMailReq q) && q.Op == (byte)MailOp.Claim && q.MailId == 77 && ZcMailListReq.TryRead(Cli.ZcMailListReq.ToBytes(), out _)
            && Cli.ZcMailReq.Size == ZcMailReq.Size && Cli.ZcMailListReq.Size == ZcMailListReq.Size);
        byte[] rb = new byte[ZcMailRes.Size];
        new ZcMailRes { Op = 3, Result = (byte)MailResult.BagFull, MailId = 9, Count = 4 }.Write(rb);
        byte[] sb2 = new byte[ZcMailSendRes.Size];
        new ZcMailSendRes { Result = (byte)MailSendResult.MailboxFull, MailId = 12 }.Write(sb2);
        Cli.ZcMailRes cr = Cli.ZcMailRes.Parse(rb); Cli.ZcMailSendRes cs = Cli.ZcMailSendRes.Parse(sb2);
        Program.Check("뷰어 호환: 서버 결과 두 가지를 뷰어가 읽는다", cr.Op == 3 && cr.Result == 5 && cr.MailId == 9 && cr.Count == 4 && cs.Result == 5 && cs.MailId == 12);

        List<KeyValuePair<uint, uint>> rw = new List<KeyValuePair<uint, uint>> { new KeyValuePair<uint, uint>(1001, 3), new KeyValuePair<uint, uint>(1002, 4) };
        byte[] xb = Cli.ZcMailSendReq.ToBytes(Cli.MailKind.Item, 15, 99, "제목입니다", "내용입니다", rw);
        Program.Check("뷰어 호환: 뷰어의 보내기 요청을 서버가 읽는다", xb.Length == ZcMailSendReq.Size && ZcMailSendReq.TryRead(xb, out ZcMailSendReq x) && x.Kind == 2 && x.Days == 15 && x.TargetCharId == 99 && x.Title == "제목입니다" && x.Body == "내용입니다"
            && x.Rewards.Count == 2 && x.Rewards[0].Key == 1001 && x.Rewards[1].Value == 4);
        string longTitle = new string('가', 40), longBody = new string('나', 100);
        Program.Check("뷰어 호환: 긴 제목/내용도 서버가 읽는다(칸 전체 16자/64자까지)", ZcMailSendReq.TryRead(Cli.ZcMailSendReq.ToBytes(Cli.MailKind.Package, 0, 0, longTitle, longBody, rw), out ZcMailSendReq y) && y.Title.Length == 16 && y.Body.Length == 64);
    }

    private static bool FillBag(ZonePlayer p) { for (uint i = 0; i < 24; ++i) p.Inventory.TryAdd(7000 + i, 1, out _); return true; }

    private static void Zone()
    {
        string? data = FindData();
        if (data == null) { Program.Check("우편 존: GameData", false); return; }
        HeroData? heroes = GameDataLoader.LoadHeroes(data);
        MonsterData? monsters = GameDataLoader.LoadMonsters(data);
        LevelData? levels = monsters == null ? null : GameDataLoader.LoadLevels(data, monsters);
        CurrencyData? currencies = monsters == null ? null : GameDataLoader.LoadCurrencies(data, monsters);
        ConsumableData? cons = heroes == null ? null : GameDataLoader.LoadConsumables(data, heroes);
        PetData? pets = currencies == null ? null : GameDataLoader.LoadPets(data, currencies);
        ShopData? shop = currencies == null || cons == null ? null : GameDataLoader.LoadShop(data, currencies, cons, levels);
        if (heroes == null || monsters == null || levels == null || currencies == null || cons == null || pets == null || shop == null) { Program.Check("우편 존: 데이터 로드", false); return; }

        Link link = new Link();
        FieldZoneConfig cfg = new FieldZoneConfig { MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000 };
        using BattleZone zone = new BattleZone(cfg, link, new Vec2 { X = 500, Y = 500 }, heroes, monsters, new MonsterSystemConfig(), null, null, levels, currencies, cons, null, pets, shop);
        zone.GuardEnabled = false;
        long now = 1_800_000_000;
        zone.UnixSeconds = () => now;

        const ulong S = 9501, C = 990701, S2 = 9502, C2 = 990702;
        zone.HandleRestore(new PlayerState { CharId = C, HeroId = 1, Level = 12 });
        zone.HandleEnter(S, C, 1);
        zone.HandleRestore(new PlayerState { CharId = C2, HeroId = 1, Level = 3 });
        zone.HandleEnter(S2, C2, 1);
        ZonePlayer p = (ZonePlayer)zone.FindEntityBase(C)!, p2 = (ZonePlayer)zone.FindEntityBase(C2)!;
        Program.Check("우편 존: 입장하면 우편함(빈 것)을 받는다", link.Count(S, MailPacketType.Notify) == 1 && link.LastBox(S).Mails.Count == 0 && link.LastBox(S).Now == (uint)now);

        MailSendResult Send(ulong sid, MailKind kind, uint days, string title, string body, ulong target, params uint[] rw)
        {
            List<KeyValuePair<uint, uint>> list = new List<KeyValuePair<uint, uint>>();
            for (int i = 0; i + 1 < rw.Length + (kind == MailKind.Package ? 1 : 0); i += kind == MailKind.Package ? 1 : 2)
                list.Add(kind == MailKind.Package ? new KeyValuePair<uint, uint>(rw[i], 1) : new KeyValuePair<uint, uint>(rw[i], rw[i + 1]));
            byte[] b = new byte[ZcMailSendReq.Size];
            new ZcMailSendReq { Kind = (byte)kind, Days = (byte)days, TargetCharId = target, Title = title, Body = body, Rewards = list }.Write(b);
            zone.HandleClientPacket(sid, b);
            return (MailSendResult)link.LastSend(sid).Result;
        }
        MailResult Req(ulong sid, MailOp op, uint id = 0)
        {
            byte[] b = new byte[ZcMailReq.Size];
            new ZcMailReq { Op = (byte)op, MailId = id }.Write(b);
            zone.HandleClientPacket(sid, b);
            return (MailResult)link.LastRes(sid).Result;
        }

        Program.Check("우편 존: 관리 명령이 꺼져 있으면 보낼 수 없다", Send(S, MailKind.Item, 7, "t", "b", 0, 1001, 5) == MailSendResult.Disabled && p.Mails.Count == 0);
        zone.AdminEnabled = true;

        Program.Check("우편 존: 본인에게 단품 우편 보내기(기한 7일)", Send(S, MailKind.Item, 7, "점검 보상", "받으세요", 0, 1001, 5, 1002, 3) == MailSendResult.Ok && p.Mails.Count == 1
            && p.Mails[0].MailId == 1 && p.Mails[0].ReceivedAt == (uint)now && p.Mails[0].ExpireAt == (uint)now + 7 * 86400 && p.Mails[0].ClaimedAt == 0 && !p.Mails[0].Read && p.Mails[0].Rewards.Count == 2 && link.LastSend(S).MailId == 1
            && link.LastBox(S).Mails.Count == 1 && link.LastBox(S).Mails[0].Title == "점검 보상");
        Program.Check("우편 존: 무제한(0)은 기한 없음", Send(S, MailKind.Item, 0, "무제한", "", 0, 1003, 1) == MailSendResult.Ok && p.Mails[1].MailId == 2 && p.Mails[1].ExpireAt == 0);
        Program.Check("우편 존: 허용하지 않는 기한/빈 제목/빈 보상/0 수량/중복은 거부",
            Send(S, MailKind.Item, 5, "t", "", 0, 1001, 1) == MailSendResult.BadArg && Send(S, MailKind.Item, 7, "  ", "", 0, 1001, 1) == MailSendResult.BadArg && Send(S, MailKind.Item, 7, "t", "", 0) == MailSendResult.BadArg
            && Send(S, MailKind.Item, 7, "t", "", 0, 1001, 0) == MailSendResult.BadArg && Send(S, MailKind.Item, 7, "t", "", 0, 1001, 10000) == MailSendResult.BadArg && Send(S, MailKind.Item, 7, "t", "", 0, 1001, 1, 1001, 2) == MailSendResult.BadArg
            && Send(S, (MailKind)3, 7, "t", "", 0, 1001, 1) == MailSendResult.BadArg && p.Mails.Count == 2);
        Program.Check("우편 존: 없는 패키지 번호는 거부", Send(S, MailKind.Package, 7, "t", "", 0, 99) == MailSendResult.NoPackage && p.Mails.Count == 2);

        // 읽기
        int boxesBefore = link.Count(S, MailPacketType.Notify);
        Program.Check("우편 존: 읽기 -> 읽음 표시(우편함은 다시 보내지 않는다)", Req(S, MailOp.Read, 1) == MailResult.Ok && p.Mails[0].Read && link.Count(S, MailPacketType.Notify) == boxesBefore);
        Program.Check("우편 존: 없는 우편", Req(S, MailOp.Read, 99) == MailResult.NotFound && Req(S, MailOp.Claim, 99) == MailResult.NotFound);
        Program.Check("우편 존: 알 수 없는 요청 종류", Req(S, (MailOp)9) == MailResult.Unknown);

        // 받기
        Program.Check("우편 존: 받기 -> 가방 지급, 받은 때 기록", Req(S, MailOp.Claim, 1) == MailResult.Ok && p.Inventory.GetCount(1001) == 5 && p.Inventory.GetCount(1002) == 3 && p.Mails[0].ClaimedAt == (uint)now && p.Mails[0].Read
            && link.LastRes(S).Count == 1 && link.LastBox(S).Mails[0].ClaimedAt == (uint)now);
        Program.Check("우편 존: 받은 우편은 다시 못 받는다(아무것도 안 바뀐다)", Req(S, MailOp.Claim, 1) == MailResult.AlreadyClaimed && p.Inventory.GetCount(1001) == 5);

        // 기한
        now += 8 * 86400;
        Program.Check("우편 존: 기한이 지난 우편은 못 받고 지워진다(무제한은 남는다)", Req(S, MailOp.Claim, 1) == MailResult.NotFound && p.Mails.Count == 1 && p.Mails[0].MailId == 2 && link.LastBox(S).Mails.Count == 1);
        Program.Check("우편 존: 기한이 지나기 전 마지막 순간까지는 받는다", Send(S, MailKind.Item, 7, "마감", "", 0, 1004, 1) == MailSendResult.Ok && (now += 7 * 86400 - 1) > 0 && Req(S, MailOp.Claim, 3) == MailResult.Ok && p.Inventory.GetCount(1004) == 1);
        Program.Check("우편 존: 기한 시각이 되면 받을 수 없다", Send(S, MailKind.Item, 7, "마감2", "", 0, 1004, 1) == MailSendResult.Ok && (now += 7 * 86400) > 0 && Req(S, MailOp.Claim, 4) == MailResult.NotFound && p.Inventory.GetCount(1004) == 1);

        // 가방 가득: 새 종류를 받을 칸이 없으면 아무것도 받지 않는다
        for (uint i = 0; i < 24; ++i) p.Inventory.TryAdd(7000 + i, 1, out _);
        Program.Check("우편 존: 가방이 가득하면 BagFull, 우편은 그대로", Req(S, MailOp.Claim, 2) == MailResult.BagFull && !p.Mails.Exists(m => m.MailId == 2 && m.Claimed) && p.Inventory.GetCount(1003) == 0);
        for (uint i = 0; i < 24; ++i) p.Inventory.TryRemove(7000 + i, 1, out _);

        // 재화 보상: 번호에 CurrencyFlag 를 켜면 지갑에 더한다(아이템과 한 통에 섞을 수 있다)
        uint CK(uint id) => MailRecord.CurrencyKey(id);
        p.Wallet.TryGetValue(1, out uint gold0); p.Wallet.TryGetValue(2, out uint blue0); p.Wallet.TryGetValue(3, out uint red0);
        uint maxRed = currencies.MaxOf(3);
        Program.Check("우편 존: 재화 보상 보내기(골드/블루/레드 + 아이템)", Send(S, MailKind.Item, 30, "재화", "", 0, CK(1), 5000, CK(2), 7, CK(3), 9, 1001, 2) == MailSendResult.Ok);
        uint mid = p.Mails[p.Mails.Count - 1].MailId, c0 = p.Inventory.GetCount(1001);
        Program.Check("우편 존: 재화 우편 받기 -> 지갑과 가방에 같이 지급", Req(S, MailOp.Claim, mid) == MailResult.Ok && p.Wallet[1] == gold0 + 5000 && p.Wallet[2] == blue0 + 7 && p.Wallet[3] == red0 + 9 && p.Inventory.GetCount(1001) == c0 + 2);
        Program.Check("우편 존: 재화 알림이 간다", link.Count(S, CurrencyPacketType.Notify) >= 3);
        Program.Check("우편 존: 재화 수량 0 / 상한 초과 / 없는 재화는 거절", Send(S, MailKind.Item, 30, "x", "", 0, CK(1), 0) == MailSendResult.BadArg && Send(S, MailKind.Item, 30, "x", "", 0, CK(3), maxRed + 1) == MailSendResult.BadArg && Send(S, MailKind.Item, 30, "x", "", 0, CK(99), 1) == MailSendResult.BadArg);
        // 재화만 있는 우편은 가방이 가득 차도 받는다(가방 칸을 쓰지 않는다)
        Program.Check("우편 존: 재화만 있는 우편은 가방이 가득해도 받는다", Send(S, MailKind.Item, 30, "골드", "", 0, CK(1), 10) == MailSendResult.Ok && FillBag(p) && Req(S, MailOp.Claim, p.Mails[p.Mails.Count - 1].MailId) == MailResult.Ok && p.Wallet[1] == gold0 + 5010);
        for (uint i = 0; i < 24; ++i) p.Inventory.TryRemove(7000 + i, 1, out _);

        Req(S, MailOp.DeleteRead);      // 위에서 받은 우편을 치워 뒤의 검사가 그대로 이어지게 한다

        // 모두 받기 / 지우기
        Send(S, MailKind.Item, 30, "a", "", 0, 1001, 1);
        Send(S, MailKind.Item, 30, "b", "", 0, 1002, 2);
        uint a0 = p.Inventory.GetCount(1001), b0 = p.Inventory.GetCount(1002);
        MailResult all = Req(S, MailOp.ClaimAll);
        Program.Check("우편 존: 모두 받기 -> 받을 수 있는 것을 전부", all == MailResult.Ok && link.LastRes(S).Count == 3 && p.Inventory.GetCount(1001) == a0 + 1 && p.Inventory.GetCount(1002) == b0 + 2 && p.Inventory.GetCount(1003) == 1 && p.Mails.TrueForAll(m => m.Claimed));
        Program.Check("우편 존: 받을 게 없으면 NothingToClaim", Req(S, MailOp.ClaimAll) == MailResult.NothingToClaim);
        MailResult del = Req(S, MailOp.DeleteRead);
        Program.Check("우편 존: 읽고 받은 우편 지우기", del == MailResult.Ok && link.LastRes(S).Count == 3 && p.Mails.Count == 0 && link.LastBox(S).Mails.Count == 0 && Req(S, MailOp.DeleteRead) == MailResult.NothingToClaim);
        Send(S, MailKind.Item, 7, "안 받은 것", "", 0, 1001, 1);
        Req(S, MailOp.Read, p.Mails[0].MailId);
        Program.Check("우편 존: 읽기만 한(안 받은) 우편은 지워지지 않는다", Req(S, MailOp.DeleteRead) == MailResult.NothingToClaim && p.Mails.Count == 1);
        Req(S, MailOp.Claim, p.Mails[0].MailId); Req(S, MailOp.DeleteRead);

        // 패키지 우편
        Program.Check("우편 존: 패키지 우편 보내기", Send(S, MailKind.Package, 15, "시작 패키지", "선물", 0, 1u) == MailSendResult.Ok && p.Mails[0].Kind == MailKind.Package && p.Mails[0].Rewards[0].Key == 1);
        uint id1 = p.Mails[0].MailId;
        p.Wallet.TryGetValue(1, out uint goldBeforePkg);
        Program.Check("우편 존: 패키지 우편 받기 -> 그 패키지를 얻고 구매 즉시 보상 지급(재화는 쓰지 않는다)", Req(S, MailOp.Claim, id1) == MailResult.Ok && p.Packages.Count == 1 && p.Packages[0].PackageId == 1 && p.Packages[0].ClaimedMask == 0b1111
            && p.Inventory.GetCount(1101) == 3 && (p.Wallet.TryGetValue(1, out uint goldAfterPkg) ? goldAfterPkg : 0) == goldBeforePkg);
        Send(S, MailKind.Package, 15, "또 시작 패키지", "", 0, 1u);
        Program.Check("우편 존: 이미 가진 패키지 우편은 AlreadyOwned 이고 받은 우편이 된다(영영 못 받는 우편이 칸을 막지 않는다)", Req(S, MailOp.Claim, p.Mails[p.Mails.Count - 1].MailId) == MailResult.AlreadyOwned && p.Mails[p.Mails.Count - 1].Claimed && p.Packages.Count == 1
            && link.LastBox(S).Mails[link.LastBox(S).Mails.Count - 1].Claimed);
        Program.Check("우편 존: 그 우편은 읽은 우편 삭제로 지워진다", Req(S, MailOp.DeleteRead) == MailResult.Ok && link.LastRes(S).Count == 2 && p.Mails.Count == 0);
        MailRecord ghost = new MailRecord { MailId = 50, Kind = MailKind.Package, ReceivedAt = (uint)now, Title = "없어진 패키지" };
        ghost.Rewards.Add(new KeyValuePair<uint, uint>(77, 1));
        p.Mails.Add(ghost);
        Program.Check("우편 존: 상점에서 없어진 패키지(77)만 담긴 무제한 우편도 한 번 받으면 지울 수 있다", Req(S, MailOp.ClaimAll) == MailResult.AlreadyOwned && p.Mails[0].Claimed && Req(S, MailOp.DeleteRead) == MailResult.Ok && p.Mails.Count == 0);
        p.Mails.Clear();
        Send(S, MailKind.Package, 15, "성장+판다", "", 0, 2u, 3u);
        Program.Check("우편 존: 패키지를 여러 개 한 통에 -> 모두 얻는다(레벨 보상은 상점에서)", Req(S, MailOp.Claim, p.Mails[0].MailId) == MailResult.Ok && p.Packages.Count == 3 && p.Packages.Exists(r => r.PackageId == 2 && r.ClaimedMask == 0) && p.Packages.Exists(r => r.PackageId == 3));

        // 다른 캐릭터 / 우편함 가득
        Program.Check("우편 존: 같은 존의 다른 캐릭터에게 보내기", Send(S, MailKind.Item, 7, "선물", "", C2, 1001, 2) == MailSendResult.Ok && p2.Mails.Count == 1 && link.LastBox(S2).Mails.Count == 1 && link.LastSend(S).MailId == 1 && p.Mails.Count == 1);
        Program.Check("우편 존: 접속해 있지 않은 캐릭터는 NotFound", Send(S, MailKind.Item, 7, "x", "", 123, 1001, 1) == MailSendResult.NotFound);
        p.Mails.Clear();
        for (int i = 0; i < PlayerState.MaxMails; ++i) Send(S, MailKind.Item, 7, "m" + i, "", 0, 1001, 1);
        Program.Check("우편 존: 우편함은 10통까지, 넘치면 MailboxFull", p.Mails.Count == 10 && Send(S, MailKind.Item, 7, "넘침", "", 0, 1001, 1) == MailSendResult.MailboxFull && p.Mails.Count == 10);
        Program.Check("우편 존: 우편 번호는 겹치지 않는다", p.Mails.Count == 10 && new HashSet<uint>(p.Mails.ConvertAll(m => m.MailId)).Count == 10);
        Req(S, MailOp.Claim, p.Mails[0].MailId);
        Req(S, MailOp.DeleteRead);
        uint topId = p.Mails[p.Mails.Count - 1].MailId;
        p.Mails.RemoveAt(p.Mails.Count - 1);
        Program.Check("우편 존: 가장 큰 번호의 우편을 지워도 그 번호를 다시 쓰지 않는다", Send(S, MailKind.Item, 7, "번호", "", 0, 1001, 1) == MailSendResult.Ok && p.Mails[p.Mails.Count - 1].MailId == topId + 1);
        Program.Check("우편 존: 지우면 다시 보낼 수 있고 번호는 가장 큰 번호 다음", p.Mails.Count == 9 && Send(S, MailKind.Item, 7, "다시", "", 0, 1001, 1) == MailSendResult.Ok && p.Mails[9].MailId == p.Mails[8].MailId + 1);

        // 저장과 복원: 기한이 지난 우편은 입장 때 버려진다
        PlayerState keep = new PlayerState { CharId = 990703, HeroId = 1, Level = 5 };
        MailRecord live = Sample(1); live.ReceivedAt = (uint)now; live.ExpireAt = (uint)now + 100; live.ClaimedAt = 0;
        MailRecord dead = Sample(2); dead.ReceivedAt = (uint)now - 500; dead.ExpireAt = (uint)now - 1; dead.ClaimedAt = 0;
        MailRecord forever = Sample(3); forever.ExpireAt = 0;
        keep.Mails.Add(live); keep.Mails.Add(dead); keep.Mails.Add(forever);
        zone.HandleRestore(keep);
        zone.HandleEnter(9503, 990703, 1);
        ZonePlayer p3 = (ZonePlayer)zone.FindEntityBase(990703)!;
        Program.Check("우편 존: 복원 -> 기한 지난 우편은 버리고 나머지는 그대로(받은 때 포함)", p3.Mails.Count == 2 && p3.Mails[0].MailId == 1 && p3.Mails[1].MailId == 3 && p3.Mails[1].ClaimedAt == forever.ClaimedAt && link.LastBox(9503).Mails.Count == 2);
        zone.HandleClientPacket(9503, ListReqBytes());
        Program.Check("우편 존: 우편함 다시 받기 요청에 답한다", link.Count(9503, MailPacketType.Notify) == 2);
    }

    private static byte[] ListReqBytes()
    {
        byte[] b = new byte[ZcMailListReq.Size];
        new ZcMailListReq().Write(b);
        return b;
    }
}
