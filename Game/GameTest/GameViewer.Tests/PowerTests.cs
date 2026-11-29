using System;
using GameViewer.Core.Data;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using GameViewer.Core.World;
using Core.Ui;

namespace GameViewer.Tests
{
    /// <summary>전투력 창(클라이언트): 패킷(서버 배치 그대로), 출처 계산, 길 설명(경험치/진급 조건), 창 그리기, 퍼센트 글자.</summary>
    public static class PowerTests
    {
        private static byte[] ServerBytes(byte count, uint current, uint[] stage, double[] terms, uint total, int[][] paths)
        {
            byte[] b = new byte[ZcPowerInfoRes.Size];            // 서버 배치: [헤더 4][result][count][pad 2][current][stage x5][terms 6 f64 + total][길 x5 (kind, arg, pad 2, delta i32)]
            BitConverter.GetBytes((ushort)b.Length).CopyTo(b, 0); BitConverter.GetBytes((ushort)2076).CopyTo(b, 2);
            b[5] = count; BitConverter.GetBytes(current).CopyTo(b, 8);
            for (int i = 0; i < 5; ++i) BitConverter.GetBytes(stage[i]).CopyTo(b, 12 + i * 4);
            for (int i = 0; i < 6; ++i) BitConverter.GetBytes(terms[i]).CopyTo(b, 32 + i * 8);
            BitConverter.GetBytes(total).CopyTo(b, 80);
            for (int i = 0; i < paths.Length; ++i) { b[84 + i * 8] = (byte)paths[i][0]; b[85 + i * 8] = (byte)paths[i][1]; BitConverter.GetBytes(paths[i][2]).CopyTo(b, 88 + i * 8); }
            return b;
        }

        public static void Packets()
        {
            byte[] rq = ZcPowerInfoReq.ToBytes();
            T.Check(rq.Length == 8 && BitConverter.ToUInt16(rq, 0) == 8 && BitConverter.ToUInt16(rq, 2) == 2075, "power info request layout");

            T.Eq(124, ZcPowerInfoRes.Size, "power info response size");
            byte[] b = ServerBytes(2, 9000, new uint[] { 5000, 6000, 7000, 7000, 8000 }, new double[] { 4000.5, 2000, 1500, 500, 500, 500 }, 9000, new[] { new[] { 3, 2, 321 }, new[] { 4, 1, 45 } });
            ZcPowerInfoRes r = ZcPowerInfoRes.Parse(b);
            T.Check(r.Result == 0 && r.Current == 9000 && r.Stage[0] == 5000 && r.Stage[4] == 8000 && r.Terms.Terms[0] == 4000.5 && r.Terms.Total == 9000, "power info parse: current, stages, terms");
            T.Check(r.Paths.Length == 2 && r.Paths[0].Kind == (byte)PowerPathKind.PetEquip && r.Paths[0].Arg == 2 && r.Paths[0].Delta == 321 && r.Paths[1].Kind == (byte)PowerPathKind.Rank && r.Paths[1].Delta == 45, "power info parse: paths");
            long[] s = r.Sources();
            long sum = 0; foreach (long v in s) sum += v;
            T.Check(s[0] == 5000 && s[1] == 1000 && s[2] == 1000 && s[3] == 0 && s[4] == 1000 && s[5] == 1000 && sum == 9000, "sources are the stage differences and the skill part, summing to the total");
            b[5] = 9;
            T.Eq(5, ZcPowerInfoRes.Parse(b).Paths.Length, "path count is clamped");
            bool threw = false; try { ZcPowerInfoRes.Parse(new byte[20]); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "short power info is a format error");

            ZcPowerInfoRes odd = new ZcPowerInfoRes { Current = 100 };
            odd.Stage[0] = 100; odd.Stage[1] = 90; odd.Stage[2] = 120; odd.Stage[3] = 120; odd.Stage[4] = 130;      // 서버가 이상한 값을 줘도 음수 몫은 0
            long[] os = odd.Sources(); bool neg = false; foreach (long v in os) neg |= v < 0;
            T.Check(!neg && os[1] == 0, "sources are never negative");
        }

        public static void Text()
        {
            T.Eq("-", PowerView.PercentText(0, 100), "zero share");
            T.Eq("-", PowerView.PercentText(5, 0), "no total");
            T.Eq("<1%", PowerView.PercentText(0.4, 100), "below one percent");
            T.Eq("48%", PowerView.PercentText(48, 100), "share");
            T.Eq("100%", PowerView.PercentText(7, 7), "whole");
        }

        public static void Source()
        {
            GameData d = GameData.Load(Program.Dir("GameData"), 1);
            WorldModel w = WorldTests.NewWorld();
            w.MyLevel = 20; w.MyExp = 50; w.MyExpToNext = 200; w.MyMerit = 10;
            ZcPetNotify book = new ZcPetNotify { Equipped = 1, Count = 2, Tiers = new byte[] { 1, 2 }, Levels = new byte[] { 3, 1 }, Exps = new uint[] { 40, 0 }, ExpToNexts = new uint[] { 100, 60 } };
            w.Apply(new Frame(ZcPetNotify.Type, book.ToBytes()), 0);

            ZcPowerInfoRes r = new ZcPowerInfoRes { Current = 9000 };
            uint[] st = { 5000, 6000, 7000, 7000, 8000 }; Array.Copy(st, r.Stage, 5);
            for (int i = 0; i < 6; ++i) r.Terms.Terms[i] = 1500;
            r.Paths = new[]
            {
                new PowerInfoPath { Kind = (byte)PowerPathKind.HeroLevel, Delta = 120 },
                new PowerInfoPath { Kind = (byte)PowerPathKind.PetLevel, Arg = 1, Delta = 80 },
                new PowerInfoPath { Kind = (byte)PowerPathKind.PetEquip, Arg = 2, Delta = 50 },
                new PowerInfoPath { Kind = (byte)PowerPathKind.Rank, Arg = 1, Delta = 30 },
                new PowerInfoPath { Kind = 99, Delta = 5 },        // 모르는 종류는 버린다
            };
            UiPowerInfo b = new UiPowerInfo();
            ServerPowerSource.Fill(b, r, d, w, 1);
            T.Check(b.Known && b.Total == 9000 && b.Level == 20 && b.HeroName.Length > 0, "header values");
            T.Check(b.Sources.Count == 6 && b.Sources[0].Name == "기본" && b.Sources[0].Value == 5000 && b.Sources[5].Name == "스킬" && b.Sources[5].Value == 1000, "source parts");
            T.Check(b.Terms.Count == 6 && b.Terms[0].Name == "공격" && b.Terms[5].Name == "스킬" && b.Terms[2].Value == 1500, "term parts");
            T.Eq(4, b.Paths.Count, "unknown path kind is dropped");
            T.Check(b.Paths[0].Label == "레벨 업  Lv 20 → 21" && b.Paths[0].Sub == "경험치 150 남음" && b.Paths[0].Delta == 120, "hero level path: label and remaining exp");
            T.Check(b.Paths[1].Label.Contains("레벨 업") && b.Paths[1].Label.Contains("Lv 3 → 4") && b.Paths[1].Sub == "경험치 60 남음", "pet level path: label and remaining exp");
            T.Check(b.Paths[2].Label.EndsWith("장착") && b.Paths[2].Ready, "pet equip path is ready");
            d.PetTiers[1] = new PetTierRow { Tier = 1, Name = "아기 판다" };
            ServerPowerSource.Fill(b, r, d, w, 1);
            T.Check(b.Paths[1].Label.StartsWith("아기 판다 레벨 업") && b.Paths[2].Label == "판다 장착", "pet name comes from the table (unknown tiers read as 판다)");

            d.Ranks.Clear();                                     // 시험 폴더에는 계급 표가 없어서 직접 채운다
            d.Ranks.Add(new RankRow { Rank = 0, Name = "훈련병", MinLevel = 1, Merit = 0 });
            d.Ranks.Add(new RankRow { Rank = 1, Name = "이병", MinLevel = 5, Merit = 100 });
            RankRow rk = d.Ranks[1];
            ServerPowerSource.Fill(b, r, d, w, 1);
            T.Eq(rk.Name + " 진급", b.Paths[3].Label, "rank path label");
            w.MyLevel = 999; w.MyMerit = uint.MaxValue / 2;
            ServerPowerSource.Fill(b, r, d, w, 1);
            T.Check(b.Paths[3].Ready && b.Paths[3].Sub.StartsWith("조건 충족"), "rank path is ready when level and merit are enough");
            w.MyLevel = 1; w.MyMerit = 0;
            ServerPowerSource.Fill(b, r, d, w, 1);
            bool needsLevel = rk.MinLevel > 1, needsMerit = rk.Merit > 0;
            T.Check(!b.Paths[3].Ready && (!needsLevel || b.Paths[3].Sub.Contains("레벨 " + rk.MinLevel + " 필요")) && (!needsMerit || b.Paths[3].Sub.Contains("공적 " + rk.Merit.ToString("N0") + " 더 필요")), "rank path says what is missing");

            w.MyLevel = 20; w.MyExpToNext = 0;
            ServerPowerSource.Fill(b, r, d, w, 1);
            T.Eq("", b.Paths[0].Sub, "no exp table -> no remaining exp text");
        }

        public static void Window()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            UiPowerInfo info = new UiPowerInfo { Known = true, HeroName = "전사", Level = 20, Total = 12345 };
            string[] sn = { "기본", "레벨", "판다", "장비", "계급", "스킬" };
            double[] sv = { 6000, 3000, 2000, 0, 1000, 345 };
            for (int i = 0; i < 6; ++i) info.Sources.Add(new UiPowerPart { Name = sn[i], Color = ServerPowerSource.ColorBase, Value = sv[i] });
            string[] tn = { "공격", "방어", "체력", "MP", "회복", "스킬" };
            for (int i = 0; i < 6; ++i) info.Terms.Add(new UiPowerPart { Name = tn[i], Color = ServerPowerSource.ColorLevel, Value = 100 * (i + 1) });
            info.Paths.Add(new UiPowerPath { Label = "레벨 업  Lv 20 → 21", Sub = "경험치 150 남음", Delta = 120, Color = ServerPowerSource.ColorLevel });
            info.Paths.Add(new UiPowerPath { Label = "일병 진급", Sub = "조건 충족 · 진급 NPC에게", Delta = 30, Color = ServerPowerSource.ColorRank, Ready = true });
            FixedPowerSource src = new FixedPowerSource(info);
            PowerWindow win = new PowerWindow(src);
            m.Show(win); m.Update(1100);
            T.Check(win.Bounds.W == UiWindowSize.TallW && win.Bounds.H == UiWindowSize.TallH, "power window uses the tall tier");
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("전사") && c.HasText("Lv 20") && c.HasText("12,345") && c.HasText("출처별 전투력") && c.HasText("항목별 기여") && c.HasText("강해지는 길"), "header and section titles");
            AttendanceViewTests.DumpWindow(m, "power");
            T.Check(c.HasText("6,000") && c.HasText("49%") && c.HasText("레벨") && c.HasText("판다") && c.HasText("계급") && c.HasText("공격") && c.HasText("회복"), "legend values and shares");
            T.Check(c.HasText("▲ +120") && c.HasText("▲ +30") && c.HasText("레벨 업  Lv 20 → 21") && c.HasText("경험치 150 남음") && c.HasText("일병 진급"), "paths with their gains");

            info.Paths.Clear(); c.Clear(); m.Draw(c);
            T.Check(c.HasText("지금 바로 전투력을 올릴 수 있는 길이 없습니다."), "empty path list message");
            for (int i = 0; i < 8; ++i) info.Paths.Add(new UiPowerPath { Label = "길 " + i, Delta = 10 + i });
            c.Clear(); m.Draw(c);
            T.Check(c.HasText("길 4") && !c.HasText("길 5"), "at most five paths are drawn");
            info.Known = false; c.Clear(); m.Draw(c);
            T.Check(c.HasText("서버에서 전투력 정보를 받는 중입니다.") && !c.HasText("출처별 전투력"), "message before the server reports");
        }
    }
}
