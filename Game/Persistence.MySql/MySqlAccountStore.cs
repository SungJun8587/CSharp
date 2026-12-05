// MySqlAccountStore.cs : Dapper + MySqlConnector 로 만든 IAccountStore. 스키마는 Persistence/Schema/005_accounts.sql.
// 이름 유일성은 UNIQUE 키(대소문자 무시 collation)가 보장하고, 중복 오류(1062)를 "이미 있음"으로 돌려준다.
// 캐릭터 수 한도는 계정 행을 FOR UPDATE 로 잠가 같은 계정의 동시 생성을 한 줄로 세운 다음 세어서 지킨다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Core.Data;
using Dapper;
using Game.ZoneCommon;
using MySqlConnector;

namespace Game.Persistence.MySql;

public sealed class MySqlAccountStore : IAccountStore, IDisposable
{
    private readonly MySqlDb _db;
    private readonly bool _ownsDb;
    private readonly bool _initializeOwnership;

    public MySqlAccountStore(string connectionString, bool initializeOwnership = false) : this(new MySqlDb(connectionString, name: "game"), true, initializeOwnership) { }

    /// <summary>이미 만든 MySqlDb 를 쓴다(캐릭터 상태 저장소와 연결 풀을 나눠 쓸 때). ownsDb 가 true 면 Dispose 에서 DB 도 닫는다.</summary>
    public MySqlAccountStore(MySqlDb db, bool ownsDb = false, bool initializeOwnership = false)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _ownsDb = ownsDb;
        _initializeOwnership = initializeOwnership;
    }

    public void Dispose()
    {
        if (_ownsDb)
            _db.Dispose();
    }

    private sealed class AccountRow
    {
        public ulong AccountId { get; set; }
        public string Name { get; set; } = "";
        public string PasswordHash { get; set; } = "";
    }

    private sealed class CharRow
    {
        public ulong CharId { get; set; }
        public ulong AccountId { get; set; }
        public string Name { get; set; } = "";
        public uint HeroId { get; set; }
        public uint Level { get; set; }
    }

    private static AccountInfo ToInfo(AccountRow r) => new AccountInfo { AccountId = r.AccountId, Name = r.Name, PasswordHash = r.PasswordHash };
    private static CharacterInfo ToInfo(CharRow r) => new CharacterInfo { CharId = r.CharId, AccountId = r.AccountId, Name = r.Name, HeroId = r.HeroId, Level = r.Level == 0 ? 1u : r.Level };

    public async Task<ulong> CreateAccountAsync(string name, string passwordHash, CancellationToken ct)
    {
        ulong id = 0;
        await _db.InTransactionAsync("account.create", async (conn, tx, t) =>
        {
            id = 0;
            try
            {
                id = await conn.ExecuteScalarAsync<ulong>(new CommandDefinition(
                    "INSERT INTO accounts (name, password_hash) VALUES (@Name, @Hash); SELECT LAST_INSERT_ID();",
                    new { Name = name, Hash = passwordHash }, tx, cancellationToken: t)).ConfigureAwait(false);
            }
            catch (MySqlException e) when (e.Number == DbErrors.DuplicateEntry)
            {
                id = 0;         // 같은 이름이 이미 있다
            }
        }, ct).ConfigureAwait(false);
        return id;
    }

    public Task<AccountInfo?> FindByNameAsync(string name, CancellationToken ct)
        => _db.QueryWithRetryAsync("account.find", async (conn, t) =>
        {
            AccountRow? r = await conn.QueryFirstOrDefaultAsync<AccountRow>(new CommandDefinition(
                "SELECT account_id AS AccountId, name AS Name, password_hash AS PasswordHash FROM accounts WHERE name = @Name",
                new { Name = name }, cancellationToken: t)).ConfigureAwait(false);
            return r == null ? null : ToInfo(r);
        }, ct);

    public Task<AccountInfo?> GetAsync(ulong accountId, CancellationToken ct)
        => _db.QueryWithRetryAsync("account.get", async (conn, t) =>
        {
            AccountRow? r = await conn.QueryFirstOrDefaultAsync<AccountRow>(new CommandDefinition(
                "SELECT account_id AS AccountId, name AS Name, password_hash AS PasswordHash FROM accounts WHERE account_id = @Id",
                new { Id = accountId }, cancellationToken: t)).ConfigureAwait(false);
            return r == null ? null : ToInfo(r);
        }, ct);

    public Task UpdatePasswordHashAsync(ulong accountId, string passwordHash, CancellationToken ct)
        => _db.ExecuteOnceAsync("account.rehash", async (conn, t) =>
        {
            await conn.ExecuteAsync(new CommandDefinition("UPDATE accounts SET password_hash = @Hash WHERE account_id = @Id",
                new { Id = accountId, Hash = passwordHash }, cancellationToken: t)).ConfigureAwait(false);
            return true;
        }, ct);

    // 레벨은 캐릭터 상태 표(players)에서 가져온다. 아직 저장된 적이 없으면 NULL -> 1.
    private const string ListSql =
        "SELECT c.char_id AS CharId, c.account_id AS AccountId, c.name AS Name, c.hero_id AS HeroId, COALESCE(p.level, 1) AS Level " +
        "FROM characters c LEFT JOIN players p ON p.char_id = c.char_id WHERE c.account_id = @Id ORDER BY c.char_id";

    public Task<IReadOnlyList<CharacterInfo>> ListCharactersAsync(ulong accountId, CancellationToken ct)
        => _db.QueryWithRetryAsync("character.list", async (conn, t) =>
        {
            IEnumerable<CharRow> rows = await conn.QueryAsync<CharRow>(new CommandDefinition(ListSql, new { Id = accountId }, cancellationToken: t)).ConfigureAwait(false);
            return (IReadOnlyList<CharacterInfo>)rows.Select(ToInfo).ToList();
        }, ct);

    public async Task<CreateCharacterOutcome> CreateCharacterAsync(ulong accountId, string name, uint heroId, int maxChars, CancellationToken ct)
    {
        CreateCharacterOutcome outcome = default;
        await _db.InTransactionAsync("character.create", async (conn, tx, t) =>
        {
            // 계정 행을 잠가 같은 계정의 동시 생성을 직렬화한다(없는 계정이면 잠글 행이 없다).
            ulong? locked = await conn.ExecuteScalarAsync<ulong?>(new CommandDefinition(
                "SELECT account_id FROM accounts WHERE account_id = @Id FOR UPDATE", new { Id = accountId }, tx, cancellationToken: t)).ConfigureAwait(false);
            if (locked == null) { outcome = new CreateCharacterOutcome(AccountResult.NotAuthenticated); return; }
            long count = await conn.ExecuteScalarAsync<long>(new CommandDefinition(
                "SELECT COUNT(*) FROM characters WHERE account_id = @Id", new { Id = accountId }, tx, cancellationToken: t)).ConfigureAwait(false);
            if (count >= maxChars) { outcome = new CreateCharacterOutcome(AccountResult.CharLimit); return; }
            ulong id;
            try
            {
                id = await conn.ExecuteScalarAsync<ulong>(new CommandDefinition(
                    "INSERT INTO characters (account_id, name, hero_id) VALUES (@Acc, @Name, @Hero); SELECT LAST_INSERT_ID();",
                    new { Acc = accountId, Name = name, Hero = heroId }, tx, cancellationToken: t)).ConfigureAwait(false);
            }
            catch (MySqlException e) when (e.Number == DbErrors.DuplicateEntry)
            {
                outcome = new CreateCharacterOutcome(AccountResult.CharNameTaken);
                return;
            }
            if (id == 0) throw new InvalidOperationException("Invalid character identity.");
            if (_initializeOwnership)
            {
                var initial = new { CharId = id, HeroId = heroId, TransferId = Guid.NewGuid().ToString("N") };
                // Do not catch duplicate errors here: any initialization failure must roll back character creation.
                await conn.ExecuteAsync(new CommandDefinition("INSERT INTO players (char_id, hero_id, level) VALUES (@CharId, @HeroId, 1)", initial, tx, cancellationToken: t)).ConfigureAwait(false);
                await conn.ExecuteAsync(new CommandDefinition("INSERT INTO player_save_version (char_id, ownership_epoch, save_revision) VALUES (@CharId, 0, 0)", initial, tx, cancellationToken: t)).ConfigureAwait(false);
                await conn.ExecuteAsync(new CommandDefinition("INSERT INTO player_ownership (char_id, ownership_epoch, transfer_id, phase) VALUES (@CharId, 0, @TransferId, 0)", initial, tx, cancellationToken: t)).ConfigureAwait(false);
            }
            outcome = new CreateCharacterOutcome(AccountResult.Ok, new CharacterInfo { CharId = id, AccountId = accountId, Name = name, HeroId = heroId, Level = 1 });
        }, ct, System.Data.IsolationLevel.ReadCommitted).ConfigureAwait(false);
        return outcome;
    }

    public Task<CharacterInfo?> GetCharacterAsync(ulong accountId, ulong charId, CancellationToken ct)
        => _db.QueryWithRetryAsync("character.get", async (conn, t) =>
        {
            CharRow? r = await conn.QueryFirstOrDefaultAsync<CharRow>(new CommandDefinition(
                "SELECT c.char_id AS CharId, c.account_id AS AccountId, c.name AS Name, c.hero_id AS HeroId, COALESCE(p.level, 1) AS Level " +
                "FROM characters c LEFT JOIN players p ON p.char_id = c.char_id WHERE c.char_id = @Char AND c.account_id = @Acc",
                new { Char = charId, Acc = accountId }, cancellationToken: t)).ConfigureAwait(false);
            return r == null ? null : ToInfo(r);
        }, ct);
}
