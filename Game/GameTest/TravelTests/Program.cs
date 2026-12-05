// 존 이동 상태 유지 통합 테스트.
//  1) 관문 안쪽에서 떠나면 이어지는 존의 도착 지점에서 시작하고, 체력/가방이 이어진다.
//  2) 연결을 끊고 같은 캐릭터가 바로 다시 들어와도(상태가 늦게 도착하는 경주 상황 포함) 체력/가방이 이어진다.
//  3) 새 캐릭터는 가득 찬 체력으로 기본 위치에서 시작한다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Core.Data;
using Core.Net;
using Core.Util;
using Game.GatewayServer;
using Game.Persistence;
using Game.Generated;
using Game.ZoneCommon;
using Game.ZoneCore;
using Game.ZoneServer;
using ZoneRuleTable = Game.ZoneServer.ZoneRuleTable;    // Game.Generated 에도 같은 이름의 표 클래스가 생길 수 있어 서버의 것으로 고정한다

namespace Game.TravelTests;

public sealed class Client : PacketSession
{
    public Client() : base(1024) { }
    protected override int MaxRecvPacketSize => ProtocolConst.MaxClientPacketBytes;
    private readonly object _lock = new object();
    private readonly List<byte[]> _rx = new List<byte[]>();
    protected override void OnDisconnected(CloseReason reason) { }
    protected override void OnRecvPacket(ReadOnlySpan<byte> packet) { lock (_lock) _rx.Add(packet.ToArray()); }

    public void Tx<T>(T p) where T : struct, IPacket { byte[] b = new byte[T.PacketSize]; p.Write(b); Send(b); }

    public byte[]? Take(ushort type, int timeoutMs = 6000)
    {
        long end = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            lock (_lock)
                for (int i = 0; i < _rx.Count; ++i)
                    if (PacketIO.ReadType(_rx[i]) == type) { byte[] r = _rx[i]; _rx.RemoveAt(i); return r; }
            if (Environment.TickCount64 >= end) return null;
            Thread.Sleep(5);
        }
    }
}

public static class Program
{
    static int s_fail, s_pass;
    static void Check(bool ok, string what) { if (ok) ++s_pass; else { ++s_fail; Console.WriteLine("  FAIL: " + what); } }

    static string FindData()
    {
        string d = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && d != null; ++i, d = Path.GetDirectoryName(d)!)
            if (File.Exists(Path.Combine(d, "GameData", "Hero.json"))) return Path.Combine(d, "GameData");
        throw new Exception("GameData not found");
    }

    static T OnZone<T>(ZoneServerMain z, Func<BattleZone, T> f)
    {
        T result = default!; using ManualResetEventSlim done = new ManualResetEventSlim();
        if (!z.Zone!.Post(zz => { result = f((BattleZone)zz); done.Set(); })) throw new Exception("post failed");
        if (!done.Wait(5000)) throw new Exception("zone timeout");
        return result;
    }

    static Client Connect(ClientService svc) => (Client)svc.ConnectAsync().GetAwaiter().GetResult();

    static bool Login(Client c, ulong id)
    {
        c.Tx(new GwLoginReq { CharId = id });
        byte[]? r = c.Take((ushort)GatewayPacketType.GwLoginRes);
        return r != null && GwLoginRes.TryRead(r, out GwLoginRes v) && v.Success == 1;
    }

    static GwEnterZoneRes? Enter(Client c, uint zone, uint hero)
    {
        c.Tx(new GwEnterZoneReq { ZoneId = zone, HeroId = hero });
        byte[]? r = c.Take((ushort)GatewayPacketType.GwEnterZoneRes);
        return r != null && GwEnterZoneRes.TryRead(r, out GwEnterZoneRes v) ? v : null;
    }

    public sealed class AllocListener : System.Diagnostics.Tracing.EventListener
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> Types = new System.Collections.Concurrent.ConcurrentDictionary<string, long>();
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource src)
        {
            if (src.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(src, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)0x1);
        }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs e)
        {
            if (e.EventName != null && e.EventName.StartsWith("GCAllocationTick") && e.Payload != null)
            {
                int i = e.PayloadNames!.IndexOf("TypeName");
                if (i >= 0) Types.AddOrUpdate((string)e.Payload[i]!, 1, (_, v) => v + 1);
            }
        }
    }

    public sealed class Bot : PacketSession
    {
        public Bot() : base(1024) { }
        protected override int MaxRecvPacketSize => ProtocolConst.MaxClientPacketBytes;
        public long Rx, RxBytes;
        protected override void OnDisconnected(CloseReason reason) { }
        protected override void OnRecvPacket(ReadOnlySpan<byte> packet) { Interlocked.Increment(ref Rx); Interlocked.Add(ref RxBytes, packet.Length); }
        public void Tx<T>(T p) where T : struct, IPacket { byte[] b = new byte[T.PacketSize]; p.Write(b); Send(b); }
    }

    // load [bots] [seconds] [zones]: one gateway, multiple local zone servers.
    static int Load(int bots, int seconds, int zones = 1)
    {
        if (bots < 1 || bots > 10000 || seconds < 1 || seconds > 3600 || zones < 1 || zones > 3 || zones > bots)
        {
            Console.Error.WriteLine("load: bots 1..10000, seconds 1..3600, zones 1..3 (<= bots)");
            return 2;
        }
        string data = FindData();
        using GatewayServerMain gw = new GatewayServerMain();
        List<ZoneServerMain> servers = new List<ZoneServerMain>();
        List<LoadBot>[] groups = Enumerable.Range(0, zones).Select(_ => new List<LoadBot>()).ToArray();
        try
        {
            if (!gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientMaxPacketsPerSec = 0, MaxClientSessions = bots + 8 }))
                return 1;
            for (int i = 0; i < zones; ++i)
            {
                ZoneServerMain z = new ZoneServerMain();
                servers.Add(z);
                uint capacity = (uint)(bots / zones + (i < bots % zones ? 1 : 0) + 10);
                if (!z.Start(new ZoneServerOptions { ZoneId = (uint)(i + 1), Capacity = capacity, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = (ushort)gw.ZoneEndPoint!.Port, GameDataDir = data, SpawnX = 500, SpawnY = 500, MetricsIntervalMs = 0 }))
                    return 1;
            }
            for (int i = 0; i < 400 && servers.Any(z => !z.IsRegistered); ++i)
                Thread.Sleep(25);
            if (servers.Any(z => !z.IsRegistered || z.Zone == null))
                return 1;
            using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new LoadBot(), new NetServiceOptions { MaxSessionCount = bots + 8 });
            long admissionStart = Environment.TickCount64;
            for (int i = 0; i < bots; ++i)
            {
                int group = i % zones;
                using CancellationTokenSource timeout = new CancellationTokenSource(6000);
                LoadBot bot = (LoadBot)svc.ConnectAsync(timeout.Token).GetAwaiter().GetResult();
                bot.ExpectedZone = (uint)(group + 1);
                bot.Tx(new GwLoginReq { CharId = (ulong)(9000 + i) });
                if (!bot.Login.Task.Wait(6000) || !bot.Login.Task.Result)
                    throw new InvalidOperationException($"login failed: bot={i}");
                bot.Tx(new GwEnterZoneReq { ZoneId = bot.ExpectedZone, HeroId = (uint)(i % 4 + 1) });
                if (!bot.Enter.Task.Wait(6000) || !bot.Enter.Task.Result)
                    throw new InvalidOperationException($"enter failed: bot={i}, zone={bot.ExpectedZone}");
                groups[group].Add(bot);
            }
            Console.WriteLine($"requested={bots} admitted={groups.Sum(g => g.Count)} zones={zones} admissionMs={Environment.TickCount64 - admissionStart}");
            ZoneStats[] before = servers.Select(z => z.Zone!.GetStats()).ToArray();
            long[] rx0 = groups.Select(g => g.Sum(b => Interlocked.Read(ref b.Rx))).ToArray();
            long[] bytes0 = groups.Select(g => g.Sum(b => Interlocked.Read(ref b.RxBytes))).ToArray();
            long[] moves = new long[zones];
            int[] peakPending = new int[zones];
            long mem0 = GC.GetTotalAllocatedBytes();
            int gc0 = GC.CollectionCount(0), gc2 = GC.CollectionCount(2);
            Random rnd = new Random(1);
            long start = Environment.TickCount64;
            long end = start + seconds * 1000L;
            bool idle = Environment.GetEnvironmentVariable("IDLE") != null;
            while (Environment.TickCount64 < end)
            {
                for (int i = 0; i < zones; ++i)
                {
                    if (!servers[i].IsRegistered || groups[i].Any(b => !b.IsConnected))
                        throw new InvalidOperationException($"connection lost: zone={i + 1}");
                    if (!idle)
                    {
                        foreach (LoadBot bot in groups[i])
                        {
                            bot.Tx(new ZcMoveReq { PosX = 500, PosY = 500, DestX = 350 + (float)rnd.NextDouble() * 300, DestY = 350 + (float)rnd.NextDouble() * 300 });
                            ++moves[i];
                        }
                    }
                    peakPending[i] = Math.Max(peakPending[i], servers[i].Zone!.GetStats().PendingJobs);
                }
                Thread.Sleep(300);
            }
            ZoneStats[] after = servers.Select(z => z.Zone!.GetStats()).ToArray();
            long elapsed = Math.Max(1, Environment.TickCount64 - start);
            bool healthy = true;
            long totalRx = 0, totalBytes = 0;
            for (int i = 0; i < zones; ++i)
            {
                ZoneStats s0 = before[i], s1 = after[i];
                ulong ticks = s1.TickCount - s0.TickCount;
                ulong[] buckets = s1.TickBuckets!.Select((v, j) => v - s0.TickBuckets![j]).ToArray();
                ulong rejected = s1.RejectedJobs - s0.RejectedJobs;
                ulong failed = s1.FailedJobs - s0.FailedJobs;
                ulong skipped = s1.SkippedTicks - s0.SkippedTicks;
                ulong overrun = s1.OverrunTicks - s0.OverrunTicks;
                long rx = groups[i].Sum(b => Interlocked.Read(ref b.Rx)) - rx0[i];
                long bytes = groups[i].Sum(b => Interlocked.Read(ref b.RxBytes)) - bytes0[i];
                totalRx += rx;
                totalBytes += bytes;
                bool ok = ticks > 0 && rejected == 0 && failed == 0 && skipped == 0 && overrun == 0 && servers[i].IsRegistered && groups[i].All(b => b.IsConnected);
                healthy &= ok;
                Console.WriteLine($"zone={i + 1} admitted={groups[i].Count} ticks={ticks} avgTickUs={(s1.TotalTickUs - s0.TotalTickUs) / Math.Max(1UL, ticks)} p95={BucketPercentile(buckets, 0.95)} p99={BucketPercentile(buckets, 0.99)} buckets={string.Join(",", buckets)}");
                Console.WriteLine($"zone={i + 1} overrun={overrun} skipped={skipped} rejected={rejected} failed={failed} sampledPeakPending={peakPending[i]} pendingEnd={s1.PendingJobs} allocatedBytes={s1.TickAllocatedBytes - s0.TickAllocatedBytes} moveAttempts={moves[i]} rx={rx} rxBytes={bytes} pass={ok}");
            }
            Console.WriteLine($"elapsedMs={elapsed} moveAttempts={moves.Sum()} clientRx={totalRx} clientRxBytes={totalBytes} clientRxPerSec={totalRx * 1000.0 / elapsed:F1} gc0={GC.CollectionCount(0) - gc0} gc2={GC.CollectionCount(2) - gc2} processAllocatedBytes={GC.GetTotalAllocatedBytes() - mem0}");
            Console.WriteLine(healthy ? "PASS: distributed smoke load criteria" : "FAIL: distributed smoke load criteria");
            return healthy ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"load failed: {ex.Message}; admitted={groups.Sum(g => g.Count)}");
            return 1;
        }
        finally
        {
            for (int i = servers.Count - 1; i >= 0; --i)
                servers[i].Dispose();
        }
    }

    // External staging-only load generator. No server processes are started here.
    static int ExternalLoad(string[] args)
    {
        bool authenticated = args[0] == "authenticated-load";
        string[][]? accounts = null;
        Uri? origin = null;
        if (authenticated)
        {
            if (args.Length != 11 || !Uri.TryCreate(args[9], UriKind.Absolute, out origin) || origin.Scheme != "https" || origin.AbsolutePath != "/" || origin.UserInfo.Length != 0 || origin.Query.Length != 0 || origin.Fragment.Length != 0)
                return 2;
            try
            {
                accounts = File.ReadAllLines(args[10]).Select(line => line.Split('\t')).ToArray();
                if (accounts.Any(a => a.Length != 3 || string.IsNullOrWhiteSpace(a[0]) || string.IsNullOrEmpty(a[1]) || !ulong.TryParse(a[2], out ulong id) || id == 0) || accounts.Select(a => a[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count() != accounts.Length || accounts.Select(a => ulong.Parse(a[2])).Distinct().Count() != accounts.Length)
                    return 2;
            }
            catch (Exception) { Console.Error.WriteLine("Invalid staging account manifest"); return 2; }
        }
        if (args.Length != (authenticated ? 11 : 9) || args[8] != "--confirm-staging" || !IPAddress.TryParse(args[1], out IPAddress? ip) || !int.TryParse(args[2], out int port) || port < 1 || port > 65535 || !int.TryParse(args[3], out int bots) || bots < 1 || bots > 10000 || !int.TryParse(args[4], out int seconds) || seconds < 1 || seconds > 3600 || !ulong.TryParse(args[5], out ulong first) || first == 0 || first > ulong.MaxValue - (ulong)bots)
        {
            Console.Error.WriteLine("external-load IP port bots seconds firstCharId zoneIds csvPath --confirm-staging");
            return 2;
        }
        string[] zoneParts = args[6].Split(',');
        uint[] zones = new uint[zoneParts.Length];
        for (int i = 0; i < zones.Length; ++i)
        {
            if (!uint.TryParse(zoneParts[i], out zones[i]) || zones[i] == 0 || zones.Take(i).Contains(zones[i]))
                return 2;
        }
        if (authenticated && accounts!.Length != bots)
            return 2;
        List<LoadBot> clients = new List<LoadBot>();
        try
        {
            using HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10) };
            using StreamWriter csv = new StreamWriter(new FileStream(args[7], FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            csv.WriteLine("elapsed_ms,zone_id,connected,move_attempts,rx_packets,rx_bytes");
            using ClientService svc = new ClientService(new IPEndPoint(ip, port), () => new LoadBot(), new NetServiceOptions { MaxSessionCount = bots + 8 });
            long admissionStart = Environment.TickCount64;
            for (int i = 0; i < bots; ++i)
            {
                using CancellationTokenSource timeout = new CancellationTokenSource(6000);
                LoadBot bot = (LoadBot)svc.ConnectAsync(timeout.Token).GetAwaiter().GetResult();
                clients.Add(bot);
                bot.ExpectedZone = zones[i % zones.Length];
                ulong charId = first + (ulong)i;
                if (authenticated)
                {
                    string[] account = accounts![i];
                    charId = ulong.Parse(account[2]);
                    using HttpResponseMessage response = http.PostAsJsonAsync(new Uri(origin!, "auth/login"), new { Name = account[0], Password = account[1], Token = "", RemoteKey = "" }).GetAwaiter().GetResult();
                    response.EnsureSuccessStatusCode();
                    using JsonDocument doc = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    JsonElement root = doc.RootElement;
                    string? ticket = root.GetProperty("ticket").GetString();
                    ulong accountId = root.GetProperty("accountId").GetUInt64();
                    if (root.GetProperty("result").GetInt32() != 0 || accountId == 0 || ticket == null || ticket.Length != 71 || !ticket.StartsWith("ticket:", StringComparison.Ordinal))
                        throw new InvalidOperationException($"ticket issuance failed: {i}");
                    bot.ExpectedAccount = accountId;
                    bot.Tx(new GwTokenLoginReq { Token = ticket });
                    if (!bot.Auth.Task.Wait(6000) || !bot.Auth.Task.Result)
                        throw new InvalidOperationException($"ticket authentication failed: {i}");
                }
                bot.Tx(new GwLoginReq { CharId = charId });
                if (!bot.Login.Task.Wait(6000) || !bot.Login.Task.Result)
                    throw new InvalidOperationException($"login failed: {i}");
                bot.Tx(new GwEnterZoneReq { ZoneId = bot.ExpectedZone, HeroId = (uint)(i % 4 + 1) });
                if (!bot.Enter.Task.Wait(6000) || !bot.Enter.Task.Result)
                    throw new InvalidOperationException($"enter failed: {i}");
            }
            Console.WriteLine($"admitted={clients.Count} admissionMs={Environment.TickCount64 - admissionStart}");
            LoadBot[][] groups = zones.Select(z => clients.Where(b => b.ExpectedZone == z).ToArray()).ToArray();
            long[] rx0 = groups.Select(g => g.Sum(b => Interlocked.Read(ref b.Rx))).ToArray();
            long[] bytes0 = groups.Select(g => g.Sum(b => Interlocked.Read(ref b.RxBytes))).ToArray();
            long[] moves = new long[zones.Length];
            long start = Environment.TickCount64;
            long nextSample = start + 1000;
            Random random = new Random(1);
            bool idle = Environment.GetEnvironmentVariable("IDLE") != null;
            while (true)
            {
                long now = Environment.TickCount64;
                bool lost = clients.Any(b => !b.IsConnected);
                bool finished = now - start >= seconds * 1000L;
                if (now >= nextSample || finished || lost)
                {
                    for (int i = 0; i < groups.Length; ++i)
                    {
                        long rx = groups[i].Sum(b => Interlocked.Read(ref b.Rx)) - rx0[i];
                        long bytes = groups[i].Sum(b => Interlocked.Read(ref b.RxBytes)) - bytes0[i];
                        csv.WriteLine(FormattableString.Invariant($"{now - start},{zones[i]},{groups[i].Count(b => b.IsConnected)},{moves[i]},{rx},{bytes}"));
                    }
                    csv.Flush();
                    nextSample = now + 1000;
                }
                if (lost)
                    throw new InvalidOperationException("client connection lost");
                if (finished)
                    break;
                if (!idle)
                {
                    for (int i = 0; i < groups.Length; ++i)
                    {
                        foreach (LoadBot bot in groups[i])
                        {
                            bot.Tx(new ZcMoveReq { PosX = 500, PosY = 500, DestX = 350 + (float)random.NextDouble() * 300, DestY = 350 + (float)random.NextDouble() * 300 });
                            ++moves[i];
                        }
                    }
                }
                Thread.Sleep(300);
            }
            Console.WriteLine("PASS: external client connectivity criteria only");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"external-load failed: {(authenticated ? ex.GetType().Name : ex.Message)}");
            return 1;
        }
    }

    static string BucketPercentile(ulong[] buckets, double percentile)
    {
        ulong total = 0;
        foreach (ulong count in buckets)
            total += count;
        if (total == 0)
            return "n/a";
        ulong target = (ulong)Math.Ceiling(total * percentile);
        ulong seen = 0;
        for (int i = 0; i < buckets.Length; ++i)
        {
            seen += buckets[i];
            if (seen >= target)
                return i < Zone.TickBucketEdgesUs.Length ? $"<{Zone.TickBucketEdgesUs[i]}us" : ">=50000us";
        }
        return "n/a";
    }

    public sealed class LoadBot : PacketSession
    {
        public LoadBot() : base(1024) { }
        protected override int MaxRecvPacketSize => ProtocolConst.MaxClientPacketBytes;
        public uint ExpectedZone;
        public ulong ExpectedAccount;
        public readonly TaskCompletionSource<bool> Auth = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<bool> Login = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<bool> Enter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public long Rx, RxBytes;
        protected override void OnDisconnected(CloseReason reason)
        {
            Auth.TrySetResult(false);
            Login.TrySetResult(false);
            Enter.TrySetResult(false);
        }
        protected override void OnRecvPacket(ReadOnlySpan<byte> packet)
        {
            Interlocked.Increment(ref Rx);
            Interlocked.Add(ref RxBytes, packet.Length);
            ushort type = PacketIO.ReadType(packet);
            if (type == AccountPacketType.AuthRes)
                Auth.TrySetResult(GwAuthRes.TryRead(packet, out GwAuthRes auth) && auth.Result == AccountResult.Ok && auth.AccountId == ExpectedAccount);
            else if (type == (ushort)GatewayPacketType.GwLoginRes)
                Login.TrySetResult(GwLoginRes.TryRead(packet, out GwLoginRes login) && login.Success == 1);
            else if (type == (ushort)GatewayPacketType.GwEnterZoneRes)
                Enter.TrySetResult(GwEnterZoneRes.TryRead(packet, out GwEnterZoneRes enter) && enter.Success == 1 && enter.ZoneId == ExpectedZone);
        }
        public void Tx<T>(T p) where T : struct, IPacket
        {
            byte[] b = new byte[T.PacketSize];
            p.Write(b);
            Send(b);
        }
    }

    static ZcDuelNotify? DuelRx(Client c, DuelState want, int timeoutMs = 6000)
    {
        long end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            byte[]? r = c.Take(DuelPacketType.Notify, 200);
            if (r != null && ZcDuelNotify.TryRead(r, out ZcDuelNotify v) && v.State == (byte)want) return v;
        }
        return null;
    }

    static void DuelTx(Client c, DuelAction a, ulong target) => c.Tx(new ZcDuelReq { Action = (byte)a, TargetId = target });


    // ---- 혼돈 시험: 봇이 이동/공격/스킬/결투/존 이동/재접속/쓰레기 패킷을 무작위로 쏟아붓는다. 끝난 뒤 서버 상태에 찌꺼기가 남지 않았는지,
    // 존 작업이 예외로 중단되지 않았는지, 틱이 밀리지 않았는지 본다. 실행: Game.TravelTests.dll chaos [봇수] [초]
    static void DumpCounts(string label, object o)
    {
        for (Type? t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
            foreach (System.Reflection.FieldInfo f in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
            {
                object? v = f.GetValue(o);
                if (v is System.Collections.ICollection c && c.Count != 0) Console.WriteLine($"    {label}.{f.Name} = {c.Count}");
                else if (v != null && v.GetType().Name.StartsWith("ConcurrentDictionary") && v is System.Collections.IEnumerable e)
                { int n = 0; foreach (object _ in e) ++n; if (n != 0) Console.WriteLine($"    {label}.{f.Name} = {n}"); }
            }
    }

    static int Chaos(int bots, int seconds)
    {
        string realData = FindData();
        using GatewayServerMain gw = new GatewayServerMain();
        ZoneServerMain[] zs = new ZoneServerMain[3];
        gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientMaxPacketsPerSec = 0 });
        for (int i = 0; i < 3; ++i)
        {
            zs[i] = new ZoneServerMain();
            zs[i].Start(new ZoneServerOptions { ZoneId = (uint)(i + 1), Capacity = 500, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = (ushort)gw.ZoneEndPoint!.Port, GameDataDir = realData, SpawnX = 500, SpawnY = 500, MetricsIntervalMs = 0, AllowPvp = i == 2 });
        }
        for (int i = 0; i < 400 && !(zs[0].IsRegistered && zs[1].IsRegistered && zs[2].IsRegistered); ++i) Thread.Sleep(25);
        ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Bot(), new NetServiceOptions { MaxSessionCount = bots * 4 });
        long end = Environment.TickCount64 + seconds * 1000L;
        long actions = 0, reconnects = 0;
        Thread[] th = new Thread[bots];
        for (int b = 0; b < bots; ++b)
        {
            int id = b;
            th[b] = new Thread(() =>
            {
                Random rnd = new Random(id * 7919 + 1);
                ulong charId = (ulong)(50000 + id);
                Bot? bot = null; bool inZone = false;
                byte[] junk = new byte[64];
                while (Environment.TickCount64 < end)
                {
                    try
                    {
                        if (bot == null || !bot.IsConnected)
                        {
                            bot = (Bot)svc.ConnectAsync().GetAwaiter().GetResult(); inZone = false; Interlocked.Increment(ref reconnects);
                            bot.Tx(new GwLoginReq { CharId = charId }); Thread.Sleep(30);
                        }
                        Interlocked.Increment(ref actions);
                        int a = rnd.Next(100);
                        ulong other = (ulong)(50000 + rnd.Next(bots));
                        if (!inZone || a < 2) { bot.Tx(new GwEnterZoneReq { ZoneId = (uint)rnd.Next(1, 4), HeroId = (uint)rnd.Next(0, 6) }); inZone = true; }
                        else if (a < 30) bot.Tx(new ZcMoveReq { PosX = 500, PosY = 500, DestX = (float)rnd.NextDouble() * 1000, DestY = (float)rnd.NextDouble() * 1000 });
                        else if (a < 45) bot.Tx(new ZcAttackReq { TargetId = rnd.Next(2) == 0 ? other : (0x8000000000000000UL | (ulong)(uint)rnd.Next(1, 700)) });
                        else if (a < 62) bot.Tx(new ZcSkillReq { SkillId = (uint)rnd.Next(0, 40), TargetId = rnd.Next(2) == 0 ? other : (0x8000000000000000UL | (ulong)(uint)rnd.Next(1, 700)), X = (float)rnd.NextDouble() * 1000, Y = (float)rnd.NextDouble() * 1000 });
                        else if (a < 72) bot.Tx(new ZcDuelReq { Action = (byte)rnd.Next(0, 6), TargetId = other });
                        else if (a < 76) bot.Tx(new ZcPickupReq { EntityId = 0x4000000000000000UL | (ulong)(uint)rnd.Next(1, 100) });
                        else if (a < 80) bot.Tx(new ZcPingReq { Seq = (uint)rnd.Next(), ClientMs = (ulong)rnd.Next() });
                        else if (a < 84) bot.Tx(new GwLeaveZoneReq());
                        else if (a < 87) { bot.Disconnect(CloseReason.Local); bot = null; }
                        else if (a < 93)
                        {
                            // 쓰레기: 올바른 크기 머리말 + 무작위 몸통. 타입은 알려진 요청/알 수 없는 값 섞기
                            int len = rnd.Next(4, 64); rnd.NextBytes(junk);
                            ushort type = rnd.Next(3) == 0 ? (ushort)rnd.Next(2000, 2100) : (ushort)new int[] { 2001, 2003, 2005, 2009, 2013, 2021, 2030 }[rnd.Next(7)];
                            byte[] f = new byte[len]; Array.Copy(junk, f, len); f[0] = (byte)len; f[1] = (byte)(len >> 8); f[2] = (byte)type; f[3] = (byte)(type >> 8);
                            bot.Send(f);
                        }
                        else bot.Tx(new ZcChatReq { Channel = (byte)rnd.Next(0, 5), TargetId = other });
                    }
                    catch (Exception) { bot = null; }
                    Thread.Sleep(rnd.Next(20, 120));
                }
                try { bot?.Disconnect(CloseReason.Local); } catch (Exception) { }
            });
            th[b].Start();
        }
        foreach (Thread t in th) t.Join();
        Thread.Sleep(4000);       // 모든 연결이 끊긴 뒤 서버가 정리할 시간(상태 보관 마감 2초 포함)
        Console.WriteLine($"chaos bots={bots} sec={seconds} actions={actions} connects={reconnects}");
        int bad = 0;
        for (int i = 0; i < 3; ++i)
        {
            ZoneStats st = zs[i].Zone!.GetStats();
            int players = (int)OnZone(zs[i], zz => zz.PlayerCount);
            Console.WriteLine($"  zone {i + 1}: ticks={st.TickCount} avg={st.TotalTickUs / Math.Max(1UL, st.TickCount)}us max={st.MaxTickUs}us overrun={st.OverrunTicks} skipped={st.SkippedTicks} failedJobs={st.FailedJobs} rejectedJobs={st.RejectedJobs} players={players}");
            if (st.FailedJobs != 0 || players != 0) ++bad;
            DumpCounts("zone" + (i + 1), zs[i].Zone!);
        }
        DumpCounts("gateway", gw);
        Console.WriteLine(bad == 0 ? "  invariants OK" : "  INVARIANT VIOLATION");
        svc.Close();
        foreach (ZoneServerMain z in zs) z.Dispose();
        return bad;
    }

    /// <summary>연결은 받지만 등록에 응답하지 않는 Gateway.</summary>
    sealed class SilentSession : Session
    {
        public static int Connected;
        protected override void OnConnected() => Interlocked.Increment(ref Connected);
        protected override int OnRecv(ReadOnlySpan<byte> buffer) => buffer.Length;
    }

    static void SilentGateway()
    {
        ServerService silent = new ServerService(new IPEndPoint(IPAddress.Loopback, 0), () => new SilentSession());
        Check(silent.Start(), "silent gateway starts");
        using ZoneServerMain z = new ZoneServerMain();
        try
        {
            Check(z.Start(new ZoneServerOptions { ZoneId = 9, GatewayIp = "127.0.0.1", GatewayPort = (ushort)silent.LocalEndPoint!.Port, GameDataDir = "", RegisterTimeoutMs = 300, MetricsIntervalMs = 0 }), "zone starts against a silent gateway");
            // 응답이 없으면 제한 시간 뒤에 연결을 끊고 백오프 뒤에 다시 접속한다(2회 이상 접속).
            for (int i = 0; i < 400 && Volatile.Read(ref SilentSession.Connected) < 2; ++i) Thread.Sleep(25);
            Check(Volatile.Read(ref SilentSession.Connected) >= 2, "zone drops the link after the register timeout and reconnects");
            Check(!z.IsRegistered, "zone stays unregistered while the gateway is silent");
        }
        finally
        {
            z.Dispose();
            silent.Close();
        }
    }

    // 같은 존 ID 의 이전 인스턴스가 아직 살아 있는 동안 뜬 인스턴스는 바로 종료하지 않고 재시도하며, 이전 인스턴스가 사라지면 등록된다.
    static void DuplicateZoneRetry()
    {
        using GatewayServerMain gw = new GatewayServerMain();
        Check(gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, HeartbeatIntervalMs = 200 }), "gateway starts (duplicate zone test)");
        ushort port = (ushort)gw.ZoneEndPoint!.Port;
        ZoneServerMain a = new ZoneServerMain();
        using ZoneServerMain b = new ZoneServerMain();
        try
        {
            Check(a.Start(new ZoneServerOptions { ZoneId = 5, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = "", MetricsIntervalMs = 0 }), "zone A starts");
            for (int i = 0; i < 200 && !a.IsRegistered; ++i) Thread.Sleep(25);
            Check(a.IsRegistered, "zone A registered");

            Check(b.Start(new ZoneServerOptions { ZoneId = 5, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = "", MetricsIntervalMs = 0, DuplicateRetryMs = 30000 }), "zone B (same id) starts");
            Thread.Sleep(2500);
            Check(!b.IsRegistered && !b.IsRegisterRejected, "zone B keeps retrying while A holds the id");

            a.Dispose();
            for (int i = 0; i < 400 && !b.IsRegistered; ++i) Thread.Sleep(25);
            Check(b.IsRegistered && !b.IsRegisterRejected, "zone B registers after A is gone");
        }
        finally
        {
            a.Dispose();
        }

        // 재시도 시간이 0 이면 예전처럼 바로 거부로 끝난다.
        using ZoneServerMain c = new ZoneServerMain();
        using ZoneServerMain d = new ZoneServerMain();
        Check(c.Start(new ZoneServerOptions { ZoneId = 6, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = "", MetricsIntervalMs = 0 }), "zone C starts");
        for (int i = 0; i < 200 && !c.IsRegistered; ++i) Thread.Sleep(25);
        Check(d.Start(new ZoneServerOptions { ZoneId = 6, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = "", MetricsIntervalMs = 0, DuplicateRetryMs = 0 }), "zone D (same id, no retry) starts");
        for (int i = 0; i < 200 && !d.IsRegisterRejected; ++i) Thread.Sleep(25);
        Check(d.IsRegisterRejected, "with DuplicateRetryMs=0 the duplicate is rejected at once");
    }

    // 0 번 존(시험장): 존 서버가 0 번으로 등록하고, 클라이언트가 0 번 입장을 요청하면 0 번으로 답이 오고, 존 1 과 0 을 오갈 수 있다.
    static void TestZoneZero()
    {
        string data = FindData();
        using GatewayServerMain gw = new GatewayServerMain();
        using ZoneServerMain z0 = new ZoneServerMain();
        using ZoneServerMain z1 = new ZoneServerMain();
        gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientMaxPacketsPerSec = 0 });
        ushort port = (ushort)gw.ZoneEndPoint!.Port;
        Check(z0.Start(new ZoneServerOptions { ZoneId = 0, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = data, MetricsIntervalMs = 0 }), "zone 0 starts");
        Check(z1.Start(new ZoneServerOptions { ZoneId = 1, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = data, MetricsIntervalMs = 0 }), "zone 1 starts");
        for (int i = 0; i < 200 && !(z0.IsRegistered && z1.IsRegistered); ++i) Thread.Sleep(25);
        Check(z0.IsRegistered, "zone 0 registers with the gateway");
        using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 4 });
        Client c = Connect(svc);
        Check(Login(c, 777001), "login (zone 0 test)");
        GwEnterZoneRes? r = Enter(c, 0, 1);
        Check(r != null && r.Value.Success == 1 && r.Value.ZoneId == 0, "enter zone 0 succeeds and the answer says zone 0");
        Check(OnZone(z0, zz => zz.PlayerCount) == 1, "the player is on the zone 0 server");
        int kinds = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "Monster.json"))).RootElement.GetProperty("Monster").GetArrayLength();
        int bosses = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "Boss.json"))).RootElement.GetProperty("Boss").GetArrayLength();
        Check(OnZone(z0, zz => zz.MonsterCount) == (kinds - bosses) * 3 + bosses, "zone 0 spawns every regular monster x3 and every boss x1 from ZoneRule alone");
        c.Tx(new GwLeaveZoneReq());
        c.Take((ushort)GatewayPacketType.GwLeaveZoneRes);
        GwEnterZoneRes? r1 = Enter(c, 1, 1);
        Check(r1 != null && r1.Value.Success == 1 && r1.Value.ZoneId == 1, "then zone 1 still works");
        Check(OnZone(z0, zz => zz.PlayerCount) == 0 && OnZone(z1, zz => zz.PlayerCount) == 1, "players moved from zone 0 to zone 1");
    }

    // 시험장 지형 치트: 존 0 만 ZcTerrainReq 를 받아 장애물 맵을 바꾸고(존 전원에게 ZcTerrainNotify), 새 장애물 안에 있던 엔티티는 밖으로 옮긴다.
    // 다른 존은 요청을 무시한다. 바뀐 뒤 들어온 플레이어는 입장 때 현재 지형을 받는다.
    static void TestTerrainCheat()
    {
        string data = FindData();
        using GatewayServerMain gw = new GatewayServerMain();
        using ZoneServerMain z0 = new ZoneServerMain();
        using ZoneServerMain z1 = new ZoneServerMain();
        gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, ClientMaxPacketsPerSec = 0 });
        ushort port = (ushort)gw.ZoneEndPoint!.Port;
        Check(z0.Start(new ZoneServerOptions { ZoneId = 0, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = data, MetricsIntervalMs = 0 }), "terrain: zone 0 starts");
        Check(z1.Start(new ZoneServerOptions { ZoneId = 1, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = port, GameDataDir = data, MetricsIntervalMs = 0 }), "terrain: zone 1 starts");
        for (int i = 0; i < 200 && !(z0.IsRegistered && z1.IsRegistered); ++i) Thread.Sleep(25);
        using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 8 });

        Check(GameDataLoader.LoadBlockMap(data, 1, 0, 0, 1000, 1000, out BlockMap? map1) && map1 != null, "terrain: map 1 loads");
        Check(GameDataLoader.LoadBlockMap(data, 5, 0, 0, 1000, 1000, out BlockMap? map5) && map5 != null, "terrain: map 5 loads");
        Vec2 inside5 = new Vec2 { X = 796.4f, Y = 525.8f };                 // 지형 5 의 첫 장애물 안(지형 1 에서는 비어 있어야 한다)
        Check(map5!.IsBlocked(inside5) && !map1!.IsBlocked(inside5), "terrain: the probe point is blocked only in terrain 5");

        Client a = Connect(svc);
        Check(Login(a, 777101) && Enter(a, 0, 1)?.Success == 1, "terrain: client A enters zone 0");
        int blocked0 = OnZone(z0, zz => zz.BlockMap!.BlockedCellCount);
        Check(blocked0 == map1!.BlockedCellCount, "terrain: zone 0 starts with the ZoneRule terrain (1)");
        Check(OnZone(z0, zz => zz.Teleport(777101UL, inside5)), "terrain: A is placed where terrain 5 has an obstacle");

        a.Tx(new ZcTerrainReq { Terrain = 5 });
        byte[]? n = a.Take(TerrainPacketType.Notify);
        Check(n != null && ZcTerrainNotify.TryRead(n, out ZcTerrainNotify tn) && tn.Terrain == 5, "terrain: the zone answers with ZcTerrainNotify(5)");
        Check(OnZone(z0, zz => zz.BlockMap!.BlockedCellCount) == map5.BlockedCellCount, "terrain: zone 0 now uses the terrain 5 obstacles");
        Vec2 pos = OnZone(z0, zz => zz.FindEntity(777101UL)!.Pos);
        Check(!map5.IsBlocked(pos) && Vec2.DistanceSq(pos, inside5) < 80.0f * 80.0f, "terrain: A was moved out of the new obstacle");
        byte[]? fix = a.Take((ushort)ZonePacketType.ZcCorrectPosNotify, 2000);
        Check(fix != null, "terrain: A got a position correction");

        Client b = Connect(svc);
        Check(Login(b, 777102) && Enter(b, 0, 1)?.Success == 1, "terrain: client B enters zone 0 later");
        byte[]? nb = b.Take(TerrainPacketType.Notify, 3000);
        Check(nb != null && ZcTerrainNotify.TryRead(nb, out ZcTerrainNotify tb) && tb.Terrain == 5, "terrain: a late entrant is told the current terrain");

        a.Tx(new ZcTerrainReq { Terrain = 3 });                              // 쿨다운(500ms) 안의 연타는 무시한다
        Thread.Sleep(700);
        a.Tx(new ZcTerrainReq { Terrain = 3 });
        Check(a.Take(TerrainPacketType.Notify, 3000) != null && b.Take(TerrainPacketType.Notify, 3000) != null, "terrain: a change reaches everyone in the zone");

        a.Tx(new ZcTerrainReq { Terrain = 99 });
        Thread.Sleep(700);
        Check(OnZone(z0, zz => zz.BlockMap != null), "terrain: an unknown terrain keeps the current map");

        Client c = Connect(svc);
        Check(Login(c, 777103) && Enter(c, 1, 1)?.Success == 1, "terrain: client C enters zone 1");
        c.Tx(new ZcTerrainReq { Terrain = 4 });
        Check(c.Take(TerrainPacketType.Notify, 1000) == null, "terrain: other zones ignore the cheat");
    }

    // 저장 실패를 흉내 내는 저장소: FailAll 이면 모두, PoisonId 는 항상 실패한다.
    sealed class FlakyStore : Game.Persistence.IPlayerStore
    {
        public readonly Game.Persistence.InMemoryPlayerStore Inner = new Game.Persistence.InMemoryPlayerStore();
        public volatile bool FailAll;
        public volatile bool CircuitOpen;     // 서킷 브레이커가 열려 접속하지 않고 거절하는 상태
        public int OpenRejects;
        public int FailNext;                 // 앞으로 이 횟수만큼의 저장 호출을 실패시킨다
        public ulong PoisonId;
        public int SaveCalls;
        public Task<PlayerState?> LoadAsync(ulong id, CancellationToken ct) => FailAll ? Task.FromException<PlayerState?>(new InvalidOperationException("db down")) : Inner.LoadAsync(id, ct);
        public Task SaveAsync(PlayerState s, CancellationToken ct)
        {
            Interlocked.Increment(ref SaveCalls);
            if (CircuitOpen) { Interlocked.Increment(ref OpenRejects); return Task.FromException(new Core.Util.CircuitOpenException()); }
            if (FailAll || s.CharId == PoisonId || Interlocked.Decrement(ref FailNext) >= 0) return Task.FromException(new InvalidOperationException("db error"));
            return Inner.SaveAsync(s, ct);
        }
        public Task SaveBatchAsync(IReadOnlyList<PlayerState> states, CancellationToken ct)
        {
            Interlocked.Increment(ref SaveCalls);
            if (CircuitOpen) { Interlocked.Increment(ref OpenRejects); return Task.FromException(new Core.Util.CircuitOpenException()); }
            if (FailAll || states.Any(x => x.CharId == PoisonId) || Interlocked.Decrement(ref FailNext) >= 0) return Task.FromException(new InvalidOperationException("db error"));
            return Inner.SaveBatchAsync(states, ct);
        }
    }

    /// <summary>1번 영웅의 기본 체력(Hero.json). 레벨 1 능력치다.</summary>
    static int HeroBaseHp(string data)
    {
        foreach (var r in System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "Hero.json"))).RootElement.GetProperty("Hero").EnumerateArray())
            if (r.GetProperty("Id").GetUInt32() == 1) return r.GetProperty("MaxHp").GetInt32();
        throw new Exception("hero 1 not found");
    }

    static PlayerState PS(ulong id, int hp) { PlayerState p = new PlayerState { CharId = id, HeroId = 1, HasVitals = true, Hp = hp, Mp = 1 }; p.Items.Add(new KeyValuePair<uint, uint>(1001, 3)); return p; }

    static bool WaitFor(Func<bool> f, int ms = 5000) { long end = Environment.TickCount64 + ms; while (Environment.TickCount64 < end) { if (f()) return true; Thread.Sleep(10); } return f(); }

    // 경험치/레벨: 표 검사, 저장된 레벨 복원, 처치 경험치, 레벨 업(능력치 재계산 + 완전 회복), 퇴장 시 저장.
    // 존 입장 최소 레벨(ZoneRule.MinLevel): Gateway가 보관/저장된 레벨로 먼저 거르고(복원 패킷도 보내지 않는다), 존 서버도 한 번 더 거른다.
    static void TestEntryLevel()
    {
        string data = FindData();
        Game.Persistence.InMemoryPlayerStore store = new Game.Persistence.InMemoryPlayerStore();
        const ulong Low = 880601, High = 880602;
        PlayerState lo = PS(Low, 100); lo.Level = 4; lo.Items.Clear();
        PlayerState hi = PS(High, 100); hi.Level = 5; hi.Items.Clear();
        store.SaveAsync(lo, CancellationToken.None).GetAwaiter().GetResult();
        store.SaveAsync(hi, CancellationToken.None).GetAwaiter().GetResult();

        // 1) Gateway가 GameDataDir로 규칙을 읽는 경우
        using (GatewayServerMain gw = new GatewayServerMain())
        using (ZoneServerMain z2 = new ZoneServerMain())
        {
            Check(gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, PlayerStore = store, SaveFlushIntervalMs = 50, GameDataDir = data }), "entry level: gateway starts");
            Check(z2.Start(new ZoneServerOptions { ZoneId = 2, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = (ushort)gw.ZoneEndPoint!.Port, GameDataDir = data, MetricsIntervalMs = 0 }), "entry level: zone 2 starts");
            for (int i = 0; i < 200 && !z2.IsRegistered; ++i) Thread.Sleep(25);
            using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 4 });
            Client a = Connect(svc);
            Check(Login(a, Low), "entry level: login (low)");
            GwEnterZoneRes? r = Enter(a, 2, 1);
            Check(r != null && r.Value.Success == 0 && r.Value.Reason == (byte)GatewayResult.LevelTooLow, "level 4 is refused by the gateway for zone 2 (min 5)");
            Check(OnZone(z2, zz => zz.PlayerCount) == 0, "the refused player never reached the zone");
            r = Enter(a, 2, 1);
            Check(r != null && r.Value.Reason == (byte)GatewayResult.LevelTooLow, "asking again is refused again (no stuck zone claim)");
            Client b = Connect(svc);
            Check(Login(b, High), "entry level: login (high)");
            r = Enter(b, 2, 1);
            Check(r != null && r.Value.Success == 1, "level 5 enters zone 2");
        }

        // 2) Gateway가 규칙을 모르는 경우(GameDataDir 없음): 존 서버가 거르고, 받아 둔 상태는 Gateway로 돌아온다
        using (GatewayServerMain gw = new GatewayServerMain())
        using (ZoneServerMain z3 = new ZoneServerMain())
        {
            Check(gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, PlayerStore = store, SaveFlushIntervalMs = 50, GameDataDir = "" }), "entry level: gateway without rules starts");
            Check(z3.Start(new ZoneServerOptions { ZoneId = 3, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = (ushort)gw.ZoneEndPoint!.Port, GameDataDir = data, MetricsIntervalMs = 0 }), "entry level: zone 3 starts");
            for (int i = 0; i < 200 && !z3.IsRegistered; ++i) Thread.Sleep(25);
            using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 4 });
            Client a = Connect(svc);
            Check(Login(a, High), "entry level: login (level 5)");
            GwEnterZoneRes? r = Enter(a, 3, 1);
            Check(r != null && r.Value.Success == 0 && r.Value.Reason == (byte)GatewayResult.LevelTooLow, "level 5 is refused by zone 3 (min 10) even without gateway rules");
            Check(OnZone(z3, zz => zz.PlayerCount) == 0, "nobody is in zone 3");
        }
    }

    static void TestLevel()
    {
        string data = FindData();
        LevelData bad = new LevelData();
        Check(!bad.Validate(out _), "an empty level table is invalid");
        Check(!bad.AddLevel(new LevelData.Row { Level = 2, ExpToNext = 10, StatPercent = 100 }), "levels must start at 1");
        bad.AddLevel(new LevelData.Row { Level = 1, ExpToNext = 10, StatPercent = 110 });
        Check(!bad.Validate(out _), "level 1 must have statPercent 100");

        LevelData lv = new LevelData();
        lv.AddLevel(new LevelData.Row { Level = 1, ExpToNext = 10, StatPercent = 100 });
        lv.AddLevel(new LevelData.Row { Level = 2, ExpToNext = 20, StatPercent = 150 });
        lv.AddLevel(new LevelData.Row { Level = 3, ExpToNext = 0, StatPercent = 200 });
        Check(lv.Validate(out _) && lv.MaxLevel == 3, "a consecutive table validates");
        CombatStats cs = CombatStats.Default; cs.MaxHp = 1000; cs.Attack = 10; cs.AttackRange = 2.5f; cs.AttackIntervalMs = 800;
        CombatStats sc = lv.Scale(cs, 2);
        Check(sc.MaxHp == 1500 && sc.Attack == 15 && sc.AttackRange == 2.5f && sc.AttackIntervalMs == 800, "scale multiplies hp/attack only");
        Check(lv.Scale(cs, 99).MaxHp == 2000 && lv.ClampLevel(0) == 1, "out-of-range levels are clamped");

        PlayerState w = PS(1, 10); w.Level = 7; w.Exp = 123456;
        Span<byte> buf = stackalloc byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = w }.Write(buf);
        Check(ZoneStateSave.TryRead(buf, out ZoneStateSave back) && back.State.Level == 7 && back.State.Exp == 123456 && back.State.Items.Count == 1 && back.State.Items[0].Value == 3, "level/exp survive the wire format");

        ZcExpNotify en = new ZcExpNotify { Level = 5, Flags = ZcExpNotify.FlagLevelUp, Exp = 9, ExpToNext = 99, Gained = 4 };
        Span<byte> eb = stackalloc byte[ZcExpNotify.Size];
        en.Write(eb);
        Span<byte> cb = stackalloc byte[ZcCurrencyNotify.Size];
        new ZcCurrencyNotify { CurrencyId = 1, Amount = 77, Gained = 5 }.Write(cb);
        Check(ZcCurrencyNotify.TryRead(cb, out ZcCurrencyNotify c2) && c2.CurrencyId == 1 && c2.Amount == 77 && c2.Gained == 5, "ZcCurrencyNotify round trip");
        PlayerState ws = PS(2, 10); ws.Wallet.Add(new KeyValuePair<uint, uint>(1, 123456)); ws.Wallet.Add(new KeyValuePair<uint, uint>(2, 9));
        Span<byte> wb = stackalloc byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = ws }.Write(wb);
        Check(ZoneStateSave.TryRead(wb, out ZoneStateSave wback) && wback.State.Wallet.Count == 2 && wback.State.Wallet[0].Value == 123456 && wback.State.Wallet[1].Key == 2 && wback.State.Items.Count == 1, "wallet survives the wire format");
        CurrencyData cd = new CurrencyData();
        cd.AddCurrency(new CurrencyData.Currency { Id = 1, Name = "gold", MaxAmount = 100 });
        cd.AddReward(new CurrencyData.Reward { MonsterId = 1, CurrencyId = 1, MinAmount = 5, MaxAmount = 50, ChancePermille = 500 });
        Check(cd.Validate(out _), "a valid currency table validates");
        cd.AddReward(new CurrencyData.Reward { MonsterId = 2, CurrencyId = 1, MinAmount = 5, MaxAmount = 500, ChancePermille = 500 });
        Check(!cd.Validate(out _), "a reward above the currency cap is invalid");
        CurrencyData cd2 = new CurrencyData();
        cd2.AddCurrency(new CurrencyData.Currency { Id = 1, Name = "gold", MaxAmount = 100 });
        cd2.AddReward(new CurrencyData.Reward { MonsterId = 1, CurrencyId = 9, MinAmount = 1, MaxAmount = 2, ChancePermille = 1000 });
        Check(!cd2.Validate(out _), "a reward of an unknown currency is invalid");
        CurrencyData cd3 = new CurrencyData();
        cd3.AddCurrency(new CurrencyData.Currency { Id = 2, Name = "blue", MaxAmount = 100, Paid = true });
        Check(cd3.IsPaid(2) && !cd3.IsPaid(1) && cd3.Validate(out _), "a paid currency is flagged and validates without rewards");
        cd3.AddReward(new CurrencyData.Reward { MonsterId = 1, CurrencyId = 2, MinAmount = 1, MaxAmount = 2, ChancePermille = 1000 });
        Check(!cd3.Validate(out _), "a paid currency cannot be a monster reward");
        Check(ZcExpNotify.TryRead(eb, out ZcExpNotify e2) && e2.Level == 5 && e2.Exp == 9 && e2.ExpToNext == 99 && e2.Gained == 4 && e2.Flags == ZcExpNotify.FlagLevelUp, "ZcExpNotify round trip");

        var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "Level.json"))).RootElement.GetProperty("Level");
        uint need3 = doc[2].GetProperty("ExpToNext").GetUInt32(), pct4 = doc[3].GetProperty("StatPercent").GetUInt32();
        uint slimeExp = 0;
        foreach (var r in System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "MonsterExp.json"))).RootElement.GetProperty("MonsterExp").EnumerateArray())
            if (r.GetProperty("MonsterId").GetUInt32() == 1) slimeExp = r.GetProperty("Exp").GetUInt32();
        Check(slimeExp > 0, "slime has an exp value");

        // 골드 확률이 1000분율이라 시험은 항상 주도록 확률만 1000으로 바꾼 사본을 쓴다.
        string cdata = Path.Combine(Path.GetTempPath(), "travel_tests_currency_" + Environment.ProcessId);
        Directory.CreateDirectory(cdata);
        foreach (string f in Directory.GetFiles(data, "*.json")) File.Copy(f, Path.Combine(cdata, Path.GetFileName(f)), true);
        File.WriteAllText(Path.Combine(cdata, "MonsterCurrency.json"), System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Path.Combine(data, "MonsterCurrency.json")), "\"ChancePermille\": \\d+", "\"ChancePermille\": 1000"));
        uint goldMin = 0, goldMax = 0;
        foreach (var r in System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "MonsterCurrency.json"))).RootElement.GetProperty("MonsterCurrency").EnumerateArray())
            if (r.GetProperty("MonsterId").GetUInt32() == 1) { goldMin = r.GetProperty("MinAmount").GetUInt32(); goldMax = r.GetProperty("MaxAmount").GetUInt32(); }
        Check(goldMax >= goldMin && goldMin > 0, "slime has a gold range");

        Game.Persistence.InMemoryPlayerStore store = new Game.Persistence.InMemoryPlayerStore();
        const ulong Id = 880101;
        PlayerState seed = PS(Id, 50); seed.Wallet.Add(new KeyValuePair<uint, uint>(1, 1000)); seed.Level = 3; seed.Exp = need3 - 1;      // 레벨 3에서 한 마리만 잡아도 레벨 업
        store.SaveAsync(seed, CancellationToken.None).GetAwaiter().GetResult();

        using (GatewayServerMain gw = new GatewayServerMain())
        using (ZoneServerMain z1 = new ZoneServerMain())
        {
            Check(gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, PlayerStore = store, SaveFlushIntervalMs = 50 }), "level: gateway starts");
            Check(z1.Start(new ZoneServerOptions { ZoneId = 1, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = (ushort)gw.ZoneEndPoint!.Port, GameDataDir = cdata }), "level: zone starts");
            for (int i = 0; i < 200 && !z1.IsRegistered; ++i) Thread.Sleep(25);
            using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 4 });

            Client c = Connect(svc);
            Check(Login(c, Id), "level: login");
            GwEnterZoneRes? r = Enter(c, 1, 1);
            Check(r != null && r.Value.Success == 1, "level: enter");
            int baseHp = HeroBaseHp(data);
            Check(OnZone(z1, zz => (int)((ZonePlayer)zz.FindEntityBase(Id)!).Level) == 3, "the saved level is restored");
            Check(OnZone(z1, zz => zz.FindEntityBase(Id)!.CombatStats.MaxHp) == baseHp * (int)doc[2].GetProperty("StatPercent").GetUInt32() / 100, "max hp follows the level");

            Check(OnZone(z1, zz => (long)((ZonePlayer)zz.FindEntityBase(Id)!).Wallet.GetValueOrDefault(1u)) == 1000, "the saved gold is restored");

            OnZone(z1, zz =>
            {
                Monster? slime = null;
                zz.ForEachInRadius(new Vec2(500, 500), 5000f, e => { if (slime == null && e is Monster m && m.Template.Id == 1 && !m.IsBoss) slime = m; });
                zz.DealDamage(slime!, zz.FindEntityBase(Id), 1_000_000);
                return 0;
            });
            Check(OnZone(z1, zz => (int)((ZonePlayer)zz.FindEntityBase(Id)!).Level) == 4, "a kill that completes the bar raises the level");
            Check(OnZone(z1, zz => (long)((ZonePlayer)zz.FindEntityBase(Id)!).Exp) == slimeExp - 1, "surplus exp carries over to the new level");
            Check(OnZone(z1, zz => zz.FindEntityBase(Id)!.CombatStats.MaxHp) == baseHp * (int)pct4 / 100, "level up recomputes max hp");
            Check(OnZone(z1, zz => zz.FindEntityBase(Id)!.Hp == zz.FindEntityBase(Id)!.CombatStats.MaxHp), "level up refills hp");

            uint gold = OnZone(z1, zz => ((ZonePlayer)zz.FindEntityBase(Id)!).Wallet.GetValueOrDefault(1u));
            Check(gold >= 1000 + goldMin && gold <= 1000 + goldMax, "a kill pays gold from the monster's range");

            c.Tx(new GwLeaveZoneReq());
            Check(WaitFor(() => { PlayerState? p = store.Peek(Id); return p != null && p.Wallet.Count == 1 && p.Wallet[0].Value == gold; }), "gold is saved on leave");
            Check(WaitFor(() => { PlayerState? p = store.Peek(Id); return p != null && p.Level == 4 && p.Exp == slimeExp - 1; }), "level and exp are saved on leave");
        }
    }

    // 소모품(물약): 정의 없는/없는 아이템/재사용 대기/효과 없음은 거부되고 수량을 건드리지 않는다. 성공하면 수량이 줄고 체력/MP가 회복되며, 상급 물약은 방어 버프를 건다. 수량은 저장된다.
    static void TestPotions()
    {
        Span<byte> pb = stackalloc byte[ZcItemUseResNotify.Size];
        new ZcItemUseResNotify { Result = (byte)ItemUseResult.Cooldown, ItemId = 1003, Remaining = 4, CooldownGroup = 1, CooldownMs = 750 }.Write(pb);
        Check(ZcItemUseResNotify.TryRead(pb, out ZcItemUseResNotify pn) && pn.Result == (byte)ItemUseResult.Cooldown && pn.ItemId == 1003 && pn.Remaining == 4 && pn.CooldownGroup == 1 && pn.CooldownMs == 750, "ZcItemUseResNotify round trip");
        Span<byte> ib = stackalloc byte[ZcInventoryNotify.Size];
        new ZcInventoryNotify { Count = 2, ItemIds = new uint[] { 1001, 1002 }, Counts = new uint[] { 3, 9 } }.Write(ib);
        Check(ZcInventoryNotify.TryRead(ib, out ZcInventoryNotify inv) && inv.Count == 2 && inv.ItemIds[1] == 1002 && inv.Counts[0] == 3, "ZcInventoryNotify round trip");

        string data = FindData();
        ConsumableData cdBad = new ConsumableData();
        cdBad.Add(new ConsumableTemplate { ItemId = 5, Name = "none" });
        Check(!cdBad.Validate(null, out _), "a consumable without any effect is invalid");
        ConsumableData cdGrp = new ConsumableData();
        cdGrp.Add(new ConsumableTemplate { ItemId = 1, HpHeal = 1, CooldownMs = 1000, CooldownGroup = 1 });
        cdGrp.Add(new ConsumableTemplate { ItemId = 2, HpHeal = 1, CooldownMs = 2000, CooldownGroup = 1 });
        Check(!cdGrp.Validate(null, out _), "one cooldown group cannot have two different cooldowns");
        Check(!new ConsumableData().Add(new ConsumableTemplate { ItemId = 0, HpHeal = 1 }), "item id 0 is refused");
        ConsumableData cdHot = new ConsumableData();
        cdHot.Add(new ConsumableTemplate { ItemId = 3, Name = "hot only", HotStatusId = 9 });
        Check(cdHot.Validate(null, out _), "a consumable with only a heal-over-time status is valid");
        Inventory bag = new Inventory();
        bag.TryAdd(7, 2, out _);
        Check(!bag.TryRemove(7, 3, out _) && bag.GetCount(7) == 2 && bag.TryRemove(7, 2, out uint left) && left == 0 && bag.SlotCount == 0, "removing frees the slot only at zero and refuses to go below zero");

        Game.Persistence.InMemoryPlayerStore store = new Game.Persistence.InMemoryPlayerStore();
        const ulong Id = 880401;
        PlayerState seed = PS(Id, 50);
        seed.Items.Clear();
        seed.Items.Add(new KeyValuePair<uint, uint>(1001, 3)); seed.Items.Add(new KeyValuePair<uint, uint>(1002, 1)); seed.Items.Add(new KeyValuePair<uint, uint>(1003, 1)); seed.Items.Add(new KeyValuePair<uint, uint>(1004, 2));
        seed.Hp = HeroBaseHp(data); seed.Mp = 50;       // 체력은 가득, MP는 많이 쓴 상태로 입장한다
        store.SaveAsync(seed, CancellationToken.None).GetAwaiter().GetResult();

        using (GatewayServerMain gw = new GatewayServerMain())
        using (ZoneServerMain z1 = new ZoneServerMain())
        {
            Check(gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, PlayerStore = store, SaveFlushIntervalMs = 50 }), "potions: gateway start");
            Check(z1.Start(new ZoneServerOptions { ZoneId = 1, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = (ushort)gw.ZoneEndPoint!.Port, GameDataDir = data }), "potions: zone start");
            for (int i = 0; i < 200 && !z1.IsRegistered; ++i) Thread.Sleep(25);
            using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 4 });
            Client c = Connect(svc);
            Check(Login(c, Id), "potions: login");
            GwEnterZoneRes? r = Enter(c, 1, 1);
            Check(r != null && r.Value.Success == 1, "potions: enter");

            byte[]? invRaw = c.Take(ItemPacketType.Inventory);
            Check(invRaw != null && ZcInventoryNotify.TryRead(invRaw, out ZcInventoryNotify invn) && invn.Count == 4, "the bag is sent on enter");

            ZcItemUseResNotify Use(uint itemId)
            {
                c.Tx(new ZcItemUseReq { ItemId = itemId });
                byte[]? raw = c.Take(ItemPacketType.UseRes);
                Check(raw != null && ZcItemUseResNotify.TryRead(raw, out _), "a use request is always answered");
                ZcItemUseResNotify.TryRead(raw!, out ZcItemUseResNotify res);
                return res;
            }
            int Hp() => OnZone(z1, zz => zz.FindEntityBase(Id)!.Hp);
            int Mp() => OnZone(z1, zz => ((ZonePlayer)zz.FindEntityBase(Id)!).Mp);
            int Def() => OnZone(z1, zz => zz.FindEntityBase(Id)!.Defense);
            uint Count(uint id) => OnZone(z1, zz => ((ZonePlayer)zz.FindEntityBase(Id)!).Inventory.GetCount(id));

            Check(Use(1001).Result == (byte)ItemUseResult.NoEffect && Count(1001) == 3, "a potion at full hp is refused and not spent");
            Check(Use(1004).Result == (byte)ItemUseResult.NotUsable && Count(1004) == 2, "an item without a consumable definition is refused");
            Check(Use(9999).Result == (byte)ItemUseResult.NotUsable, "an unknown item id is refused");

            // MP 물약은 체력 물약과 다른 대기 그룹이다.
            int mp0 = Mp();
            Check(mp0 < 250, "the player entered with spent mp");
            ZcItemUseResNotify mpRes = Use(1002);
            Check(mpRes.Result == (byte)ItemUseResult.Ok && mpRes.CooldownGroup == 2 && Mp() >= Math.Min(300, mp0 + 200) && Count(1002) == 0, "a mana potion restores mp");

            int max = OnZone(z1, zz => zz.FindEntityBase(Id)!.CombatStats.MaxHp);
            OnZone(z1, zz => { zz.DealDamage(zz.FindEntityBase(Id)!, null, max * 6 / 10); return 0; });
            int before = Hp();
            Check(before < max - max / 3, "the player is hurt");
            ZcItemUseResNotify ok = Use(1001);
            Check(ok.Result == (byte)ItemUseResult.Ok && ok.Remaining == 2 && ok.CooldownMs == 1000 && ok.CooldownGroup == 1, "a hp potion is used: count drops and the cooldown is reported");
            Check(Hp() >= before + 100 && Count(1001) == 2, "hp is restored by the potion's amount");

            ZcItemUseResNotify cd = Use(1001);
            Check(cd.Result == (byte)ItemUseResult.Cooldown && cd.CooldownMs > 0 && cd.CooldownMs <= 1000 && Count(1001) == 2, "using it again during the cooldown is refused and not spent");
            Check(Use(1003).Result == (byte)ItemUseResult.Cooldown && Count(1003) == 1, "hp potions share one cooldown");

            int def0 = Def();
            Thread.Sleep(1100);
            int before2 = Hp();
            ZcItemUseResNotify adv = Use(1003);
            Check(adv.Result == (byte)ItemUseResult.Ok && adv.Remaining == 0, "the advanced potion is used after the cooldown");
            Check(Hp() >= Math.Min(max, before2 + 1200) && Def() > def0, "it restores hp and raises defense");
            Check(Count(1003) == 0 && OnZone(z1, zz => ((ZonePlayer)zz.FindEntityBase(Id)!).Inventory.SlotCount) == 2, "a used-up item frees its slot");
            Check(Use(1003).Result == (byte)ItemUseResult.NotOwned, "an item that ran out cannot be used");

            c.Tx(new GwLeaveZoneReq());
            Check(WaitFor(() =>
            {
                PlayerState? p = store.Peek(Id);
                if (p == null) return false;
                Dictionary<uint, uint> d = new Dictionary<uint, uint>();
                foreach (var kv in p.Items) d[kv.Key] = kv.Value;
                return d.Count == 2 && d[1001] == 2 && d[1004] == 2;
            }), "the remaining items are saved on leave");
        }
    }

    // 스킬 개방/구매/장착: 무료 스킬은 레벨이 되면 고정 칸(1~6)으로 자동 지급되고, 상점 스킬은 레벨/재화를 검사해 사서 레벨로 열린 칸 7·8 에 끼운다. 상태는 저장된다.
    static void TestSkillBook()
    {
        // 와이어 왕복: 보유 스킬과 장착 칸이 상태 저장 패킷을 거쳐도 그대로다.
        PlayerState ws = PS(2, 10); ws.Skills.Add(new KeyValuePair<uint, byte>(60, 7)); ws.Skills.Add(new KeyValuePair<uint, byte>(2, 2));
        Span<byte> wb = stackalloc byte[ZoneStateSave.PacketSize];
        new ZoneStateSave { State = ws }.Write(wb);
        Check(ZoneStateSave.TryRead(wb, out ZoneStateSave back) && back.State.Skills.Count == 2 && back.State.Skills[0].Key == 60 && back.State.Skills[0].Value == 7 && back.State.Skills[1].Value == 2, "skills survive the state wire");
        Check(Game.Persistence.PlayerStateCopy.Clone(ws).Skills.Count == 2, "clone keeps skills");
        Span<byte> bk = stackalloc byte[ZcSkillBookNotify.Size];
        new ZcSkillBookNotify { Count = 2, SkillIds = new ushort[] { 3, 9 }, Slots = new byte[] { 1, 0 }, ShopSlot7Level = 25, ShopSlot8Level = 35 }.Write(bk);
        Check(ZcSkillBookNotify.TryRead(bk, out ZcSkillBookNotify bn) && bn.Count == 2 && bn.SkillIds[1] == 9 && bn.Slots[0] == 1 && bn.ShopSlot7Level == 25 && bn.ShopSlot8Level == 35, "ZcSkillBookNotify round trip");

        string data = FindData();
        uint price60 = 0, level61 = 0;
        foreach (var r in System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "HeroSkill.json"))).RootElement.GetProperty("HeroSkill").EnumerateArray())
        {
            if (r.GetProperty("HeroId").GetUInt32() != 1) continue;
            if (r.GetProperty("SkillId").GetUInt32() == 60) price60 = r.GetProperty("Price").GetUInt32();
            if (r.GetProperty("SkillId").GetUInt32() == 61) level61 = r.GetProperty("UnlockLevel").GetUInt32();
        }
        Check(price60 > 0 && level61 > SkillRules.SlotUnlockLevel(7), "hero 1 has shop skills 60 and 61 (61 needs a higher level)");

        Game.Persistence.InMemoryPlayerStore store = new Game.Persistence.InMemoryPlayerStore();
        const ulong Id = 880301;
        PlayerState seed = PS(Id, 50); seed.Level = SkillRules.SlotUnlockLevel(7); seed.Wallet.Add(new KeyValuePair<uint, uint>(1, price60 + 2000));
        store.SaveAsync(seed, CancellationToken.None).GetAwaiter().GetResult();

        using (GatewayServerMain gw = new GatewayServerMain())
        using (ZoneServerMain z1 = new ZoneServerMain())
        {
            Check(gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, PlayerStore = store, SaveFlushIntervalMs = 50 }), "skills: gateway start");
            Check(z1.Start(new ZoneServerOptions { ZoneId = 1, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = (ushort)gw.ZoneEndPoint!.Port, GameDataDir = data }), "skills: zone start");
            for (int i = 0; i < 200 && !z1.IsRegistered; ++i) Thread.Sleep(25);
            using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 4 });
            Client c = Connect(svc);
            Check(Login(c, Id), "skills: login");
            GwEnterZoneRes? r = Enter(c, 1, 1);
            Check(r != null && r.Value.Success == 1, "skills: enter");

            Dictionary<uint, byte> Book() => OnZone(z1, zz => new Dictionary<uint, byte>(((ZonePlayer)zz.FindEntityBase(Id)!).Skills));
            uint Gold() => OnZone(z1, zz => ((ZonePlayer)zz.FindEntityBase(Id)!).Wallet.GetValueOrDefault(1u));

            Dictionary<uint, byte> b0 = Book();
            Check(b0.Count == 6 && b0[1] == 1 && b0[2] == 2 && b0[7] == 3 && b0[16] == 4 && b0[17] == 5 && b0[28] == 6 && !b0.ContainsKey(60), "the six free skills are granted into their fixed slots");

            c.Tx(new ZcSkillBuyReq { SkillId = 61 });       // 레벨이 모자란다
            c.Tx(new ZcSkillBuyReq { SkillId = 999 });      // 내 영웅의 스킬이 아니다
            c.Tx(new ZcSkillBuyReq { SkillId = 7 });        // 이미 보유(무료)
            Thread.Sleep(300);
            Check(Book().Count == 6 && Gold() == price60 + 2000, "rejected purchases change nothing");

            c.Tx(new ZcSkillBuyReq { SkillId = 60 });
            Check(WaitFor(() => Book().ContainsKey(60)), "a shop skill is bought");
            Check(Book()[60] == 7 && Gold() == 2000, "the price is charged and the skill goes into the first open shop slot");
            c.Tx(new ZcSkillBuyReq { SkillId = 60 });
            Thread.Sleep(200);
            Check(Gold() == 2000, "buying twice does not charge twice");

            c.Tx(new ZcSkillEquipReq { SkillId = 17, Slot = 7 });       // 무료 스킬은 고정 칸
            c.Tx(new ZcSkillEquipReq { SkillId = 60, Slot = 8 });       // 칸 8 은 아직 안 열렸다
            c.Tx(new ZcSkillEquipReq { SkillId = 60, Slot = 3 });       // 고정 칸에는 끼울 수 없다
            Thread.Sleep(300);
            Dictionary<uint, byte> b1 = Book();
            Check(b1[17] == 5 && b1[60] == 7, "fixed skills stay put, locked and fixed slots are refused");
            c.Tx(new ZcSkillEquipReq { SkillId = 60, Slot = 0 });
            Check(WaitFor(() => Book()[60] == 0), "a shop skill can be unequipped");
            c.Tx(new ZcSkillEquipReq { SkillId = 60, Slot = 7 });
            Check(WaitFor(() => Book()[60] == 7), "and equipped again");

            c.Tx(new GwLeaveZoneReq());
            Check(WaitFor(() =>
            {
                PlayerState? p = store.Peek(Id);
                if (p == null) return false;
                Dictionary<uint, byte> d = new Dictionary<uint, byte>();
                foreach (var kv in p.Skills) d[kv.Key] = kv.Value;
                return d.Count == 7 && d[60] == 7 && d[28] == 6 && p.Wallet.Count == 1 && p.Wallet[0].Value == 2000;
            }), "skills, slots and the remaining gold are saved");
        }
    }

    // 몬스터 기본 공격: 바로 때리지 않고 예비 동작(시전)을 거친 뒤 맞힌다. 예비 동작 중 대상이 사거리 밖으로 피하면 빗나간다.
    static void TestMonsterWindup()
    {
        string data = FindData();
        const ulong Id = 880301;
        Game.Persistence.InMemoryPlayerStore store = new Game.Persistence.InMemoryPlayerStore();
        store.SaveAsync(PS(Id, 4000), CancellationToken.None).GetAwaiter().GetResult();
        using GatewayServerMain gw = new GatewayServerMain();
        using ZoneServerMain z1 = new ZoneServerMain();
        gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, PlayerStore = store });
        Check(z1.Start(new ZoneServerOptions { ZoneId = 1, Capacity = 50, TickIntervalMs = 10, GatewayIp = "127.0.0.1", GatewayPort = (ushort)gw.ZoneEndPoint!.Port, GameDataDir = data, MetricsIntervalMs = 0 }), "windup: zone starts");
        for (int i = 0; i < 200 && !z1.IsRegistered; ++i) Thread.Sleep(25);
        using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 4 });
        Client c = Connect(svc);
        Check(Login(c, Id), "windup: login");
        GwEnterZoneRes? r = Enter(c, 1, 1);
        Check(r != null && r.Value.Success == 1, "windup: enter");

        ulong monId = OnZone(z1, zz =>
        {
            Monster? slime = null;
            zz.ForEachInRadius(new Vec2(500, 500), 5000f, e => { if (slime == null && e is Monster m && m.Template.Id == 1 && !m.IsBoss) slime = m; });
            zz.Teleport(Id, new Vec2(slime!.Pos.X + 1.2f, slime.Pos.Y));      // 몬스터를 옮기면 복귀 한계를 넘어 돌아가 버리므로 플레이어를 옮긴다
            slime.AddThreat(Id, 100);
            return slime.Id;
        });

        int startHp = OnZone(z1, zz => zz.FindEntityBase(Id)!.Hp);
        bool sawWindup = false, hitAfterWindup = false;
        long end = Environment.TickCount64 + 6000;
        while (Environment.TickCount64 < end && !hitAfterWindup)
        {
            (bool casting, int hp) = OnZone(z1, zz => (zz.FindEntityBase(monId)!.IsCasting, zz.FindEntityBase(Id)!.Hp));
            if (casting) sawWindup = true;
            if (hp < startHp) hitAfterWindup = sawWindup;
            if (hp < startHp) break;
            Thread.Sleep(5);
        }
        Check(sawWindup, "a monster prepares (casts) before its basic attack lands");
        Check(hitAfterWindup, "the basic attack lands after the windup");

        // 예비 동작 중에 멀리 피하면 빗나간다.
        int hp0 = OnZone(z1, zz => zz.FindEntityBase(Id)!.Hp);
        bool dodged = false;
        for (long end2 = Environment.TickCount64 + 6000; Environment.TickCount64 < end2 && !dodged;)
        {
            bool casting = OnZone(z1, zz => zz.FindEntityBase(monId)!.IsCasting);
            if (!casting) { Thread.Sleep(5); continue; }
            int before = OnZone(z1, zz => zz.FindEntityBase(Id)!.Hp);
            OnZone(z1, zz => { Vec2 mp = zz.FindEntityBase(monId)!.Pos; foreach (Vec2 d in new[] { new Vec2(30f, 0f), new Vec2(-30f, 0f), new Vec2(0f, 30f), new Vec2(0f, -30f) }) if (zz.Teleport(Id, new Vec2(mp.X + d.X, mp.Y + d.Y))) break; return 0; });      // 다른 몬스터가 없을 만큼 멀리
            Thread.Sleep(700);
            dodged = OnZone(z1, zz => zz.FindEntityBase(Id)!.Hp) >= before;      // 체력 재생이 있으므로 줄지 않았는지만 본다
        }
        Check(dodged, "leaving the reach during the windup makes the attack miss");
    }

    // 쓰기 큐: 같은 캐릭터 합치기, 대기 중 최신 상태 읽기, 실패 후 재시도, 문제 있는 한 건 격리(버림), 종료 때 내려 쓰기.
    class ResultStore : Game.Persistence.IPlayerStore, Game.Persistence.IPlayerSaveResultStore, Game.Persistence.IPlayerOwnershipStore
    {
        public Game.Persistence.PlayerSaveResult Result;
        public ulong Epoch;
        public bool FailClaim;
        public int CircuitFailures;
        public int SaveCalls;
        public Task<ulong?> TryAcquireOwnershipAsync(ulong id, ulong expectedEpoch, ulong expectedRevision, CancellationToken ct)
        {
            if (FailClaim) throw new InvalidOperationException("Unknown commit outcome.");
            if (Epoch != expectedEpoch || expectedRevision != 0) return Task.FromResult<ulong?>(null);
            return Task.FromResult<ulong?>(++Epoch);
        }

        public virtual Task<PlayerState?> LoadAsync(ulong id, CancellationToken ct) => Task.FromResult<PlayerState?>(null);
        public Task SaveAsync(PlayerState state, CancellationToken ct) => throw new InvalidOperationException("Legacy API must not be called.");
        public Task SaveBatchAsync(IReadOnlyList<PlayerState> states, CancellationToken ct) => throw new InvalidOperationException("Legacy API must not be called.");
        public Task<Game.Persistence.PlayerSaveResult> SaveWithResultAsync(PlayerState state, CancellationToken ct)
        {
            Interlocked.Increment(ref SaveCalls);
            if (Interlocked.Decrement(ref CircuitFailures) >= 0) throw new Core.Util.CircuitOpenException();
            return Task.FromResult(Result);
        }
        public Task<IReadOnlyDictionary<ulong, Game.Persistence.PlayerSaveResult>> SaveBatchWithResultsAsync(IReadOnlyList<PlayerState> states, CancellationToken ct) => Task.FromResult<IReadOnlyDictionary<ulong, Game.Persistence.PlayerSaveResult>>(states.ToDictionary(s => s.CharId, s => Result));
    }

    sealed class BlockingOwnedStore : ResultStore, Game.Persistence.IDurablePlayerOwnershipStore
    {
        public readonly TaskCompletionSource<bool> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<bool> ReleaseGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly List<ulong> Revisions = new();
        public async Task<Game.Persistence.PlayerSaveResult> SaveOwnedAsync(PlayerState state, Guid transferId, bool release, CancellationToken ct)
        {
            Entered.TrySetResult(true);
            await ReleaseGate.Task.ConfigureAwait(false);
            Revisions.Add(state.SaveRevision);
            return Game.Persistence.PlayerSaveResult.Applied;
        }
        public Task<Game.Persistence.PlayerOwnershipSnapshot?> LoadOwnershipAsync(ulong id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> BootstrapReleasedAsync(ulong id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ulong?> ReserveAsync(ulong id, ulong epoch, ulong revision, Guid transferId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> TransitionAsync(ulong id, ulong epoch, ulong revision, Guid transferId, Game.Persistence.PlayerOwnershipPhase from, Game.Persistence.PlayerOwnershipPhase to, CancellationToken ct) => throw new NotSupportedException();
    }

    sealed class TransitionStore : ResultStore, IDurablePlayerOwnershipStore, IFinalSaveReceiptStore
    {
        public PlayerOwnershipSnapshot Current = new(9050, 0, 0, Guid.NewGuid(), PlayerOwnershipPhase.Released);
        public bool CorruptRead;
        public byte[]? ReceiptHash;
        public Task<bool> HasCommittedFinalAsync(PlayerState state, Guid transferId, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(ReceiptHash != null && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(ReceiptHash, FinalSaveReceiptHash.Compute(state, transferId)));
        }
        public override Task<PlayerState?> LoadAsync(ulong id, CancellationToken ct)
        {
            PlayerState state = PS(id, 10);
            state.OwnershipEpoch = Current.OwnershipEpoch;
            state.SaveRevision = Current.SaveRevision;
            return Task.FromResult<PlayerState?>(state);
        }

        public Task<PlayerOwnershipSnapshot?> LoadOwnershipAsync(ulong id, CancellationToken ct) => Task.FromResult<PlayerOwnershipSnapshot?>(id == Current.CharId ? (CorruptRead ? Current with { TransferId = Guid.Empty } : Current) : null);
        public Task<bool> BootstrapReleasedAsync(ulong id, CancellationToken ct) => throw new NotSupportedException();
        public Task<PlayerSaveResult> SaveOwnedAsync(PlayerState state, Guid transferId, bool release, CancellationToken ct) => throw new NotSupportedException();
        public Task<ulong?> ReserveAsync(ulong id, ulong epoch, ulong revision, Guid transferId, CancellationToken ct)
        {
            if (id != Current.CharId || epoch != Current.OwnershipEpoch || revision != Current.SaveRevision || Current.Phase != PlayerOwnershipPhase.Released) return Task.FromResult<ulong?>(null);
            Current = new(id, epoch + 1, 0, transferId, PlayerOwnershipPhase.Reserved);
            return Task.FromResult<ulong?>(Current.OwnershipEpoch);
        }
        public Task<bool> TransitionAsync(ulong id, ulong epoch, ulong revision, Guid transferId, PlayerOwnershipPhase from, PlayerOwnershipPhase to, CancellationToken ct)
        {
            if (Current != new PlayerOwnershipSnapshot(id, epoch, revision, transferId, from)) return Task.FromResult(false);
            Current = Current with { Phase = to };
            return Task.FromResult(true);
        }
    }

    static void TestStablePersistenceGuards()
    {
        using GatewayServerMain gateway = new GatewayServerMain();
        Check(!gateway.Start(new GatewayOptions { ExperimentalOwnershipTransfer = true }), "unfinished ownership protocol cannot start");
        using WriteBehindPlayerStore wb = new WriteBehindPlayerStore(new FlakyStore());
        bool rejected = false;
        try { wb.Enqueue(PS(0, 10)); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected && wb.Pending == 0, "zero character snapshot rejected before memory queue");
    }

    static void TestManagedAdmissionGuard()
    {
        TransitionStore inner = new();
        using WriteBehindPlayerStore wb = new(inner);
        Check(wb.HasDurableOwnershipBackend && !wb.SupportsDurableOwnership, "ownership guard available without journal");
        Check(wb.LoadOwnershipForAdmissionAsync(inner.Current.CharId, CancellationToken.None).GetAwaiter().GetResult() == inner.Current, "managed ownership visible without journal");
        Check(wb.LoadOwnershipForAdmissionAsync(inner.Current.CharId + 1, CancellationToken.None).GetAwaiter().GetResult() == null, "unmanaged ownership absent");
        inner.CorruptRead = true;
        bool rejected = false;
        try { wb.LoadOwnershipForAdmissionAsync(inner.Current.CharId, CancellationToken.None).GetAwaiter().GetResult(); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "corrupt ownership rejected on admission");
    }

    static void TestDurableOwnershipTransitions()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".journal");
        try
        {
            TransitionStore inner = new();
            using WriteBehindPlayerStore wb = new(inner, journalPath: path);
            var reserved = wb.ReserveDurableOwnershipAsync(inner.Current, Guid.NewGuid(), 3000, CancellationToken.None).GetAwaiter().GetResult();
            Check(reserved != null && reserved.OwnershipEpoch == 1 && reserved.Phase == PlayerOwnershipPhase.Reserved, "durable reserve verified");
            if (reserved == null) return;
            var stale = reserved with { TransferId = Guid.NewGuid() };
            var restore = wb.LoadReservedRestoreAsync(reserved, CancellationToken.None).GetAwaiter().GetResult();
            Check(restore != null && restore.CharId == reserved.CharId && restore.OwnershipEpoch == reserved.OwnershipEpoch && restore.SaveRevision == 0 && !restore.Interim, "reserved restore payload verified");
            Check(wb.LoadReservedRestoreAsync(stale, CancellationToken.None).GetAwaiter().GetResult() == null, "foreign reservation cannot load restore");
            Check(wb.TransitionDurableOwnershipAsync(stale, PlayerOwnershipPhase.Restoring, 3000, CancellationToken.None).GetAwaiter().GetResult() == null && !wb.IsFaulted, "stale transition rejected without fault");
            bool rejected = false;
            try { wb.TransitionDurableOwnershipAsync(reserved, PlayerOwnershipPhase.Active, 3000, CancellationToken.None).GetAwaiter().GetResult(); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "phase skip rejected");
            Check(wb.PrepareOwnedRestoreAsync(stale, 3000, CancellationToken.None).GetAwaiter().GetResult() == null, "foreign reservation cannot prepare packet");
            var prepared = wb.PrepareOwnedRestoreAsync(reserved, 3000, CancellationToken.None).GetAwaiter().GetResult();
            Check(prepared.HasValue, "owned restore packet prepared");
            if (!prepared.HasValue) return;
            byte[] wire = new byte[ZoneOwnedRestore.PacketSize];
            prepared.Value.Write(wire);
            Check(ZoneOwnedRestore.TryRead(wire, out var decoded) && decoded.TransferId == reserved.TransferId && decoded.State.CharId == reserved.CharId, "prepared restore wire identity");
            Check(wb.PrepareOwnedRestoreAsync(reserved, 3000, CancellationToken.None).GetAwaiter().GetResult() == null, "reservation cannot prepare twice");
            var restoring = wb.LoadOwnershipAsync(reserved.CharId, CancellationToken.None).GetAwaiter().GetResult();
            Check(restoring?.Phase == PlayerOwnershipPhase.Restoring, "restoring verified");
            if (restoring == null) return;
            Check(wb.LoadReservedRestoreAsync(reserved, CancellationToken.None).GetAwaiter().GetResult() == null, "exposed reservation cannot load restore");
            var active = wb.TransitionDurableOwnershipAsync(restoring, PlayerOwnershipPhase.Active, 3000, CancellationToken.None).GetAwaiter().GetResult();
            Check(active?.Phase == PlayerOwnershipPhase.Active, "active verified");
            if (active == null) return;
            rejected = false;
            try { wb.TransitionDurableOwnershipAsync(active, PlayerOwnershipPhase.Released, 3000, CancellationToken.None).GetAwaiter().GetResult(); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "direct release rejected");
            inner.CorruptRead = true;
            rejected = false;
            try { wb.TransitionDurableOwnershipAsync(active, PlayerOwnershipPhase.Releasing, 3000, CancellationToken.None).GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && wb.IsFaulted && inner.Current.Phase == PlayerOwnershipPhase.Releasing, "unverified committed transition faults store");
        }
        finally { File.Delete(path); }
    }

    static void TestCancelledActiveOwnership()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".journal");
        try
        {
            TransitionStore inner = new();
            using WriteBehindPlayerStore wb = new(inner, journalPath: path);
            var reserved = wb.ReserveDurableOwnershipAsync(inner.Current, Guid.NewGuid(), 3000, CancellationToken.None).GetAwaiter().GetResult();
            if (reserved == null) throw new InvalidOperationException("reservation failed");
            inner.Current = reserved with { Phase = PlayerOwnershipPhase.Active };
            Check(!wb.ReleaseUndispatchedOwnershipAsync(reserved, CancellationToken.None).GetAwaiter().GetResult(), "active cannot use undispatched release");
            Check(!wb.ReleaseCancelledOwnershipAsync(reserved with { TransferId = Guid.NewGuid() }, CancellationToken.None).GetAwaiter().GetResult(), "foreign cancellation rejected");
            inner.Current = inner.Current with { SaveRevision = 1 };
            Check(!wb.ReleaseCancelledOwnershipAsync(reserved, CancellationToken.None).GetAwaiter().GetResult(), "saved active cannot cancel");
            inner.Current = reserved with { Phase = PlayerOwnershipPhase.Active };
            Check(wb.ReleaseCancelledOwnershipAsync(reserved, CancellationToken.None).GetAwaiter().GetResult(), "confirmed active cancellation released");
            Check(inner.Current.Phase == PlayerOwnershipPhase.Released, "released verified");
        }
        finally { File.Delete(path); }
    }

    static void TestOwnedSessionBinding()
    {
        using GatewayServerMain gateway = new GatewayServerMain();
        GatewayZoneSession first = new GatewayZoneSession(gateway);
        GatewayZoneSession second = new GatewayZoneSession(gateway);
        Guid transfer = Guid.NewGuid();
        var ownership = new Game.Persistence.PlayerOwnershipSnapshot(9040, 1, 0, transfer, Game.Persistence.PlayerOwnershipPhase.Reserved);
        var binding = new OwnedSessionBinding(first, ownership);
        var bindings = new OwnedSessionBindings();
        PlayerState state = PS(9040, 10);
        state.OwnershipEpoch = 1;
        state.SaveRevision = 1;
        state.Interim = true;
        ZoneOwnedSave save = new ZoneOwnedSave { State = state, TransferId = transfer, Release = false };
        Check(bindings.TryAdd(binding), "owned binding added");
        Check(!bindings.TryAdd(new OwnedSessionBinding(second, ownership)), "owned binding cannot be replaced");
        Check(bindings.Matches(first, save), "owned binding matches original session");
        Check(!bindings.Matches(second, save), "owned binding rejects different session");
        save.TransferId = Guid.NewGuid();
        Check(!bindings.Matches(first, save), "owned binding rejects different transfer");
        save.TransferId = transfer;
        state.OwnershipEpoch = 2;
        Check(!bindings.Matches(first, save), "owned binding rejects different epoch");
        state.OwnershipEpoch = 1;
        Check(!bindings.TryRemove(new OwnedSessionBinding(first, ownership)), "owned binding rejects unrelated removal");
        Check(bindings.TryRemove(binding) && !bindings.Matches(first, save), "owned binding exact removal");
        var replacement = new OwnedSessionBinding(first, ownership);
        Check(bindings.TryAdd(replacement), "replacement binding added");
        Check(!bindings.IsCurrent(binding) && bindings.IsCurrent(replacement), "late completion cannot authorize replacement binding");
        Check(bindings.TryRemove(replacement), "replacement removed");
        Check(bindings.TryAdd(binding), "owned binding re-added");
        var other = new OwnedSessionBinding(second, ownership with { CharId = 9041 });
        Check(bindings.TryAdd(other), "other session binding added");
        Check(bindings.RemoveSession(first) == 1 && !bindings.Matches(first, save), "closed session binding removed");
        Check(bindings.RemoveSession(first) == 0, "duplicate cleanup harmless");
        Check(bindings.TryRemove(other), "other session binding preserved");
    }

    static void TestOwnedFinalPayloadIdentity()
    {
        using GatewayServerMain gateway = new GatewayServerMain();
        var session = new GatewayZoneSession(gateway);
        Guid transfer = Guid.NewGuid();
        var reserved = new PlayerOwnershipSnapshot(9050, 1, 0, transfer, PlayerOwnershipPhase.Reserved);
        var inner = new TransitionStore { Current = reserved with { Phase = PlayerOwnershipPhase.Released, SaveRevision = 2 } };
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".journal");
        try
        {
            using var store = new WriteBehindPlayerStore(inner, journalPath: path);
            var binding = new OwnedSessionBinding(session, reserved);
            PlayerState state = PS(9050, 10);
            state.OwnershipEpoch = 1;
            state.SaveRevision = 2;
            var save = new ZoneOwnedSave { State = state, TransferId = transfer, Release = true };
            Check(!binding.SubmitSave(store, save).GetAwaiter().GetResult(), "released revision alone is not commit evidence");
            inner.ReceiptHash = FinalSaveReceiptHash.Compute(state, transfer);
            Check(binding.SubmitSave(store, save).GetAwaiter().GetResult(), "committed final acknowledged");
            state.Hp = 11;
            Check(!binding.SubmitSave(store, save).GetAwaiter().GetResult(), "changed final payload rejected");
            state.Hp = 10;
            Check(binding.SubmitSave(store, save).GetAwaiter().GetResult(), "identical final retry acknowledged");
            var bindings = new OwnedSessionBindings();
            Check(bindings.TryAdd(binding), "final binding registered");
            Check(bindings.RetireCommitted(binding, save), "committed binding retired");
            Check(!bindings.IsCurrent(binding), "retired binding no longer active");
            Check(bindings.MatchesCommittedFinal(session, save), "exact committed receipt retained");
            Check(!bindings.MatchesCommittedFinal(new GatewayZoneSession(gateway), save), "receipt rejects another connection");
            state.Hp = 11;
            Check(!bindings.MatchesCommittedFinal(session, save), "receipt rejects changed payload");
            state.Hp = 10;
            bindings.RemoveSession(session);
            Check(!bindings.MatchesCommittedFinal(session, save), "receipt removed on disconnect");
        }
        finally { File.Delete(path); }
    }

    static void TestOwnedQueueDrain()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".journal");
        BlockingOwnedStore inner = new();
        try
        {
            using Game.Persistence.WriteBehindPlayerStore wb = new(inner, journalPath: path, ownedQueueCapacity: 1, shutdownTimeoutMs: 10000);
            Guid transfer = Guid.NewGuid();
            PlayerState state = PS(9020, 10);
            state.OwnershipEpoch = 1;
            state.SaveRevision = 1;
            state.Interim = true;
            int rejected = 0;
            wb.SaveCommitted += _ =>
            {
                try { wb.Flush(100); }
                catch (InvalidOperationException) { Interlocked.Increment(ref rejected); }
                try { wb.Dispose(); }
                catch (InvalidOperationException) { Interlocked.Increment(ref rejected); }
            };
            Task<bool> first = wb.EnqueueOwnedAsync(state, transfer, false);
            try
            {
                Check(inner.Entered.Task.Wait(3000), "owned consumer entered");
                state.SaveRevision = 2;
                Task<bool> second = wb.EnqueueOwnedAsync(state, transfer, false);
                state.SaveRevision = 3;
                Check(!wb.EnqueueOwnedAsync(state, transfer, false).GetAwaiter().GetResult(), "owned queue backpressure");
                Check(wb.AsyncOwnedPending == 2 && !wb.Flush(0), "owned pending includes active request");
                Task shutdown = Task.Run(wb.Dispose);
                // Full queue or closed admission must reject without blocking.
                Check(!wb.EnqueueOwnedAsync(state, transfer, false).GetAwaiter().GetResult(), "owned admission during shutdown");
                inner.ReleaseGate.TrySetResult(true);
                Check(Task.WaitAll(new Task[] { first, second, shutdown }, 8000), "owned shutdown drains");
                Check(first.IsCompletedSuccessfully && first.Result && second.IsCompletedSuccessfully && second.Result, "accepted requests committed");
                Check(inner.Revisions.SequenceEqual(new ulong[] { 1, 2 }), "owned FIFO and snapshot isolation");
                Check(rejected == 4 && wb.AsyncOwnedPending == 0, "observer reentry rejected and queue drained");
                Check(!wb.EnqueueOwnedAsync(state, transfer, false).GetAwaiter().GetResult(), "disposed admission rejected");
            }
            finally { inner.ReleaseGate.TrySetResult(true); }
        }
        finally { File.Delete(path); }
    }

    static void TestMixedJournalQueue()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".journal");
        BlockingOwnedStore inner = new() { Result = Game.Persistence.PlayerSaveResult.Applied };
        try
        {
            using Game.Persistence.WriteBehindPlayerStore wb = new(inner, journalPath: path, ownedQueueCapacity: 1);
            Guid transfer = Guid.NewGuid();
            PlayerState owned = PS(9030, 10);
            owned.OwnershipEpoch = 1;
            owned.SaveRevision = 1;
            owned.Interim = true;
            List<ulong> order = new();
            List<ZoneOwnedSaveAck> receipts = new();
            wb.SaveCommitted += ack => order.Add(ack.CharId);
            wb.OwnedSaveCommitted += ack => { receipts.Add(ack); order.Add(ack.CharId); };
            Task<bool> first = wb.EnqueueOwnedAsync(owned, transfer, false);
            try
            {
                Check(inner.Entered.Task.Wait(3000), "mixed queue consumer entered");
                PlayerState ordinary = PS(9031, 20);
                ordinary.OwnershipEpoch = 1;
                ordinary.SaveRevision = 2;
                Task<bool> second = wb.EnqueueJournalAsync(ordinary);
                Check(!wb.EnqueueJournalAsync(ordinary).GetAwaiter().GetResult(), "mixed queue backpressure");
                Check(wb.AsyncJournalPending == 2 && inner.SaveCalls == 0, "ordinary waits behind owned");
                inner.ReleaseGate.TrySetResult(true);
                Check(Task.WaitAll(new Task[] { first, second }, 8000), "mixed queue completes");
                Check(first.IsCompletedSuccessfully && first.Result && second.IsCompletedSuccessfully && second.Result, "mixed saves committed");
                Check(wb.Flush(1000) && order.SequenceEqual(new ulong[] { 9030, 9031 }), "mixed FIFO");
                Check(receipts.Count == 1 && receipts[0].TransferId == transfer && !receipts[0].Release, "owned receipt identity");
            }
            finally { inner.ReleaseGate.TrySetResult(true); }
        }
        finally { File.Delete(path); }
    }

    static void TestOwnedRestoreStaging()
    {
        OwnedRestoreStaging staging = new(1);
        PlayerState state = PS(9040, 100);
        state.OwnershipEpoch = 2;
        ZoneOwnedRestore request = new() { State = state, TransferId = Guid.NewGuid() };
        Check(staging.TryStage(request, out ZoneOwnedRestoreAck ack) && request.MatchesAck(ack), "stage owned restore");
        Check(staging.Contains(state.CharId) && staging.Count == 1, "stage retained");
        Check(staging.TryStage(request, out ack) && request.MatchesAck(ack), "stage duplicate ack");
        state.Hp++;
        Check(!staging.TryStage(request, out _), "stage changed snapshot rejected");
        state.Hp--;
        state.OwnershipEpoch--;
        Check(!staging.TryStage(request, out _), "stage older epoch rejected");
        state.OwnershipEpoch += 2;
        Check(!staging.TryStage(request, out _), "stage newer epoch requires recovery");
        state.OwnershipEpoch--;
        ZoneOwnedRestore wrong = request;
        wrong.TransferId = Guid.NewGuid();
        Check(!staging.TryStage(wrong, out _), "stage wrong transfer rejected");
        PlayerState other = PS(9041, 100);
        other.OwnershipEpoch = 1;
        Check(!staging.TryStage(new ZoneOwnedRestore { State = other, TransferId = Guid.NewGuid() }, out _), "stage capacity rejected");
        Check(staging.TryStage(request, out ack) && request.MatchesAck(ack), "stage original retained");
    }

    static void TestOwnedEntryAckWire()
    {
        var entry = new ZoneOwnedEnter { CharId = 9059, OwnershipEpoch = 4, TransferId = Guid.NewGuid(), ClientSessionId = 55, HeroId = 2 };
        var ack = new ZoneOwnedEnterAck { Entry = entry, Success = 1, SpawnX = 12.5f, SpawnY = -3f };
        byte[] bytes = new byte[ZoneOwnedEnterAck.PacketSize];
        Check(ack.Write(bytes) == bytes.Length, "owned entry ack size");
        Check(ZoneOwnedEnterAck.TryRead(bytes, out var decoded) && decoded.Matches(entry) && decoded.SpawnX == 12.5f && decoded.SpawnY == -3f, "owned entry ack roundtrip");
        entry.OwnershipEpoch++;
        Check(!decoded.Matches(entry), "stale epoch rejected");
        entry.OwnershipEpoch--;
        entry.TransferId = Guid.NewGuid();
        Check(!decoded.Matches(entry), "stale transfer rejected");
        bytes[48] = 2;
        Check(!ZoneOwnedEnterAck.TryRead(bytes, out _), "invalid result rejected");
        Check(!ZoneOwnedEnterAck.TryRead(bytes.AsSpan(0, 57), out _), "truncated ack rejected");
    }

    static void TestOwnedEntryCancellationFence()
    {
        var staging = new OwnedRestoreStaging();
        var source = new object();
        var state = PS(9059, 100);
        state.OwnershipEpoch = 4;
        var transfer = Guid.NewGuid();
        var restore = new ZoneOwnedRestore { State = state, TransferId = transfer };
        var activate = new ZoneOwnedActivate { CharId = state.CharId, OwnershipEpoch = 4, TransferId = transfer, ClientSessionId = 55 };
        var cancel = new ZoneOwnedCancel { CharId = state.CharId, OwnershipEpoch = 4, TransferId = transfer, ClientSessionId = 55 };
        Check(staging.TryStage(restore, out _, source), "entry cancel stage");
        Check(staging.TryAuthorize(activate, out _, source), "entry cancel authorize");
        Check(staging.TryGetAuthorized(activate, out var candidate, source), "construction can inspect staged restore");
        Check(candidate.State.CharId == state.CharId, "construction snapshot identity");
        Check(staging.TryGetAuthorized(activate, out _, source), "failed construction leaves authorization available");
        Check(staging.TryCancel(cancel, source), "unconsumed entry cancellation");
        Check(staging.TryCancel(cancel, source), "duplicate cancellation");
        Check(!staging.TryConsumeAuthorized(activate, out _, source), "late entry fenced");
        Check(!staging.TryStage(restore, out _, source), "late restore fenced");
        var consumed = new OwnedRestoreStaging();
        Check(consumed.TryStage(restore, out _, source), "consumed stage");
        Check(consumed.TryAuthorize(activate, out _, source), "consumed authorize");
        Check(consumed.TryConsumeAuthorized(activate, out _, source), "entry consumed");
        Check(!consumed.TryCancel(cancel, source), "consumed entry cannot cancel");
    }

    static void TestOwnedActivation()
    {
        OwnedRestoreStaging staging = new(1);
        PlayerState state = PS(9050, 100);
        state.OwnershipEpoch = 3;
        Guid transfer = Guid.NewGuid();
        ZoneOwnedActivate request = new() { CharId = state.CharId, OwnershipEpoch = 3, TransferId = transfer, ClientSessionId = 42 };
        Check(!staging.TryAuthorize(request, out _), "activation without restore rejected");
        Check(staging.TryStage(new ZoneOwnedRestore { State = state, TransferId = transfer }, out _), "activation stage");
        byte[] bytes = new byte[ZoneOwnedActivate.PacketSize];
        Check(request.Write(bytes) == bytes.Length && ZoneOwnedActivate.TryRead(bytes, out _), "activation packet roundtrip");
        Check(staging.TryAuthorize(request, out ZoneOwnedActivateAck ack) && request.MatchesAck(ack), "activation authorized");
        byte[] receipt = new byte[ZoneOwnedActivateAck.PacketSize];
        Check(ack.Write(receipt) == receipt.Length && ZoneOwnedActivateAck.TryRead(receipt, out ZoneOwnedActivateAck decoded) && request.MatchesAck(decoded), "activation ack roundtrip");
        Check(staging.TryAuthorize(request, out ack) && request.MatchesAck(ack), "activation duplicate");
        ZoneOwnedActivate wrong = request;
        wrong.ClientSessionId++;
        Check(!staging.TryAuthorize(wrong, out _), "activation wrong client");
        wrong = request;
        wrong.OwnershipEpoch++;
        Check(!staging.TryAuthorize(wrong, out _), "activation wrong epoch");
        wrong = request;
        wrong.TransferId = Guid.NewGuid();
        Check(!staging.TryAuthorize(wrong, out _), "activation wrong transfer");
        Check(staging.TryGetAuthorized(request, out ZoneOwnedRestore restored) && restored.State.Hp == 100, "activation snapshot retained");
        restored.State.Hp++;
        Check(staging.TryGetAuthorized(request, out restored) && restored.State.Hp == 100, "activation snapshot immutable");
        var bound = new OwnedRestoreStaging();
        object source = new object();
        object replacement = new object();
        var restoreRequest = new ZoneOwnedRestore { State = state, TransferId = transfer };
        Check(bound.TryStage(restoreRequest, out _, source), "source-bound restore");
        Check(!bound.TryStage(restoreRequest, out _, replacement), "replacement restore rejected");
        Check(!bound.TryAuthorize(request, out _, replacement), "replacement activation rejected");
        Check(bound.TryAuthorize(request, out _, source), "original activation accepted");
        Check(!bound.TryGetAuthorized(request, out _, replacement), "replacement read rejected");
        Check(bound.TryGetAuthorized(request, out _, source), "original read accepted");
        PlayerState other = PS(9051, 100);
        other.OwnershipEpoch = 4;
        Check(bound.TryStage(new ZoneOwnedRestore { State = other, TransferId = Guid.NewGuid() }, out _, replacement), "other source staged");
        Check(bound.RemoveSource(new object()) == 0, "unknown source reset ignored");
        Check(bound.RemoveSource(source) == 1 && bound.Count == 1, "scoped restore cleanup");
        Check(bound.Contains(other.CharId) && !bound.Contains(state.CharId), "other source preserved");
        Check(!bound.TryGetAuthorized(request, out _, source), "disconnected authorization removed");
        Check(bound.RemoveSource(source) == 0, "duplicate reset harmless");
        Check(bound.TryStage(restoreRequest, out _, replacement), "new connection can stage after cleanup");
        Check(!bound.TryGetAuthorized(request, out _, replacement), "old authorization not inherited");
        Check(bound.TryAuthorize(request, out _, replacement), "new authorization required");
        Check(bound.RemoveSource(source) == 0 && bound.Contains(state.CharId), "late reset preserves replacement");
        Check(!bound.TryConsumeAuthorized(request, out _, source), "wrong source cannot consume");
        Check(!bound.TryConsumeAuthorized(wrong, out _, replacement), "wrong transfer cannot consume");
        Check(bound.TryConsumeAuthorized(request, out var consumed, replacement) && consumed.State.CharId == state.CharId && consumed.TransferId == transfer, "exact authorization consumed");
        Check(!bound.TryConsumeAuthorized(request, out _, replacement), "authorization cannot be consumed twice");
        Check(bound.Contains(other.CharId) && !bound.Contains(state.CharId), "consume preserves unrelated restore");
        Check(staging.Contains(state.CharId), "activation does not consume stage");
        Check(!ZoneOwnedActivate.TryRead(bytes.AsSpan(0, bytes.Length - 1), out _), "activation truncated");
    }

    static void TestOwnedRestorePacket()
    {
        PlayerState state = PS(9033, 123);
        state.OwnershipEpoch = 2;
        state.SaveRevision = 0;
        state.Interim = false;
        Guid transfer = Guid.NewGuid();
        ZoneOwnedRestore restore = new() { State = state, TransferId = transfer };
        byte[] bytes = new byte[ZoneOwnedRestore.PacketSize];
        Check(bytes.Length <= 8192 && restore.Write(bytes) == bytes.Length, "owned restore size");
        Check(ZoneOwnedRestore.TryRead(bytes, out ZoneOwnedRestore decoded), "owned restore decode");
        Check(decoded.State.CharId == state.CharId && decoded.State.Hp == state.Hp && decoded.State.OwnershipEpoch == 2 && decoded.State.SaveRevision == 0 && !decoded.State.Interim && decoded.TransferId == transfer, "owned restore roundtrip");
        ZoneOwnedRestoreAck ack = new() { CharId = state.CharId, OwnershipEpoch = 2, TransferId = transfer };
        byte[] receipt = new byte[ZoneOwnedRestoreAck.PacketSize];
        Check(ack.Write(receipt) == receipt.Length, "owned restore ack size");
        Check(ZoneOwnedRestoreAck.TryRead(receipt, out ZoneOwnedRestoreAck parsed) && decoded.MatchesAck(parsed), "owned restore matching ack");
        parsed.OwnershipEpoch++;
        Check(!decoded.MatchesAck(parsed), "owned restore wrong epoch");
        parsed = ack;
        parsed.CharId++;
        Check(!decoded.MatchesAck(parsed), "owned restore wrong character");
        parsed = ack;
        parsed.TransferId = Guid.NewGuid();
        Check(!decoded.MatchesAck(parsed), "owned restore wrong transfer");
        Check(!ZoneOwnedRestore.TryRead(bytes.AsSpan(0, bytes.Length - 1), out _), "owned restore truncated");
        bytes[24] |= 2;
        Check(!ZoneOwnedRestore.TryRead(bytes, out _), "owned restore interim");
        restore.Write(bytes);
        bytes[bytes.Length - 24] = 1;
        Check(!ZoneOwnedRestore.TryRead(bytes, out _), "owned restore nonzero revision");
        restore.Write(bytes);
        Array.Clear(bytes, bytes.Length - 16, 16);
        Check(!ZoneOwnedRestore.TryRead(bytes, out _), "owned restore empty transfer");
        restore.Write(bytes);
        Array.Clear(bytes, 4, 8);
        Check(!ZoneOwnedRestore.TryRead(bytes, out _), "owned restore empty character");
        Check(!ZoneOwnedRestoreAck.TryRead(receipt.AsSpan(0, receipt.Length - 1), out _), "owned restore ack truncated");
        Array.Clear(receipt, 20, 16);
        Check(!ZoneOwnedRestoreAck.TryRead(receipt, out _), "owned restore ack empty transfer");
    }

    static void TestOwnedSavePacket()
    {
        PlayerState state = PS(9032, 123);
        state.OwnershipEpoch = 2;
        state.SaveRevision = 3;
        Guid transfer = Guid.NewGuid();
        foreach (bool release in new[] { false, true })
        {
            state.Interim = !release;
            ZoneOwnedSave save = new() { State = state, TransferId = transfer, Release = release };
            byte[] bytes = new byte[ZoneOwnedSave.PacketSize];
            Check(bytes.Length <= 8192 && save.Write(bytes) == bytes.Length, "owned save size");
            Check(ZoneOwnedSave.TryRead(bytes, out ZoneOwnedSave decoded), "owned save decode");
            Check(decoded.State.CharId == state.CharId && decoded.State.Hp == state.Hp && decoded.State.OwnershipEpoch == 2 && decoded.State.SaveRevision == 3 && decoded.State.Interim == !release && decoded.TransferId == transfer && decoded.Release == release, "owned save roundtrip");
            ZoneOwnedSaveAck ack = new() { CharId = state.CharId, OwnershipEpoch = 2, SaveRevision = 3, TransferId = transfer, Release = release };
            Check(decoded.MatchesAck(ack), "owned save matching ack");
            ack.CharId = state.CharId + 1;
            Check(!decoded.MatchesAck(ack), "owned save wrong character ack");
            ack.CharId = state.CharId;
            ack.OwnershipEpoch = 1;
            Check(!decoded.MatchesAck(ack), "owned save stale epoch ack");
            ack.OwnershipEpoch = 2;
            ack.SaveRevision = 2;
            Check(!decoded.MatchesAck(ack), "owned save stale revision ack");
            ack.SaveRevision = 4;
            Check(!decoded.MatchesAck(ack), "owned save future revision ack");
            ack.SaveRevision = 3;
            Check(decoded.MatchesAck(ack), "owned save exact retry ack");
            ack.TransferId = Guid.Empty;
            Check(!decoded.MatchesAck(ack), "owned save wrong transfer ack");
            ack.TransferId = transfer;
            ack.Release = !release;
            Check(!decoded.MatchesAck(ack), "owned save wrong release ack");
            Check(!ZoneOwnedSave.TryRead(bytes.AsSpan(0, bytes.Length - 1), out _), "owned save truncated");
            bytes[^1] = 2;
            Check(!ZoneOwnedSave.TryRead(bytes, out _), "owned save invalid release");
            bytes[^1] = release ? (byte)0 : (byte)1;
            Check(!ZoneOwnedSave.TryRead(bytes, out _), "owned save inconsistent release");
            bytes[^1] = release ? (byte)1 : (byte)0;
            Array.Clear(bytes, bytes.Length - 17, 16);
            Check(!ZoneOwnedSave.TryRead(bytes, out _), "owned save empty transfer");
            save.Write(bytes);
            Array.Clear(bytes, 4, 8);
            Check(!ZoneOwnedSave.TryRead(bytes, out _), "owned save empty character");
        }
    }

    static void TestOwnedAckPacket()
    {
        ZoneOwnedSaveAck ack = new() { CharId = 9030, OwnershipEpoch = 2, SaveRevision = 3, TransferId = Guid.NewGuid(), Release = true };
        byte[] bytes = new byte[ZoneOwnedSaveAck.PacketSize];
        Check(ack.Write(bytes) == bytes.Length && ZoneOwnedSaveAck.TryRead(bytes, out ZoneOwnedSaveAck decoded) && decoded.CharId == ack.CharId && decoded.OwnershipEpoch == ack.OwnershipEpoch && decoded.SaveRevision == ack.SaveRevision && decoded.TransferId == ack.TransferId && decoded.Release, "owned ack roundtrip");
        Check(!ZoneOwnedSaveAck.TryRead(bytes.AsSpan(0, bytes.Length - 1), out _), "owned ack truncated");
        bytes[44] = 2;
        Check(!ZoneOwnedSaveAck.TryRead(bytes, out _), "owned ack invalid release flag");
        bytes[44] = 1;
        Array.Clear(bytes, 28, 16);
        Check(!ZoneOwnedSaveAck.TryRead(bytes, out _), "owned ack empty transfer");
    }

    static void TestOwnershipAdapter()
    {
        ResultStore inner = new ResultStore();
        using Game.Persistence.WriteBehindPlayerStore wb = new Game.Persistence.WriteBehindPlayerStore(inner);
        Check(wb.SupportsOwnership, "ownership capability");
        Check(wb.TryAcquireOwnershipAsync(9001, 0, 0, 100, CancellationToken.None).GetAwaiter().GetResult() == 1, "first claim");
        Check(wb.TryAcquireOwnershipAsync(9001, 0, 0, 100, CancellationToken.None).GetAwaiter().GetResult() == null && !wb.IsFaulted, "CAS mismatch");
        inner.FailClaim = true;
        bool failed = false;
        try { wb.TryAcquireOwnershipAsync(9001, 1, 0, 100, CancellationToken.None).GetAwaiter().GetResult(); }
        catch (InvalidOperationException) { failed = true; }
        Check(failed && wb.IsFaulted && !wb.Enqueue(PS(9001, 100)), "unknown claim blocks admission");
    }

    static void TestWriteBehindResults()
    {
        foreach (Game.Persistence.PlayerSaveResult result in new[] { Game.Persistence.PlayerSaveResult.Applied, Game.Persistence.PlayerSaveResult.DuplicateVersion, Game.Persistence.PlayerSaveResult.StaleVersion, Game.Persistence.PlayerSaveResult.InvalidOwnership })
        {
            using Game.Persistence.WriteBehindPlayerStore wb = new Game.Persistence.WriteBehindPlayerStore(new ResultStore { Result = result }, flushIntervalMs: 20, maxAttempts: 1, retryBackoffMs: 10);
            PlayerState state = PS(9001, 100); state.OwnershipEpoch = 1; state.SaveRevision = 1;
            int notifications = 0;
            wb.SaveCommitted += ack => { if (ack.CharId == 9001 && ack.OwnershipEpoch == 1 && ack.SaveRevision == 1) Interlocked.Increment(ref notifications); };
            wb.SaveCommitted += _ => throw new InvalidOperationException("observer failure");
            Check(wb.Enqueue(state), "result store accepts queue request");
            bool accepted = result == Game.Persistence.PlayerSaveResult.Applied || result == Game.Persistence.PlayerSaveResult.DuplicateVersion;
            Check(WaitFor(() => wb.Pending == 0), "result store drains");
            Check(wb.IsFaulted == !accepted && wb.Saved == (accepted ? 1 : 0), "result store distinguishes " + result);
            Check(wb.FlushCharacter(state.CharId, 100) == accepted, "result store flush distinguishes " + result);
            Check(Volatile.Read(ref notifications) == (accepted ? 1 : 0), "commit notification distinguishes " + result);
        }
    }

    static void TestJournalOutageRetry()
    {
        foreach (int failures in new[] { 2, 3 })
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".journal");
            try
            {
                ResultStore inner = new ResultStore { CircuitFailures = failures, Result = Game.Persistence.PlayerSaveResult.Applied };
                using Game.Persistence.WriteBehindPlayerStore wb = new Game.Persistence.WriteBehindPlayerStore(inner, journalPath: path, journalOutageRetries: 2, journalRetryBackoffMs: 1);
                bool saved = wb.Enqueue(PS(9011, 10));
                Check(saved == (failures == 2), "journal retry budget");
                Check(inner.SaveCalls == 3, "journal retries same entry");
                Check(wb.IsFaulted == !saved && wb.Pending == (saved ? 0 : 1), "journal retains exhausted entry");
                Check(wb.JournalFailedRequests == (saved ? 0 : 1), "journal failed request count");
                Check(wb.MaxFlushMs >= wb.LastFlushMs && wb.LastFlushMs >= 0, "journal flush timing");
                Check(wb.FailedBatches == 0 && wb.Dropped == 0, "journal does not use memory worker counters");
            }
            finally { File.Delete(path); }
        }
    }

    static void TestCommittedLoad()
    {
        FlakyStore inner = new FlakyStore();
        using Game.Persistence.WriteBehindPlayerStore wb = new Game.Persistence.WriteBehindPlayerStore(inner, flushIntervalMs: 60000);
        Check(wb.Enqueue(PS(9010, 10)) && wb.Flush(3000), "seed committed state");
        Check(wb.Enqueue(PS(9010, 20)), "queue newer state");
        Check(wb.LoadAsync(9010, CancellationToken.None).GetAwaiter().GetResult()?.Hp == 20, "pending read");
        Check(wb.LoadCommittedAsync(9010, CancellationToken.None).GetAwaiter().GetResult()?.Hp == 10, "committed read bypasses pending");
        Check(wb.Flush(3000), "drain newer state");
        Check(wb.LoadCommittedAsync(9010, CancellationToken.None).GetAwaiter().GetResult()?.Hp == 20, "committed read after drain");
    }

    static void TestWriteBehind()
    {
        FlakyStore fs = new FlakyStore();
        using (Game.Persistence.WriteBehindPlayerStore wb = new Game.Persistence.WriteBehindPlayerStore(fs, flushIntervalMs: 200, batchSize: 10, maxAttempts: 3, retryBackoffMs: 20))
        {
            wb.Enqueue(PS(1, 10)); wb.Enqueue(PS(1, 20)); wb.Enqueue(PS(1, 30));
            PlayerState? pend = wb.LoadAsync(1, CancellationToken.None).GetAwaiter().GetResult();
            Check(pend != null && pend.Hp == 30, "load sees the newest pending state before it reaches the db");
            Check(wb.Flush(3000), "flush drains the queue");
            Check(fs.Inner.Peek(1)?.Hp == 30 && fs.Inner.Count == 1, "same character is coalesced: only the newest state is written");
            Check(fs.Inner.Peek(1)!.Items.Count == 1 && fs.Inner.Peek(1)!.Items[0].Key == 1001, "items are saved");

            fs.FailNext = 2; wb.Enqueue(PS(2, 55));      // 묶음 저장과 한 명씩 저장이 한 번씩 실패한 뒤 다음 시도에서 성공한다
            Check(WaitFor(() => fs.Inner.Peek(2)?.Hp == 55), "a failed save is retried and lands once the db is back");
            Check(wb.Dropped == 0, "nothing dropped after a recovered failure");

            fs.FailNext = 0; fs.PoisonId = 666;
            long dropped0 = wb.Dropped;
            wb.Enqueue(PS(666, 1)); wb.Enqueue(PS(3, 77)); wb.Enqueue(PS(4, 78));
            Check(WaitFor(() => fs.Inner.Peek(3)?.Hp == 77 && fs.Inner.Peek(4)?.Hp == 78), "one poison record does not block the others (batch falls back to single saves)");
            Check(WaitFor(() => wb.Dropped == dropped0 + 1 && wb.Pending == 0), "the poison record is dropped after max attempts");

            fs.FailAll = true;
            Task<PlayerState?> failed = wb.LoadAsync(999, CancellationToken.None);
            Check(WaitFor(() => failed.IsCompleted) && failed.IsFaulted, "a db read failure surfaces as an error, not as 'new character'");
            fs.FailAll = false;

            Check(!wb.Enqueue(PS(5, 90)), "faulted store rejects new writes");
        }
        using (Game.Persistence.WriteBehindPlayerStore healthy = new Game.Persistence.WriteBehindPlayerStore(fs, flushIntervalMs: 60000))
        {
            PlayerState newer = PS(5, 90); newer.OwnershipEpoch = 2; newer.SaveRevision = 8;
            PlayerState older = PS(5, 10); older.OwnershipEpoch = 2; older.SaveRevision = 6;
            Check(healthy.Enqueue(newer) && healthy.Enqueue(older), "versioned enqueue");
            Check(healthy.LoadAsync(5, CancellationToken.None).GetAwaiter().GetResult()?.Hp == 90, "older queued state cannot replace newer");
            Check(healthy.FlushCharacter(5, 3000), "character flush drains pending state");
            Check(healthy.Enqueue(PS(6, 91)), "healthy store accepts shutdown write");
        }
        Check(fs.Inner.Peek(5)?.Hp == 90 && fs.Inner.Peek(6)?.Hp == 91, "flush and dispose preserve latest state");
    }

    // Gateway + 저장소: 떠날 때 상태가 저장되고, 새 Gateway(메모리 상태 없음)가 저장소에서 읽어 복원하며, 읽기 실패는 입장을 거부한다.
    // 저장소 장애(서킷 열림) 동안에는 저장을 버리지 않고 대기열에 둔다. 돌아오면 저장한다. 건별로 나눠 두드리지도 않는다.
    static void TestWriteBehindOutage()
    {
        FlakyStore fs = new FlakyStore { CircuitOpen = true };
        using (Game.Persistence.WriteBehindPlayerStore wb = new Game.Persistence.WriteBehindPlayerStore(fs, flushIntervalMs: 50, batchSize: 10, maxAttempts: 2, retryBackoffMs: 20))
        {
            wb.Enqueue(PS(1, 11)); wb.Enqueue(PS(2, 22)); wb.Enqueue(PS(3, 33));
            Check(WaitFor(() => fs.OpenRejects >= 6), "outage: the worker keeps trying while the circuit is open");
            Check(wb.Dropped == 0 && wb.Pending == 3, "outage: nothing dropped even after more failures than maxAttempts");
            Check(fs.SaveCalls == fs.OpenRejects && fs.Inner.Count == 0, "outage: rejected calls reached nothing");
            Check(wb.LoadAsync(2, CancellationToken.None).GetAwaiter().GetResult()?.Hp == 22, "outage: load still sees the pending state");
            fs.CircuitOpen = false;
            Check(WaitFor(() => fs.Inner.Peek(1)?.Hp == 11 && fs.Inner.Peek(2)?.Hp == 22 && fs.Inner.Peek(3)?.Hp == 33), "outage: queued states are saved once the db is back");
            Check(wb.Dropped == 0, "outage: still nothing dropped after recovery");
        }

        Core.Util.CircuitBreaker br = new Core.Util.CircuitBreaker(2, 10_000);
        Check(DbErrors.IsOutageCode(DbErrors.ServerGone) && DbErrors.IsOutageCode(DbErrors.CantConnectHost) && DbErrors.IsOutageCode(DbErrors.TooManyConnections), "connection errors count toward the circuit");
        Check(DbErrors.IsOutageCode(1042) && DbErrors.IsTransientCode(1042), "unable-to-connect (1042) is an outage");
        Check(!DbErrors.IsOutageCode(DbErrors.LockDeadlock) && !DbErrors.IsOutageCode(DbErrors.LockWaitTimeout) && !DbErrors.IsOutageCode(1062), "deadlock / lock wait / duplicate key do not count toward the circuit");
        Check(br.TryAllow(), "circuit starts closed");
    }

    static void TestSqlBatchAndFingerprint()
    {
        string[] cols = { "char_id", "slot", "item_id" };
        List<object?[]> rows = new List<object?[]> { new object?[] { 1UL, 0, 10 }, new object?[] { 1UL, 1, null } };
        SqlBatch b = new SqlBatch()
            .AddReplaceRows("player_items", "char_id", new List<object> { 1UL, 2UL }, cols, rows)
            .AddUpsertRows("players", new[] { "char_id", "hp" }, new[] { "char_id" }, new List<object?[]> { new object?[] { 1UL, 5 } });
        List<SqlBatch.Command> cmds = b.BuildCommands();
        Check(cmds.Count == 1 && cmds[0].StatementCount == 3, "SqlBatch packs delete + insert + upsert into one command");
        string sql = cmds[0].Sql;
        Check(sql.Contains("DELETE FROM `player_items` WHERE `char_id` IN (@s0_k0,@s0_k1);\nINSERT INTO `player_items`") && sql.Contains("(@s1_r0c0,@s1_r0c1,@s1_r0c2),(@s1_r1c0,@s1_r1c1,@s1_r1c2)") && sql.Contains("INSERT INTO `players` (`char_id`, `hp`) VALUES (@s2_r0c0,@s2_r0c1) ON DUPLICATE KEY UPDATE `hp` = VALUES(`hp`)"), "SqlBatch statement text and unique parameter prefixes");
        Check(cmds[0].ParameterCount == 2 + 6 + 2 && cmds[0].Statements.SelectMany(st => st.Names).Distinct().Count() == cmds[0].ParameterCount, "SqlBatch parameters are all uniquely named");
        Check(cmds[0].Statements.Any(st => { int i = Array.IndexOf(st.Names, "@s1_r1c2"); return i >= 0 && st.Values[i] == null; }), "SqlBatch keeps null values");

        Check(new SqlBatch().AddReplaceRows("t", "k", new List<object>(), cols, new List<object?[]>()).IsEmpty, "SqlBatch replace with no keys and no rows adds nothing");
        Check(new SqlBatch().AddReplaceRows("t", "k", new List<object> { 1UL }, cols, new List<object?[]>()).StatementCount == 1, "SqlBatch replace with no rows only deletes");
        bool bad = false;
        try { new SqlBatch().AddInsertRows("t", cols, new List<object?[]> { new object?[] { 1 } }); } catch (ArgumentException) { bad = true; }
        Check(bad, "SqlBatch rejects a row with the wrong width");

        // 문장이 많으면 명령을 나눈다(파라미터 한도 안에서), 순서는 유지된다.
        SqlBatch big = new SqlBatch();
        List<object?[]> many = new List<object?[]>();
        for (int i = 0; i < 4000; ++i) many.Add(new object?[] { (ulong)i, i, i, i });
        string[] c4 = { "a", "b", "c", "d" };
        for (int i = 0; i < 6; ++i) big.AddInsertRows("t", c4, many);        // 6 x 4000 x 4 = 96000 파라미터, 문장당 500행
        List<SqlBatch.Command> split = big.BuildCommands();
        Check(split.Count >= 4 && split.All(c => c.ParameterCount <= SqlBatch.MaxParametersPerCommand) && split.Sum(c => c.StatementCount) == big.StatementCount && split.Sum(c => c.ParameterCount) == 96000, "SqlBatch splits commands at the parameter limit");
        Check(split.All(c => c.Sql.Length <= SqlBatch.MaxCharsPerCommand + 4096), "SqlBatch splits commands at the size limit");

        Core.Util.Hash64 h1 = Core.Util.Hash64.Create(); h1.Add(1); h1.Add(2UL);
        Core.Util.Hash64 h2 = Core.Util.Hash64.Create(); h2.Add(1); h2.Add(2UL);
        Core.Util.Hash64 h3 = Core.Util.Hash64.Create(); h3.Add(2UL); h3.Add(1);
        Check(h1.Value == h2.Value && h1.Value != h3.Value, "Hash64 depends on values and order");

        Core.Util.FingerprintCache<ulong> fc = new Core.Util.FingerprintCache<ulong>(4, 3);
        ulong[] fp = { 1, 2, 3, 4 };
        Check(fc.Changed(7, fp) == 0xF, "FingerprintCache: unknown key = every section changed");
        fc.Commit(7, fp);
        Check(fc.Changed(7, fp) == 0 && fc.Changed(7, new ulong[] { 1, 9, 3, 8 }) == 0b1010, "FingerprintCache: only differing sections are flagged");
        fp[0] = 99;                                              // 건넨 배열을 나중에 바꿔도 기록은 영향받지 않는다
        Check(fc.Changed(7, new ulong[] { 1, 2, 3, 4 }) == 0, "FingerprintCache stores a copy");
        fc.Commit(8, fp); fc.Commit(9, fp); fc.Commit(10, fp);
        Check(fc.Count <= 3, "FingerprintCache is bounded");
        fc.Clear();
        Check(fc.Count == 0, "FingerprintCache clear");

        PlayerState a = PS(1, 50); a.Wallet.Add(new KeyValuePair<uint, uint>(1, 100)); a.Skills.Add(new KeyValuePair<uint, byte>(5, 1));
        ulong[] fa = Game.Persistence.PlayerStateFingerprint.Compute(a);
        PlayerState a2 = PS(1, 50); a2.Wallet.Add(new KeyValuePair<uint, uint>(1, 100)); a2.Skills.Add(new KeyValuePair<uint, byte>(5, 1));
        Check(fa.SequenceEqual(Game.Persistence.PlayerStateFingerprint.Compute(a2)), "PlayerState fingerprint is stable for equal states");
        a2.Hp = 51;
        ulong[] fb = Game.Persistence.PlayerStateFingerprint.Compute(a2);
        Check(fb[Game.Persistence.PlayerStateFingerprint.Player] != fa[Game.Persistence.PlayerStateFingerprint.Player] && fb[1] == fa[1] && fb[2] == fa[2] && fb[3] == fa[3], "hp change flags only the player row");
        a2.Hp = 50; a2.Wallet[0] = new KeyValuePair<uint, uint>(1, 101);
        ulong[] fw = Game.Persistence.PlayerStateFingerprint.Compute(a2);
        Check(fw[1] != fa[1] && fw[0] == fa[0] && fw[3] == fa[3], "wallet change flags only the wallet");
        a2.Wallet[0] = new KeyValuePair<uint, uint>(1, 100); a2.Items.Clear();
        Check(Game.Persistence.PlayerStateFingerprint.Compute(a2)[3] != fa[3], "removing items flags the item table");
        PlayerState e1 = new PlayerState { CharId = 1 }, e2 = new PlayerState { CharId = 1 }; e2.Wallet.Add(new KeyValuePair<uint, uint>(0, 0));
        Check(Game.Persistence.PlayerStateFingerprint.Compute(e1)[1] != Game.Persistence.PlayerStateFingerprint.Compute(e2)[1], "empty wallet differs from a zero entry");
    }

    static void TestDbReview2()
    {
        // 지문 캐시: 시간이 지난 항목 삭제, 접속 중(바뀐 것 없이 조회)인 항목은 유지, 상한 초과 시 오래된 것부터 90%까지
        long now = 0;
        Core.Util.FingerprintCache<ulong> fc = new Core.Util.FingerprintCache<ulong>(2, maxEntries: 10, ttlMs: 1000, clock: () => now);
        ulong[] h = { 1, 2 };
        fc.Commit(1, h); fc.Commit(2, h);
        now = 900;
        Check(fc.Changed(1, h) == 0, "cache: unchanged lookup keeps the entry alive");
        now = 1300;
        fc.Commit(3, h);                                         // 청소가 돈다(마지막 청소 후 ttl/4 경과)
        Check(fc.Changed(1, h) == 0 && fc.Changed(2, h) == 0b11 && fc.Count == 2, "cache: idle entry expired, touched entry kept (count " + fc.Count + ")");
        Core.Util.FingerprintCache<ulong> cap = new Core.Util.FingerprintCache<ulong>(1, maxEntries: 10, ttlMs: 0, clock: () => now);
        for (ulong k = 1; k <= 11; ++k) { now = (long)k; cap.Commit(k, new ulong[] { k }); }
        Check(cap.Count <= 9 && cap.Count >= 8 && cap.Changed(11, new ulong[] { 11 }) == 0 && cap.Changed(1, new ulong[] { 1 }) == 1, "cache: over the limit drops the oldest down to 90% (count " + cap.Count + ")");
        cap.Remove(11);
        Check(cap.Changed(11, new ulong[] { 11 }) == 1, "cache: remove");

        // SqlBatch: 키 없이 행만 주면 예외, 큰 문자열은 글자 수 한도에서 명령을 나눈다
        bool threw = false;
        try { new SqlBatch().AddReplaceRows("t", "k", new List<object>(), new[] { "a" }, new List<object?[]> { new object?[] { 1 } }); } catch (ArgumentException) { threw = true; }
        Check(threw, "SqlBatch replace: rows without keys is an error");
        SqlBatch big = new SqlBatch();
        string blob = new string('x', 300_000);
        for (int i = 0; i < 4; ++i) big.AddInsertRows("t", new[] { "a" }, new List<object?[]> { new object?[] { blob } });
        List<SqlBatch.Command> bc = big.BuildCommands();
        Check(bc.Count == 4 && bc.All(c => c.StatementCount == 1), "SqlBatch: long string values split commands by size (" + bc.Count + " commands)");
        SqlBatch bytes = new SqlBatch().AddInsertRows("t", new[] { "a" }, new List<object?[]> { new object?[] { new byte[200_000] }, new object?[] { new byte[200_000] } });
        Check(bytes.BuildCommands().Count == 1, "SqlBatch: a single statement is never split");

        // 지표: 작업별 히스토그램과 풀 고갈 계수
        Core.Util.MetricRegistry reg = new Core.Util.MetricRegistry();
        DbMetrics m = new DbMetrics(reg, 0, null, "t_x");
        m.Record("player.save", 5, false); m.Record("player.save", 7, false); m.Record("player.load", 3, false); m.PoolTimeout();
        Check(reg.Histogram("t_x_op_ms_player_save").Count == 2 && reg.Histogram("t_x_op_ms_player_load").Count == 1 && reg.Histogram("t_x_op_ms").Count == 3 && m.PoolExhausted == 1, "per-operation histograms and pool timeout counter");
        for (int i = 0; i < 200; ++i) m.Record("op" + i, 1, false);
        Check(reg.Histogram("t_x_op_ms").Count == 203, "operations beyond the histogram cap still count in the total");

        Check(DbErrors.IsCommandTimeoutMessage("The Command Timeout expired before the operation completed.") && !DbErrors.IsCommandTimeoutMessage("Connect Timeout expired.") && !DbErrors.IsCommandTimeoutMessage(null), "command timeout message detection");
        Check(DbErrors.IsPoolExhaustedMessage("Connect Timeout expired. All pooled connections are in use.") && !DbErrors.IsPoolExhaustedMessage("Unable to connect to any of the specified MySQL hosts.") && !DbErrors.IsPoolExhaustedMessage(null), "pool exhaustion message detection");

        // 마이그레이션 스크립트 목록(순수)
        List<MigrationScript> built = MigrationScripts.Build(new[]
        {
            new KeyValuePair<string, string>("002_b.sql", "B"), new KeyValuePair<string, string>("001_a.sql", "A"), new KeyValuePair<string, string>("notes.txt", "x"), new KeyValuePair<string, string>("bad.sql", "x"),
        });
        Check(built.Count == 2 && built[0].Version == 1 && built[1].Name == "b" && built[0].Checksum == SqlScript.Checksum("A"), "MigrationScripts.Build sorts and skips bad names");
        threw = false;
        try { MigrationScripts.Build(new[] { new KeyValuePair<string, string>("001_a.sql", "A"), new KeyValuePair<string, string>("1_b.sql", "B") }); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "MigrationScripts.Build rejects duplicate versions");
        List<MigrationScript> emb = MigrationScripts.FromAssembly(typeof(Game.Persistence.IPlayerStore).Assembly, "Game.Persistence.Schema.");
        Check(emb.Count >= 4 && emb[0].Version == 1 && emb[0].Name == "players" && emb[1].Version == 2 && SqlScript.Split(emb[1].Text).Count >= 3, "schema scripts are embedded in the Persistence assembly (" + emb.Count + ")");
        string? schemaDir = null;
        for (string? d = AppContext.BaseDirectory; d != null && schemaDir == null; d = Path.GetDirectoryName(d))
            if (Directory.Exists(Path.Combine(d, "Persistence", "Schema")))
                schemaDir = Path.Combine(d, "Persistence", "Schema");
        if (schemaDir != null)
        {
            List<MigrationScript> fromDir = MigrationScripts.FromDirectory(schemaDir);
            Check(fromDir.Count == emb.Count && fromDir.Zip(emb, (a, b) => a.Checksum == b.Checksum).All(x => x), "embedded scripts are identical to the files on disk");
        }
    }

    static void TestSqlBuilder()
    {
        string[] cols = { "char_id", "slot", "item_id" };
        Check(SqlBuilder.InsertRows("player_items", cols, 2) ==
            "INSERT INTO `player_items` (`char_id`, `slot`, `item_id`) VALUES (@r0c0,@r0c1,@r0c2),(@r1c0,@r1c1,@r1c2)", "SqlBuilder insert text");
        string up = SqlBuilder.UpsertRows("players", new[] { "char_id", "hp", "mp" }, new[] { "char_id" }, 1);
        Check(up == "INSERT INTO `players` (`char_id`, `hp`, `mp`) VALUES (@r0c0,@r0c1,@r0c2) ON DUPLICATE KEY UPDATE `hp` = VALUES(`hp`), `mp` = VALUES(`mp`)", "SqlBuilder upsert text");
        string noUpd = SqlBuilder.UpsertRows("t", new[] { "a", "b" }, new[] { "a", "b" }, 1);
        Check(noUpd.EndsWith("ON DUPLICATE KEY UPDATE `a` = `a`"), "SqlBuilder upsert with only key columns");
        Check(SqlBuilder.InsertRows("acct.ledger", new[] { "a" }, 1).StartsWith("INSERT INTO `acct`.`ledger` (`a`)"), "SqlBuilder schema-qualified table");
        Check(SqlBuilder.DeleteByKeys("acct.t", "k", 1) == "DELETE FROM `acct`.`t` WHERE `k` IN (@k0)", "SqlBuilder schema-qualified delete");
        bool threeThrew = false, dottedColThrew = false;
        try { SqlBuilder.Table("a.b.c"); } catch (ArgumentException) { threeThrew = true; }
        try { SqlBuilder.Ident("a.b"); } catch (ArgumentException) { dottedColThrew = true; }
        Check(threeThrew && dottedColThrew, "SqlBuilder rejects 3-part names and dotted column names");
        Check(SqlBuilder.DeleteByKeys("t", "k", 3) == "DELETE FROM `t` WHERE `k` IN (@k0,@k1,@k2)", "SqlBuilder delete text");

        bool threw = false;
        try { SqlBuilder.Ident("a`; DROP TABLE x; --"); } catch (ArgumentException) { threw = true; }
        Check(threw, "SqlBuilder rejects bad identifier");
        threw = false;
        try { SqlBuilder.Ident("1abc"); } catch (ArgumentException) { threw = true; }
        Check(threw, "SqlBuilder rejects leading digit");
        threw = false;
        try { SqlBuilder.UpsertRows("t", new[] { "a" }, new[] { "z" }, 1); } catch (ArgumentException) { threw = true; }
        Check(threw, "SqlBuilder rejects key not in columns");

        Check(SqlBuilder.RowsPerStatement(3) == SqlBuilder.DefaultMaxRows, "rows per statement default");
        Check(SqlBuilder.RowsPerStatement(10, 5000) * 10 <= SqlBuilder.MaxParameters, "rows per statement parameter cap");
        Check(SqlBuilder.RowsPerStatement(SqlBuilder.MaxParameters + 5) == 1, "rows per statement minimum 1");

        Check(DbErrors.IsTransientCode(DbErrors.LockDeadlock) && DbErrors.IsTransientCode(DbErrors.LockWaitTimeout), "deadlock / lock wait are transient");
        Check(!DbErrors.IsTransientCode(1062) && !DbErrors.IsTransientCode(1064), "duplicate key / syntax error are not transient");
    }

    static void TestSqlScriptAndMetrics()
    {
        Check(SqlScript.TryParseFileName("003_player_currency.sql", out int v, out string n) && v == 3 && n == "player_currency", "migration file name parse");
        Check(!SqlScript.TryParseFileName("readme.txt", out _, out _) && !SqlScript.TryParseFileName("x_abc.sql", out _, out _) && !SqlScript.TryParseFileName("000_zero.sql", out _, out _) && !SqlScript.TryParseFileName("004_.sql", out _, out _), "migration file name rejects");

        List<string> st = SqlScript.Split("-- c1\nCREATE TABLE a (x INT); /* c; */\n# c2; x\nINSERT INTO a VALUES ('a;b', \"c;d\", 'it''s');\nSET @s = 'x\\';y'; ;\n  ;DO 0");
        Check(st.Count == 4 && st[0] == "CREATE TABLE a (x INT)" && st[1] == "INSERT INTO a VALUES ('a;b', \"c;d\", 'it''s')" && st[2] == "SET @s = 'x\\';y'" && st[3] == "DO 0", "SqlScript.Split quotes/comments/empty");
        Check(SqlScript.Split("SELECT `a;b` FROM t").Count == 1, "SqlScript.Split backtick");
        List<string> ex = SqlScript.Split("/*!40101 SET NAMES utf8mb4 */;\nSELECT /*+ NO_ICP(t) */ 1; /* drop me */ DO 0");
        Check(ex.Count == 3 && ex[0] == "/*!40101 SET NAMES utf8mb4 */" && ex[1] == "SELECT /*+ NO_ICP(t) */ 1" && ex[2] == "DO 0", "SqlScript.Split keeps /*! and /*+ comments");
        Check(SqlScript.Split("  \n-- only comment\n").Count == 0, "SqlScript.Split empty");

        Check(SqlScript.Checksum("a\r\nb") == SqlScript.Checksum("\uFEFFa\nb") && SqlScript.Checksum("a") != SqlScript.Checksum("b") && SqlScript.Checksum("a").Length == 64, "checksum ignores BOM/CRLF");

        string? schemaDir = null;
        for (string? d = AppContext.BaseDirectory; d != null && schemaDir == null; d = Path.GetDirectoryName(d))
            if (Directory.Exists(Path.Combine(d, "Persistence", "Schema")))
                schemaDir = Path.Combine(d, "Persistence", "Schema");
        Check(schemaDir != null, "schema dir found");
        if (schemaDir != null)
        {
            int sum = 0;
            foreach (string f in Directory.GetFiles(schemaDir, "*.sql"))
            {
                bool ok = SqlScript.TryParseFileName(Path.GetFileName(f), out _, out _) && SqlScript.Split(File.ReadAllText(f)).Count > 0;
                if (!ok) Console.WriteLine("  bad schema file: " + f);
                sum += ok ? 1 : 0;
            }
            Check(sum == Directory.GetFiles(schemaDir, "*.sql").Length && sum >= 4, "real schema files parse");
        }

        Core.Util.MetricRegistry reg = new Core.Util.MetricRegistry();
        List<string> slow = new List<string>();
        DbMetrics m = new DbMetrics(reg, 100, slow.Add);
        m.Record("a", 5, false);
        m.Record("b", 150, false);
        m.Record("c", 100, true);
        m.Retry();
        Check(m.Ops == 3 && m.Errors == 1 && m.Slow == 2 && m.Retries == 1, "DbMetrics counters");
        Check(slow.Count == 2 && slow[0].Contains("op=b") && slow[1].Contains("op=c") && slow[1].Contains("failed"), "DbMetrics slow log");
        Core.Util.MetricRegistry reg2 = new Core.Util.MetricRegistry();
        DbMetrics a1 = new DbMetrics(reg2, 100, slow.Add, "db_a"), b1 = new DbMetrics(reg2, 100, slow.Add, "db_b");
        a1.Record("x", 1, false);
        Check(a1.Ops == 1 && b1.Ops == 0, "DbMetrics prefix keeps databases apart");
        DbMetrics off = new DbMetrics(new Core.Util.MetricRegistry(), 0, slow.Add);
        off.Record("z", 99999, false);
        Check(off.Slow == 0 && slow.Count == 2, "DbMetrics slow disabled");
    }

    static void TestPersistence()
    {
        string data = FindData();
        Game.Persistence.InMemoryPlayerStore store = new Game.Persistence.InMemoryPlayerStore();
        const ulong SeededId = 880002, NewId = 880003;

        using (GatewayServerMain gw = new GatewayServerMain())
        using (ZoneServerMain z1 = new ZoneServerMain())
        {
            Check(gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, PlayerStore = store, SaveFlushIntervalMs = 50 }), "gateway with a store starts");
            Check(z1.Start(new ZoneServerOptions { ZoneId = 1, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = (ushort)gw.ZoneEndPoint!.Port, GameDataDir = data, MetricsIntervalMs = 0 }), "zone starts (persistence test)");
            for (int i = 0; i < 200 && !z1.IsRegistered; ++i) Thread.Sleep(25);
            using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 8 });

            Client c = Connect(svc);
            Check(Login(c, NewId), "login new character");
            GwEnterZoneRes? r = Enter(c, 1, 1);
            Check(r != null && r.Value.Success == 1, "a character without a saved row enters normally");
            int maxHp = OnZone(z1, zz => zz.FindEntityBase(NewId)!.CombatStats.MaxHp);
            Check(OnZone(z1, zz => zz.FindEntityBase(NewId)!.Hp) == maxHp, "new character starts at full hp");
            c.Tx(new GwLeaveZoneReq());
            Check(WaitFor(() => store.Peek(NewId) != null), "leaving the zone writes the character to the store");

            // 저장소에 미리 넣어 둔 상태(예: 이전 접속 때 저장된 것)를 새로 접속하면 읽어 와 복원한다. Gateway 메모리에는 없다.
            store.SaveAsync(PS(SeededId, 50), CancellationToken.None).GetAwaiter().GetResult();
            Client c2 = Connect(svc);
            Check(Login(c2, SeededId), "login seeded character");
            GwEnterZoneRes? r2 = Enter(c2, 1, 1);
            Check(r2 != null && r2.Value.Success == 1, "seeded character enters");
            Check(OnZone(z1, zz => zz.FindEntityBase(SeededId)?.Hp ?? -1) == 50, "hp is restored from the store");
        }

        // 저장소 읽기가 실패하면 입장시키지 않는다(빈 상태로 들어가 좋은 데이터를 덮어쓰지 않도록).
        FlakyStore down = new FlakyStore { FailAll = true };
        using (GatewayServerMain gw = new GatewayServerMain())
        using (ZoneServerMain z1 = new ZoneServerMain())
        {
            Check(gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, PlayerStore = down }), "gateway with a failing store starts");
            Check(z1.Start(new ZoneServerOptions { ZoneId = 1, Capacity = 50, TickIntervalMs = 50, GatewayIp = "127.0.0.1", GatewayPort = (ushort)gw.ZoneEndPoint!.Port, GameDataDir = data, MetricsIntervalMs = 0 }), "zone starts (failing store test)");
            for (int i = 0; i < 200 && !z1.IsRegistered; ++i) Thread.Sleep(25);
            using ClientService svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 4 });
            Client c = Connect(svc);
            Check(Login(c, 880010), "login (failing store)");
            GwEnterZoneRes? r = Enter(c, 1, 1);
            Check(r != null && r.Value.Success == 0, "enter is refused when the store cannot be read");
            Check(OnZone(z1, zz => zz.PlayerCount) == 0, "and nobody was placed in the zone");
            down.FailAll = false;
            GwEnterZoneRes? r2 = Enter(c, 1, 1);
            Check(r2 != null && r2.Value.Success == 1, "after the db is back the same character can enter");
        }
    }

    sealed class FakeConfig : IServerConfig<int>
    {
        public bool Init(string path) => true;
        public bool Save(string path) => true;
        public void PrintInfo() { }
        public int ToOptions() => 0;
    }

    sealed class FakeHost : IServerHost
    {
        public void Stop() { }
        public void Dispose() { }
    }

    // 서버가 스스로 중단을 요청하면 종료 코드는 실패(-1)여야 한다. 프로세스 관리자가 정상 종료로 보고 재시작을 멈추지 않도록.
    static void AbortExitCode()
    {
        int code = ServerMain.Run<int>(new string[0], "none.json", () => new FakeConfig(), (_, _) => true, _ => new FakeHost(), _ => "abort requested by test");
        Check(code == -1, "ServerMain.Run returns -1 when the server aborts itself");
        int startFail = ServerMain.Run<int>(new string[0], "none.json", () => new FakeConfig(), (_, _) => true, _ => null);
        Check(startFail == -1, "ServerMain.Run returns -1 when start fails");
    }

    private sealed class AoiProbe : ZoneEntity
    {
        public readonly List<ulong> Entered = new List<ulong>();
        public readonly List<ulong> Left = new List<ulong>();
        public AoiProbe(ulong id, float x) : base(id, EntityType.Player)
        {
            SetStartPos(new Vec2(x, 5));
        }
        protected override void OnAoiEnter(ZoneEntity other) => Entered.Add(other.Id);
        protected override void OnAoiLeave(ZoneEntity other) => Left.Add(other.Id);
    }

    static void TestAoiCellDifference()
    {
        GridAOI<AoiProbe> aoi = new GridAOI<AoiProbe>();
        Check(!aoi.Init(0, 0, 100, 100, float.PositiveInfinity), "AOI rejects infinite cell size");
        Check(aoi.Init(0, 0, 100, 100, 10, 1, 0), "AOI initializes");
        AoiProbe left = new AoiProbe(1, 5);
        AoiProbe overlap = new AoiProbe(2, 15);
        AoiProbe right = new AoiProbe(3, 35);
        AoiProbe mover = new AoiProbe(4, 15);
        foreach (AoiProbe probe in new[] { left, overlap, right, mover })
            Check(aoi.Add(probe), "AOI adds probe");
        Check(!aoi.Init(0, 0, 100, 100, 10), "AOI rejects reinitialization with live entities");
        mover.Entered.Clear();
        mover.Left.Clear();
        mover.SetStartPos(new Vec2(25, 5));
        Check(aoi.Update(mover), "AOI crosses cell");
        Check(mover.Left.SequenceEqual(new ulong[] { 1 }), "AOI leaves only old strip");
        Check(mover.Entered.SequenceEqual(new ulong[] { 3 }), "AOI enters only new strip");
        mover.Entered.Clear();
        mover.Left.Clear();
        mover.SetStartPos(new Vec2(95, 95));
        Check(aoi.Update(mover), "AOI teleports");
        Check(mover.Left.SequenceEqual(new ulong[] { 2, 3 }) && mover.Entered.Count == 0, "AOI disjoint view preserves leave order");
    }

    static void TestZoneInboxBudget()
    {
        using ManualResetEventSlim entered = new ManualResetEventSlim();
        using ManualResetEventSlim release = new ManualResetEventSlim();
        using Zone zone = new Zone(new ZoneConfig { TickIntervalMs = 10, MaxInboxSize = 4, MaxJobsPerTick = 1 });
        List<int> order = new List<int>();
        Check(zone.Start(), "budget zone starts");
        try
        {
            Check(zone.Post(_ => { entered.Set(); release.Wait(); }), "blocking job accepted");
            if (!entered.Wait(5000))
            {
                Check(false, "blocking job entered");
                return;
            }
            for (int i = 0; i < 4; ++i)
            {
                int value = i;
                Check(zone.Post(_ => order.Add(value)), "normal job accepted");
            }
            Check(!zone.Post(_ => order.Add(-1)), "full inbox rejects normal job");
            Check(zone.PostControl(_ => order.Add(4)), "control job accepted despite full inbox");
            Check(zone.GetStats().PendingJobs == 5, "pending includes control job");
            release.Set();
            Check(SpinWait.SpinUntil(() => zone.GetStats().BudgetLimitedTicks > 0, 5000), "budget defers remaining jobs");
        }
        finally
        {
            release.Set();
            zone.Stop();
        }
        Check(order.SequenceEqual(new int[] { 0, 1, 2, 3, 4 }), "stop drains accepted jobs in FIFO order");
        Check(zone.GetStats().PendingJobs == 0, "pending zero after stop");
    }

    static void TestScratchListPool()
    {
        using (var outer = ListPool<ulong>.Lease())
        {
            outer.Value.Add(42);
            using (var inner = ListPool<ulong>.Lease())
            {
                Check(!ReferenceEquals(outer.Value, inner.Value), "nested scratch leases independent");
                Check(inner.Value.Count == 0, "scratch list initially empty");
                inner.Value.Add(99);
            }
            Check(outer.Value.Count == 1 && outer.Value[0] == 42, "nested lease preserves outer contents");
        }
        using var next = ListPool<ulong>.Lease();
        Check(next.Value.Count == 0, "returned scratch list cleared");
    }

    public static int Main(string[] args)
    {
        if (args.Length > 0 && (args[0] == "external-load" || args[0] == "authenticated-load")) return ExternalLoad(args);
        if (args.Length > 0 && args[0] == "load") return Load(args.Length > 1 ? int.Parse(args[1]) : 100, args.Length > 2 ? int.Parse(args[2]) : 10, args.Length > 3 ? int.Parse(args[3]) : 1);
        TestScratchListPool();
        Check(ZoneMetrics.CounterDelta(15, 10) == 5, "metrics counter delta");
        Check(ZoneMetrics.CounterDelta(1, 10) == 0, "metrics counter reset does not underflow");
        TestAoiCellDifference();
        TestZoneInboxBudget();
        AbortExitCode();
        SilentGateway();
        DuplicateZoneRetry();
        TestZoneZero();
        TestTerrainCheat();
        TestMonsterWindup();
        TestSkillBook();
        TestPotions();
        TestWriteBehind();
        TestWriteBehindResults();
        TestOwnershipAdapter();
        TestCommittedLoad();
        TestJournalOutageRetry();
        TestOwnedQueueDrain();
        TestMixedJournalQueue();
        TestOwnedAckPacket();
        TestOwnedSavePacket();
        TestOwnedRestorePacket();
        TestOwnedRestoreStaging();
        TestOwnedActivation();
        TestOwnedEntryAckWire();
        TestOwnedEntryCancellationFence();
        TestOwnedSessionBinding();
        TestOwnedFinalPayloadIdentity();
        TestStablePersistenceGuards();
        TestManagedAdmissionGuard();
        TestDurableOwnershipTransitions();
        TestCancelledActiveOwnership();
        byte[] ackBytes = new byte[ZoneStateSaveAck.PacketSize];
        new ZoneStateSaveAck { CharId = 7, OwnershipEpoch = 8, SaveRevision = 9 }.Write(ackBytes);
        Check(ZoneStateSaveAck.TryRead(ackBytes, out ZoneStateSaveAck ack) && ack.CharId == 7 && ack.OwnershipEpoch == 8 && ack.SaveRevision == 9, "save ack round trip");
        Check(!ZoneStateSaveAck.TryRead(ackBytes.AsSpan(0, ackBytes.Length - 1), out _), "save ack truncated rejected");
        TestWriteBehindOutage();
        TestPersistence();
        TestSqlBuilder();
        TestSqlBatchAndFingerprint();
        TestDbReview2();
        TestSqlScriptAndMetrics();
        TestLevel();
        TestEntryLevel();
        if (args.Length > 0 && args[0] == "chaos") return Chaos(args.Length > 1 ? int.Parse(args[1]) : 60, args.Length > 2 ? int.Parse(args[2]) : 20);
        string realData = FindData();
        string data = Path.Combine(Path.GetTempPath(), "travel_tests_data_" + Environment.ProcessId);
        Directory.CreateDirectory(data);
        foreach (string f in Directory.GetFiles(realData, "*.json")) File.Copy(f, Path.Combine(data, Path.GetFileName(f)), true);
        // 존별 규칙 시험용: 1 = 결투만, 2 = 결투 불가, 3 = 자유 PvP(결투 불가)
        File.WriteAllText(Path.Combine(data, "ZoneRule.json"), "{\"ZoneRule\":[{\"ZoneId\":1,\"AllowPvp\":false,\"AllowDuel\":true},{\"ZoneId\":2,\"AllowPvp\":false,\"AllowDuel\":false},{\"ZoneId\":3,\"AllowPvp\":true,\"AllowDuel\":false}]}");
        using GatewayServerMain gw = new GatewayServerMain();
        using ZoneServerMain z1 = new ZoneServerMain();
        using ZoneServerMain z2 = new ZoneServerMain();
        using ZoneServerMain z3 = new ZoneServerMain();
        ClientService? svc = null;
        try
        {
            Check(gw.Start(new GatewayOptions { ClientBindIp = "127.0.0.1", ClientPort = 0, ZoneBindIp = "127.0.0.1", ZonePort = 0, HeartbeatIntervalMs = 200, HeartbeatTimeoutMs = 5000 }), "gateway starts");
            int zp = gw.ZoneEndPoint!.Port;
            // 존 1: 동쪽 관문 안쪽(996,500)에서 입장한다. 존 2는 기본 위치.
            Check(z1.Start(new ZoneServerOptions { ZoneId = 1, Capacity = 50, TickIntervalMs = 10, GatewayIp = "127.0.0.1", GatewayPort = (ushort)zp, GameDataDir = data, SpawnX = 996, SpawnY = 500 }), "zone 1 starts (monsters, ZoneLink loaded)");
            Check(z2.Start(new ZoneServerOptions { ZoneId = 2, Capacity = 50, TickIntervalMs = 10, GatewayIp = "127.0.0.1", GatewayPort = (ushort)zp, GameDataDir = data, SpawnX = 100, SpawnY = 100 }), "zone 2 starts");
            Check(z3.Start(new ZoneServerOptions { ZoneId = 3, Capacity = 50, TickIntervalMs = 10, GatewayIp = "127.0.0.1", GatewayPort = (ushort)zp, GameDataDir = data, SpawnX = 100, SpawnY = 100 }), "zone 3 starts");
            for (int i = 0; i < 200 && !(z1.IsRegistered && z2.IsRegistered && z3.IsRegistered); ++i) Thread.Sleep(25);
            Check(z1.IsRegistered && z2.IsRegistered && z3.IsRegistered, "all zones registered");

            svc = new ClientService(gw.ClientEndPoint!, () => new Client(), new NetServiceOptions { MaxSessionCount = 16 });

            // ---- 1) 관문을 통한 존 이동
            Client a = Connect(svc);
            Check(Login(a, 7001), "login 7001");
            GwEnterZoneRes? e1 = Enter(a, 1, 1);
            Check(e1 != null && e1.Value.Success == 1, "enter zone 1");
            Check(e1 != null && Math.Abs(e1.Value.SpawnX - 996f) < 0.01f, "zone 1 spawn = test position (inside east gate)");

            int maxHp = OnZone(z1, zz => zz.FindEntityBase(7001)!.CombatStats.MaxHp);
            int hurt = OnZone(z1, zz =>
            {
                ZoneEntity p = zz.FindEntityBase(7001)!;
                zz.DealDamage(p, null, 37);
                ((ZonePlayer)p).Inventory.TryAdd(501, 3, out _);
                ((ZonePlayer)p).Inventory.TryAdd(777, 12, out _);
                return p.Hp;
            });
            Check(hurt == maxHp - 37, $"damage applied ({hurt} of {maxHp})");

            a.Tx(new GwLeaveZoneReq());
            Check(a.Take((ushort)GatewayPacketType.GwLeaveZoneRes) != null, "leave response");
            GwEnterZoneRes? e2 = Enter(a, 2, 1);            // 바로 이어서 입장: 존 1의 상태가 아직 안 왔어도 보류됐다가 이어진다
            Check(e2 != null && e2.Value.Success == 1, "enter zone 2 right after leaving");
            Check(e2 != null && Math.Abs(e2.Value.SpawnX - 14f) < 0.01f && Math.Abs(e2.Value.SpawnY - 500f) < 0.01f, $"arrival at gate target (14,500), got ({e2?.SpawnX},{e2?.SpawnY})");
            int hp2 = OnZone(z2, zz => zz.FindEntityBase(7001)?.Hp ?? -1);
            Check(hp2 == hurt, $"hp carried across zones (expected {hurt}, got {hp2})");
            (uint, uint) inv = OnZone(z2, zz => { ZonePlayer p = (ZonePlayer)zz.FindEntityBase(7001)!; return (p.Inventory.GetCount(501), p.Inventory.GetCount(777)); });
            Check(inv == (3u, 12u), $"inventory carried ({inv.Item1},{inv.Item2})");
            Vec2 spawnAfter = OnZone(z2, zz => zz.FindEntityBase(7001)!.SpawnPos);
            Check(Math.Abs(spawnAfter.X - 100f) < 0.01f, "respawn point stays the zone default");

            // ---- 2) 연결을 끊고 바로 다시 접속(존 2의 W 관문 밖이라 도착 지점은 없다)
            OnZone(z2, zz => { zz.DealDamage(zz.FindEntityBase(7001)!, null, 20); return 0; });
            int hp3 = OnZone(z2, zz => zz.FindEntityBase(7001)!.Hp);
            a.Disconnect(CloseReason.Local);
            Client b = Connect(svc);
            bool ok = false;
            for (int i = 0; i < 40 && !ok; ++i) { ok = Login(b, 7001); if (!ok) { b.Disconnect(CloseReason.Local); Thread.Sleep(50); b = Connect(svc); } }
            Check(ok, "relogin after disconnect");
            GwEnterZoneRes? e3 = Enter(b, 1, 1);
            Check(e3 != null && e3.Value.Success == 1, "re-enter zone 1");
            Check(e3 != null && Math.Abs(e3.Value.SpawnX - 996f) < 0.01f, "no stale arrival point (spawns at the zone's own start)");
            int hp4 = OnZone(z1, zz => zz.FindEntityBase(7001)?.Hp ?? -1);
            Check(hp4 == hp3, $"hp survives reconnect (expected {hp3}, got {hp4})");
            uint c501 = OnZone(z1, zz => ((ZonePlayer)zz.FindEntityBase(7001)!).Inventory.GetCount(501));
            Check(c501 == 3, $"inventory survives reconnect ({c501})");

            // ---- 3) 새 캐릭터는 가득 찬 체력
            Client n = Connect(svc);
            Check(Login(n, 7002), "login 7002");
            Check(Enter(n, 1, 1)?.Success == 1, "enter zone 1 (new char)");
            int hpN = OnZone(z1, zz => zz.FindEntityBase(7002)!.Hp);
            Check(hpN == maxHp, $"new character starts at full hp ({hpN}/{maxHp})");

            // ---- 3b) 연결을 끊은 클라이언트의 보류 입장이 정리되고, 같은 캐릭터가 다시 접속해도 정상 입장한다
            Client d = Connect(svc);
            Check(Login(d, 7003), "login 7003");
            Check(Enter(d, 1, 1)?.Success == 1, "7003 enter");
            d.Tx(new GwLeaveZoneReq());
            d.Tx(new GwEnterZoneReq { ZoneId = 2, HeroId = 1 });
            d.Tx(new GwEnterZoneReq { ZoneId = 2, HeroId = 1 });          // 보류 중 중복 입장: 한 번은 응답을 받아야 한다
            int responses = 0; byte[]? rr;
            while ((rr = d.Take((ushort)GatewayPacketType.GwEnterZoneRes, 3000)) != null) { ++responses; if (responses >= 2) break; }
            Check(responses >= 1, "duplicate enter during park gets a response");
            d.Disconnect(CloseReason.Local);

            // ---- 5) 결투: 신청/수락 전에는 서로 공격할 수 없고, 수락 뒤 시작하면 기존 전투 코드로 싸운다
            Client p1 = Connect(svc), p2 = Connect(svc);
            Check(Login(p1, 7101) && Login(p2, 7102), "login duelists");
            Check(Enter(p1, 1, 1)?.Success == 1 && Enter(p2, 1, 1)?.Success == 1, "duelists enter zone 1");
            Func<ulong, int> hpOf = id => OnZone(z1, zz => zz.FindEntityBase(id)?.Hp ?? -1);
            int hp2Before = hpOf(7102);
            p1.Tx(new ZcAttackReq { TargetId = 7102 });
            Thread.Sleep(300);
            Check(hpOf(7102) == hp2Before, "no pvp without a duel");

            DuelTx(p1, DuelAction.Request, 7102);
            Check(DuelRx(p1, DuelState.RequestSent) != null, "challenger gets RequestSent");
            Check(DuelRx(p2, DuelState.Requested)?.OpponentId == 7101, "target gets Requested from 7101");
            DuelTx(p2, DuelAction.Accept, 7101);
            Check(DuelRx(p1, DuelState.Countdown) != null && DuelRx(p2, DuelState.Countdown) != null, "countdown starts for both");
            p1.Tx(new ZcAttackReq { TargetId = 7102 });             // 카운트다운 중에는 아직 공격 불가
            Thread.Sleep(300);
            Check(hpOf(7102) == hp2Before, "no damage during countdown");
            Check(DuelRx(p1, DuelState.Started, 6000) != null && DuelRx(p2, DuelState.Started, 3000) != null, "duel starts after countdown");
            for (int i = 0; i < 5 && hpOf(7102) == hp2Before; ++i) { p1.Tx(new ZcAttackReq { TargetId = 7102 }); Thread.Sleep(400); }
            Check(hpOf(7102) < hp2Before, "damage lands on the duel opponent (existing combat code)");
            Client third = Connect(svc);
            Check(Login(third, 7103) && Enter(third, 1, 1)?.Success == 1, "third player enters");
            int hp3Before = hpOf(7103);
            for (int i = 0; i < 3; ++i) { p1.Tx(new ZcAttackReq { TargetId = 7103 }); Thread.Sleep(400); }
            Check(hpOf(7103) == hp3Before, "duelist cannot hit a bystander");
            DuelTx(third, DuelAction.Request, 7101);
            Check(DuelRx(third, DuelState.RejectBusy) != null, "busy duelist cannot be challenged");

            OnZone(z1, zz => { ZoneEntity v = zz.FindEntityBase(7102)!; zz.DealDamage(v, zz.FindEntityBase(7101), v.Hp + 1000); return 0; });
            ZcDuelNotify? ended = DuelRx(p1, DuelState.Ended);
            Check(ended != null && ended.Value.WinnerId == 7101, "duel ends with the killer as winner");
            Check(DuelRx(p2, DuelState.Ended)?.WinnerId == 7101, "loser is told the same winner");

            // 거절 / 기권 / 떠남
            Thread.Sleep(300);
            DuelTx(p1, DuelAction.Request, 7103);
            Check(DuelRx(third, DuelState.Requested) != null, "request to 7103");
            DuelTx(third, DuelAction.Decline, 7101);
            Check(DuelRx(p1, DuelState.Declined) != null, "decline reaches challenger");
            DuelTx(p1, DuelAction.Request, 7103);
            DuelRx(third, DuelState.Requested);
            DuelTx(third, DuelAction.Accept, 7101);
            Check(DuelRx(p1, DuelState.Started, 6000) != null, "second duel starts");
            DuelTx(third, DuelAction.Cancel, 0);
            ZcDuelNotify? ff = DuelRx(p1, DuelState.Cancelled);
            Check(ff != null && ff.Value.WinnerId == 7101, "forfeit gives the win to the other side");
            DuelTx(p1, DuelAction.Request, 7103);
            DuelRx(third, DuelState.Requested);
            third.Tx(new GwLeaveZoneReq());
            Check(DuelRx(p1, DuelState.OpponentLeft) != null, "leaving zone ends the pending duel");
            DuelTx(p1, DuelAction.Request, 999999);
            Check(DuelRx(p1, DuelState.RejectNoTarget) != null, "unknown target is rejected");

            // ---- 6) 존별 규칙: 입장 시 규칙 통지, 결투 불가 존의 거부, 자유 PvP 존의 직접 공격
            Client r1 = Connect(svc);
            Check(Login(r1, 7201), "login 7201");
            Check(Enter(r1, 2, 1)?.Success == 1, "7201 enters zone 2 (duel off)");
            Check(DuelRx(r1, DuelState.ZoneRules)?.RemainMs == 0, "zone 2 reports no pvp, no duel");
            Client r2 = Connect(svc);
            Check(Login(r2, 7202) && Enter(r2, 2, 1)?.Success == 1, "7202 enters zone 2");
            DuelTx(r1, DuelAction.Request, 7202);
            Check(DuelRx(r1, DuelState.RejectNotAllowed) != null, "duel refused in a no-duel zone");
            int hpSafe = OnZone(z2, zz => zz.FindEntityBase(7202)!.Hp);
            for (int i = 0; i < 4; ++i) { r1.Tx(new ZcAttackReq { TargetId = 7202 }); Thread.Sleep(400); }
            Check(OnZone(z2, zz => zz.FindEntityBase(7202)!.Hp) == hpSafe, "safe zone (no pvp, no duel): players cannot hurt each other"); 
            r1.Tx(new GwLeaveZoneReq()); r1.Take((ushort)GatewayPacketType.GwLeaveZoneRes);
            r2.Tx(new GwLeaveZoneReq()); r2.Take((ushort)GatewayPacketType.GwLeaveZoneRes);
            Check(Enter(r1, 3, 1)?.Success == 1 && Enter(r2, 3, 1)?.Success == 1, "both enter zone 3 (open pvp)");
            Check(DuelRx(r1, DuelState.ZoneRules)?.RemainMs == 1, "zone 3 reports pvp only");
            int hpR2 = OnZone(z3, zz => zz.FindEntityBase(7202)!.Hp);
            for (int i = 0; i < 5 && OnZone(z3, zz => zz.FindEntityBase(7202)!.Hp) == hpR2; ++i) { r1.Tx(new ZcAttackReq { TargetId = 7202 }); Thread.Sleep(400); }
            Check(OnZone(z3, zz => zz.FindEntityBase(7202)!.Hp) < hpR2, "free pvp zone lets players attack without a duel");
            Check(ZoneRuleTable.TryLoad(realData, 10, out ZoneRuleEntry? real10) && real10 != null && real10.AllowPvp && !real10.AllowDuel, "real data: zone 10 is the open pvp zone");
            Check(ZoneRuleTable.TryLoad(realData, 1, out ZoneRuleEntry? real1) && real1 != null && !real1.AllowPvp && !real1.AllowDuel, "real data: zone 1 is a safe zone (no pvp, no duel)");
            Check(ZoneRuleTable.TryLoad(realData, 2, out ZoneRuleEntry? real2) && real2 != null && !real2.AllowPvp && real2.AllowDuel, "real data: zone 2 is duel only");
            Check(ZoneRuleTable.TryLoad(realData, 999, out ZoneRuleEntry? none) && none == null, "no row = defaults");

            // ---- 7) 데이터 파일 검증: 존 규칙/관문 파일은 다른 게임 데이터처럼 엄격하게 읽는다
            string bad = Path.Combine(Path.GetTempPath(), "travel_tests_bad_" + Environment.ProcessId);
            Directory.CreateDirectory(bad);
            try
            {
                File.WriteAllText(Path.Combine(bad, "ZoneRule.json"), "{\"ZoneRule\":[{\"ZoneId\":1,\"AllowPvp\":false,\"AllowDuel\":true,\"Extra\":1}]}");
                Check(!ZoneRuleTable.TryLoad(bad, 1, out _), "zone rule: unknown key is rejected");
                File.WriteAllText(Path.Combine(bad, "ZoneRule.json"), "{\"ZoneRule\":[{\"ZoneId\":1,\"AllowPvp\":false,\"AllowDuel\":true},{\"ZoneId\":1,\"AllowPvp\":true,\"AllowDuel\":true}]}");
                Check(!ZoneRuleTable.TryLoad(bad, 1, out _), "zone rule: duplicate zone row is rejected");
                Check(ZoneRuleTable.TryLoad(bad, 2, out ZoneRuleEntry? other2) && other2 == null, "zone rule: other zone ignores the file");
                File.WriteAllText(Path.Combine(bad, "ZoneRule.json"), "{\"ZoneRule\":[{\"ZoneId\":1,\"AllowPvp\":\"yes\",\"AllowDuel\":true}]}");
                Check(!ZoneRuleTable.TryLoad(bad, 1, out _), "zone rule: wrong type is rejected");
                File.WriteAllText(Path.Combine(bad, "ZoneLink.json"), "{\"ZoneLink\":[{\"ZoneId\":1,\"Edge\":\"X\",\"Pos\":500,\"Width\":24,\"TargetZone\":2,\"TargetX\":14,\"TargetY\":500}]}");
                Check(ZoneLinkTable.Load(bad, 1) == null, "zone link: bad edge is rejected");
                File.WriteAllText(Path.Combine(bad, "ZoneLink.json"), "{\"ZoneLink\":[{\"ZoneId\":1,\"Edge\":\"E\",\"Pos\":500,\"Width\":0,\"TargetZone\":2,\"TargetX\":14,\"TargetY\":500}]}");
                Check(ZoneLinkTable.Load(bad, 1) == null, "zone link: zero width is rejected");
                Check(ZoneLinkTable.Load(realData, 1)?.Count > 0, "zone link: real data loads");
            }
            finally { Directory.Delete(bad, true); }

            // ---- 4) 다른 영웅으로 다시 들어오면 체력은 이어가지 않는다(가방은 유지)
            b.Tx(new GwLeaveZoneReq()); b.Take((ushort)GatewayPacketType.GwLeaveZoneRes);
            Check(Enter(b, 1, 3)?.Success == 1, "re-enter with another hero");
            int maxHp3 = OnZone(z1, zz => zz.FindEntityBase(7001)!.CombatStats.MaxHp);
            int hp5 = OnZone(z1, zz => zz.FindEntityBase(7001)!.Hp);
            Check(hp5 == maxHp3, $"other hero starts full ({hp5}/{maxHp3})");
            Check(OnZone(z1, zz => ((ZonePlayer)zz.FindEntityBase(7001)!).Inventory.GetCount(777)) == 12, "inventory kept across hero change");
        }
        catch (Exception ex) { ++s_fail; Console.WriteLine("EXCEPTION: " + ex); }
        finally { svc?.Close(); try { Directory.Delete(data, true); } catch (IOException) { } }
        Console.WriteLine($"passed {s_pass}, failed {s_fail}");
        return s_fail == 0 ? 0 : 1;
    }
}
