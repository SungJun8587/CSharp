// AccountService.cs : 계정 가입/로그인/토큰/캐릭터 만들기 규칙. 소켓을 모르고 IAccountStore 만 안다(그래서 DB 없이 시험한다).
// 비밀번호 해시는 일부러 느려서(수십 ms) 호출한 쪽 스레드를 막는다: Gateway 는 패킷 처리 스레드가 아니라 작업 스레드에서 부른다.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Core.Util;
using Game.ZoneCommon;

namespace Game.Persistence;

public sealed class AccountOptions
{
    public int PasswordIterations = PasswordHasher.DefaultIterations;
    public int MaxCharactersPerAccount = 5;                         // AccountLimits.MaxListed 이하
    public long TokenTtlMs = 12L * 3600 * 1000;                     // 비밀번호 로그인 때 주는 재접속 토큰의 유효 시간
    public int LoginAttemptsPerMinutePerName = 6;                   // 같은 계정 이름으로 시도할 수 있는 횟수(성공 포함)
    public int LoginAttemptsPerMinutePerRemote = 30;                // 같은 접속 주소에서 시도할 수 있는 횟수(가입 포함)
    public int MaxConcurrentHashes = Math.Max(1, Environment.ProcessorCount / 2);   // 동시에 돌릴 비밀번호 해시 수(해시는 CPU 를 오래 쓰므로 여러 주소에서 몰려도 스레드 풀을 채우지 못하게)
    public int MaxQueuedHashes = 64;                                // 해시 차례를 기다릴 수 있는 요청 수. 넘으면 TooManyAttempts 로 바로 거절한다
    public Func<uint, bool>? IsValidHero;                           // null 이면 0 이 아닌 값은 모두 허용(영웅 데이터는 존 서버가 최종 판정)
    public Func<long> NowMs = TimeUtil.NowMillis;                   // 벽시계(UTC ms): 토큰 발급/만료처럼 프로세스 밖과 비교하는 시각
    public Func<long> MonotonicMs = TimeUtil.MonotonicNowMillis;    // 단조 시계(ms): 시도 제한/스윕처럼 경과 시간만 보는 곳(시계가 조정돼도 토큰 보충이 흔들리지 않는다)
}

public readonly struct AuthOutcome
{
    public readonly AccountResult Result;
    public readonly ulong AccountId;
    public readonly string Token;           // 비밀번호 로그인에 성공했을 때만 채워진다
    public readonly uint ExpiresInSec;
    public AuthOutcome(AccountResult result, ulong accountId = 0, string token = "", uint expiresInSec = 0)
    { Result = result; AccountId = accountId; Token = token; ExpiresInSec = expiresInSec; }
}

public sealed class AccountService
{
    public const int MinAccountName = 4, MaxAccountName = 16, MinPassword = 8, MaxPassword = 64, MinCharName = 2, MaxCharName = 12;

    private readonly IAccountStore _store;
    private readonly AuthTokenSigner _signer;
    private readonly AccountOptions _o;
    private readonly long _tokenTtlMs;
    private readonly KeyedRateLimiter<string> _byName, _byRemote;
    private readonly Lazy<string> _dummyHash;                       // 없는 계정에도 같은 시간만큼 해시를 계산해, 응답 시간으로 계정 존재 여부가 새지 않게 한다
    private long _lastSweepMs;
    private readonly SemaphoreSlim _hashGate;
    private int _hashInFlight;                                      // 해시 중이거나 차례를 기다리는 요청 수

    public AccountService(IAccountStore store, AuthTokenSigner signer, AccountOptions? options = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _signer = signer ?? throw new ArgumentNullException(nameof(signer));
        _o = options ?? new AccountOptions();
        _tokenTtlMs = _o.TokenTtlMs;
        if (_tokenTtlMs < 1000 || _tokenTtlMs > 30L * 24 * 3600 * 1000)
            throw new ArgumentOutOfRangeException(nameof(options), "Invalid token lifetime.");
        if (_o.MaxCharactersPerAccount < 1 || _o.MaxCharactersPerAccount > AccountLimits.MaxListed)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxCharactersPerAccount 는 1~" + AccountLimits.MaxListed);
        _byName = new KeyedRateLimiter<string>(Math.Max(1, _o.LoginAttemptsPerMinutePerName), Math.Max(1, _o.LoginAttemptsPerMinutePerName) / 60.0);
        _byRemote = new KeyedRateLimiter<string>(Math.Max(1, _o.LoginAttemptsPerMinutePerRemote), Math.Max(1, _o.LoginAttemptsPerMinutePerRemote) / 60.0);
        _hashGate = new SemaphoreSlim(Math.Max(1, _o.MaxConcurrentHashes));
        _dummyHash = new Lazy<string>(() => PasswordHasher.Hash("dummy-password-for-timing", _o.PasswordIterations), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    // ---------------------------------------------------------------- 형식 검사 (패킷 처리 스레드에서 불러도 싸다)

    /// <summary>계정 이름 형식(영문/숫자/밑줄 4~16자)을 검사하고 소문자로 정규화한다.</summary>
    public static bool TryNormalizeAccountName(string? name, out string normalized)
    {
        normalized = "";
        if (name == null || name.Length < MinAccountName || name.Length > MaxAccountName)
            return false;
        foreach (char c in name)
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_'))
                return false;
        normalized = name.ToLowerInvariant();
        return true;
    }

    public static bool IsValidPassword(string? password)
    {
        if (password == null || password.Length < MinPassword || password.Length > MaxPassword)
            return false;
        foreach (char c in password)
            if (char.IsControl(c))
                return false;
        return true;
    }

    /// <summary>캐릭터 이름: 글자(한글 포함)와 숫자 2~12자. 공백/기호/제어 문자는 거부한다.</summary>
    public static bool IsValidCharName(string? name)
    {
        if (name == null || name.Length < MinCharName || name.Length > MaxCharName)
            return false;
        foreach (char c in name)
            if (!char.IsLetterOrDigit(c) || char.IsSurrogate(c))
                return false;
        return true;
    }

    // ---------------------------------------------------------------- 가입/로그인

    public async Task<AuthOutcome> RegisterAsync(string? name, string? password, string remoteKey, CancellationToken ct = default)
    {
        if (!AllowRemote(remoteKey)) return new AuthOutcome(AccountResult.TooManyAttempts);
        if (!TryNormalizeAccountName(name, out string n)) return new AuthOutcome(AccountResult.InvalidName);
        if (!IsValidPassword(password)) return new AuthOutcome(AccountResult.InvalidPassword);
        try
        {
            (bool ran, string hash) = await HashedAsync(() => PasswordHasher.Hash(password!, _o.PasswordIterations), ct).ConfigureAwait(false);
            if (!ran) return new AuthOutcome(AccountResult.TooManyAttempts);
            ulong id = await _store.CreateAccountAsync(n, hash, ct).ConfigureAwait(false);
            return id == 0 ? new AuthOutcome(AccountResult.NameTaken) : new AuthOutcome(AccountResult.Ok, id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogManager.Error("[AccountService] register failed: {0}", e.GetType().Name);
            return new AuthOutcome(AccountResult.ServerError);
        }
    }

    /// <summary>이름+비밀번호 로그인. 성공하면 재접속용 토큰을 함께 준다. 이름이 없는 것과 비밀번호가 틀린 것은 같은 BadCredentials 다.</summary>
    public async Task<AuthOutcome> LoginAsync(string? name, string? password, string remoteKey, CancellationToken ct = default)
    {
        if (!AllowRemote(remoteKey)) return new AuthOutcome(AccountResult.TooManyAttempts);
        if (!TryNormalizeAccountName(name, out string n) || password == null || password.Length > MaxPassword)
            return new AuthOutcome(AccountResult.BadCredentials);      // 형식이 틀린 이름은 있을 수 없으므로 DB 에 가지 않는다
        if (!AllowName(n)) return new AuthOutcome(AccountResult.TooManyAttempts);
        try
        {
            AccountInfo? a = await _store.FindByNameAsync(n, ct).ConfigureAwait(false);
            if (a == null)
            {
                (bool ranDummy, _) = await HashedAsync(() => PasswordHasher.Verify(password, _dummyHash.Value), ct).ConfigureAwait(false);
                return new AuthOutcome(ranDummy ? AccountResult.BadCredentials : AccountResult.TooManyAttempts);
            }
            (bool ranVerify, bool good) = await HashedAsync(() => PasswordHasher.Verify(password, a.PasswordHash), ct).ConfigureAwait(false);
            if (!ranVerify)
                return new AuthOutcome(AccountResult.TooManyAttempts);
            if (!good)
                return new AuthOutcome(AccountResult.BadCredentials);

            if (PasswordHasher.NeedsRehash(a.PasswordHash, _o.PasswordIterations))
            {
                try
                {
                    (bool ranHash, string newHash) = await HashedAsync(() => PasswordHasher.Hash(password, _o.PasswordIterations), ct).ConfigureAwait(false);
                    if (ranHash)        // 바쁘면 이번에는 건너뛴다(다음 로그인에서 다시 시도한다)
                        await _store.UpdatePasswordHashAsync(a.AccountId, newHash, ct).ConfigureAwait(false);
                }
                catch (Exception e) when (e is not OperationCanceledException) { LogManager.Warning("[AccountService] rehash save failed: {0}", e.GetType().Name); }
            }
            ct.ThrowIfCancellationRequested();
            long exp = checked(_o.NowMs() + _tokenTtlMs);
            string token = _signer.Issue(a.AccountId.ToString(System.Globalization.CultureInfo.InvariantCulture), exp);
            return new AuthOutcome(AccountResult.Ok, a.AccountId, token, (uint)Math.Min(uint.MaxValue, _tokenTtlMs / 1000));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogManager.Error("[AccountService] login failed: {0}", e.GetType().Name);
            return new AuthOutcome(AccountResult.ServerError);
        }
    }

    /// <summary>재접속 토큰으로 로그인한다. 토큰이 가리키는 계정이 아직 있어야 한다.</summary>
    public async Task<AuthOutcome> TokenLoginAsync(string? token, string remoteKey, CancellationToken ct = default)
    {
        if (!AllowRemote(remoteKey)) return new AuthOutcome(AccountResult.TooManyAttempts);
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(token) || token.Length > AccountLimits.TokenBytes) return new AuthOutcome(AccountResult.InvalidToken);
        TokenStatus st = _signer.Verify(token, _o.NowMs(), out string accountIdText);
        if (st == TokenStatus.Expired) return new AuthOutcome(AccountResult.TokenExpired);
        if (st != TokenStatus.Ok || !ulong.TryParse(accountIdText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ulong id) || id == 0)
            return new AuthOutcome(AccountResult.InvalidToken);
        try
        {
            AccountInfo? a = await _store.GetAsync(id, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            st = _signer.Verify(token, _o.NowMs(), out _);
            if (st == TokenStatus.Expired) return new AuthOutcome(AccountResult.TokenExpired);
            return a == null || a.AccountId != id || st != TokenStatus.Ok ? new AuthOutcome(AccountResult.InvalidToken) : new AuthOutcome(AccountResult.Ok, id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogManager.Error("[AccountService] token login failed: {0}", e.GetType().Name);
            return new AuthOutcome(AccountResult.ServerError);
        }
    }

    // ---------------------------------------------------------------- 캐릭터

    public async Task<(AccountResult Result, IReadOnlyList<CharacterInfo> Chars)> ListCharactersAsync(ulong accountId, CancellationToken ct = default)
    {
        try
        {
            return (AccountResult.Ok, await _store.ListCharactersAsync(accountId, ct).ConfigureAwait(false));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogManager.Error("[AccountService] list characters failed: {0}", e.GetType().Name);
            return (AccountResult.ServerError, Array.Empty<CharacterInfo>());
        }
    }

    public async Task<CreateCharacterOutcome> CreateCharacterAsync(ulong accountId, string? name, uint heroId, CancellationToken ct = default)
    {
        if (!IsValidCharName(name)) return new CreateCharacterOutcome(AccountResult.InvalidCharName);
        if (heroId == 0 || (_o.IsValidHero != null && !_o.IsValidHero(heroId))) return new CreateCharacterOutcome(AccountResult.InvalidHero);
        try
        {
            return await _store.CreateCharacterAsync(accountId, name!, heroId, _o.MaxCharactersPerAccount, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogManager.Error("[AccountService] create character failed: {0}", e.GetType().Name);
            return new CreateCharacterOutcome(AccountResult.ServerError);
        }
    }

    /// <summary>이 계정의 캐릭터를 읽는다(없거나 남의 것이면 null). 저장소 오류는 예외로 올린다(호출자가 ServerError 로 답한다).</summary>
    public Task<CharacterInfo?> GetCharacterAsync(ulong accountId, ulong charId, CancellationToken ct = default) => _store.GetCharacterAsync(accountId, charId, ct);

    // ---------------------------------------------------------------- 해시 동시성 제한

    /// <summary>
    /// 해시 작업을 동시 실행 상한(MaxConcurrentHashes) 안에서 돌린다. 기다리는 요청이 MaxQueuedHashes 를 넘으면 실행하지 않고 (false, 기본값)을 돌려준다.
    /// </summary>
    private async Task<(bool Ran, T Value)> HashedAsync<T>(Func<T> work, CancellationToken ct)
    {
        if (Interlocked.Increment(ref _hashInFlight) > Math.Max(1, _o.MaxConcurrentHashes) + Math.Max(0, _o.MaxQueuedHashes))
        {
            Interlocked.Decrement(ref _hashInFlight);
            return (false, default!);
        }
        try
        {
            await _hashGate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            Interlocked.Decrement(ref _hashInFlight);
            throw;
        }
        try
        {
            return (true, work());
        }
        finally
        {
            _hashGate.Release();
            Interlocked.Decrement(ref _hashInFlight);
        }
    }

    // ---------------------------------------------------------------- 시도 제한

    private bool AllowRemote(string remoteKey)
    {
        SweepOccasionally();
        return _byRemote.TryTake(remoteKey ?? "", _o.MonotonicMs());
    }

    private bool AllowName(string name) => _byName.TryTake(name, _o.MonotonicMs());

    private void SweepOccasionally()
    {
        long now = _o.MonotonicMs(), last = Interlocked.Read(ref _lastSweepMs);
        if (now - last < 60_000 || Interlocked.CompareExchange(ref _lastSweepMs, now, last) != last)
            return;
        _byName.Sweep(now, 10 * 60_000);
        _byRemote.Sweep(now, 10 * 60_000);
    }
}
