//***************************************************************************
// ServerListPacket.cs : 관리 도구의 서버 목록 보기 패킷(Client <-> Gateway, 28~29). 서버의 ServerListPackets.cs 와 같은 레이아웃이다.
// Gateway 의 설정/상태와 연결된 존 서버들의 주소/상태를 읽기 전용으로 받는다. Gateway 의 AdminCommands 가 꺼져 있으면 Disabled 로 거절한다.
//***************************************************************************
using System;
using System.Collections.Generic;

namespace GameViewer.Core.Protocol
{
    /// <summary>서버 목록 요청(Client -> Gateway, 28). [헤더 4]</summary>
    public static class GwServerListReq
    {
        public const ushort Type = 28;
        public static byte[] ToBytes() { return new PacketWriter(Type, 4).Finish(); }
    }

    /// <summary>존 서버 한 곳. [zoneId u32][kind u8][flags u8][port u16][active u32][capacity u32][reported u32][lastTickUs u32][maxTickUs u32][heartbeatAgeMs u32][name 32][ip 48]</summary>
    public sealed class GwServerListEntry
    {
        public const int NameBytes = 32, IpBytes = 48;
        public const int Size = 4 + 4 + 6 * 4 + NameBytes + IpBytes;
        public uint ZoneId; public byte Kind; public ushort Port;
        public uint Active, Capacity, Reported, LastTickUs, MaxTickUs, HeartbeatAgeMs;
        public string Name = "", Ip = "";

        internal static GwServerListEntry Read(PacketReader r)
        {
            GwServerListEntry e = new GwServerListEntry();
            e.ZoneId = r.U32(); e.Kind = r.U8(); r.U8(); e.Port = r.U16();
            e.Active = r.U32(); e.Capacity = r.U32(); e.Reported = r.U32(); e.LastTickUs = r.U32(); e.MaxTickUs = r.U32(); e.HeartbeatAgeMs = r.U32();
            e.Name = r.Str(NameBytes); e.Ip = r.Str(IpBytes);
            return e;
        }
    }

    /// <summary>
    /// Gateway 의 설정/상태와 존 서버 목록(Gateway -> Client, 29). 실패(Result != 0: 1 = 관리 명령이 꺼진 Gateway, 2 = 로그인 전)면 나머지는 0.
    /// [헤더 4][result u8][count u8][flags u8][pad 1](flags: 1 계정 인증, 2 존 서버 인증, 4 목록이 넘쳐 일부만 담음)
    /// [u32 x 10: clientPort, maxClients, clients, zonePort, maxZoneSessions, zoneSessions, uptimeSec, heartbeatTimeoutMs, clientMaxPacketsPerSec, pad]
    /// [서버 시각 u64][이름 32][클라이언트 바인드 IP 48][존 바인드 IP 48][항목 12 x 112]
    /// </summary>
    public sealed class GwServerListRes
    {
        public const ushort Type = 29;
        public const int MaxEntries = 12;
        public const byte FlagAccountAuth = 1, FlagZoneAuth = 2, FlagTruncated = 4;
        public const int NameBytes = 32, IpBytes = 48;
        public const int Size = 4 + 4 + 10 * 4 + 8 + NameBytes + 2 * IpBytes + MaxEntries * GwServerListEntry.Size;

        public byte Result, Flags;
        public uint ClientPort, MaxClients, Clients, ZonePort, MaxZoneSessions, ZoneSessions, UptimeSec, HeartbeatTimeoutMs, ClientMaxPacketsPerSec;
        public ulong ServerUnix;
        public string Name = "", ClientIp = "", ZoneIp = "";
        public List<GwServerListEntry> Zones = new List<GwServerListEntry>();

        public bool Ok { get { return Result == 0; } }
        public bool Has(byte flag) { return (Flags & flag) != 0; }
        public GwServerListEntry Zone(uint id) { foreach (GwServerListEntry z in Zones) if (z.ZoneId == id) return z; return null; }

        public static GwServerListRes Parse(byte[] d)
        {
            if (d == null || d.Length < Size) throw new PacketFormatException("GwServerListRes too short");
            PacketReader r = new PacketReader(d, ProtocolConst.HeaderSize);
            GwServerListRes v = new GwServerListRes { Result = r.U8() };
            int n = Math.Min((int)r.U8(), MaxEntries);
            v.Flags = r.U8(); r.U8();
            v.ClientPort = r.U32(); v.MaxClients = r.U32(); v.Clients = r.U32(); v.ZonePort = r.U32(); v.MaxZoneSessions = r.U32();
            v.ZoneSessions = r.U32(); v.UptimeSec = r.U32(); v.HeartbeatTimeoutMs = r.U32(); v.ClientMaxPacketsPerSec = r.U32(); r.U32();
            v.ServerUnix = r.U64();
            v.Name = r.Str(NameBytes); v.ClientIp = r.Str(IpBytes); v.ZoneIp = r.Str(IpBytes);
            for (int i = 0; i < n; ++i) v.Zones.Add(GwServerListEntry.Read(r));
            return v;
        }
    }
}
