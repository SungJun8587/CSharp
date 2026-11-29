using System;
using System.Collections.Generic;
using GameViewer.Core;
using GameViewer.Core.Data;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using GameViewer.Core.World;
using Core.Ui;

namespace GameViewer.Tests
{
    /// <summary>NPC: 패킷, Npc 표 읽기, 이야기 상태/거리 규칙, 대화창 흐름.</summary>
    public static class NpcTests
    {
        const string Json = "{\"Npc\":[{\"Id\":1,\"Name\":\"노인\",\"ZoneId\":1,\"X\":107.0,\"Y\":102.0,\"Kind\":\"PetGift\",\"PetTier\":1,\"MinLevel\":10," +
            "\"Intro\":\"하나|둘|셋\",\"Ready\":\"받겠나?\",\"TooLow\":\"레벨 {level}이 되면 오게\",\"Done\":\"잘 지내나?\",\"Thanks\":\"고맙네\"}," +
            "{\"Id\":2,\"Name\":\"다른 존\",\"ZoneId\":2,\"X\":1,\"Y\":1,\"Kind\":\"Talk\",\"Intro\":\"가|나|다\",\"Done\":\"안녕\"}]}";

        static NpcRow Row()
        {
            GameData d = GameData.Load(delegate (string name) { return name == "Npc" ? Json : null; }, 1);
            return d.Npcs.Count == 1 ? d.Npcs[0] : null;
        }

        static WorldModel World(uint level, params byte[] ownedTiers)
        {
            WorldModel w = new WorldModel(GameData.Load(Program.Dir("GameData"), 1), 100);
            w.MyLevel = level;
            ZcPetNotify p = new ZcPetNotify();
            p.Count = ownedTiers.Length; p.Tiers = ownedTiers; p.Levels = new byte[ownedTiers.Length]; p.Exps = new uint[ownedTiers.Length]; p.ExpToNexts = new uint[ownedTiers.Length];
            w.MyPets = p;
            return w;
        }

        public static void Packets()
        {
            byte[] b = ZcNpcGiftReq.ToBytes(77);
            T.Eq(ZcNpcGiftReq.Size, b.Length, "request is 8 bytes");
            T.Eq(2066, b[2] | (b[3] << 8), "request type 2066");
            T.Eq(77, b[4] | (b[5] << 8), "request carries the npc id");
            ZcNpcGiftRes r = new ZcNpcGiftRes { NpcId = 9, Result = (byte)NpcGiftResult.TooFar, Tier = 1 };
            byte[] rb = r.ToBytes();
            T.Eq(ZcNpcGiftRes.Size, rb.Length, "result is 12 bytes");
            ZcNpcGiftRes back = ZcNpcGiftRes.Parse(rb);
            T.Check(back.NpcId == 9 && back.Result == 2 && back.Tier == 1, "result round trip");
            T.Eq("", ZcNpcGiftRes.Text(0), "no text for success");
            T.Check(ZcNpcGiftRes.Text((byte)NpcGiftResult.TooFar).Length > 0 && ZcNpcGiftRes.Text(99).Contains("99"), "failure texts");
            T.Check((int)NpcGiftResult.Ok == 0 && (int)NpcGiftResult.Unknown == 1 && (int)NpcGiftResult.TooFar == 2 && (int)NpcGiftResult.Dead == 3 && (int)NpcGiftResult.LevelTooLow == 4 && (int)NpcGiftResult.AlreadyOwned == 5, "result codes match the server");
            bool threw = false; try { ZcNpcGiftRes.Parse(new byte[6]); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "short result is rejected");
        }

        public static void Table()
        {
            NpcRow n = Row();
            T.Check(n != null, "only the npc of this zone is read");
            if (n == null) return;
            T.Check(n.Id == 1 && n.Name == "노인" && n.IsPetGift && n.PetTier == 1 && n.MinLevel == 10 && Math.Abs(n.X - 107f) < 0.01f && Math.Abs(n.Y - 102f) < 0.01f, "npc fields");
            T.Eq(3, n.Intro.Length, "intro is split into pages");
            T.Check(n.Ready == "받겠나?" && n.Thanks == "고맙네" && n.Done.Length > 0 && n.TooLow.Contains("{level}"), "dialogue texts");
            T.Eq(0, GameData.Load(delegate (string name) { return name == "Npc" ? Json : null; }, 3).Npcs.Count, "a zone without npcs has none");
            // 모습과 칭호: 정하지 않으면 종류에 따라 정하고, 정하면 그대로 쓴다
            T.Check(n.Look == 0 && n.TitleShown == "판다의 벗", "gift npc: elder look and default title");
            NpcRow k = new NpcRow { Kind = "Shop" }; NpcRow pr = new NpcRow { Kind = "Promote" }; NpcRow tk = new NpcRow { Kind = "Talk" };
            T.Check(k.Look == 1 && pr.Look == 2 && tk.Look == 3 && pr.TitleShown == "진급 심사관", "shop / promote / talk looks");
            k.LookOverride = 3; k.Title = "약장수";
            T.Check(k.Look == 3 && k.TitleShown == "약장수", "an explicit look and title win");
            k.LookOverride = 4; T.Check(k.Look == 4, "the bamboo keeper look");
            k.LookOverride = 5; T.Check(k.Look == 5, "the bamboo craftsman look");
            k.LookOverride = 9;
            T.Check(k.Look == 1, "an out of range look falls back to the kind");
            T.Check(n.AccentArgb != pr.AccentArgb && n.AccentArgb != k.AccentArgb, "each kind has its own accent");        }

        public static void Rules()
        {
            NpcRow n = Row();
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            T.Eq(10u, NpcLogic.RequiredLevel(n, d), "required level is the npc level when the tier table has no larger one");
            T.Check(NpcLogic.State(n, d, World(9)) == NpcTalkState.TooLow, "below the level: too low");
            T.Check(NpcLogic.State(n, d, World(10)) == NpcTalkState.Ready && NpcLogic.HasGift(n, d, World(10)), "at the level: ready, gift marker");
            T.Check(NpcLogic.State(n, d, World(30, 1)) == NpcTalkState.Done && !NpcLogic.HasGift(n, d, World(30, 1)), "already owned: done, no marker");
            WorldModel noPets = new WorldModel(d, 100); noPets.MyLevel = 12;
            T.Check(NpcLogic.State(n, d, noPets) == NpcTalkState.Ready, "pet list not received yet counts as not owned");
            NpcRow plain = new NpcRow { Id = 5, Kind = "Talk" };
            T.Check(NpcLogic.State(plain, d, World(50)) == NpcTalkState.Done, "an npc without a gift only talks");

            float x, y;
            NpcLogic.StandPoint(n, 107f + 20f, 102f, out x, out y);
            T.Near(110, x, 0.01, "stand point is 3 units from the npc on the hero's side (x)"); T.Near(102, y, 0.01, "stand point y");
            NpcLogic.StandPoint(n, 108f, 102f, out x, out y);
            T.Check(x == 108f && y == 102f, "already close: stay where you are");
            T.Check(NpcLogic.TalkRange < 6f, "talk range is inside the server's interaction range");
        }

        // ---------------------------------------------------------------- 안내

        static GameData NpcData() { return GameData.Load(delegate (string name) { return name == "Npc" ? Json : null; }, 1); }

        public static void Guide()
        {
            GameData d = NpcData();
            NpcGuide g = new NpcGuide();
            g.Update(1000, d, World(9), true);
            T.Check(g.Npc == null, "below the level: no guide");
            g.Update(1000, d, World(10), true);
            T.Check(g.Npc != null && g.Npc.Id == 1 && g.ShownMs == 1000, "level reached: the guide appears");
            g.Update(5000, d, World(10), true);
            T.Check(g.Npc != null && g.ShownMs == 1000, "it stays without restarting its timer");
            g.Update(6000, d, World(10, 1), true);
            T.Check(g.Npc == null, "receiving the gift closes it");
            g.Update(7000, d, World(10), true);
            T.Check(g.Npc == null, "and it does not come back");

            g = new NpcGuide();
            g.Update(0, d, World(10), true); g.Dismiss();
            g.Update(10, d, World(10), true);
            T.Check(g.Npc == null, "a dismissed guide is shown only once");

            g = new NpcGuide();
            g.Update(0, d, World(10), true);
            g.Update(NpcGuide.LifeMs + 1, d, World(10), true);
            T.Check(g.Npc == null, "an ignored guide closes after its life");
            g.Update(NpcGuide.LifeMs + 50, d, World(10), true);
            T.Check(g.Npc == null, "and is not shown again");

            WorldModel noPets = new WorldModel(GameData.Load(Program.Dir("GameData"), 1), 100); noPets.MyLevel = 20;
            g = new NpcGuide();
            g.Update(0, d, noPets, true);
            T.Check(g.Npc == null, "pet list unknown: no guide (it could already be owned)");
            g.Update(0, d, World(20), false);
            T.Check(g.Npc == null, "not in the zone / cannot act: no guide");
            g.Update(10, d, World(20), true);
            T.Check(g.Npc != null, "already eligible when the character arrives: shown once");

            g = new NpcGuide();
            g.Update(0, d, World(10), true);
            g.Update(10, d, World(10), false);
            T.Check(g.Npc == null, "dead / disconnected hides it");
        }

        public static void RushToNpc()
        {
            ViewerConfig cfg = new ViewerConfig(); cfg.DataDir = Program.Dir("GameData"); cfg.HeroId = 1; cfg.CharId = 5000;
            GameData d = GameData.Load(cfg.DataDir, cfg.ZoneId);
            ViewerSession s = new ViewerSession(cfg, d);
            DemoDirector demo = new DemoDirector(s);
            long now = 1000; demo.Start(now);
            for (int i = 0; i < 30; ++i) { now += 16; s.Update(now); demo.Update(now); }
            float sx, sy; s.World.Self.PosAt(now, out sx, out sy);
            NpcRow npc = new NpcRow { Id = 7, Name = "안내인", X = sx + 2f, Y = sy };
            BossRush r = new BossRush(s);
            r.BeginNpc(now, true, npc);
            T.Check(r.Active && r.Npc == npc && r.ResumeAuto && r.BossName == "안내인", "an npc rush starts with the npc as the goal");
            now += 200;
            T.Check(r.Update(now) == RushStep.Arrived && !r.Active, "already within talking range: arrives at once");
            T.Check(Math.Abs(r.TargetX - npc.X) < 0.01f, "the target is the npc");
            r.Begin(now, false);
            T.Check(r.Npc == null, "a boss rush clears the npc goal");

            NpcRow far = new NpcRow { Id = 8, Name = "먼 사람", X = sx + 40f, Y = sy };
            r.BeginNpc(now, false, far); now += 200;
            RushStep st = r.Update(now);
            T.Check(st == RushStep.Moving && r.Active && r.Distance > 30f, "far away: keeps moving (" + st + ")");
            r.Cancel();
            T.Check(!r.Active && r.Npc == far, "cancelling leaves the npc for the outro text");
        }

        public static void RushToSpot()
        {
            ViewerConfig cfg = new ViewerConfig(); cfg.DataDir = Program.Dir("GameData"); cfg.HeroId = 1; cfg.CharId = 5000;
            GameData d = GameData.Load(cfg.DataDir, cfg.ZoneId);
            ViewerSession s = new ViewerSession(cfg, d);
            DemoDirector demo = new DemoDirector(s);
            long now = 1000; demo.Start(now);
            for (int i = 0; i < 30; ++i) { now += 16; s.Update(now); demo.Update(now); }
            float sx, sy; s.World.Self.PosAt(now, out sx, out sy);
            BossRush r = new BossRush(s);
            r.BeginSpot(now, true, "보스", sx + 1f, sy);
            T.Check(r.Active && r.HasSpot && r.ResumeAuto && r.BossName == "보스" && r.Npc == null, "a spot rush starts with the spot as the goal");
            now += 200;
            T.Check(r.Update(now) == RushStep.Arrived && !r.Active, "already at the spot: arrives at once");
            T.Check(Math.Abs(r.TargetX - (sx + 1f)) < 0.01f, "the target is the spot");
            r.BeginSpot(now, false, "먼 보스", sx + 40f, sy); now += 200;
            RushStep st = r.Update(now);
            T.Check(st == RushStep.Moving && r.Active && r.Distance > 30f, "far away: keeps moving (" + st + ")");
            r.Begin(now, false);
            T.Check(!r.HasSpot, "a boss rush clears the spot goal");
        }

        // ---------------------------------------------------------------- 대화창

        static long _now = 1000;
        static UiManager NewManager() { _now = 1000; UiManager m = new UiManager { Width = 1280, Height = 720 }; m.Update(_now); return m; }
        static void Tick(UiManager m) { _now += 16; m.Update(_now); }
        static void ClickW(UiManager m, UiWidget w)
        {
            float x = w.AbsBounds.CenterX, y = w.AbsBounds.CenterY;
            m.PointerMove(x, y); Tick(m); m.PointerDown(x, y, 0); Tick(m); m.PointerUp(x, y, 0); Tick(m);
        }

        sealed class Fake
        {
            public int Gifts, Seq, Shops; public byte Result; public bool CanSend = true; public NpcTalkState State = NpcTalkState.Ready;
            public UiNpcTalk Talk(NpcRow n)
            {
                return new UiNpcTalk
                {
                    Npc = n, State = delegate { return State; },
                    Gift = delegate { ++Gifts; return CanSend; },
                    GiftSeq = delegate { return Seq; }, GiftResult = delegate { return Result; },
                    ResultText = ZcNpcGiftRes.Text, OpenShop = delegate { ++Shops; },
                };
            }
        }

        public static void Dialog()
        {
            NpcRow n = Row();
            Fake f = new Fake();
            UiManager m = NewManager();
            NpcDialogWindow w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(n)));
            T.Eq(4, w.PageCount, "three story pages and the question");
            T.Check(w.TextLabel.Text == "하나" && w.NextButton.Visible && !w.AcceptButton.Visible && !w.CloseButton.Visible, "first page: next only");
            ClickW(m, w.NextButton); ClickW(m, w.NextButton);
            T.Check(w.TextLabel.Text == "셋" && w.NextButton.Visible, "third page");
            m.KeyDown(13); Tick(m);
            T.Check(w.TextLabel.Text == "받겠나?" && !w.NextButton.Visible && w.AcceptButton.Visible && w.LaterButton.Visible && !w.CloseButton.Visible, "question page: accept / later");
            ClickW(m, w.AcceptButton);
            T.Eq(1, f.Gifts, "accepting sends one request");
            T.Check(!w.AcceptButton.Visible && w.TextLabel.Text == "…", "waiting for the answer");
            f.Seq = 1; f.Result = 0; Tick(m); Tick(m);
            T.Check(w.TextLabel.Text == "고맙네" && w.CloseButton.Visible && w.CloseButton.Enabled && !w.AcceptButton.Visible, "success shows the thanks");
            ClickW(m, w.CloseButton);
            T.Check(!m.IsOpen(NpcDialogWindow.WindowId), "close button closes the window");

            // 서버가 거절하면 사유를 보여 준다
            f = new Fake(); m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(n)));
            for (int i = 0; i < 3; ++i) ClickW(m, w.NextButton);
            ClickW(m, w.AcceptButton);
            f.Seq = 1; f.Result = (byte)NpcGiftResult.TooFar; Tick(m); Tick(m);
            T.Check(w.TextLabel.Text == ZcNpcGiftRes.Text((byte)NpcGiftResult.TooFar) && w.CloseButton.Visible, "failure shows the reason");

            // 서버에 연결되지 않아 보내지 못함
            f = new Fake { CanSend = false }; m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(n)));
            for (int i = 0; i < 3; ++i) ClickW(m, w.NextButton);
            ClickW(m, w.AcceptButton);
            T.Check(w.TextLabel.Text.Contains("처리할 수 없습니다") && w.CloseButton.Visible, "not connected: says so instead of waiting forever");

            // 나중에 = 그냥 닫는다(요청 없음)
            f = new Fake(); m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(n)));
            for (int i = 0; i < 3; ++i) ClickW(m, w.NextButton);
            ClickW(m, w.LaterButton);
            T.Check(!m.IsOpen(NpcDialogWindow.WindowId) && f.Gifts == 0, "later closes without asking");

            // 선물이 없는 NPC: 이야기 쪽을 차례로 읽고 닫는다
            NpcRow talk = GameData.Load(delegate (string name) { return name == "Npc" ? Json : null; }, 2).Npcs[0];
            T.Check(!talk.IsPetGift && talk.Intro.Length == 3, "a talk npc has story pages and no gift");
            f = new Fake { State = NpcTalkState.Done }; m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(talk)));
            T.Check(w.PageCount == 3 && w.TextLabel.Text == "가" && w.NextButton.Visible && !w.CloseButton.Visible && !w.AcceptButton.Visible, "talk: first page, next only");
            ClickW(m, w.NextButton); ClickW(m, w.NextButton);
            T.Check(w.TextLabel.Text == "다" && w.CloseButton.Visible && !w.NextButton.Visible && !w.AcceptButton.Visible, "talk: last page closes");
            ClickW(m, w.CloseButton);
            T.Check(!m.IsOpen(NpcDialogWindow.WindowId) && f.Gifts == 0, "talk never asks the server for a gift");

            // 상인: 이야기 끝에서 상점 창을 연다
            NpcRow shop = new NpcRow { Id = 4, Name = "상인", Kind = "Shop", Intro = new[] { "어서 오게", "구경하게" } };
            T.Check(shop.IsShop && !shop.IsPetGift, "a shop npc is not a gift npc");
            f = new Fake { State = NpcTalkState.Done }; m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(shop)));
            T.Check(w.PageCount == 2 && w.NextButton.Visible && !w.ShopButton.Visible, "shop: story first");
            ClickW(m, w.NextButton);
            T.Check(w.ShopButton.Visible && w.CloseButton.Visible && !w.AcceptButton.Visible, "shop: last page offers the shop and closing");
            ClickW(m, w.ShopButton);
            T.Check(f.Shops == 1 && f.Gifts == 0 && !m.IsOpen(NpcDialogWindow.WindowId), "shop: opens the shop and closes the talk");
            f = new Fake { State = NpcTalkState.Done }; m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(shop)));
            ClickW(m, w.NextButton); ClickW(m, w.CloseButton);
            T.Check(f.Shops == 0 && !m.IsOpen(NpcDialogWindow.WindowId), "shop: closing does not open the shop");

            // 선물을 받은 뒤의 Done 은 '|' 로 쪽이 나뉜다
            NpcRow pages = new NpcRow { Id = 3, Name = "노인", Kind = "PetGift", PetTier = 1, Done = "하나|둘" };
            f = new Fake { State = NpcTalkState.Done }; m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(pages)));
            T.Check(w.PageCount == 2 && w.TextLabel.Text == "하나" && w.NextButton.Visible, "done: pages split on the bar");

            // 레벨 부족 / 이미 받음
            f = new Fake { State = NpcTalkState.TooLow }; m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(n)));
            T.Check(w.PageCount == 1 && w.TextLabel.Text == "레벨 10이 되면 오게" && w.CloseButton.Visible && !w.AcceptButton.Visible && !w.NextButton.Visible, "too low: one page with the level filled in");
            f = new Fake { State = NpcTalkState.Done }; m = NewManager();
            w = (NpcDialogWindow)m.Show(new NpcDialogWindow(f.Talk(n)));
            T.Check(w.PageCount == 1 && w.TextLabel.Text == "잘 지내나?" && w.CloseButton.Visible && !w.AcceptButton.Visible, "done: the after-gift line");

            // 글이 한 글자씩 나타난다: 전체 글은 TextLabel.Text 에 그대로, 그려지는 글은 시간에 따라 늘고, 키로 한 번에 보인다
            f = new Fake { State = NpcTalkState.Ready }; m = NewManager();
            NpcDialogWindow tw = new NpcDialogWindow(f.Talk(n)); tw.CharMs = 100;
            m.Show(tw);
            long t0 = 10000;
            m.Update(t0); RecordingCanvas rc = new RecordingCanvas(); m.Draw(rc);
            T.Check(!rc.HasText("하나") && tw.TextLabel.Text == "하나" && !tw.TypingDone, "typing: nothing is shown at the first frame");
            m.Update(t0 + 150); rc = new RecordingCanvas(); m.Draw(rc);
            T.Check(!rc.HasText("하나") || tw.TextLabel.Text.Length <= 1, "typing: only part of the page is drawn");
            m.KeyDown(13); m.Update(t0 + 160); rc = new RecordingCanvas(); m.Draw(rc);
            T.Check(tw.TypingDone && tw.PageIndex == 0 && rc.HasText("하나"), "typing: the first key shows the whole page without turning it");
            m.KeyDown(13); m.Update(t0 + 170);
            T.Check(tw.PageIndex == 1, "typing: the next key turns the page");
        }
    }
}
