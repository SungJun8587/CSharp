using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;

namespace Game.ZoneServer;

internal static class GatewayDiscovery
{
    internal static IReadOnlyList<IPEndPoint> Load()
    {
        string? url = global::Game.Configuration.FeatureJson.Text("ZoneServer.Features.json", "World.Endpoint");
        string? id = global::Game.Configuration.FeatureJson.Text("ZoneServer.Features.json", "World.Id");
        string? key = global::Game.Configuration.FeatureJson.Text("ZoneServer.Features.json", "World.Key");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(id) || string.IsNullOrEmpty(key) || key.Length < 32)
            throw new InvalidOperationException("Invalid discovery configuration.");
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 65536 };
        http.DefaultRequestHeaders.Add("X-World-Key", key);
        using var response = http.GetAsync(new Uri(root, "/internal/world/" + Uri.EscapeDataString(id) + "/gateways")).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        var values = response.Content.ReadFromJsonAsync<string[]>().GetAwaiter().GetResult() ?? throw new InvalidOperationException("Missing discovery response.");
        var endpoints = new List<IPEndPoint>();
        foreach (string value in values)
        {
            if (!IPEndPoint.TryParse(value, out var endpoint) || !IPAddress.IsLoopback(endpoint.Address) || endpoint.Port == 0)
                throw new InvalidOperationException("Invalid discovery endpoint.");
            endpoints.Add(endpoint);
        }
        return endpoints;
    }
}
