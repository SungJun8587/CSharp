using System;
using System.Collections.Generic;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using GameViewer.Core.World;
using Core.Ui;
using Pk = GameViewer.Core.Protocol.ServerPackets;

namespace GameViewer.Tests
{
    /// <summary>계급: 패킷, Rank 표 읽기, 월드 반영, 진급 NPC 규칙/안내/대화.</summary>
    public static class RankTests
    {
        static readonly string[] Names = { "훈련병", "이병", "일병", "상병", "병장", "하사", "중사", "상사", "원사", "준위", "소위", "중위", "대위", "소령", "중령", "대령", "준장", "소장", "중장", "대장" };

        static string RankJson()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder("{\"Rank\":[");
            for (int i = 0; i < Names.Length; ++i)
                sb.Append(i == 0 ? "" : ",").Append("{\"Rank\":").Append(i).Append(",\"Name\":\"").Append(Names[i]).Append("\",\"MinLevel\":").Append(i <= 1 ? 1 : 1 + i * 2).Append(",\"Merit\":").Append(i < 2 ? 0 : i * i * 30).Append("}");
            return sb.Append("]}").ToString();
        }

        const string NpcJson = "{\"Npc\":[{\"Id\":4,\"Name\":\"훈련교관\",\"ZoneId\":1,\"X\":101.0,\"Y\":106.0,\"Kind\":\"Promote\"," +
            "\"Intro\":\"\",\"Ready\":\"{now}에서 {rank}으로 진급하겠나?\",\"TooLow\":\"{rank}: 레벨 {level}, 공적치 {merit}\",\"Done\":\"최고의 자리다\",\"Thanks\":\"축하한다, {done}!\"}]}";

        static GameData Data()
        {
            string dir = Program.Dir("GameData");
            return GameData.Load(delegate (string name)
            {
                if (name == "Rank") return RankJson();
                if (name == "Npc") return NpcJson;
                string f = System.IO.Path.Combine(dir, name + ".json");
                return System.IO.File.Exists(f) ? System.IO.File.ReadAllText(f) : null;
            }, 1);
        }

        /// <summary>저장소의 실제 GameData 폴더(없으면 null: 시험 폴더만 있는 환경).</summary>
        static string RepoData()
        {
            for (System.IO.DirectoryInfo d = new System.IO.DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); d != null; d = d.Parent)
            {
                string p = System.IO.Path.Combine(d.FullName, "GameData");
                if (System.IO.File.Exists(System.IO.Path.Combine(p, "Rank.json")) && System.IO.File.Exists(System.IO.Path.Combine(p, "Npc.json"))) return p;
            }
            return null;
        }

        static WorldModel World(GameData d, uint level, byte rank, uint merit, bool known = true)
        {
            WorldModel w = new WorldModel(d, 100);
            w.MyLevel = level;
            if (known) { w.MyRank = rank; w.MyMerit = merit; w.RankKnown = true; }
            return w;
        }

        static NpcRow Trainer(GameData d)
        {
            for (int i = 0; i < d.Npcs.Count; ++i) if (d.Npcs[i].IsPromote) return d.Npcs[i];
            return null;
        }

        public static void Packets()
        {
            byte[] b = new ZcRankNotify { Rank = 6, Merit = 123456 }.ToBytes();
            T.Eq(12, b.Length, "rank notify is 12 bytes");
            T.Eq(2068, b[2] | (b[3] << 8), "rank notify type 2068");
            ZcRankNotify n = ZcRankNotify.Parse(b);
            T.Check(n.Rank == 6 && n.Merit == 123456, "rank notify round trip");
            byte[] q = ZcRankPromoteReq.ToBytes(77);
            T.Check(q.Length == 8 && (q[2] | (q[3] << 8)) == 2069 && q[4] == 77, "promote request: 8 bytes, type 2069, npc id");
            byte[] rb = new ZcRankPromoteRes { NpcId = 9, Result = (byte)RankPromoteResult.MeritTooLow, Rank = 3 }.ToBytes();
            ZcRankPromoteRes r = ZcRankPromoteRes.Parse(rb);
            T.Check(rb.Length == 12 && (rb[2] | (rb[3] << 8)) == 2070 && r.NpcId == 9 && r.Result == 5 && r.Rank == 3, "promote result round trip");
            T.Eq("", ZcRankPromoteRes.Text(0), "no text for success");
            T.Check(ZcRankPromoteRes.Text((byte)RankPromoteResult.MeritTooLow).Contains("공적") && ZcRankPromoteRes.Text(99).Contains("99"), "failure texts");
            T.Check((int)RankPromoteResult.Ok == 0 && (int)RankPromoteResult.Unknown == 1 && (int)RankPromoteResult.TooFar == 2 && (int)RankPromoteResult.Dead == 3 && (int)RankPromoteResult.LevelTooLow == 4 && (int)RankPromoteResult.MeritTooLow == 5 && (int)RankPromoteResult.MaxRank == 6, "result codes match the server");
            bool threw = false; try { ZcRankNotify.Parse(new byte[8]); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "short rank notify is rejected");
            ZcPlayerNameNotify nn = ZcPlayerNameNotify.Parse(new ZcPlayerNameNotify { EntityId = 5, Name = "병사", Rank = 9 }.ToBytes());
            T.Check(nn.EntityId == 5 && nn.Name == "병사" && nn.Rank == 9 && ZcPlayerNameNotify.Size == 48, "name notify carries the rank after the name");
        }

        public static void Table()
        {
            GameData d = Data();
            T.Check(d.Ranks.Count == 20 && d.Ranks[0].Name == "훈련병" && d.Ranks[1].Name == "이병" && d.Ranks[9].Name == "준위" && d.Ranks[10].Name == "소위" && d.Ranks[19].Name == "대장", "Rank table: 20 ranks from 훈련병 to 대장 (준위 between 원사 and 소위)");
            T.Check(d.Ranks[1].MinLevel <= 1 && d.Ranks[1].Merit == 0, "first promotion needs level 1 and no merit");
            bool rising = true; for (int i = 1; i < d.Ranks.Count; ++i) if (d.Ranks[i].MinLevel < d.Ranks[i - 1].MinLevel || d.Ranks[i].Merit < d.Ranks[i - 1].Merit) rising = false;
            T.Check(rising, "level and merit never decrease");
            T.Eq("이병", d.RankName(1), "RankName"); T.Eq("", d.RankName(99), "unknown rank has no name");
            GameData bad = GameData.Load(delegate (string name) { return name == "Rank" ? "{\"Rank\":[{\"Rank\":0,\"Name\":\"가\"},{\"Rank\":2,\"Name\":\"나\"}]}" : null; }, 1);
            T.Eq(0, bad.Ranks.Count, "a table with a gap in the numbers is ignored (no rank feature)");
            T.Eq(0, GameData.Load(delegate (string name) { return null; }, 1).Ranks.Count, "no Rank table: no rank feature");
            NpcRow t = Trainer(d);
            T.Check(t != null && t.ZoneId == 1 && t.Name == "훈련교관" && t.Ready.Contains("{rank}") && t.TooLow.Contains("{merit}") && t.Done.Length > 0 && t.Thanks.Contains("{done}"), "the 훈련교관 is a Promote npc in zone 1 with its texts");

            string repo = RepoData();      // 실제 데이터 폴더가 있으면 서버가 읽는 같은 파일이 뷰어에서도 읽히는지 본다
            if (repo == null) return;
            GameData real = GameData.Load(repo, 1);
            NpcRow rt = Trainer(real);
            T.Check(real.Ranks.Count == 20 && real.Ranks[0].Name == "훈련병" && real.Ranks[1].Name == "이병" && real.Ranks[9].Name == "준위" && real.Ranks[10].Name == "소위" && real.Ranks[19].Name == "대장" && real.Ranks[1].Merit == 0 && real.Ranks[1].MinLevel <= 1, "real Rank.json: 20 ranks, 훈련병 -> 이병 needs level 1 and no merit");
            T.Check(rt != null && rt.Name == "훈련교관" && rt.Ready.Length > 0 && rt.TooLow.Length > 0 && rt.Done.Length > 0 && rt.Thanks.Length > 0, "real Npc.json has the 훈련교관 with all texts");
        }

        /// <summary>계급 번호 -> 휘장 모양: 대한민국 국군 계급장(병 막대, 부사관 갈매기, 준위 마름모 1, 위관 마름모, 영관 무궁화, 장성 별).</summary>
        public static void Shapes()
        {
            int[][] want =
            {
                new[] { 0, RankShape.Recruit, 0 }, new[] { 1, RankShape.Enlisted, 1 }, new[] { 4, RankShape.Enlisted, 4 }, new[] { 5, RankShape.Nco, 1 }, new[] { 8, RankShape.Nco, 4 },
                new[] { 9, RankShape.Warrant, 1 }, new[] { 10, RankShape.Junior, 1 }, new[] { 12, RankShape.Junior, 3 }, new[] { 13, RankShape.Field, 1 }, new[] { 15, RankShape.Field, 3 },
                new[] { 16, RankShape.General, 1 }, new[] { 19, RankShape.General, 4 }, new[] { 25, RankShape.General, 4 }
            };
            foreach (int[] w in want)
            {
                int kind, count; RankShape.Of(w[0], out kind, out count);
                T.Check(kind == w[1] && count == w[2], "rank " + w[0] + " shape");
            }
            bool bijective = true; HashSet<int> seen = new HashSet<int>();
            for (int r = 0; r < RankShape.AssetCount; ++r)
            {
                int kind, count; RankShape.Of(r, out kind, out count);
                int a = RankShape.AssetNumber(kind, count);
                if (a != r || !seen.Add(a)) bijective = false;
            }
            T.Check(bijective && seen.Count == RankShape.AssetCount, "every rank 0~19 has its own icon file number (= the rank number)");
        }

        public static void WorldApply()
        {
            GameData d = Data();
            WorldModel w = new WorldModel(d, 100);
            T.Check(!w.RankKnown && w.MyRank == 0, "rank unknown before the server tells");
            w.Apply(Pk.F(new ZcRankNotify { Rank = 3, Merit = 250 }.ToBytes()), 100);
            T.Check(w.RankKnown && w.MyRank == 3 && w.MyMerit == 250, "rank notify sets my rank and merit");
            w.Apply(Pk.F(new ZcSpawnNotify { EntityId = 77, EntityType = (byte)EntityType.Player, PosX = 12, PosY = 12, Hp = 10, MaxHp = 10, TemplateId = 1 }.ToBytes()), 100);
            Entity other = w.Entities[77];
            T.Eq(0, (int)w.RankOf(other), "unknown player: rank 0");
            w.Apply(Pk.F(new ZcPlayerNameNotify { EntityId = 77, Name = "병사", Rank = 5 }.ToBytes()), 100);
            T.Check(w.RankOf(other) == 5 && w.NameOf(other) == "병사", "name notify gives the rank of another player");
            w.Apply(Pk.F(new ZcPlayerNameNotify { EntityId = 77, Name = "병사", Rank = 6 }.ToBytes()), 200);
            T.Eq(6, (int)w.RankOf(other), "a promotion re-notify updates it");
            T.Check(w.RankIconOf(other, true) == 6 && w.RankIconOf(w.Entities[77], false) == 6 && w.RankIconOf(other, false) == 6, "the badge shows once the server reports a rank, even without a rank table on the viewer");
            int seq = w.PromoteSeq;
            w.Apply(Pk.F(new ZcRankPromoteRes { NpcId = 4, Result = 0, Rank = 4 }.ToBytes()), 300);
            T.Check(w.PromoteSeq == seq + 1 && w.LastPromote != null && w.LastPromote.Rank == 4, "promote result is stored with a new sequence number");
            w.Clear();
            T.Check(w.RankIconOf(other, false) == -1, "no table and no server rank: no badge");
            T.Check(!w.RankKnown && w.MyRank == 0 && w.MyMerit == 0 && w.LastPromote == null && w.PlayerRanks.Count == 0, "Clear forgets ranks");
        }

        public static void Rules()
        {
            GameData d = Data(); NpcRow t = Trainer(d);
            T.Check(NpcLogic.State(t, d, World(d, 99, 0, 0, false)) == NpcTalkState.Done && !NpcLogic.HasGift(t, d, World(d, 99, 0, 0, false)), "rank unknown: nothing to offer");
            T.Check(NpcLogic.State(t, d, World(d, 1, 0, 0)) == NpcTalkState.Ready && NpcLogic.HasGift(t, d, World(d, 1, 0, 0)), "훈련병 at level 1 can become 이병 right away");
            RankRow r2 = d.Ranks[2];
            T.Check(NpcLogic.State(t, d, World(d, r2.MinLevel - 1, 1, r2.Merit)) == NpcTalkState.TooLow, "level too low");
            T.Check(NpcLogic.State(t, d, World(d, r2.MinLevel, 1, r2.Merit - 1)) == NpcTalkState.TooLow, "merit too low");
            T.Check(NpcLogic.State(t, d, World(d, r2.MinLevel, 1, r2.Merit)) == NpcTalkState.Ready, "level and merit enough");
            T.Check(NpcLogic.State(t, d, World(d, 99, 19, 99999999)) == NpcTalkState.Done, "top rank: done");
            WorldModel w = World(d, 5, 1, 10);
            string s = NpcLogic.Fill("{now}>{rank} Lv{level} 공적{merit}", t, d, w);
            T.Eq("이병>일병 Lv" + r2.MinLevel + " 공적" + r2.Merit, s, "placeholders are filled");
            w.LastPromote = new ZcRankPromoteRes { Rank = 2 };
            T.Eq("일병", NpcLogic.Fill("{done}", t, d, w), "{done} is the rank just reached");
            T.Eq("그대로", NpcLogic.Fill("그대로", t, d, w), "plain text is untouched");
        }

        public static void Guide()
        {
            GameData d = Data();
            NpcGuide g = new NpcGuide();
            g.Update(1000, d, World(d, 1, 0, 0, false), true);
            T.Check(g.Npc == null, "no guide before the rank is known");
            g.Update(1000, d, World(d, 1, 0, 0), true);
            T.Check(g.Npc != null && g.Npc.IsPromote, "훈련병 can be promoted: the guide appears");
            g.Update(2000, d, World(d, 1, 1, 0), true);
            T.Check(g.Npc == null, "promoted: the guide closes");
            g.Update(3000, d, World(d, 1, 1, 0), true);
            T.Check(g.Npc == null, "not eligible for the next rank: no guide");
            RankRow r2 = d.Ranks[2];
            g.Update(4000, d, World(d, r2.MinLevel, 1, r2.Merit), true);
            T.Check(g.Npc != null && g.ShownMs == 4000, "eligible for the next rank: the guide appears again");
            g.Dismiss(); g.Update(5000, d, World(d, r2.MinLevel, 1, r2.Merit), true);
            T.Check(g.Npc == null, "but only once per rank");
        }

        sealed class Fake
        {
            public int Requests, Seq; public byte Result; public NpcTalkState State = NpcTalkState.Ready; public GameData D; public WorldModel W;
            public UiNpcTalk Talk(NpcRow n)
            {
                return new UiNpcTalk
                {
                    Npc = n, State = delegate { return State; }, Fill = delegate (string s) { return NpcLogic.Fill(s, n, D, W); },
                    Gift = delegate { ++Requests; return true; }, GiftSeq = delegate { return Seq; }, GiftResult = delegate { return Result; }, ResultText = ZcRankPromoteRes.Text,
                };
            }
        }

        static long _now;
        static UiManager NewManager() { _now = 1000; UiManager m = new UiManager { Width = 1280, Height = 720 }; m.Update(_now); return m; }
        static void Tick(UiManager m) { _now += 16; m.Update(_now); }

        static void ClickW(UiManager m, UiWidget w)
        {
            float x = w.AbsBounds.CenterX, y = w.AbsBounds.CenterY;
            m.PointerMove(x, y); Tick(m); m.PointerDown(x, y, 0); Tick(m); m.PointerUp(x, y, 0); Tick(m);
        }

        public static void Dialog()
        {
            GameData d = Data(); NpcRow t = Trainer(d);
            Fake f = new Fake { D = d, W = World(d, 1, 0, 0) };
            UiManager m = NewManager();
            NpcDialogWindow w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(t)));
            T.Check(w.TextLabel.Text.Contains("이병") && w.TextLabel.Text.Contains("훈련병") && w.AcceptButton.Visible && w.AcceptButton.Text == "진급 신청", "ready: the question names the ranks, the button says 진급 신청");
            ClickW(m, w.AcceptButton);
            T.Eq(1, f.Requests, "one promotion request");
            f.W.LastPromote = new ZcRankPromoteRes { Rank = 1 }; f.Seq = 1; f.Result = 0; Tick(m); Tick(m);
            T.Check(w.TextLabel.Text.Contains("이병") && w.CloseButton.Visible, "success: the thanks names the new rank");

            f = new Fake { D = d, W = World(d, 1, 1, 0), State = NpcTalkState.TooLow };
            m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(t)));
            T.Check(w.TextLabel.Text.Contains("일병") && w.TextLabel.Text.Contains(d.Ranks[2].MinLevel.ToString()) && !w.AcceptButton.Visible && w.CloseButton.Visible, "not eligible: the requirements are told, no button");

            f = new Fake { D = d, W = World(d, 99, 19, 0), State = NpcTalkState.Done };
            m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(t)));
            T.Check(w.TextLabel.Text == t.Done && w.CloseButton.Visible, "top rank: the closing words");
        }
    }
}
