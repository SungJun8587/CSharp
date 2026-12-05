using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Game.Persistence;
using Game.ZoneCommon;

namespace Game.GatewayServer;

internal sealed class RemoteAccountClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new SemaphoreSlim(64);

    public RemoteAccountClient(Uri endpoint, string key)
    {
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = endpoint, Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.Add("X-Gateway-Key", key);
    }

    public async Task<AuthOutcome> AuthenticateAsync(string operation, RemoteAuthRequest request, CancellationToken ct)
    {
        if (!_gate.Wait(0)) return new AuthOutcome(AccountResult.Busy);
        try
        {
            using HttpResponseMessage response = await _http.PostAsJsonAsync("internal/auth/" + operation, request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new AuthOutcome(AccountResult.ServerError);
            RemoteAuthResponse? value = await response.Content.ReadFromJsonAsync<RemoteAuthResponse>(cancellationToken: ct).ConfigureAwait(false);
            if (value == null || !Enum.IsDefined(value.Result)) return new AuthOutcome(AccountResult.ServerError);
            if (value.Result != AccountResult.Ok) return new AuthOutcome(value.Result);
            if (value.AccountId == 0 || value.Token == null || System.Text.Encoding.UTF8.GetByteCount(value.Token) >= AccountLimits.TokenBytes || (operation == "login" && string.IsNullOrEmpty(value.Token))) return new AuthOutcome(AccountResult.ServerError);
            return new AuthOutcome(value.Result, value.AccountId, value.Token, value.ExpiresInSec);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return new AuthOutcome(AccountResult.ServerError);
        }
        finally { _gate.Release(); }
    }

    public void Dispose() => _http.Dispose();
}
