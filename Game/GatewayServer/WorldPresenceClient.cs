using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Core.Util;

namespace Game.GatewayServer;

internal sealed class WorldPresenceClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly Uri _root;
    private readonly Guid _instance = Guid.NewGuid();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    private WorldPresenceClient(Uri root, string key, Func<int> count)
    {
        _root = root;
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(3) };
        _http.DefaultRequestHeaders.Add("X-World-Key", key);
        _loop = RunAsync(count);
    }

    public static WorldPresenceClient? Start(Func<int> count)
    {
        var url = global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "World.Endpoint");
        var id = global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "World.Id");
        var key = global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "World.Key");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(key)) return null;
        return new WorldPresenceClient(new Uri(root, "/internal/world/" + Uri.EscapeDataString(id) + "/"), key, count);
    }

    private async Task RunAsync(Func<int> count)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var response = await _http.PostAsJsonAsync(new Uri(_root, "pulse"), new { InstanceId = _instance, Clients = count(), ZoneEndpoint = global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "World.StagingZoneEndpoint") }, _stop.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
            }
            catch (Exception ex) when (!_stop.IsCancellationRequested)
            {
                LogManager.Warning("[WorldPresence] heartbeat failed: {0}", ex.GetType().Name);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { break; }
            try { await Task.Delay(5000, _stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _loop.GetAwaiter().GetResult(); }
        catch (Exception ex) { LogManager.Warning("[WorldPresence] stop: {0}", ex.GetType().Name); }
        try
        {
            using var response = _http.DeleteAsync(new Uri(_root, "presence/" + _instance.ToString("D"))).GetAwaiter().GetResult();
        }
        catch (Exception ex) { LogManager.Warning("[WorldPresence] unregister: {0}", ex.GetType().Name); }
        _http.Dispose();
        _stop.Dispose();
    }
}
