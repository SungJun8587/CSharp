using System;
using System.Collections.Generic;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using Pk = GameViewer.Core.Protocol.ServerPackets;

namespace GameViewer.Tests
{
    /// <summary>우편: 패킷 레이아웃(서버 MailPackets.cs 와 같다), 보상 글, 월드 모델 반영, 우편함 창 모델 변환, 서버 연결 백엔드의 접속 없음 처리.</summary>
    public static class MailClientTests
    {
        static MailEntry Sample(uint id, MailKind kind = MailKind.Item)
        {
            MailEntry e = new MailEntry { MailId = id, Kind = kind, Read = id % 2 == 0, ReceivedAt = 1_800_000_000, ExpireAt = 1_800_000_000 + 7 * 86400, ClaimedAt = id == 3 ? 1_800_000_100u : 0u, Title = "점검 보상 " + id, Body = "불편을 드려 죄송합니다.\n보상을 확인하세요." };
            if (kind == MailKind.Item) { e.Rewards.Add(new KeyValuePair<uint, uint>(1001, 5)); e.Rewards.Add(new KeyValuePair<uint, uint>(1002, 9999)); }
            else { e.Rewards.Add(new KeyValuePair<uint, uint>(1, 1)); e.Rewards.Add(new KeyValuePair<uint, uint>(2, 1)); }
            return e;
        }

        public static void Packets()
        {
            ZcMailNotify n = new ZcMailNotify { Now = 1_800_000_050 };
            n.Mails.Add(Sample(2)); n.Mails.Add(Sample(3, MailKind.Package));
            byte[] b = n.ToBytes();
            T.Check(b.Length == 3292 && b.Length <= ProtocolConst.MaxClientPacketBytes && BitConverter.ToUInt16(b, 0) == b.Length && BitConverter.ToUInt16(b, 2) == 2060, "notify layout (3292 bytes, type 2060, fits the client packet limit)");
            ZcMailNotify g = ZcMailNotify.Parse(b);
            T.Check(g.Now == 1_800_000_050 && g.Mails.Count == 2 && g.Mails[0].MailId == 2 && g.Mails[0].Read && g.Mails[0].Title == "점검 보상 2" && g.Mails[0].Body.Contains("보상을 확인하세요") && g.Mails[0].Kind == MailKind.Item
                && g.Mails[0].Rewards.Count == 2 && g.Mails[0].Rewards[1].Value == 9999 && g.Mails[0].ExpireAt == 1_800_000_000u + 7 * 86400 && g.Mails[1].Kind == MailKind.Package && g.Mails[1].Claimed && g.Mails[1].ClaimedAt == 1_800_000_100u && g.Mails[1].Rewards[1].Key == 2, "notify round trip");
            MailEntry full = Sample(1); full.Title = new string('가', 17); full.Body = new string('나', 65);
            ZcMailNotify fn = new ZcMailNotify(); fn.Mails.Add(full);
            ZcMailNotify fg = ZcMailNotify.Parse(fn.ToBytes());
            T.Check(fg.Mails[0].Title.Length == 16 && fg.Mails[0].Body.Length == 64, "title/body use the whole field (48 bytes = 16 chars, 192 bytes = 64 chars) and are cut at a character boundary");
            b[8] = 11;
            bool bad = false; try { ZcMailNotify.Parse(b); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "bad mail count rejected");
            bad = false; try { ZcMailNotify.Parse(new byte[100]); } catch (PacketFormatException) { bad = true; }
            T.Check(bad, "short notify rejected");

            byte[] l = ZcMailListReq.ToBytes();
            byte[] q = ZcMailReq.ToBytes(MailOp.Claim, 77);
            T.Check(l.Length == 8 && BitConverter.ToUInt16(l, 2) == 2061 && q.Length == 12 && BitConverter.ToUInt16(q, 2) == 2062 && q[4] == 2 && BitConverter.ToUInt32(q, 8) == 77, "list/request layout");
            ZcMailRes r = ZcMailRes.Parse(new ZcMailRes { Op = 3, Result = 5, MailId = 9, Count = 4 }.ToBytes());
            T.Check(r.Op == 3 && r.Result == 5 && r.MailId == 9 && r.Count == 4, "result round trip");
            ZcMailSendRes sr = ZcMailSendRes.Parse(new ZcMailSendRes { Result = 4, MailId = 12 }.ToBytes());
            T.Check(sr.Result == 4 && sr.MailId == 12, "send result round trip");

            List<KeyValuePair<uint, uint>> rw = new List<KeyValuePair<uint, uint>> { new KeyValuePair<uint, uint>(1001, 3), new KeyValuePair<uint, uint>(1002, 4) };
            byte[] s = ZcMailSendReq.ToBytes(MailKind.Item, 15, 99, "제목", "내용", rw);
            T.Check(s.Length == 324 && BitConverter.ToUInt16(s, 2) == 2064 && s[4] == 2 && s[5] == 15 && s[6] == 2 && s[7] == 6 && BitConverter.ToUInt16(s, 8) == 6 && BitConverter.ToUInt64(s, 12) == 99
                && System.Text.Encoding.UTF8.GetString(s, 20, 6) == "제목" && System.Text.Encoding.UTF8.GetString(s, 68, 6) == "내용" && BitConverter.ToUInt32(s, 260) == 1001 && BitConverter.ToUInt32(s, 268) == 1002 && BitConverter.ToUInt32(s, 272) == 4, "send request layout (title/body lengths, rewards)");
            T.Check((int)MailOp.Read == 1 && (int)MailOp.Claim == 2 && (int)MailOp.ClaimAll == 3 && (int)MailOp.DeleteRead == 4 && (int)MailResult.BagFull == 5 && (int)MailResult.AlreadyOwned == 6 && (int)MailSendResult.MailboxFull == 5 && (int)MailKind.Package == 1 && (int)MailKind.Item == 2, "codes match the server");
            for (byte i = 1; i <= 9; ++i) T.Check(MailText.ResultText(i).Length > 0, "result text " + i);
            for (byte i = 1; i <= 5; ++i) T.Check(MailText.SendResultText(i).Length > 0, "send result text " + i);
        }

        public static void Text()
        {
            MailEntry e = Sample(1);
            T.Check(MailText.Rewards(MailKind.Item, e.Rewards) == "1001,5;1002,9999" && MailText.Rewards(MailKind.Package, Sample(1, MailKind.Package).Rewards) == "1;2", "reward text format");
        }

        public static void Model()
        {
            GameData data = new GameData();
            ShopPackageRow pk = new ShopPackageRow { Id = 1, Name = "모험가 시작 패키지" };
            pk.Rewards.Add(new ShopPackageRewardRow { No = 1, ItemId = 1001, Count = 30 });
            pk.Rewards.Add(new ShopPackageRewardRow { No = 2, CurrencyId = 3, Count = 10 });
            pk.Rewards.Add(new ShopPackageRewardRow { No = 3, Level = 5, ItemId = 1101, Count = 2 });
            data.ShopPackages.Add(pk);
            ShopPackageRow growth = new ShopPackageRow { Id = 2, Name = "영웅 성장 패키지" };
            growth.Rewards.Add(new ShopPackageRewardRow { No = 1, Level = 5, ItemId = 1101, Count = 2 });
            data.ShopPackages.Add(growth);

            uint now = 1_800_000_000 + 86400 + 100;
            UiMail a = ServerMailBackend.Convert(Sample(2), now, data);
            T.Check(a.Id == 2 && a.Title == "점검 보상 2" && a.Read && !a.Claimed && a.DaysLeft == 5 && a.Items.Count == 2 && a.Items[0].Id == 1001 && a.Items[0].Count == 5 && !a.Items[0].IsCurrency && !a.HasPackage && a.Claimable && a.SentText.Length == 16, "item mail -> window model (5 days left, two attachments)");
            MailEntry lastDay = Sample(1); lastDay.ExpireAt = now + 3600;
            MailEntry never = Sample(1); never.ExpireAt = 0;
            MailEntry gone = Sample(1); gone.ExpireAt = now - 5;
            T.Check(ServerMailBackend.Convert(lastDay, now, data).DaysLeft == 0 && ServerMailBackend.Convert(never, now, data).DaysLeft == -1 && ServerMailBackend.Convert(gone, now, data).DaysLeft == 0, "days left: under a day is 0, unlimited is -1");
            UiMail p = ServerMailBackend.Convert(Sample(1, MailKind.Package), now, data);
            T.Check(p.HasPackage && p.Items.Count == 2 && p.Items[0].Id == 1001 && p.Items[0].Count == 30 && p.Items[1].IsCurrency && p.Items[1].Id == 3 && p.Body.Contains("[패키지] 모험가 시작 패키지") && p.Body.Contains("[패키지] 영웅 성장 패키지") && p.Body.Contains("불편을 드려") && p.Claimable, "package mail shows its immediate rewards and names");
            T.Check(p.Body.Contains("받으면 바로 지급:") && p.Body.Contains("· 아이템 1001 x30") && p.Body.Contains("· 레드 다이아 10") && p.Body.Contains("레벨 보상(상점에서 받음):") && p.Body.Contains("· Lv 5  아이템 1101 x2") && p.Body.Contains("· Lv 5  아이템 1101 x2") == p.Body.Contains("Lv 5"), "package mail lists immediate and level rewards in detail");
            ItemCatalog cat = ItemCatalog.Demo();
            UiMail named = ServerMailBackend.Convert(Sample(1, MailKind.Package), now, data, cat);
            T.Check(named.Body.Contains("· 체력 물약 x30"), "reward names come from the catalog when one is given");
            MailEntry cm = Sample(1); cm.Rewards.Clear();
            cm.Rewards.Add(new KeyValuePair<uint, uint>(1001, 5)); cm.Rewards.Add(new KeyValuePair<uint, uint>(MailEntry.CurrencyKey(1), 250000)); cm.Rewards.Add(new KeyValuePair<uint, uint>(MailEntry.CurrencyKey(3), 30));
            UiMail cu = ServerMailBackend.Convert(cm, now, data, cat);
            T.Check(cu.Items.Count == 3 && !cu.Items[0].IsCurrency && cu.Items[1].IsCurrency && cu.Items[1].Id == 1 && cu.Items[1].Count == 250000 && cu.Items[2].IsCurrency && cu.Items[2].Id == 3, "currency rewards become currency slots");
            T.Check(cu.Body.Contains("[보상 목록]") && cu.Body.Contains("· 체력 물약 x5") && cu.Body.Contains("· 골드 250,000") && cu.Body.Contains("· 레드 다이아 30"), "item mail lists every reward by name");
            // 드랍 알림/지면 아이템 이름: 데이터 표의 아이템(예: 텔레포트 캡슐 1201)도 이름이 나온다
            ItemCatalog shared = ItemCatalog.Demo(); shared.Add(new ItemInfo { Id = 1201, Name = "텔레포트 캡슐", Kind = ItemKind.Consumable });
            GameViewer.Core.World.WorldModel.UseCatalog(shared);
            T.Check(GameViewer.Core.World.WorldModel.ItemInfoOf(1201) != null && GameViewer.Core.World.WorldModel.ItemInfoOf(1201).Name == "텔레포트 캡슐", "shared catalog names data-table items");
            GameViewer.Core.World.WorldModel.UseCatalog(null);
            MailEntry only = Sample(1, MailKind.Package); only.Rewards.Clear(); only.Rewards.Add(new KeyValuePair<uint, uint>(2, 1));
            UiMail g = ServerMailBackend.Convert(only, now, data);
            T.Check(g.Items.Count == 0 && g.HasItems && g.Claimable, "a package without immediate rewards is still claimable");
            MailEntry claimed = Sample(3);
            T.Check(ServerMailBackend.Convert(claimed, now, data).Claimed && !ServerMailBackend.Convert(claimed, now, data).Claimable, "claimed mail is not claimable");
            MailEntry unknown = Sample(1, MailKind.Package); unknown.Rewards.Clear(); unknown.Rewards.Add(new KeyValuePair<uint, uint>(77, 1));
            T.Check(ServerMailBackend.Convert(unknown, now, null).Body.Contains("패키지 77"), "unknown package falls back to its number");

            GameViewer.Core.World.WorldModel w = WorldTests.NewWorld();
            ZcMailNotify n = new ZcMailNotify { Now = 1234 }; n.Mails.Add(Sample(1)); n.Mails.Add(Sample(2));
            w.Apply(Pk.F(n.ToBytes()), 500);
            T.Check(w.MailKnown && w.MailVersion == 1 && w.Mails.Count == 2 && w.MailNow == 1234 && w.Mails[1].MailId == 2, "notify stored");
            n.Mails.RemoveAt(0); w.Apply(Pk.F(n.ToBytes()), 600);
            T.Check(w.MailVersion == 2 && w.Mails.Count == 1, "a new notify replaces the mailbox");
            w.Apply(Pk.F(new ZcMailRes { Op = 2, Result = 0, MailId = 2, Count = 1 }.ToBytes()), 700);
            w.Apply(Pk.F(new ZcMailSendRes { Result = 0, MailId = 7 }.ToBytes()), 710);
            T.Check(w.MailResSeq == 1 && w.LastMailRes.Op == 2 && w.MailSendSeq == 1 && w.LastMailSendId == 7 && w.LastMailSendResult == 0, "results stored");
            w.Clear();
            T.Check(!w.MailKnown && w.Mails.Count == 0 && w.MailVersion == 0 && w.MailResSeq == 0 && w.MailSendSeq == 0 && w.LastMailRes == null, "clear forgets the mailbox");
        }

        public static void Backend()
        {
            UiMailbox box = new UiMailbox();
            ServerMailBackend be = new ServerMailBackend(box, delegate { return null; });
            UiResult r = null;
            be.Claim(1, delegate (UiResult x) { r = x; });
            T.Check(r != null && !r.Ok && r.Message.Contains("접속"), "claim without a session fails with a message");
            r = null; be.ClaimAll(delegate (UiResult x) { r = x; });
            T.Check(r != null && !r.Ok, "claim all without a session fails");
            r = null; be.DeleteRead(delegate (UiResult x) { r = x; });
            T.Check(r != null && !r.Ok, "delete without a session fails");
            be.Read(1); be.Refresh();
            T.Check(!be.Sync() && box.Mails.Count == 0, "sync without a session changes nothing");

            UiDemoData d = new UiDemoData();
            d.SyncMail();
            T.Check(d.Mailbox.Mails.Count == 3 && d.MailBackend is LocalMailBackend, "the demo keeps its local mailbox until a server is used");
        }
    }
}
