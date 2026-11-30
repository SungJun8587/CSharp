//***************************************************************************
// ServerInfoPacket.cs : 관리 도구의 서버 설정 보기 패킷. 서버의 ServerInfoPackets.cs 와 같은 레이아웃이다(번호 2097~2098).
// 접속한 존 서버의 설정(zoneserver_config.json)과 지금 상태(인원, 몬스터 수, 가동 시간)를 읽기 전용으로 받는다. 서버의 AdminCommands 가 꺼져 있으면 Disabled 로 거절한다.
//***************************************************************************
using System;

namespace GameViewer.Core.Protocol
{
    /// <summary>서버 설정 요청(Client -> Zone, 2097). [헤더 4][pad 4]</summary>
    public static class ZcServerInfoReq
    {
        public const ushort Type = 2097;
        public const int Size = 8;

        public static byte[] ToBytes()
        {
            PacketWriter w = new PacketWriter(Type, Size);
            w.U32(0);
            return w.Finish();
        }
    }

    /// <summary>
    /// 서버 설정과 지금 상태(Zone -> Client, 2098). 실패(Result != 0, 1 = 관리 명령이 꺼진 서버)면 나머지는 0.
    /// [헤더 4][result u8][kind u8][flags u8][pad 1](flags: 1 자유 PvP, 2 결투 신청, 4 요청 빈도 제한, 8 관리 명령)
    /// [u32 x 13: zoneId, capacity, players, monsters, entryMinLevel, tickMs, monsterThinkMs, maxMonsters, respawnDelayMs, respawnInvulnMs, metricsMs, uptimeSec, pad]
    /// [f32 x 7: minX, minY, maxX, maxY, cellSize, spawnX, spawnY][이름 UTF-8 32 바이트][서버 시각 u64(UTC 유닉스 초)]
    /// </summary>
    public sealed class ZcServerInfoRes
    {
        public const ushort Type = 2098;
        public const int NameBytes = 32;
        public const int Size = 4 + 4 + 13 * 4 + 7 * 4 + NameBytes + 8;
        public const byte FlagPvp = 1, FlagDuel = 2, FlagGuard = 4, FlagAdmin = 8;

        public byte Result, Kind, Flags;
        public uint ZoneId, Capacity, Players, Monsters, EntryMinLevel, TickMs, MonsterThinkMs, MaxMonsters, RespawnDelayMs, RespawnInvulnMs, MetricsMs, UptimeSec;
        public float MinX, MinY, MaxX, MaxY, CellSize, SpawnX, SpawnY;
        public string Name = "";
        public ulong ServerUnix;

        public bool Ok { get { return Result == 0; } }
        public bool Has(byte flag) { return (Flags & flag) != 0; }

        public static ZcServerInfoRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("ZcServerInfoRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            ZcServerInfoRes v = new ZcServerInfoRes { Result = r.U8(), Kind = r.U8(), Flags = r.U8() };
            r.U8();
            v.ZoneId = r.U32(); v.Capacity = r.U32(); v.Players = r.U32(); v.Monsters = r.U32(); v.EntryMinLevel = r.U32();
            v.TickMs = r.U32(); v.MonsterThinkMs = r.U32(); v.MaxMonsters = r.U32(); v.RespawnDelayMs = r.U32(); v.RespawnInvulnMs = r.U32();
            v.MetricsMs = r.U32(); v.UptimeSec = r.U32(); r.U32();
            v.MinX = r.F32(); v.MinY = r.F32(); v.MaxX = r.F32(); v.MaxY = r.F32(); v.CellSize = r.F32(); v.SpawnX = r.F32(); v.SpawnY = r.F32();
            v.Name = r.Str(NameBytes);
            v.ServerUnix = r.U64();
            return v;
        }
    }
}
