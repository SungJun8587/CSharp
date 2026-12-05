using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Core.Net;
using Game.Generated;
using Game.ZoneCommon;

namespace Game.ZoneServer;

// Transport-only staging harness. Never admits or restores a character.
internal static class MultiGatewayProbe
{
    internal static int Run(string[] args)
    {
        string secret = global::Game.Configuration.FeatureJson.Text("ZoneServer.Features.json", "Diagnostics.ProbeSecret") ?? "";
        if (args.Length < 6 || args.Length > 20 || args[1] != "--confirm-staging" || !uint.TryParse(args[2], out uint zoneId) || zoneId == 0 || !int.TryParse(args[3], out int seconds) || seconds < 10 || seconds > 3600 || secret.Length < 32)
        {
            Console.Error.WriteLine("multi-gateway-probe --confirm-staging ZONE_ID SECONDS 127.0.0.1:7100 127.0.0.1:7200 [...]; set GAME_ZONE_PROBE_SECRET");
            return 2;
        }
        var endpoints = new HashSet<IPEndPoint>();
        for (int i = 4; i < args.Length; ++i)
        {
            if (!IPEndPoint.TryParse(args[i], out IPEndPoint? endpoint) || !IPAddress.IsLoopback(endpoint.Address) || endpoint.Port == 0 || !endpoints.Add(endpoint)) return 2;
        }
        byte[] key = ZoneAuth.KeyFrom(secret)!;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var tasks = new List<Task<bool>>();
        foreach (IPEndPoint endpoint in endpoints) tasks.Add(WatchAsync(endpoint, zoneId, key, stop.Token));
        bool[] results = Task.WhenAll(tasks).GetAwaiter().GetResult();
        return Array.TrueForAll(results, static value => value) ? 0 : 1;
    }

    private static async Task<bool> WatchAsync(IPEndPoint endpoint, uint zoneId, byte[] key, CancellationToken stop)
    {
        int registrations = 0;
        int failures = 0;
        int delay = 500;
        while (!stop.IsCancellationRequested)
        {
            var service = new ClientService(endpoint, () => new ProbeSession(zoneId, key), new NetServiceOptions { MaxSessionCount = 1, NoDelay = true, KeepAlive = true });
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter(5000);
                var session = (ProbeSession)await service.ConnectAsync(deadline.Token).ConfigureAwait(false);
                if (!await session.Registered.Task.WaitAsync(deadline.Token).ConfigureAwait(false)) throw new InvalidOperationException("registration failed");
                ++registrations;
                delay = 500;
                Console.WriteLine($"{endpoint} registered count={registrations}");
                while (!stop.IsCancellationRequested)
                {
                    if (!session.IsConnected || session.Closed.Task.IsCompleted) throw new InvalidOperationException("link lost");
                    if (!session.SendPacket(new ZoneHeartbeat { ZoneId = zoneId, UserCount = 0 })) throw new InvalidOperationException("heartbeat send failed");
                    await Task.Delay(Volatile.Read(ref session.IntervalMs), stop).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                ++failures;
                Console.WriteLine($"{endpoint} retry count={failures} reason={ex.GetType().Name}");
            }
            finally
            {
                if (!service.Close())
                {
                    ++failures;
                    Console.Error.WriteLine($"{endpoint} close timeout");
                }
            }
            try { await Task.Delay(delay + Random.Shared.Next(250), stop).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            delay = Math.Min(delay * 2, 5000);
        }
        Console.WriteLine($"{endpoint} summary registrations={registrations} failures={failures}");
        return registrations > 0 && failures == 0;
    }

    private sealed class ProbeSession : PacketSession
    {
        private readonly uint _zoneId;
        private readonly byte[] _key;
        private int _challenge;
        internal int IntervalMs = 1000;
        internal readonly TaskCompletionSource<bool> Registered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<bool> Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal ProbeSession(uint zoneId, byte[] key) : base(2048)
        {
            _zoneId = zoneId;
            _key = key;
        }

        protected override int MaxRecvPacketSize => ProtocolConst.MaxServerPacketBytes;
        protected override void OnDisconnected(CloseReason reason)
        {
            Closed.TrySetResult(true);
            Registered.TrySetResult(false);
        }

        protected override void OnRecvPacket(ReadOnlySpan<byte> packet)
        {
            if (packet.Length >= 4 && PacketIO.ReadSize(packet) == packet.Length)
            {
                var type = (ZoneServerPacketType)PacketIO.ReadType(packet);
                if (type == (ZoneServerPacketType)ZoneAuthPacketType.Challenge && Interlocked.Exchange(ref _challenge, 1) == 0 && ZoneAuth.TryReadChallenge(packet, out ReadOnlySpan<byte> challenge))
                {
                    if (Send(ZoneAuth.BuildAuth(ZoneAuth.ComputeMac(_key, challenge))) && this.SendPacket(new ZoneRegisterReq { ProtocolVersion = ProtocolConst.ZoneProtocolVersion, ZoneId = _zoneId, Kind = (byte)ZoneKind.Field, Capacity = 1, ServerName = "TransportProbe" })) return;
                }
                else if (type == ZoneServerPacketType.ZoneRegisterRes && Volatile.Read(ref _challenge) == 1 && !Registered.Task.IsCompleted && ZoneRegisterRes.TryRead(packet, out ZoneRegisterRes res) && res.Success != 0)
                {
                    Volatile.Write(ref IntervalMs, (int)Math.Clamp(res.HeartbeatIntervalMs, 200u, 30000u));
                    Registered.TrySetResult(true);
                    return;
                }
            }
            // Reject every gameplay packet, including restore and enter.
            Disconnect(CloseReason.ProtocolError);
        }
    }
}
