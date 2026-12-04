// AccountService 단위 시험(메모리 저장소, 낮은 해시 반복 횟수).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Core.Util;
using Game.Persistence;
using Game.ZoneCommon;

namespace Game.AccountTests;

internal static class ServiceTests
{
    private const string Remote = "10.0.0.1";

    private static AccountService Make(out InMemoryAccountStore store, Func<long>? now = null, int perName = 6, int perRemote = 1000, long ttlMs = 60_000)
    {
        store = new InMemoryAccountStore();
        return new AccountService(store, new AuthTokenSigner("test-secret-0123456789abcdef"), new AccountOptions
        {
            PasswordIterations = 1000, MaxCharactersPerAccount = 3, TokenTtlMs = ttlMs,
            LoginAttemptsPerMinutePerName = perName, LoginAttemptsPerMinutePerRemote = perRemote,
            IsValidHero = id => id >= 1 && id <= 4, NowMs = now ?? TimeUtil.NowMillis, MonotonicMs = now ?? TimeUtil.MonotonicNowMillis,
        });
    }

    public static async Task Run()
    {
        Check_Validation();

        AccountService s = Make(out InMemoryAccountStore store);
        AuthOutcome r = await s.RegisterAsync("Alice_01", "password1", Remote);
        Program.Check("가입: 성공하고 계정 ID 를 준다", r.Result == AccountResult.Ok && r.AccountId != 0);
        Program.Check("가입: 이름은 대소문자 구분 없이 중복 거부", (await s.RegisterAsync("ALICE_01", "otherpass1", Remote)).Result == AccountResult.NameTaken);
        Program.Check("가입: 이름/비밀번호 형식 오류", (await s.RegisterAsync("ab", "password1", Remote)).Result == AccountResult.InvalidName
            && (await s.RegisterAsync("bob!", "password1", Remote)).Result == AccountResult.InvalidName
            && (await s.RegisterAsync("bobby", "short", Remote)).Result == AccountResult.InvalidPassword
            && (await s.RegisterAsync("bobby", new string('p', 65), Remote)).Result == AccountResult.InvalidPassword);
        Program.Check("저장된 것은 비밀번호가 아니라 해시", (await store.FindByNameAsync("alice_01", default))!.PasswordHash.StartsWith("pbkdf2-sha256$", StringComparison.Ordinal));

        AuthOutcome ok = await s.LoginAsync("alice_01", "password1", Remote);
        Program.Check("로그인: 맞는 비밀번호는 성공 + 토큰", ok.Result == AccountResult.Ok && ok.AccountId == r.AccountId && ok.Token.Length > 0 && ok.ExpiresInSec == 60);
        Program.Check("로그인: 이름은 대소문자 무시", (await s.LoginAsync("ALICE_01", "password1", Remote)).Result == AccountResult.Ok);
        AuthOutcome wrong = await s.LoginAsync("alice_01", "password2", Remote);
        AuthOutcome none = await s.LoginAsync("nobody1", "password1", Remote);
        Program.Check("로그인: 틀린 비밀번호와 없는 계정은 같은 결과(존재 여부가 새지 않음)", wrong.Result == AccountResult.BadCredentials && none.Result == AccountResult.BadCredentials && wrong.Token == "" && none.Token == "");

        // 토큰
        AuthOutcome t = await s.TokenLoginAsync(ok.Token, Remote);
        Program.Check("토큰 로그인: 성공(토큰은 다시 주지 않는다)", t.Result == AccountResult.Ok && t.AccountId == r.AccountId && t.Token == "");
        Program.Check("토큰 로그인: 변조/쓰레기는 거부", (await s.TokenLoginAsync(ok.Token + "x", Remote)).Result == AccountResult.InvalidToken
            && (await s.TokenLoginAsync("", Remote)).Result == AccountResult.InvalidToken && (await s.TokenLoginAsync(null, Remote)).Result == AccountResult.InvalidToken
            && (await s.TokenLoginAsync(new string('a', 300), Remote)).Result == AccountResult.InvalidToken);
        AccountService other = Make(out _);                      // 다른 서버(다른 저장소)지만 같은 비밀이면 서명은 통과해도 계정이 없다
        Program.Check("토큰 로그인: 가리키는 계정이 없으면 거부", (await other.TokenLoginAsync(ok.Token, Remote)).Result == AccountResult.InvalidToken);
        long clock = TimeUtil.NowMillis();
        AccountService timed = Make(out _, () => clock, ttlMs: 1000);
        await timed.RegisterAsync("carol_1", "password1", Remote);
        AuthOutcome tok = await timed.LoginAsync("carol_1", "password1", Remote);
        clock += 999; bool before = (await timed.TokenLoginAsync(tok.Token, Remote)).Result == AccountResult.Ok;
        clock += 2; bool after = (await timed.TokenLoginAsync(tok.Token, Remote)).Result == AccountResult.TokenExpired;
        Program.Check("토큰 로그인: 만료 시각 전에는 통과, 지나면 TokenExpired", before && after);

        bool invalidTtl = false;
        try { Make(out _, ttlMs: 0); }
        catch (ArgumentOutOfRangeException) { invalidTtl = true; }
        Program.Check("invalid token lifetime rejected", invalidTtl);

        // 시도 제한
        long c2 = TimeUtil.NowMillis();
        AccountService lim = Make(out _, () => c2, perName: 3);
        await lim.RegisterAsync("dave_1", "password1", Remote);
        List<AccountResult> rs = new List<AccountResult>();
        for (int i = 0; i < 5; ++i) rs.Add((await lim.LoginAsync("dave_1", "bad-password", Remote)).Result);
        Program.Check("시도 제한: 같은 이름으로 연속 실패하면 TooManyAttempts", rs.Take(3).All(x => x == AccountResult.BadCredentials) && rs.Skip(3).All(x => x == AccountResult.TooManyAttempts));
        Program.Check("시도 제한: 제한 중에는 맞는 비밀번호도 막힌다", (await lim.LoginAsync("dave_1", "password1", Remote)).Result == AccountResult.TooManyAttempts);
        c2 += 61_000;
        Program.Check("시도 제한: 시간이 지나면 풀린다", (await lim.LoginAsync("dave_1", "password1", Remote)).Result == AccountResult.Ok);
        // 시도 제한은 단조 시계를 쓴다: 벽시계가 거꾸로 가도 토큰 보충은 단조 시계의 경과만 따른다.
        long wall = TimeUtil.NowMillis(), mono = 1_000_000;
        AccountService mlim = new AccountService(new InMemoryAccountStore(), new AuthTokenSigner("test-secret-0123456789abcdef"), new AccountOptions
        {
            PasswordIterations = 1000, LoginAttemptsPerMinutePerName = 2, LoginAttemptsPerMinutePerRemote = 1000, NowMs = () => wall, MonotonicMs = () => mono,
        });
        await mlim.RegisterAsync("frank_1", "password1", Remote);
        await mlim.LoginAsync("frank_1", "bad-password", Remote);
        bool blocked = (await mlim.LoginAsync("frank_1", "bad-password", Remote)).Result == AccountResult.TooManyAttempts
            || (await mlim.LoginAsync("frank_1", "bad-password", Remote)).Result == AccountResult.TooManyAttempts;
        wall -= 3_600_000;                  // 벽시계가 한 시간 뒤로 감 (단조 시계는 그대로)
        bool stillBlocked = (await mlim.LoginAsync("frank_1", "password1", Remote)).Result == AccountResult.TooManyAttempts;
        mono += 61_000;
        bool freed = (await mlim.LoginAsync("frank_1", "password1", Remote)).Result == AccountResult.Ok;
        Program.Check("시도 제한: 벽시계 후퇴와 무관하게 단조 시계 경과로만 풀린다", blocked && stillBlocked && freed);
        AccountService lr = Make(out _, () => c2, perRemote: 2);
        bool a1 = (await lr.RegisterAsync("erin_1", "password1", "9.9.9.9")).Result == AccountResult.Ok, a2 = (await lr.RegisterAsync("erin_2", "password1", "9.9.9.9")).Result == AccountResult.Ok;
        Program.Check("시도 제한: 같은 주소의 가입/로그인도 제한, 다른 주소는 별개", a1 && a2 && (await lr.RegisterAsync("erin_3", "password1", "9.9.9.9")).Result == AccountResult.TooManyAttempts
            && (await lr.RegisterAsync("erin_3", "password1", "8.8.8.8")).Result == AccountResult.Ok);

        // 해시 동시성: 상한 1 + 대기 0 이면 한 번에 하나만 해시하고 나머지는 바로 TooManyAttempts(스레드 풀을 해시로 채우지 않는다)
        AccountService gate = new AccountService(new InMemoryAccountStore(), new AuthTokenSigner("test-secret-0123456789abcdef"), new AccountOptions
        {
            MaxConcurrentHashes = 1, MaxQueuedHashes = 0, LoginAttemptsPerMinutePerRemote = 1000,
        });
        Task<AuthOutcome>[] burst = new Task<AuthOutcome>[8];
        for (int i = 0; i < burst.Length; ++i)
        {
            string nm = "gate_" + i;
            burst[i] = Task.Run(() => gate.RegisterAsync(nm, "password1", "7.7.7." + nm));
        }
        AuthOutcome[] got = await Task.WhenAll(burst);
        int okCount = got.Count(x => x.Result == AccountResult.Ok), busy = got.Count(x => x.Result == AccountResult.TooManyAttempts);
        Program.Check("해시 동시성: 동시에 몰리면 하나만 해시하고 나머지는 TooManyAttempts", okCount >= 1 && busy >= 1 && okCount + busy == burst.Length);
        Program.Check("해시 동시성: 끝난 뒤에는 다시 받는다(자리가 새지 않는다)", (await gate.RegisterAsync("gate_after", "password1", "7.7.7.99")).Result == AccountResult.Ok
            && (await gate.LoginAsync("gate_after", "password1", "7.7.7.99")).Result == AccountResult.Ok);
        AccountService queued = new AccountService(new InMemoryAccountStore(), new AuthTokenSigner("test-secret-0123456789abcdef"), new AccountOptions
        {
            MaxConcurrentHashes = 1, MaxQueuedHashes = 16, LoginAttemptsPerMinutePerRemote = 1000,
        });
        Task<AuthOutcome>[] waits = new Task<AuthOutcome>[6];
        for (int i = 0; i < waits.Length; ++i)
        {
            string nm = "wait_" + i;
            waits[i] = Task.Run(() => queued.RegisterAsync(nm, "password1", "6.6.6." + nm));
        }
        Program.Check("해시 동시성: 대기 칸이 있으면 차례를 기다려 모두 처리한다", (await Task.WhenAll(waits)).All(x => x.Result == AccountResult.Ok));

        // 캐릭터
        ulong acc = r.AccountId;
        CreateCharacterOutcome c = await s.CreateCharacterAsync(acc, "용사", 1);
        Program.Check("캐릭터: 만들기 성공(ID 는 10^10 이상)", c.Result == AccountResult.Ok && c.Character != null && c.Character.CharId >= InMemoryAccountStore.FirstCharId && c.Character.HeroId == 1 && c.Character.AccountId == acc);
        Program.Check("캐릭터: 이름 중복(대소문자 무시)/형식/영웅 오류", (await s.CreateCharacterAsync(acc, "용사", 2)).Result == AccountResult.CharNameTaken
            && (await s.CreateCharacterAsync(acc, "a b", 1)).Result == AccountResult.InvalidCharName && (await s.CreateCharacterAsync(acc, "x", 1)).Result == AccountResult.InvalidCharName
            && (await s.CreateCharacterAsync(acc, "Hero2", 99)).Result == AccountResult.InvalidHero && (await s.CreateCharacterAsync(acc, "Hero2", 0)).Result == AccountResult.InvalidHero);
        await s.CreateCharacterAsync(acc, "Hero2", 2); await s.CreateCharacterAsync(acc, "Hero3", 3);
        Program.Check("캐릭터: 계정당 한도(3)", (await s.CreateCharacterAsync(acc, "Hero4", 4)).Result == AccountResult.CharLimit);
        var (lres, chars) = await s.ListCharactersAsync(acc);
        Program.Check("캐릭터: 목록은 만든 순서", lres == AccountResult.Ok && chars.Select(x => x.Name).SequenceEqual(new[] { "용사", "Hero2", "Hero3" }));

        AuthOutcome bob = await s.RegisterAsync("bobby_1", "password1", Remote);
        CharacterInfo mine = chars[0];
        Program.Check("소유: 자기 캐릭터만 읽힌다", (await s.GetCharacterAsync(acc, mine.CharId))?.HeroId == 1 && await s.GetCharacterAsync(bob.AccountId, mine.CharId) == null && await s.GetCharacterAsync(acc, 12345) == null);
        Program.Check("캐릭터: 다른 계정은 같은 이름을 쓸 수 없다(이름은 서버 전체에서 유일)", (await s.CreateCharacterAsync(bob.AccountId, "용사", 1)).Result == AccountResult.CharNameTaken);
        Program.Check("캐릭터: 없는 계정으로는 만들 수 없다", (await s.CreateCharacterAsync(987654, "Ghost1", 1)).Result == AccountResult.NotAuthenticated);

        // 동시에 만들어도 한도를 넘지 않는다
        AccountService par = Make(out InMemoryAccountStore pstore);
        AuthOutcome pa = await par.RegisterAsync("frank_1", "password1", Remote);
        CreateCharacterOutcome[] outs = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => par.CreateCharacterAsync(pa.AccountId, "Par" + i, 1)));
        Program.Check("동시 생성: 한도(3)를 넘지 않는다", outs.Count(o => o.Result == AccountResult.Ok) == 3 && outs.Count(o => o.Result == AccountResult.CharLimit) == 9 && (await pstore.ListCharactersAsync(pa.AccountId, default)).Count == 3);
        AuthOutcome[] dups = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => par.RegisterAsync("same_name", "password1", Remote)));
        Program.Check("동시 가입: 같은 이름은 하나만 성공", dups.Count(o => o.Result == AccountResult.Ok) == 1 && dups.Count(o => o.Result == AccountResult.NameTaken) == 7);
    }

    private static void Check_Validation()
    {
        Program.Check("검증: 계정 이름", AccountService.TryNormalizeAccountName("AbC_123", out string n) && n == "abc_123" && !AccountService.TryNormalizeAccountName("abc", out _)
            && !AccountService.TryNormalizeAccountName(new string('a', 17), out _) && !AccountService.TryNormalizeAccountName("한글이름", out _) && !AccountService.TryNormalizeAccountName(null, out _)
            && !AccountService.TryNormalizeAccountName("a b c d", out _));
        Program.Check("검증: 비밀번호", AccountService.IsValidPassword("12345678") && AccountService.IsValidPassword("한글비밀번호입니다") && !AccountService.IsValidPassword("1234567")
            && !AccountService.IsValidPassword("abcdefgh\n") && !AccountService.IsValidPassword(null));
        Program.Check("검증: 캐릭터 이름", AccountService.IsValidCharName("용사") && AccountService.IsValidCharName("Hero99") && !AccountService.IsValidCharName("a") && !AccountService.IsValidCharName(new string('a', 13))
            && !AccountService.IsValidCharName("a b") && !AccountService.IsValidCharName("a_b") && !AccountService.IsValidCharName("😀😀") && !AccountService.IsValidCharName("a​b"));
    }
}
