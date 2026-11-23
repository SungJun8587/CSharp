// InMemoryAccountStore.cs : 메모리에만 두는 IAccountStore(DB 없이 개발/시험할 때, 단위 테스트). 프로세스가 끝나면 사라진다.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Game.ZoneCommon;

namespace Game.Persistence;

public sealed class InMemoryAccountStore : IAccountStore
{
    /// <summary>계정으로 만든 캐릭터 ID 는 이 값부터 매긴다. 계정 없이 charId 로 직접 로그인하던 옛 방식의 작은 ID 와 겹치지 않게 한다(MySQL 스키마의 AUTO_INCREMENT 시작값과 같다).</summary>
    public const ulong FirstCharId = 10_000_000_000UL;

    private readonly object _lock = new object();
    private readonly Dictionary<string, AccountInfo> _byName = new Dictionary<string, AccountInfo>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ulong, AccountInfo> _byId = new Dictionary<ulong, AccountInfo>();
    private readonly Dictionary<ulong, List<CharacterInfo>> _chars = new Dictionary<ulong, List<CharacterInfo>>();
    private readonly HashSet<string> _charNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ulong, ulong> _charOwner = new Dictionary<ulong, ulong>();
    private ulong _nextAccountId = 1, _nextCharId = FirstCharId;

    public Task<ulong> CreateAccountAsync(string name, string passwordHash, CancellationToken ct)
    {
        lock (_lock)
        {
            if (_byName.ContainsKey(name))
                return Task.FromResult(0UL);
            AccountInfo a = new AccountInfo { AccountId = _nextAccountId++, Name = name, PasswordHash = passwordHash };
            _byName[name] = a;
            _byId[a.AccountId] = a;
            return Task.FromResult(a.AccountId);
        }
    }

    public Task<AccountInfo?> FindByNameAsync(string name, CancellationToken ct)
    {
        lock (_lock)
            return Task.FromResult(_byName.TryGetValue(name, out AccountInfo? a) ? Copy(a) : null);
    }

    public Task<AccountInfo?> GetAsync(ulong accountId, CancellationToken ct)
    {
        lock (_lock)
            return Task.FromResult(_byId.TryGetValue(accountId, out AccountInfo? a) ? Copy(a) : null);
    }

    public Task UpdatePasswordHashAsync(ulong accountId, string passwordHash, CancellationToken ct)
    {
        lock (_lock)
        {
            if (_byId.TryGetValue(accountId, out AccountInfo? a))
                a.PasswordHash = passwordHash;
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<CharacterInfo>> ListCharactersAsync(ulong accountId, CancellationToken ct)
    {
        lock (_lock)
        {
            List<CharacterInfo> r = new List<CharacterInfo>();
            if (_chars.TryGetValue(accountId, out List<CharacterInfo>? l))
                foreach (CharacterInfo c in l)
                    r.Add(Copy(c));
            return Task.FromResult<IReadOnlyList<CharacterInfo>>(r);
        }
    }

    public Task<CreateCharacterOutcome> CreateCharacterAsync(ulong accountId, string name, uint heroId, int maxChars, CancellationToken ct)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(accountId))
                return Task.FromResult(new CreateCharacterOutcome(AccountResult.NotAuthenticated));
            if (!_chars.TryGetValue(accountId, out List<CharacterInfo>? l))
                _chars[accountId] = l = new List<CharacterInfo>();
            if (l.Count >= maxChars)
                return Task.FromResult(new CreateCharacterOutcome(AccountResult.CharLimit));
            if (!_charNames.Add(name))
                return Task.FromResult(new CreateCharacterOutcome(AccountResult.CharNameTaken));
            CharacterInfo c = new CharacterInfo { CharId = _nextCharId++, AccountId = accountId, Name = name, HeroId = heroId, Level = 1 };
            l.Add(c);
            _charOwner[c.CharId] = accountId;
            return Task.FromResult(new CreateCharacterOutcome(AccountResult.Ok, Copy(c)));
        }
    }

    public Task<CharacterInfo?> GetCharacterAsync(ulong accountId, ulong charId, CancellationToken ct)
    {
        lock (_lock)
        {
            if (_charOwner.TryGetValue(charId, out ulong owner) && owner == accountId && _chars.TryGetValue(accountId, out List<CharacterInfo>? l))
                foreach (CharacterInfo c in l)
                    if (c.CharId == charId)
                        return Task.FromResult<CharacterInfo?>(Copy(c));
            return Task.FromResult<CharacterInfo?>(null);
        }
    }

    private static AccountInfo Copy(AccountInfo a) => new AccountInfo { AccountId = a.AccountId, Name = a.Name, PasswordHash = a.PasswordHash };
    private static CharacterInfo Copy(CharacterInfo c) => new CharacterInfo { CharId = c.CharId, AccountId = c.AccountId, Name = c.Name, HeroId = c.HeroId, Level = c.Level };
}
