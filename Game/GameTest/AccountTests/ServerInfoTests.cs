// 관리 도구의 서버 설정 보기 패킷(ZcServerInfoReq/Res, 2097/2098): 번호와 크기 고정, 응답 왕복, 긴 이름은 글자 경계에서 자른다, 짧은 패킷은 거절한다.
using System;
using Game.ZoneCommon;

namespace Game.AccountTests;

internal static class ServerInfoTests
{
    public static void Run()
    {
        Program.Check("서버 설정 패킷: 번호 고정(2097/2098)과 크기", ServerInfoPacketType.Req == 2097 && ServerInfoPacketType.Res == 2098 && ZcServerInfoReq.Size == 8 && ZcServerInfoRes.Size == 128);

        ZcServerInfoRes a = new ZcServerInfoRes
        {
            Result = (byte)ServerInfoResult.Ok, Kind = 1, Flags = ZcServerInfoRes.FlagDuel | ZcServerInfoRes.FlagGuard | ZcServerInfoRes.FlagAdmin,
            ZoneId = 2, Capacity = 500, Players = 7, Monsters = 1234, EntryMinLevel = 10, TickMs = 50, MonsterThinkMs = 100, MaxMonsters = 20000,
            RespawnDelayMs = 5000, RespawnInvulnMs = 3000, MetricsMs = 30000, UptimeSec = 93784,
            MinX = 0, MinY = 0, MaxX = 1000, MaxY = 1000, CellSize = 50, SpawnX = 100, SpawnY = 100, Name = "존서버-2", ServerUnix = 1796000000UL,
        };
        byte[] buf = new byte[ZcServerInfoRes.Size];
        int n = a.Write(buf);
        bool ok = ZcServerInfoRes.TryRead(buf, out ZcServerInfoRes b);
        Program.Check("서버 설정 패킷: 응답 왕복", n == ZcServerInfoRes.Size && ok && b.Result == 0 && b.Kind == 1 && b.Flags == a.Flags && b.ZoneId == 2 && b.Capacity == 500 && b.Players == 7 && b.Monsters == 1234
            && b.EntryMinLevel == 10 && b.TickMs == 50 && b.MonsterThinkMs == 100 && b.MaxMonsters == 20000 && b.RespawnDelayMs == 5000 && b.RespawnInvulnMs == 3000 && b.MetricsMs == 30000 && b.UptimeSec == 93784
            && b.MaxX == 1000 && b.CellSize == 50 && b.SpawnX == 100 && b.Name == "존서버-2" && b.ServerUnix == 1796000000UL);
        Program.Check("서버 설정 패킷: 헤더 크기와 번호", BitConverter.ToUInt16(buf, 0) == ZcServerInfoRes.Size && BitConverter.ToUInt16(buf, 2) == ServerInfoPacketType.Res);

        a.Name = new string('가', 20);                                  // 한 글자 3 바이트: 31 바이트 안에는 10 글자만 들어간다
        a.Write(buf);
        ZcServerInfoRes.TryRead(buf, out ZcServerInfoRes c);
        Program.Check("서버 설정 패킷: 긴 이름은 글자 경계에서 자른다", c.Name == new string('가', 10));

        ZcServerInfoRes off = new ZcServerInfoRes { Result = (byte)ServerInfoResult.Disabled, Name = "" };
        off.Write(buf);
        ZcServerInfoRes.TryRead(buf, out ZcServerInfoRes d);
        Program.Check("서버 설정 패킷: 관리 명령이 꺼진 서버의 응답은 Disabled 만 담는다", d.Result == (byte)ServerInfoResult.Disabled && d.ZoneId == 0 && d.Players == 0 && d.Name == "" && d.ServerUnix == 0);
        Program.Check("서버 설정 패킷: 짧은 패킷은 읽지 않는다", !ZcServerInfoRes.TryRead(new byte[ZcServerInfoRes.Size - 1], out _) && !ZcServerInfoReq.TryRead(new byte[4], out _));
    }
}
