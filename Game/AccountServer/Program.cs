using System.Security.Cryptography;
using System.Text;
using Core.Util;
using Game.Persistence;
using Game.Persistence.MySql;
using Game.ZoneCommon;

var builder = WebApplication.CreateBuilder(args);
string Required(string key) => builder.Configuration[key] is string value && !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidOperationException($"Missing {key}");
string secret = Required("Account:AuthSecret");
string gatewayKey = Required("Account:GatewayKey");
if (secret.Length < 32 || gatewayKey.Length < 32 || secret == gatewayKey)
    throw new InvalidOperationException("Distinct secrets of at least 32 characters required.");
byte[] expected = SHA256.HashData(Encoding.UTF8.GetBytes(gatewayKey));
string connection = Required("Account:GameDB");
builder.WebHost.ConfigureKestrel(o =>
{
    o.Limits.MaxRequestBodySize = 4096;
    o.Limits.MaxConcurrentConnections = 1024;
    o.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddSingleton<MySqlAccountStore>(_ => new MySqlAccountStore(connection));
builder.Services.AddSingleton<AccountService>(sp => new AccountService(sp.GetRequiredService<MySqlAccountStore>(), new AuthTokenSigner(secret), new AccountOptions
{
    TokenTtlMs = builder.Configuration.GetValue<long>("Account:TokenTtlSec", 43200) * 1000L
}));
var app = builder.Build();
var tickets = new Game.AccountServer.SharedGameTickets(connection);
var directGate = new SemaphoreSlim(64);
var internalGate = new SemaphoreSlim(64);
_ = app.Services.GetRequiredService<AccountService>();
app.Use(async (context, next) =>
{
    if (!context.Request.IsHttps || (context.Request.Path.StartsWithSegments("/internal") && !context.Request.Path.StartsWithSegments("/internal/world") && (!context.Request.Headers.TryGetValue("X-Gateway-Key", out var key) || key.Count != 1 || !CryptographicOperations.FixedTimeEquals(expected, SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString()))))))
    {
        context.Response.StatusCode = 403;
        return;
    }
    context.Response.Headers.CacheControl = "no-store";
    await next(context);
});
app.MapPost("/internal/auth/{operation}", async (string operation, RemoteAuthRequest request, AccountService service, CancellationToken ct) =>
{
    if (builder.Configuration.GetValue<bool>("Account:TicketOnly") && operation != "ticket")
        return Results.Json(RemoteAuthResponse.From(new AuthOutcome(AccountResult.Disabled)));
    if (string.IsNullOrWhiteSpace(request.RemoteKey) || request.RemoteKey.Length > 128)
        return Results.BadRequest();
    if (!internalGate.Wait(0)) return Results.Json(RemoteAuthResponse.From(new AuthOutcome(AccountResult.Busy)));
    try
    {
        AuthOutcome result = operation switch
        {
        "register" => await service.RegisterAsync(request.Name, request.Password, request.RemoteKey, ct),
        "login" => await service.LoginAsync(request.Name, request.Password, request.RemoteKey, ct),
        "token" => await service.TokenLoginAsync(request.Token, request.RemoteKey, ct),
        "ticket" => await tickets.ConsumeAsync(request.Token, ct),
        _ => new AuthOutcome(AccountResult.Disabled)
    };
        return Results.Json(RemoteAuthResponse.From(result));
    }
    catch (MySqlConnector.MySqlException) { return Results.Json(RemoteAuthResponse.From(new AuthOutcome(AccountResult.Busy))); }
    finally { internalGate.Release(); }
});
app.MapPost("/auth/{operation}", async (string operation, RemoteAuthRequest request, AccountService service, HttpContext context, CancellationToken ct) =>
{
    if (!directGate.Wait(0)) return Results.Json(new { Result = AccountResult.Busy });
    try
    {
        string remote = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        AuthOutcome result = operation switch
        {
            "register" => await service.RegisterAsync(request.Name, request.Password, remote, ct),
            "login" => await service.LoginAsync(request.Name, request.Password, remote, ct),
            "token" => await service.TokenLoginAsync(request.Token, remote, ct),
            _ => new AuthOutcome(AccountResult.Disabled)
        };
        string ticket = "";
        if (result.Result == AccountResult.Ok && operation != "register")
        {
            ticket = await tickets.IssueAsync(result.AccountId, ct);
            if (ticket.Length == 0) result = new AuthOutcome(AccountResult.Busy);
        }
        context.Response.Headers.CacheControl = "no-store";
        return Results.Json(new { result.Result, result.AccountId, result.Token, result.ExpiresInSec, Ticket = ticket });
    }
    catch (MySqlConnector.MySqlException) { return Results.Json(new { Result = AccountResult.Busy }); }
    finally { directGate.Release(); }
});
Game.AccountServer.RedisWorldDirectory.Map(app, builder.Configuration);
app.Run();
