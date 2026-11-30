// ServerInfoPackets.cs : 관리 도구의 서버 설정 보기 패킷. Packet.xlsx(생성 코드)가 아니라 손으로 쓴 파일이다.
// 타입 번호는 전투력 정보(2075~2076), 장비(2077~2080) 등 다음의 빈 번호 2097~2098을 쓴다. 클라이언트가 접속한 존 서버의 설정과 지금 상태(인원, 몬스터 수, 가동 시간)를 읽기 전용으로 돌려준다.
// 서버 설정이 드러나므로 관리 명령(AdminCommands)이 꺼져 있으면 Disabled 로 거절한다(비밀값인 AuthSecret 과 서버 주소는 담지 않는다).
using System;
using System.Buffers.Binary;
using System.Text;
using Game.Generated;

namespace Game.ZoneCommon;

public static class ServerInfoPacketType
{
    /// <summary>Client -> Zone: 서버 설정 요청.</summary>
    public const ushort Req = 2097;

    /// <summary>Zone -> Client: 서버 설정과 지금 상태(요청자에게만).</summary>
    public const ushort Res = 2098;
}

public enum ServerInfoResult : byte
{
    Ok = 0,
    Disabled = 1,       // 이 서버는 관리 명령을 받지 않는다(AdminCommands 꺼짐)
}

/// <summary>존 서버를 구동할 때 정한 값(zoneserver_config.json). BattleZone 이 서버 설정 보기 요청에 답할 때 읽는다.</summary>
public sealed class ZoneRuntimeInfo
{
    public string ServerName = "";
    public byte ZoneKind;
    public uint TickIntervalMs, MonsterThinkIntervalMs, MaxMonsterCount, RespawnDelayMs, RespawnInvulnMs, MetricsIntervalMs;
    public float MinX, MinY, MaxX, MaxY, CellSize, SpawnX, SpawnY;
}

/// <summary>서버 설정 요청. [헤더 4][pad 4]</summary>
public struct ZcServerInfoReq : IPacket
{
    public const int Size = 8;
    static int IPacket.PacketSize => Size;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, ServerInfoPacketType.Req);
        p.Slice(4, Size - 4).Clear();
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcServerInfoReq v)
    {
        v = default;
        return p.Length >= Size;
    }
}

/// <summary>
/// 서버 설정과 지금 상태. 실패(Result != Ok)면 나머지는 0 이다.
/// [헤더 4][result u8][kind u8][flags u8][pad 1](flags: 1 = 자유 PvP, 2 = 결투 신청, 4 = 요청 빈도 제한, 8 = 관리 명령)
/// [u32 x 13: zoneId, capacity, players, monsters, entryMinLevel, tickMs, monsterThinkMs, maxMonsters, respawnDelayMs, respawnInvulnMs, metricsMs, uptimeSec, pad]
/// [f32 x 7: minX, minY, maxX, maxY, cellSize, spawnX, spawnY][이름 UTF-8 32 바이트(남는 칸은 0)][서버 시각 u64(UTC 유닉스 초)]
/// </summary>
public struct ZcServerInfoRes : IPacket
{
    public const int NameBytes = 32;
    public const byte FlagPvp = 1, FlagDuel = 2, FlagGuard = 4, FlagAdmin = 8;
    public const int Size = 4 + 4 + 13 * 4 + 7 * 4 + NameBytes + 8;
    static int IPacket.PacketSize => Size;

    public byte Result, Kind, Flags;
    public uint ZoneId, Capacity, Players, Monsters, EntryMinLevel, TickMs, MonsterThinkMs, MaxMonsters, RespawnDelayMs, RespawnInvulnMs, MetricsMs, UptimeSec;
    public float MinX, MinY, MaxX, MaxY, CellSize, SpawnX, SpawnY;
    public string Name;
    public ulong ServerUnix;

    public readonly int Write(Span<byte> p)
    {
        PacketIO.WriteHeader(p, Size, ServerInfoPacketType.Res);
        p.Slice(4, Size - 4).Clear();
        p[4] = Result; p[5] = Kind; p[6] = Flags;
        uint[] u = { ZoneId, Capacity, Players, Monsters, EntryMinLevel, TickMs, MonsterThinkMs, MaxMonsters, RespawnDelayMs, RespawnInvulnMs, MetricsMs, UptimeSec };
        for (int i = 0; i < u.Length; ++i) BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(8 + i * 4), u[i]);
        float[] f = { MinX, MinY, MaxX, MaxY, CellSize, SpawnX, SpawnY };
        for (int i = 0; i < f.Length; ++i) BinaryPrimitives.WriteSingleLittleEndian(p.Slice(60 + i * 4), f[i]);
        if (!string.IsNullOrEmpty(Name))
        {
            byte[] b = Encoding.UTF8.GetBytes(Name);
            int n = Math.Min(b.Length, NameBytes - 1);
            while (n > 0 && n < b.Length && (b[n] & 0xC0) == 0x80) --n;      // 글자 중간에서 자르지 않는다
            b.AsSpan(0, n).CopyTo(p.Slice(88));
        }
        BinaryPrimitives.WriteUInt64LittleEndian(p.Slice(88 + NameBytes), ServerUnix);
        return Size;
    }

    public static bool TryRead(ReadOnlySpan<byte> p, out ZcServerInfoRes v)
    {
        v = default;
        if (p.Length < Size)
            return false;
        ReadOnlySpan<byte> n = p.Slice(88, NameBytes);
        int len = n.IndexOf((byte)0); if (len < 0) len = NameBytes;
        v = new ZcServerInfoRes
        {
            Result = p[4], Kind = p[5], Flags = p[6],
            ZoneId = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(8)), Capacity = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(12)),
            Players = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(16)), Monsters = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(20)),
            EntryMinLevel = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(24)), TickMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(28)),
            MonsterThinkMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(32)), MaxMonsters = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(36)),
            RespawnDelayMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(40)), RespawnInvulnMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(44)),
            MetricsMs = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(48)), UptimeSec = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(52)),
            MinX = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(60)), MinY = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(64)),
            MaxX = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(68)), MaxY = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(72)),
            CellSize = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(76)), SpawnX = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(80)),
            SpawnY = BinaryPrimitives.ReadSingleLittleEndian(p.Slice(84)),
            Name = Encoding.UTF8.GetString(n.Slice(0, len)),
            ServerUnix = BinaryPrimitives.ReadUInt64LittleEndian(p.Slice(88 + NameBytes)),
        };
        return true;
    }
}
