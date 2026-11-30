using System;
using GameViewer.Core.Logic;
using GameViewer.Core.Protocol;
using GameViewer.Core.Ui;
using Core.Ui;

namespace GameViewer.Tests
{
    /// <summary>서버 설정 보기 패킷(2097~2098)과 관리 창의 서버 설정 탭, 환경설정의 순간이동 캡슐 자동 사용 자리.</summary>
    public static class ServerInfoTests
    {
        sealed class Src : IUiAdminSource, IUiServerInfoSource
        {
            public int Asked; public ZcServerInfoRes Reply; public int Seq; public bool Connected = true;
            public bool Send(AdminOp op, bool set, uint arg, long value) { return false; }
            public string Result(out bool ok) { ok = true; return ""; }
            public bool SendMail(MailKind kind, byte days, string title, string body, System.Collections.Generic.IList<System.Collections.Generic.KeyValuePair<uint, uint>> rewards) { return false; }
            public bool SendCombatSim(CombatSimInput q) { return false; }
            public ZcCombatSimRes CombatSim(out int seq) { seq = 0; return null; }
            public bool SendServerInfo() { if (!Connected) return false; ++Asked; return true; }
            public ZcServerInfoRes ServerInfo(out int seq) { seq = Seq; return Reply; }
        }

        /// <summary>서버가 보내는 것과 같은 배치의 응답 바이트(서버 ServerInfoPackets.cs 의 Write 와 같은 오프셋).</summary>
        static byte[] Bytes(byte result, string name)
        {
            PacketWriter w = new PacketWriter(ZcServerInfoRes.Type, ZcServerInfoRes.Size);
            w.U8(result); w.U8(1); w.U8((byte)(ZcServerInfoRes.FlagDuel | ZcServerInfoRes.FlagGuard | ZcServerInfoRes.FlagAdmin)); w.U8(0);
            uint[] u = { 1, 500, 7, 1234, 10, 50, 100, 20000, 5000, 3000, 30000, 93784, 0 };
            foreach (uint v in u) w.U32(v);
            float[] f = { 0f, 0f, 1000f, 1000f, 50f, 100f, 100f };
            foreach (float v in f) w.F32(v);
            w.Str(name, ZcServerInfoRes.NameBytes);
            w.U64(1796000000UL);
            return w.Finish();
        }

        public static void Packet()
        {
            T.Eq(8, ZcServerInfoReq.ToBytes().Length, "request is 8 bytes");
            T.Eq((ushort)2097, BitConverter.ToUInt16(ZcServerInfoReq.ToBytes(), 2), "request type is 2097");
            T.Eq(128, ZcServerInfoRes.Size, "response is 128 bytes");
            ZcServerInfoRes r = ZcServerInfoRes.Parse(Bytes(0, "존서버-1"));
            T.Check(r.Ok && r.Kind == 1 && !r.Has(ZcServerInfoRes.FlagPvp) && r.Has(ZcServerInfoRes.FlagDuel) && r.Has(ZcServerInfoRes.FlagGuard) && r.Has(ZcServerInfoRes.FlagAdmin), "result and flags");
            T.Check(r.ZoneId == 1 && r.Capacity == 500 && r.Players == 7 && r.Monsters == 1234 && r.EntryMinLevel == 10, "zone numbers");
            T.Check(r.TickMs == 50 && r.MonsterThinkMs == 100 && r.MaxMonsters == 20000 && r.RespawnDelayMs == 5000 && r.RespawnInvulnMs == 3000 && r.MetricsMs == 30000 && r.UptimeSec == 93784, "intervals and uptime");
            T.Check(r.MaxX == 1000f && r.CellSize == 50f && r.SpawnX == 100f && r.SpawnY == 100f && r.Name == "존서버-1" && r.ServerUnix == 1796000000UL, "area, name and time");
            T.Eq("1일 2시간 3분 4초", AdminWindow.Uptime(93784), "uptime text");
            T.Eq("5초", AdminWindow.Uptime(5), "uptime text, seconds only");
            T.Eq("2시간 0분 0초", AdminWindow.Uptime(7200), "uptime text, hours");
            ZcServerInfoRes off = ZcServerInfoRes.Parse(Bytes(1, ""));
            T.Check(!off.Ok, "a disabled reply is not Ok");
            bool threw = false; try { ZcServerInfoRes.Parse(new byte[20]); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "a short reply is rejected");
        }

        public static void Tab()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            Src src = new Src();
            AdminWindow win = new AdminWindow(src);
            m.Show(win); m.Update(1100);
            T.Eq(0, src.Asked, "nothing is asked before the tab is opened");
            win.Tabs.Selected = 7; win.Tabs.Changed(7);
            m.Update(1200);
            T.Eq(1, src.Asked, "opening the tab asks the server once");
            T.Check(!win.Amount.Visible && !win.ApplyButton.Visible && !win.AddButton.Visible, "the shared amount row is hidden on the server tab");
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("서버에 물어보는 중") && c.HasText("틱 간격") && c.HasText("접속 인원"), "waiting text and row names are drawn");
            m.Update(1300);
            T.Eq(1, src.Asked, "it does not ask again before the refresh interval");
            src.Reply = ZcServerInfoRes.Parse(Bytes(0, "존서버-1")); ++src.Seq;
            m.Update(1400);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("접속한 서버: 존서버-1") && c.HasText("7 / 500") && c.HasText("1234 / 최대 20000") && c.HasText("1일 2시간 3분 4초") && c.HasText("50 ms") && c.HasText("5000 ms"), "settings and state are shown");
            T.Check(c.HasText("0,0 ~ 1000,1000") && c.HasText("100, 100") && c.HasText("2026-"), "area, spawn, min level and server time are shown");
            T.Check(c.HasText("켜짐") && c.HasText("꺼짐"), "on/off flags are shown (duel on, pvp off)");
            m.Update(1200 + (int)AdminWindow.ServerRefreshMs + 50);
            T.Eq(2, src.Asked, "the tab refreshes every two seconds while it is shown");
            UiButton refresh = null; foreach (UiWidget w in win.Children) { }
            Find(win, "새로 고침").Click(); m.Update(1200 + (int)AdminWindow.ServerRefreshMs + 100);
            T.Eq(3, src.Asked, "the refresh button asks again at once");
            win.Tabs.Selected = 0; win.Tabs.Changed(0); m.Update(20000);
            T.Eq(3, src.Asked, "nothing is asked while another tab is shown");
            win.Tabs.Selected = 7; win.Tabs.Changed(7); m.Update(20100);
            T.Eq(4, src.Asked, "coming back asks again");

            src.Reply = ZcServerInfoRes.Parse(Bytes(1, "")); ++src.Seq; m.Update(20200);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("관리 명령이 꺼져 있어"), "a server with admin commands off says why nothing is shown");

            AdminWindow plain = new AdminWindow(new NoAdminSource());
            m.Show(plain); plain.Tabs.Selected = 7; plain.Tabs.Changed(7); m.Update(20300);
            T.Check(plain.ServerInfoShown == null && plain.ServerHeadText.Length > 0, "the demo source shows nothing and does not fail");
        }

        sealed class ListSrc : IUiAdminSource, IUiServerInfoSource, IUiServerListSource
        {
            public int Asked, ListAsked; public ZcServerInfoRes Reply; public int Seq; public GwServerListRes List; public int ListSeq;
            public bool Send(AdminOp op, bool set, uint arg, long value) { return false; }
            public string Result(out bool ok) { ok = true; return ""; }
            public bool SendMail(MailKind kind, byte days, string title, string body, System.Collections.Generic.IList<System.Collections.Generic.KeyValuePair<uint, uint>> rewards) { return false; }
            public bool SendCombatSim(CombatSimInput q) { return false; }
            public ZcCombatSimRes CombatSim(out int seq) { seq = 0; return null; }
            public bool SendServerInfo() { ++Asked; return true; }
            public ZcServerInfoRes ServerInfo(out int seq) { seq = Seq; return Reply; }
            public bool SendServerList() { ++ListAsked; return true; }
            public GwServerListRes ServerList(out int seq) { seq = ListSeq; return List; }
            public string ConnectedAddress { get { return "10.0.0.5:7000"; } }
            public uint MyZoneId { get { return 1; } }
        }

        /// <summary>Gateway 가 보내는 것과 같은 배치의 응답 바이트(서버 ServerListPackets.cs 의 Write 와 같은 오프셋).</summary>
        static byte[] ListBytes(byte result, params uint[] zoneIds)
        {
            PacketWriter w = new PacketWriter(GwServerListRes.Type, GwServerListRes.Size);
            w.U8(result); w.U8((byte)zoneIds.Length); w.U8((byte)(GwServerListRes.FlagAccountAuth)); w.U8(0);
            uint[] u = { 7000, 5000, 3, 7100, 64, (uint)zoneIds.Length, 4000, 15000, 120, 0 };
            foreach (uint v in u) w.U32(v);
            w.U64(1796000000UL);
            w.Str("Gateway", GwServerListRes.NameBytes); w.Str("0.0.0.0", GwServerListRes.IpBytes); w.Str("127.0.0.1", GwServerListRes.IpBytes);
            for (int i = 0; i < GwServerListRes.MaxEntries; ++i)
            {
                if (i >= zoneIds.Length) { for (int k = 0; k < GwServerListEntry.Size; ++k) w.U8(0); continue; }
                w.U32(zoneIds[i]); w.U8(1); w.U8(0); w.U16((ushort)(50000 + i));
                w.U32((uint)(10 + i)); w.U32(500); w.U32((uint)(9 + i)); w.U32(1500); w.U32(9000); w.U32(700);
                w.Str("존서버-" + zoneIds[i], GwServerListEntry.NameBytes); w.Str("192.168.0." + (10 + i), GwServerListEntry.IpBytes);
            }
            return w.Finish();
        }

        public static void ListPacket()
        {
            T.Eq(4, GwServerListReq.ToBytes().Length, "request is 4 bytes");
            T.Eq((ushort)28, BitConverter.ToUInt16(GwServerListReq.ToBytes(), 2), "request type is 28");
            T.Eq(1528, GwServerListRes.Size, "response is 1528 bytes");
            GwServerListRes r = GwServerListRes.Parse(ListBytes(0, 1, 2));
            T.Check(r.Ok && r.Has(GwServerListRes.FlagAccountAuth) && !r.Has(GwServerListRes.FlagZoneAuth), "result and flags");
            T.Check(r.ClientPort == 7000 && r.MaxClients == 5000 && r.Clients == 3 && r.ZonePort == 7100 && r.MaxZoneSessions == 64 && r.ZoneSessions == 2, "gateway numbers");
            T.Check(r.UptimeSec == 4000 && r.HeartbeatTimeoutMs == 15000 && r.ClientMaxPacketsPerSec == 120 && r.ServerUnix == 1796000000UL, "gateway intervals and time");
            T.Check(r.Name == "Gateway" && r.ClientIp == "0.0.0.0" && r.ZoneIp == "127.0.0.1", "gateway name and bind addresses");
            T.Eq(2, r.Zones.Count, "two zone entries");
            GwServerListEntry z = r.Zone(2);
            T.Check(z != null && z.Kind == 1 && z.Port == 50001 && z.Active == 11 && z.Capacity == 500 && z.Reported == 10 && z.LastTickUs == 1500 && z.MaxTickUs == 9000 && z.HeartbeatAgeMs == 700, "zone entry numbers");
            T.Check(z.Name == "존서버-2" && z.Ip == "192.168.0.11", "zone entry name and address");
            T.Check(r.Zone(9) == null, "an unknown zone is not found");
            T.Check(!GwServerListRes.Parse(ListBytes(1)).Ok, "a disabled reply is not Ok");
            bool threw = false; try { GwServerListRes.Parse(new byte[40]); } catch (PacketFormatException) { threw = true; }
            T.Check(threw, "a short reply is rejected");
        }

        public static void ServerPick()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            ListSrc src = new ListSrc();
            AdminWindow win = new AdminWindow(src);
            m.Show(win); m.Update(1100);
            win.Tabs.Selected = 7; win.Tabs.Changed(7);
            m.Update(1200);
            T.Check(src.Asked == 1 && src.ListAsked == 1, "opening the tab asks for both the zone settings and the server list");
            src.Reply = ZcServerInfoRes.Parse(Bytes(0, "존서버-1")); ++src.Seq;
            src.List = GwServerListRes.Parse(ListBytes(0, 1, 2)); ++src.ListSeq;
            m.Update(1300);
            T.Eq(3, win.ServerSelect.Items.Count, "the box lists the gateway and both zones");
            T.Check(win.ServerSelect.Items[0].Contains("10.0.0.5:7000") && win.ServerSelect.Items[1].Contains("192.168.0.10:50000") && win.ServerSelect.Items[1].Contains("접속 중") && win.ServerSelect.Items[2].Contains("192.168.0.11:50001"), "items show IP and port, and mark the zone we are in");
            T.Eq(1, win.ServerSelect.Selected, "the zone we are in is chosen first");
            RecordingCanvas c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("접속한 서버: 존서버-1") && c.HasText("192.168.0.10:50000") && c.HasText("1234 / 최대 20000"), "our zone shows full settings and its address");
            win.ServerSelect.Pick(0); m.Update(1400);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("0.0.0.0:7000") && c.HasText("127.0.0.1:7100") && c.HasText("3 / 5000") && c.HasText("2 / 64") && c.HasText("10.0.0.5:7000"), "the gateway shows its ports, sessions and the address we dialed");
            T.Check(c.HasText("연결된 존 서버 2곳") && !c.HasText("몬스터 수"), "the zone rows are replaced by gateway rows");
            win.ServerSelect.Pick(2); m.Update(1500);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("존 2  존서버-2") && c.HasText("192.168.0.11:50001") && c.HasText("11 / 500") && c.HasText("1.5 ms") && c.HasText("9.0 ms") && c.HasText("0.7초 전") && c.HasText("Gateway 가 아는 정보만"), "another zone shows what the gateway knows");
            src.List = GwServerListRes.Parse(ListBytes(0, 1, 2)); ++src.ListSeq; m.Update(1600);
            T.Eq(2, win.ServerSelect.Selected, "a refresh keeps the server the user chose");
            src.List = GwServerListRes.Parse(ListBytes(0, 1)); ++src.ListSeq; m.Update(1700);
            T.Check(win.ServerSelect.Selected == 1, "when the chosen zone disappears the box falls back to our zone");

            src.List = GwServerListRes.Parse(ListBytes(1)); ++src.ListSeq; m.Update(1800);
            c = new RecordingCanvas(); m.Draw(c);
            T.Eq(1, win.ServerSelect.Items.Count, "a gateway with admin commands off leaves only our zone in the box");
            T.Check(c.HasText("접속한 서버: 존서버-1") && c.HasText("1234 / 최대 20000"), "our zone settings are still shown");

            src.Reply = ZcServerInfoRes.Parse(Bytes(1, "")); ++src.Seq; m.Update(1900);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("관리 명령이 꺼져 있어"), "both off says why nothing is shown");

            src.List = GwServerListRes.Parse(ListBytes(0, 1, 2)); ++src.ListSeq; m.Update(2000);
            win.ServerSelect.Pick(1); m.Update(2100);
            c = new RecordingCanvas(); m.Draw(c);
            T.Check(c.HasText("접속 중, 설정은 관리 명령이 꺼져 있어 숨김") && c.HasText("192.168.0.10:50000"), "our zone with its admin commands off still shows what the gateway knows");
        }

        static UiButton Find(UiWidget root, string text)
        {
            foreach (UiWidget w in root.Children)
            {
                if (!w.Visible) continue;
                UiButton b = w as UiButton; if (b != null && b.Text == text) return b;
                UiButton d = Find(w, text); if (d != null) return d;
            }
            return null;
        }

        static bool HasCheckbox(UiWidget root, string text)
        {
            foreach (UiWidget w in root.Children)
            {
                UiCheckbox cb = w as UiCheckbox; if (cb != null && cb.Text == text) return true;
                if (HasCheckbox(w, text)) return true;
            }
            return false;
        }

        public static void TeleportSetting()
        {
            UiManager m = new UiManager { Width = 1280, Height = 720 };
            m.Update(1000);
            ViewSettings st = new ViewSettings();
            SettingsWindow w = (SettingsWindow)m.Show(new SettingsWindow(st, null));
            string label = "NPC/보스로 이동할 때 순간이동 캡슐 자동 사용";
            UiWidget screen = w.Children[3], items = w.Children[5];
            T.Check(!HasCheckbox(screen, label), "the screen tab no longer holds the auto teleport checkbox");
            T.Check(HasCheckbox(items, label) && HasCheckbox(items, "가까이 있는 아이템 자동으로 줍기"), "the item tab holds auto teleport next to auto pickup");
            UiCheckbox cb = null; foreach (UiWidget c in items.Children) { UiCheckbox x = c as UiCheckbox; if (x != null && x.Text == label) cb = x; }
            T.Check(cb != null && cb.Checked == st.AutoTeleport, "the checkbox shows the saved value");
            bool before = st.AutoTeleport; cb.Changed(!before);
            T.Check(st.AutoTeleport == !before, "toggling it writes ViewSettings.AutoTeleport");
            foreach (UiWidget c in items.Children) T.Check(c.Bounds.Bottom <= 300f, "every item tab widget stays inside the page (" + c.Bounds.Bottom + ")");
        }
    }
}
