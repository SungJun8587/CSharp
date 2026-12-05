using System;
using System.Net.Http;
using System.Text.Json;
using Core.Util;
#if USE_MYSQL
using MySqlConnector;
#endif

namespace Game.GatewayServer;

internal static class WorldDirectoryCheck
{
    public static bool Validate(string connectionString)
    {
        string? url = global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "World.Endpoint");
        string? id = global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "World.Id");
        string? key = global::Game.Configuration.FeatureJson.Text("GatewayServer.Features.json", "World.Key");
        if (string.IsNullOrEmpty(url) && string.IsNullOrEmpty(id) && string.IsNullOrEmpty(key)) return true;
#if USE_MYSQL
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(id) || id.Length > 64 || key == null || key.Length < 32) return false;
            using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(root, "/internal/world/" + Uri.EscapeDataString(id)));
            request.Headers.Add("X-World-Key", key);
            using var response = http.Send(request);
            if (!response.IsSuccessStatusCode) return false;
            using var stream = response.Content.ReadAsStream();
            using var json = JsonDocument.Parse(stream);
            var database = new MySqlConnectionStringBuilder(connectionString).Database;
            return !string.IsNullOrWhiteSpace(database) && json.RootElement.GetProperty("id").GetString() == id && json.RootElement.GetProperty("database").GetString() == database;
        }
        catch (Exception ex)
        {
            LogManager.Error("[WorldDirectoryCheck] rejected: {0}", ex.GetType().Name);
            return false;
        }
#else
        return false;
#endif
    }
}
