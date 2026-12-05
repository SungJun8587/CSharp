using System.Net;
using System.Security.Cryptography;
using System.Text;
using StackExchange.Redis;

namespace Game.AccountServer;

internal static class RedisWorldDirectory
{
    private sealed record WorldEntry(string Id, string Host, int Port, string Database);
    private sealed record GatewayPulse(Guid InstanceId, int Clients, string? ZoneEndpoint);

    public static void Map(WebApplication app, IConfiguration config)
    {
        if (!config.GetValue<bool>("World:Enabled")) return;
        string key = config["World:GatewayKey"] ?? "";
        string connection = config["World:Redis"] ?? "";
        var worlds = config.GetSection("World:Entries").Get<WorldEntry[]>() ?? Array.Empty<WorldEntry>();
        if (key.Length < 32 || string.IsNullOrWhiteSpace(connection) || worlds.Length == 0 || worlds.Any(w => string.IsNullOrWhiteSpace(w.Id) || w.Id.Length > 64 || w.Id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_') || string.IsNullOrWhiteSpace(w.Host) || string.IsNullOrWhiteSpace(w.Database) || w.Port is < 1 or > 65535) || worlds.Select(w => w.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != worlds.Length || worlds.Select(w => w.Database).Distinct(StringComparer.OrdinalIgnoreCase).Count() != worlds.Length)
            throw new InvalidOperationException("Invalid World configuration.");
        byte[] expected = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        bool Authorized(HttpContext context) => context.Request.Headers.TryGetValue("X-World-Key", out var supplied) && supplied.Count == 1 && CryptographicOperations.FixedTimeEquals(expected, SHA256.HashData(Encoding.UTF8.GetBytes(supplied.ToString())));
        var options = ConfigurationOptions.Parse(connection);
        options.AbortOnConnectFail = false;
        options.AsyncTimeout = 2000;
        options.ConnectTimeout = 2000;
        var redis = ConnectionMultiplexer.Connect(options);
        app.Lifetime.ApplicationStopped.Register(redis.Dispose);
        var db = redis.GetDatabase();
        string Prefix(string id) => "game:world:{" + id + "}:presence:";
        // A sorted set holds expiration times; a hash holds counts. Both share a cluster slot.
        const string Pulse = "local t=redis.call('TIME'); local now=t[1]*1000+math.floor(t[2]/1000); local dead=redis.call('ZRANGEBYSCORE',KEYS[1],'-inf',now); for _,v in ipairs(dead) do redis.call('HDEL',KEYS[2],v); redis.call('HDEL',KEYS[3],v) end; redis.call('ZREMRANGEBYSCORE',KEYS[1],'-inf',now); if not redis.call('ZSCORE',KEYS[1],ARGV[1]) and redis.call('ZCARD',KEYS[1])>=256 then return 0 end; redis.call('ZADD',KEYS[1],now+15000,ARGV[1]); redis.call('HSET',KEYS[2],ARGV[1],ARGV[2]); redis.call('HSET',KEYS[3],ARGV[1],ARGV[3]); redis.call('PEXPIRE',KEYS[3],30000); redis.call('PEXPIRE',KEYS[1],30000); redis.call('PEXPIRE',KEYS[2],30000); return 1";
        const string Status = "local t=redis.call('TIME'); local now=t[1]*1000+math.floor(t[2]/1000); local live=redis.call('ZRANGEBYSCORE',KEYS[1],'('..now,'+inf'); local total=0; for _,v in ipairs(live) do local n=redis.call('HGET',KEYS[2],v); if not n then return redis.error_reply('missing presence count') end; total=total+tonumber(n) end; return {#live,total}";
        RedisKey[] Keys(string id) => new RedisKey[] { Prefix(id) + "expiry", Prefix(id) + "clients", Prefix(id) + "endpoints" };
        app.MapGet("/worlds", () => worlds.Select(w => new { w.Id, w.Host, w.Port }));
        app.MapGet("/internal/world/{id}", (string id, HttpContext context) =>
        {
            if (!Authorized(context)) return Results.StatusCode(403);
            var world = worlds.SingleOrDefault(w => w.Id == id);
            return world is null ? Results.NotFound() : Results.Json(world);
        });
        app.MapGet("/world-status", async () =>
        {
            try
            {
                var result = new List<object>();
                foreach (var world in worlds)
                {
                    var values = (RedisResult[]) (await db.ScriptEvaluateAsync(Status, Keys(world.Id)))!;
                    long instances = (long)values[0];
                    result.Add(new { world.Id, Online = instances > 0, Clients = instances > 0 ? (long?) (long)values[1] : null, Instances = instances });
                }
                return Results.Json(result);
            }
            catch (RedisException) { return Results.StatusCode(503); }
        });
        app.MapPost("/internal/world/{id}/pulse", async (string id, GatewayPulse pulse, HttpContext context) =>
        {
            if (!Authorized(context)) return Results.StatusCode(403);
            if (!worlds.Any(w => w.Id == id)) return Results.NotFound();
            if (pulse.InstanceId == Guid.Empty || pulse.Clients < 0) return Results.BadRequest();
            if (!string.IsNullOrEmpty(pulse.ZoneEndpoint) && (!IPEndPoint.TryParse(pulse.ZoneEndpoint, out var endpoint) || !IPAddress.IsLoopback(endpoint.Address) || endpoint.Port == 0)) return Results.BadRequest();
            try
            {
                long accepted = (long)await db.ScriptEvaluateAsync(Pulse, Keys(id), new RedisValue[] { pulse.InstanceId.ToString("N"), pulse.Clients, pulse.ZoneEndpoint ?? "" });
                return accepted == 1 ? Results.NoContent() : Results.StatusCode(503);
            }
            catch (RedisException) { return Results.StatusCode(503); }
        });
        app.MapGet("/internal/world/{id}/gateways", async (string id, HttpContext context) =>
        {
            if (!Authorized(context)) return Results.StatusCode(403);
            if (!worlds.Any(w => w.Id == id)) return Results.NotFound();
            try
            {
                const string script = "local t=redis.call('TIME'); local now=t[1]*1000+math.floor(t[2]/1000); local result={}; for _,v in ipairs(redis.call('ZRANGEBYSCORE',KEYS[1],'('..now,'+inf')) do local e=redis.call('HGET',KEYS[3],v); if e and e~='' then table.insert(result,e) end end; return result";
                var entries = (RedisResult[])(await db.ScriptEvaluateAsync(script, Keys(id)))!;
                return Results.Json(entries.Select(e => (string)e!).Distinct().ToArray());
            }
            catch (RedisException) { return Results.StatusCode(503); }
        });
        app.MapDelete("/internal/world/{id}/presence/{instance:guid}", async (string id, Guid instance, HttpContext context) =>
        {
            if (!Authorized(context)) return Results.StatusCode(403);
            if (!worlds.Any(w => w.Id == id)) return Results.NotFound();
            try
            {
                await db.ScriptEvaluateAsync("redis.call('ZREM',KEYS[1],ARGV[1]); redis.call('HDEL',KEYS[2],ARGV[1]); redis.call('HDEL',KEYS[3],ARGV[1]); return 1", Keys(id), new RedisValue[] { instance.ToString("N") });
                return Results.NoContent();
            }
            catch (RedisException) { return Results.StatusCode(503); }
        });
    }
}
