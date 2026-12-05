// MySqlPlayerStore.cs : Dapper + MySqlConnector 로 만든 IPlayerStore. 스키마는 Persistence/Schema/001_players.sql.
// 커넥션 풀은 MySqlConnector 가 연결 문자열 옵션(MaximumPoolSize, MinimumPoolSize, ConnectionIdleTimeout 등)으로 관리한다.
// 예) "Server=127.0.0.1;Port=3306;Database=game;User ID=game;Password=...;MaximumPoolSize=16;Pooling=true"
using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Core.Data;
using Core.Util;
using Dapper;
using Game.ZoneCommon;
using MySqlConnector;

namespace Game.Persistence.MySql;

public sealed class MySqlPlayerStore : IPlayerStore, IPlayerOwnershipStore, IPlayerSaveResultStore, IDurablePlayerOwnershipStore, IOfflineOwnershipRecoveryStore, IFinalSaveReceiptStore, IProducerIdentityStore, IDisposable
{
    private readonly MySqlDb _db;
    private readonly bool _ownsDb;
    private readonly SemaphoreSlim _saveGate = new SemaphoreSlim(1, 1);

    /// <summary>연결 문자열로 자기 MySqlDb 를 만들어 쓴다(닫을 때 함께 닫는다).</summary>
    public MySqlPlayerStore(string connectionString)
        : this(new MySqlDb(connectionString), true)
    {
    }

    /// <summary>이미 만든 MySqlDb 를 쓴다(서킷 브레이커, 지표 이름, 재시도 설정을 바꾸거나 다른 저장소와 연결 풀을 나눠 쓸 때). ownsDb 가 true 면 Dispose 에서 DB 도 닫는다.</summary>
    public MySqlPlayerStore(MySqlDb db, bool ownsDb = false)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _ownsDb = ownsDb;
    }

    /// <summary>일시적 오류(교착, 락 대기 초과, 연결 끊김)로 다시 시도한 횟수.</summary>
    public long Retries => _db.Retries;

    public void Dispose()
    {
        if (_ownsDb)
            _db.Dispose();
    }

    private sealed class PlayerRow
    {
        public ulong CharId { get; set; }
        public ulong OwnershipEpoch { get; set; }
        public ulong SaveRevision { get; set; }
        public uint HeroId { get; set; }
        public bool HasVitals { get; set; }
        public int Hp { get; set; }
        public int Mp { get; set; }
        public uint ArrivalZone { get; set; }
        public float ArrivalX { get; set; }
        public float ArrivalY { get; set; }
        public uint Level { get; set; }
        public uint Exp { get; set; }
        public byte Rank { get; set; }
        public uint Merit { get; set; }
        public byte BagStep { get; set; }
    }

    private sealed class EquipRow
    {
        public byte Category { get; set; }              // 1 = 장비 부위, 2 = 장신구 종류
        public byte Slot { get; set; }
        public byte WornTier { get; set; }
        public byte OwnedMask { get; set; }
    }

    private sealed class EnhanceRow
    {
        public byte Slot { get; set; }
        public byte Level { get; set; }
        public byte FailStreak { get; set; }
    }

    private sealed class CurrencyRow
    {
        public uint CurrencyId { get; set; }
        public uint Amount { get; set; }
    }

    private sealed class ItemRow
    {
        public uint ItemId { get; set; }
        public uint Count { get; set; }
    }

    private sealed class SkillRow
    {
        public uint SkillId { get; set; }
        public byte Slot { get; set; }
    }

    private sealed class ShopBuyRow
    {
        public uint ProductId { get; set; }
        public uint Day { get; set; }
        public uint Count { get; set; }
    }

    private sealed class PackageRow
    {
        public uint PackageId { get; set; }
        public uint ClaimedMask { get; set; }
    }

    private sealed class AttendanceRow
    {
        public uint EventId { get; set; }
        public uint DaysDone { get; set; }
        public uint LastDay { get; set; }
    }

    private sealed class GrowthRow
    {
        public uint EventId { get; set; }
        public uint StartDay { get; set; }
        public uint DaysDone { get; set; }
        public uint LastDay { get; set; }
        public uint ClaimedMask { get; set; }
    }

    private sealed class QuestRow
    {
        public uint QuestId { get; set; }
        public bool Done { get; set; }
        public uint Day { get; set; }
        public byte[]? Progress { get; set; }           // 목표 8개 x u16(작은 바이트 먼저)
    }

    private sealed class MailRow
    {
        public uint MailId { get; set; }
        public byte Kind { get; set; }
        public bool IsRead { get; set; }
        public string Title { get; set; } = "";
        public string Body { get; set; } = "";
        public string Rewards { get; set; } = "";
        public uint ReceivedAt { get; set; }
        public uint ExpireAt { get; set; }
        public uint ClaimedAt { get; set; }
    }

    private sealed class PetRow
    {
        public byte Tier { get; set; }
        public byte Level { get; set; }
        public uint Exp { get; set; }
        public bool Equipped { get; set; }
    }

    public Task<PlayerState?> LoadAsync(ulong charId, CancellationToken ct)
        => _db.QueryWithRetryAsync("player.load", async (conn, t) =>
        {
            await using MySqlTransaction tx = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, t).ConfigureAwait(false);
            PlayerState? state = await LoadCore(conn, tx, charId, t).ConfigureAwait(false);
            await tx.CommitAsync(t).ConfigureAwait(false);
            return state;
        }, ct);

    // 열 표를 문장 열 개로 한 번에 보낸다(왕복 1번). 문장 사이에 트랜잭션은 없다: 저장과 겹치면 표마다 조금 다른 시점을 볼 수 있지만, 저장이 한 트랜잭션이라 그 폭은 문장 사이 시간뿐이다.
    private const string LoadSql =
        "SELECT char_id AS CharId, hero_id AS HeroId, has_vitals AS HasVitals, hp AS Hp, mp AS Mp, " +
        "arrival_zone AS ArrivalZone, arrival_x AS ArrivalX, arrival_y AS ArrivalY, level AS Level, exp AS Exp, char_rank AS `Rank`, merit AS Merit, bag_step AS BagStep, COALESCE(v.ownership_epoch, 0) AS OwnershipEpoch, COALESCE(v.save_revision, 0) AS SaveRevision FROM players LEFT JOIN player_save_version v USING (char_id) WHERE char_id = @CharId;" +
        "SELECT item_id AS ItemId, item_cnt AS Count FROM player_items WHERE char_id = @CharId ORDER BY slot;" +
        "SELECT currency_id AS CurrencyId, amount AS Amount FROM player_currency WHERE char_id = @CharId ORDER BY currency_id;" +
        "SELECT skill_id AS SkillId, slot AS Slot FROM player_skill WHERE char_id = @CharId ORDER BY skill_id;" +
        "SELECT tier AS Tier, level AS Level, exp AS Exp, equipped AS Equipped FROM player_pet WHERE char_id = @CharId ORDER BY tier;" +
        "SELECT product_id AS ProductId, buy_day AS Day, cnt AS Count FROM player_shop_buy WHERE char_id = @CharId ORDER BY product_id;" +
        "SELECT package_id AS PackageId, claimed_mask AS ClaimedMask FROM player_package WHERE char_id = @CharId ORDER BY package_id;" +
        "SELECT mail_id AS MailId, kind AS Kind, is_read AS IsRead, title AS Title, body AS Body, rewards AS Rewards, received_at AS ReceivedAt, expire_at AS ExpireAt, claimed_at AS ClaimedAt FROM player_mail WHERE char_id = @CharId ORDER BY mail_id;" +
        "SELECT quest_id AS QuestId, done AS Done, quest_day AS Day, progress AS Progress FROM player_quest WHERE char_id = @CharId ORDER BY done, quest_id;" +
        "SELECT event_id AS EventId, days_done AS DaysDone, last_day AS LastDay FROM player_attendance WHERE char_id = @CharId ORDER BY event_id;" +
        "SELECT event_id AS EventId, start_day AS StartDay, days_done AS DaysDone, last_day AS LastDay, claimed_mask AS ClaimedMask FROM player_growth WHERE char_id = @CharId ORDER BY event_id;" +
        "SELECT category AS Category, slot AS Slot, worn_tier AS WornTier, owned_mask AS OwnedMask FROM player_equip WHERE char_id = @CharId ORDER BY category, slot;" +
        "SELECT slot AS Slot, level AS Level, fail_streak AS FailStreak FROM player_enhance WHERE char_id = @CharId ORDER BY slot";

    private static async Task<PlayerState?> LoadCore(MySqlConnection conn, MySqlTransaction tx, ulong charId, CancellationToken ct)
    {
        using SqlMapper.GridReader multi = await conn.QueryMultipleAsync(new CommandDefinition(LoadSql, new { CharId = charId }, transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        // 결과 열 개를 항상 끝까지 읽는다: 읽지 않은 결과가 남은 채 닫으면 Dapper 가 명령 취소(KILL QUERY, 연결 하나 더)를 보낼 수 있다(신규 캐릭터도 마찬가지).
        PlayerRow? row = await multi.ReadFirstOrDefaultAsync<PlayerRow>().ConfigureAwait(false);
        IEnumerable<ItemRow> items = await multi.ReadAsync<ItemRow>().ConfigureAwait(false);
        IEnumerable<CurrencyRow> wallet = await multi.ReadAsync<CurrencyRow>().ConfigureAwait(false);
        IEnumerable<SkillRow> skills = await multi.ReadAsync<SkillRow>().ConfigureAwait(false);
        IEnumerable<PetRow> pets = await multi.ReadAsync<PetRow>().ConfigureAwait(false);
        IEnumerable<ShopBuyRow> buys = await multi.ReadAsync<ShopBuyRow>().ConfigureAwait(false);
        IEnumerable<PackageRow> packages = await multi.ReadAsync<PackageRow>().ConfigureAwait(false);
        IEnumerable<MailRow> mails = await multi.ReadAsync<MailRow>().ConfigureAwait(false);
        IEnumerable<QuestRow> quests = await multi.ReadAsync<QuestRow>().ConfigureAwait(false);
        IEnumerable<AttendanceRow> attendance = await multi.ReadAsync<AttendanceRow>().ConfigureAwait(false);
        IEnumerable<GrowthRow> growth = await multi.ReadAsync<GrowthRow>().ConfigureAwait(false);
        IEnumerable<EquipRow> equips = await multi.ReadAsync<EquipRow>().ConfigureAwait(false);
        IEnumerable<EnhanceRow> enhances = await multi.ReadAsync<EnhanceRow>().ConfigureAwait(false);
        if (row == null)
            return null;

        PlayerState s = new PlayerState
        {
            OwnershipEpoch = row.OwnershipEpoch, SaveRevision = row.SaveRevision,
            CharId = row.CharId, HeroId = row.HeroId, HasVitals = row.HasVitals, Hp = row.Hp, Mp = row.Mp,
            ArrivalZone = row.ArrivalZone, ArrivalX = row.ArrivalX, ArrivalY = row.ArrivalY, Level = row.Level, Exp = row.Exp, Rank = row.Rank, Merit = row.Merit, BagStep = row.BagStep,
        };
        foreach (EquipRow e in equips)
        {
            if (e.Category == 1 && e.Slot < PlayerState.EquipSlots)
            {
                s.Equip[e.Slot] = e.WornTier;
                s.EquipOwned[e.Slot] = e.OwnedMask;
            }
            else if (e.Category == 2 && e.Slot < PlayerState.AccessoryKinds)
            {
                s.AccOwned[e.Slot] = e.OwnedMask;
                if (e.WornTier != 0 && s.AccTier == 0)          // 장신구는 한 번에 하나만 낀다(여러 행이면 첫 것만 인정한다)
                {
                    s.AccKind = e.Slot;
                    s.AccTier = e.WornTier;
                }
            }
        }
        foreach (EnhanceRow e in enhances)
            if (e.Slot < PlayerState.EnhanceSlots)
            {
                s.EnhanceLevel[e.Slot] = e.Level;
                s.EnhanceFail[e.Slot] = e.FailStreak;
            }
        foreach (CurrencyRow c in wallet)
            if (s.Wallet.Count < PlayerState.MaxCurrencies)
                s.Wallet.Add(new KeyValuePair<uint, uint>(c.CurrencyId, c.Amount));
        foreach (SkillRow k in skills)
            if (s.Skills.Count < PlayerState.MaxSkills)
                s.Skills.Add(new KeyValuePair<uint, byte>(k.SkillId, k.Slot));
        foreach (ItemRow it in items)
            if (s.Items.Count < PlayerState.MaxItems)
                s.Items.Add(new KeyValuePair<uint, uint>(it.ItemId, it.Count));
        foreach (PetRow pr in pets)
        {
            if (s.Pets.Count >= PlayerState.MaxPets || pr.Tier == 0 || pr.Tier > PlayerState.MaxPets || pr.Level == 0)
                continue;
            s.Pets.Add(new PetRecord(pr.Tier, pr.Level, pr.Exp));
            if (pr.Equipped)
                s.EquippedPet = pr.Tier;
        }
        foreach (ShopBuyRow b in buys)
            if (s.ShopBuys.Count < PlayerState.MaxShopLimits && b.ProductId != 0 && b.Count != 0)
                s.ShopBuys.Add(new ShopBuyRecord(b.ProductId, b.Day, b.Count));
        foreach (PackageRow k in packages)
            if (s.Packages.Count < PlayerState.MaxPackages && k.PackageId != 0)
                s.Packages.Add(new PackageRecord(k.PackageId, k.ClaimedMask));
        foreach (MailRow r in mails)
        {
            // 모양이 틀린 행(손으로 고친 DB 등)은 버린다: 우편함에 못 읽는 우편이 끼어 입장이 막히면 안 된다.
            MailRecord m = new MailRecord { MailId = r.MailId, Kind = (MailKind)r.Kind, Read = r.IsRead, Title = MailRecord.Fit(r.Title, MailRecord.TitleBytes), Body = MailRecord.Fit(r.Body, MailRecord.BodyBytes), ReceivedAt = r.ReceivedAt, ExpireAt = r.ExpireAt, ClaimedAt = r.ClaimedAt };
            if (s.Mails.Count < PlayerState.MaxMails && MailRecord.TryParseRewards(m.Kind, r.Rewards, m.Rewards))
                s.Mails.Add(m);
        }
        foreach (AttendanceRow r in attendance)
            if (s.Attendance.Count < PlayerState.MaxAttendance && r.EventId != 0)
                s.Attendance.Add(new AttendanceRecord(r.EventId, r.DaysDone, r.LastDay));
        foreach (GrowthRow r in growth)
            if (s.Growth.Count < PlayerState.MaxGrowth && r.EventId != 0)
                s.Growth.Add(new GrowthRecord(r.EventId, r.StartDay, r.DaysDone, r.LastDay, r.ClaimedMask));
        foreach (QuestRow r in quests)
        {
            // 모양이 틀린 행(손으로 고친 DB 등)은 버린다: 입장이 막히면 안 된다.
            if (r.QuestId == 0 || r.QuestId > ushort.MaxValue || r.Day > ushort.MaxValue)
                continue;
            if (r.Done)
            {
                if (s.QuestsDone.Count < PlayerState.MaxQuestDone)
                    s.QuestsDone.Add(new QuestDoneRecord((ushort)r.QuestId, (ushort)r.Day));
                continue;
            }
            if (s.Quests.Count >= PlayerState.MaxQuestActive)
                continue;
            QuestRecord q = new QuestRecord((ushort)r.QuestId, (ushort)r.Day);
            if (r.Progress != null)
                for (int k = 0; k < PlayerState.MaxQuestObjectives && r.Progress.Length >= (k + 1) * 2; ++k)
                    q.Progress[k] = (ushort)(r.Progress[k * 2] | (r.Progress[k * 2 + 1] << 8));
            s.Quests.Add(q);
        }
        return s;
    }

    public async Task<ulong?> TryAcquireOwnershipAsync(ulong charId, ulong expectedEpoch, ulong expectedRevision, CancellationToken ct)
    {
        if (charId == 0) throw new ArgumentOutOfRangeException(nameof(charId));
        ulong next = checked(expectedEpoch + 1);
        ulong? acquired = null;
        await _saveGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _db.InTransactionAsync("player.acquire-ownership", async (conn, tx, t) =>
            {
                acquired = null;
                var key = new { CharId = charId };
                await conn.ExecuteAsync(new CommandDefinition("INSERT INTO player_save_version (char_id) VALUES (@CharId) ON DUPLICATE KEY UPDATE char_id = char_id", key, tx, cancellationToken: t)).ConfigureAwait(false);
                if (await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM player_ownership WHERE char_id = @CharId", key, tx, cancellationToken: t)).ConfigureAwait(false) != 0) return;
                int changed = await conn.ExecuteAsync(new CommandDefinition("UPDATE player_save_version SET ownership_epoch = @Next, save_revision = 0 WHERE char_id = @CharId AND ownership_epoch = @ExpectedEpoch AND save_revision = @ExpectedRevision", new { CharId = charId, Next = next, ExpectedEpoch = expectedEpoch, ExpectedRevision = expectedRevision }, tx, cancellationToken: t)).ConfigureAwait(false);
                if (changed == 1) acquired = next;
            }, ct, IsolationLevel.ReadCommitted).ConfigureAwait(false);
            return acquired;
        }
        finally { _saveGate.Release(); }
    }

    private sealed class OwnershipRow
    {
        public ulong CharId { get; set; }
        public ulong OwnershipEpoch { get; set; }
        public ulong? VersionEpoch { get; set; }
        public ulong? SaveRevision { get; set; }
        public string TransferId { get; set; } = string.Empty;
        public byte Phase { get; set; }
    }

    public Task<PlayerOwnershipSnapshot?> LoadOwnershipAsync(ulong charId, CancellationToken ct)
    {
        if (charId == 0) throw new ArgumentOutOfRangeException(nameof(charId));
        return _db.QueryWithRetryAsync<PlayerOwnershipSnapshot?>("ownership.load", async (conn, t) =>
        {
            const string sql = "SELECT o.char_id AS CharId, o.ownership_epoch AS OwnershipEpoch, v.ownership_epoch AS VersionEpoch, v.save_revision AS SaveRevision, o.transfer_id AS TransferId, o.phase AS Phase FROM player_ownership o LEFT JOIN player_save_version v ON v.char_id = o.char_id WHERE o.char_id = @CharId";
            OwnershipRow? row = await conn.QuerySingleOrDefaultAsync<OwnershipRow>(new CommandDefinition(sql, new { CharId = charId }, cancellationToken: t)).ConfigureAwait(false);
            if (row == null) return null;
            if (row.VersionEpoch == null || row.SaveRevision == null || row.OwnershipEpoch != row.VersionEpoch || row.Phase > (byte)PlayerOwnershipPhase.Releasing || !Guid.TryParseExact(row.TransferId, "N", out Guid id) || id == Guid.Empty)
                throw new InvalidOperationException("Inconsistent durable ownership.");
            return new PlayerOwnershipSnapshot(row.CharId, row.OwnershipEpoch, row.SaveRevision.Value, id, (PlayerOwnershipPhase)row.Phase);
        }, ct);
    }

    public async Task<bool> BootstrapReleasedAsync(ulong charId, CancellationToken ct)
    {
        if (charId == 0) throw new ArgumentOutOfRangeException(nameof(charId));
        bool applied = false;
        await _db.InTransactionAsync("ownership.bootstrap", async (conn, tx, t) =>
        {
            applied = false;
            var key = new { CharId = charId };
            // Offline bootstrap only: older saved characters may not have a version row.
            // Never create a version row for a missing player or an inconsistent managed character.
            await conn.ExecuteAsync(new CommandDefinition("INSERT INTO player_save_version (char_id) SELECT p.char_id FROM players p LEFT JOIN player_ownership o ON o.char_id = p.char_id WHERE p.char_id = @CharId AND o.char_id IS NULL ON DUPLICATE KEY UPDATE char_id = player_save_version.char_id", key, tx, cancellationToken: t)).ConfigureAwait(false);
            PlayerRow? version = await conn.QuerySingleOrDefaultAsync<PlayerRow>(new CommandDefinition("SELECT ownership_epoch AS OwnershipEpoch, save_revision AS SaveRevision FROM player_save_version WHERE char_id = @CharId FOR UPDATE", key, tx, cancellationToken: t)).ConfigureAwait(false);
            if (version == null || version.OwnershipEpoch != 0 || version.SaveRevision != 0) return;
            if (await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM players WHERE char_id = @CharId", key, tx, cancellationToken: t)).ConfigureAwait(false) != 1) return;
            if (await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM player_ownership WHERE char_id = @CharId", key, tx, cancellationToken: t)).ConfigureAwait(false) != 0) return;
            applied = await conn.ExecuteAsync(new CommandDefinition("INSERT INTO player_ownership (char_id, ownership_epoch, transfer_id, phase) VALUES (@CharId, 0, @Id, 0)", new { CharId = charId, Id = Guid.NewGuid().ToString("N") }, tx, cancellationToken: t)).ConfigureAwait(false) == 1;
        }, ct, IsolationLevel.ReadCommitted).ConfigureAwait(false);
        return applied;
    }

    public Task<ulong?> ReserveAsync(ulong charId, ulong epoch, ulong revision, Guid transferId, CancellationToken ct)
        => ReserveAsyncCore(charId, epoch, revision, transferId, null, ct);

    public Task<ulong?> ReserveAsync(ulong charId, ulong epoch, ulong revision, Guid transferId, ProducerIdentity producer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(producer);
        producer.Validate();
        return ReserveAsyncCore(charId, epoch, revision, transferId, producer, ct);
    }

    private async Task<ulong?> ReserveAsyncCore(ulong charId, ulong epoch, ulong revision, Guid transferId, ProducerIdentity? producer, CancellationToken ct)
    {
        if (charId == 0 || transferId == Guid.Empty) throw new ArgumentException("Invalid ownership identity.");
        ulong next = checked(epoch + 1);
        ulong? result = null;
        await _db.InTransactionAsync("ownership.reserve", async (conn, tx, t) =>
        {
            result = null;
            if (!await LockProducerAsync(conn, tx, producer, t).ConfigureAwait(false)) return;
            var args = new { CharId = charId, Epoch = epoch, Revision = revision, Next = next, Id = transferId.ToString("N") };
            PlayerRow? version = await conn.QuerySingleOrDefaultAsync<PlayerRow>(new CommandDefinition("SELECT ownership_epoch AS OwnershipEpoch, save_revision AS SaveRevision FROM player_save_version WHERE char_id = @CharId FOR UPDATE", args, tx, cancellationToken: t)).ConfigureAwait(false);
            if (version == null) return;
            // Retry only while the same reservation is still unexposed (Reserved).
            // The caller must reuse the original immutable request and TransferId.
            if (version.OwnershipEpoch == next && version.SaveRevision == 0)
            {
                int matches = await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM player_ownership WHERE char_id = @CharId AND ownership_epoch = @Next AND transfer_id = @Id AND phase = 1", args, tx, cancellationToken: t)).ConfigureAwait(false);
                if (matches == 1 && await MatchesProducerAsync(conn, tx, charId, producer, t).ConfigureAwait(false)) result = next;
                return;
            }
            if (version.OwnershipEpoch != epoch || version.SaveRevision != revision) return;
            if (producer == null && !await MatchesProducerAsync(conn, tx, charId, null, t).ConfigureAwait(false)) return;
            if (await conn.ExecuteAsync(new CommandDefinition("UPDATE player_ownership SET ownership_epoch = @Next, transfer_id = @Id, phase = 1 WHERE char_id = @CharId AND ownership_epoch = @Epoch AND phase = 0 AND transfer_id <> @Id", args, tx, cancellationToken: t)).ConfigureAwait(false) != 1) return;
            if (await conn.ExecuteAsync(new CommandDefinition("UPDATE player_save_version SET ownership_epoch = @Next, save_revision = 0 WHERE char_id = @CharId", args, tx, cancellationToken: t)).ConfigureAwait(false) != 1) throw new InvalidOperationException("Ownership version update failed.");
            if (producer != null)
                await conn.ExecuteAsync(new CommandDefinition("INSERT INTO player_ownership_producer (char_id, server_id, instance_epoch, instance_id) VALUES (@CharId, @Server, @Epoch, @Instance) ON DUPLICATE KEY UPDATE server_id = @Server, instance_epoch = @Epoch, instance_id = @Instance", new { CharId = charId, Server = producer.ServerId.ToString("N"), Epoch = producer.InstanceEpoch, Instance = producer.InstanceId.ToString("N") }, tx, cancellationToken: t)).ConfigureAwait(false);
            result = next;
        }, ct, IsolationLevel.ReadCommitted).ConfigureAwait(false);
        return result;
    }

    public Task<bool> TransitionAsync(ulong charId, ulong epoch, ulong revision, Guid transferId, PlayerOwnershipPhase from, PlayerOwnershipPhase to, CancellationToken ct)
        => TransitionAsyncCore(charId, epoch, revision, transferId, from, to, null, ct);

    public Task<bool> TransitionAsync(ulong charId, ulong epoch, ulong revision, Guid transferId, PlayerOwnershipPhase from, PlayerOwnershipPhase to, ProducerIdentity producer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(producer);
        producer.Validate();
        return TransitionAsyncCore(charId, epoch, revision, transferId, from, to, producer, ct);
    }

    private async Task<bool> TransitionAsyncCore(ulong charId, ulong epoch, ulong revision, Guid transferId, PlayerOwnershipPhase from, PlayerOwnershipPhase to, ProducerIdentity? producer, CancellationToken ct)
    {
        if (charId == 0 || epoch == 0 || transferId == Guid.Empty) throw new ArgumentException("Invalid ownership identity.");
        bool allowed = (from, to) is (PlayerOwnershipPhase.Reserved, PlayerOwnershipPhase.Restoring) or (PlayerOwnershipPhase.Restoring, PlayerOwnershipPhase.Active) or (PlayerOwnershipPhase.Active, PlayerOwnershipPhase.Releasing);
        allowed |= revision == 0 && to == PlayerOwnershipPhase.Released && from is (PlayerOwnershipPhase.Reserved or PlayerOwnershipPhase.Restoring or PlayerOwnershipPhase.Active);
        if (!allowed) throw new ArgumentException("Invalid ownership transition.");
        bool result = false;
        await _db.InTransactionAsync("ownership.transition", async (conn, tx, t) =>
        {
            result = false;
            if (!await LockProducerAsync(conn, tx, producer, t).ConfigureAwait(false)) return;
            var args = new { CharId = charId, Epoch = epoch, Revision = revision, Id = transferId.ToString("N"), From = (byte)from, To = (byte)to };
            PlayerRow? version = await conn.QuerySingleOrDefaultAsync<PlayerRow>(new CommandDefinition("SELECT ownership_epoch AS OwnershipEpoch, save_revision AS SaveRevision FROM player_save_version WHERE char_id = @CharId FOR UPDATE", args, tx, cancellationToken: t)).ConfigureAwait(false);
            if (version == null || version.OwnershipEpoch != epoch || version.SaveRevision != revision) return;
            if (!await MatchesProducerAsync(conn, tx, charId, producer, t).ConfigureAwait(false)) return;
            result = await conn.ExecuteAsync(new CommandDefinition("UPDATE player_ownership SET phase = @To WHERE char_id = @CharId AND ownership_epoch = @Epoch AND transfer_id = @Id AND phase = @From", args, tx, cancellationToken: t)).ConfigureAwait(false) == 1;
            // An ambiguous commit may be retried only for the exact same version and transfer.
            if (!result)
                result = await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM player_ownership WHERE char_id = @CharId AND ownership_epoch = @Epoch AND transfer_id = @Id AND phase = @To", args, tx, cancellationToken: t)).ConfigureAwait(false) == 1;
        }, ct, IsolationLevel.ReadCommitted).ConfigureAwait(false);
        return result;
    }

    public async Task<bool> RecoverCheckpointAsync(PlayerOwnershipSnapshot expected, CancellationToken ct)
    {
        OwnershipRecoveryManager.Validate(expected);
        bool recovered = false;
        await _db.InTransactionAsync("ownership.offline-recovery", async (conn, tx, t) =>
        {
            recovered = false;
            var args = new { expected.CharId, Epoch = expected.OwnershipEpoch, Revision = expected.SaveRevision, Id = expected.TransferId.ToString("N"), Phase = (byte)expected.Phase };
            PlayerRow? version = await conn.QuerySingleOrDefaultAsync<PlayerRow>(new CommandDefinition("SELECT ownership_epoch AS OwnershipEpoch, save_revision AS SaveRevision FROM player_save_version WHERE char_id = @CharId FOR UPDATE", args, tx, cancellationToken: t)).ConfigureAwait(false);
            if (version == null || version.OwnershipEpoch != expected.OwnershipEpoch || version.SaveRevision != expected.SaveRevision)
            {
                return;
            }
            recovered = await conn.ExecuteAsync(new CommandDefinition("UPDATE player_ownership o JOIN players p ON p.char_id = o.char_id SET o.phase = 0 WHERE o.char_id = @CharId AND o.ownership_epoch = @Epoch AND o.transfer_id = @Id AND o.phase = @Phase", args, tx, cancellationToken: t)).ConfigureAwait(false) == 1;
        }, ct, IsolationLevel.ReadCommitted).ConfigureAwait(false);
        return recovered;
    }

    public Task SaveAsync(PlayerState state, CancellationToken ct)
        => SaveBatchAsync(new[] { state }, ct);

    private static readonly string[] PlayerCols = { "char_id", "hero_id", "has_vitals", "hp", "mp", "arrival_zone", "arrival_x", "arrival_y", "level", "exp", "char_rank", "merit", "bag_step" };
    private static readonly string[] PlayerKey = { "char_id" };
    private static readonly string[] WalletCols = { "char_id", "currency_id", "amount" };
    private static readonly string[] SkillCols = { "char_id", "skill_id", "slot" };
    private static readonly string[] ItemCols = { "char_id", "slot", "item_id", "item_cnt" };
    private static readonly string[] ShopBuyCols = { "char_id", "product_id", "buy_day", "cnt" };
    private static readonly string[] PackageCols = { "char_id", "package_id", "claimed_mask" };
    private static readonly string[] MailCols = { "char_id", "mail_id", "kind", "is_read", "title", "body", "rewards", "received_at", "expire_at", "claimed_at" };
    private static readonly string[] AttendanceCols = { "char_id", "event_id", "days_done", "last_day" };
    private static readonly string[] EquipCols = { "char_id", "category", "slot", "worn_tier", "owned_mask" };
    private static readonly string[] EnhanceCols = { "char_id", "slot", "level", "fail_streak" };
    private static readonly string[] GrowthCols = { "char_id", "event_id", "start_day", "days_done", "last_day", "claimed_mask" };
    private static readonly string[] QuestCols = { "char_id", "quest_id", "done", "quest_day", "progress" };
    private static readonly string[] PetCols = { "char_id", "tier", "level", "exp", "equipped" };

    // 마지막으로 커밋한 표별 지문. 바뀐 표만 쓰고, 아무것도 안 바뀐 플레이어는 건너뛴다(변경 없는 주기 저장과 로그아웃 저장이 DB 를 건드리지 않는다).
    private readonly FingerprintCache<ulong> _saved = new FingerprintCache<ulong>(PlayerStateFingerprint.SectionCount);
    private long _skipped, _tablesWritten;

    /// <summary>바뀐 것이 없어 건너뛴 플레이어 저장 수(누적).</summary>
    public long SkippedSaves => Interlocked.Read(ref _skipped);

    /// <summary>저장 배치마다 실제로 쓴 표 수의 합(누적, 최대 9개/배치).</summary>
    public long TablesWritten => Interlocked.Read(ref _tablesWritten);

    /// <summary>DB 를 이 프로세스 밖에서 고쳤을 때 부른다. 다음 저장은 모든 플레이어의 모든 표를 다시 쓴다.</summary>
    public void InvalidateSavedCache() => _saved.Clear();

    /// <summary>
    /// 여러 플레이어를 트랜잭션 하나로 저장한다. 마지막 커밋과 비교해 바뀐 표만 쓰고(아무것도 안 바뀌면 DB 에 가지 않는다), 모든 문장을 한 명령으로 묶어 보낸다
    /// (왕복: 트랜잭션 시작, 문장 묶음, 커밋 = 3번). players 는 다중 행 UPSERT 로, 재화/스킬/가방/펫은 키 목록으로 지우고 다중 행 INSERT 로 다시 넣는다.
    /// 같은 CharId 가 여럿이면 마지막 것만 쓴다. 일시적 오류면 트랜잭션을 통째로 다시 한다(통째 교체/UPSERT 라 여러 번 실행해도 결과가 같다).
    /// 지문은 커밋에 성공한 뒤에만 기록하므로 실패한 저장은 다음에 다시 보낸다. 같은 캐릭터를 동시에 저장하지 않는다는 전제다(WriteBehind 는 한 스레드로 저장한다).
    /// </summary>
    public async Task SaveBatchAsync(IReadOnlyList<PlayerState> states, CancellationToken ct)
    {
        await SaveBatchWithResultsAsync(states, ct).ConfigureAwait(false);
    }

    public async Task<PlayerSaveResult> SaveWithResultAsync(PlayerState state, CancellationToken ct)
    {
        IReadOnlyDictionary<ulong, PlayerSaveResult> results = await SaveBatchWithResultsAsync(new[] { state }, ct).ConfigureAwait(false);
        return results[state.CharId];
    }

    public async Task<IReadOnlyDictionary<ulong, PlayerSaveResult>> SaveBatchWithResultsAsync(IReadOnlyList<PlayerState> states, CancellationToken ct)
    {
        await _saveGate.WaitAsync(ct).ConfigureAwait(false);
        try { return await SaveBatchCoreAsync(states, ct).ConfigureAwait(false); }
        catch { _saved.Clear(); throw; }
        finally { _saveGate.Release(); }
    }

    public Task<PlayerSaveResult> SaveOwnedAsync(PlayerState state, Guid transferId, bool release, CancellationToken ct)
        => SaveOwnedAsyncCore(state, transferId, release, null, ct);

    public Task<PlayerSaveResult> SaveOwnedAsync(PlayerState state, Guid transferId, bool release, ProducerIdentity producer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(producer);
        producer.Validate();
        return SaveOwnedAsyncCore(state, transferId, release, producer, ct);
    }

    private async Task<PlayerSaveResult> SaveOwnedAsyncCore(PlayerState state, Guid transferId, bool release, ProducerIdentity? producer, CancellationToken ct)
    {
        if (state.CharId == 0 || state.OwnershipEpoch == 0 || state.SaveRevision == 0 || transferId == Guid.Empty || state.Interim == release)
            throw new ArgumentException("Invalid owned snapshot.");
        await _saveGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var results = await SaveBatchCoreAsync(new[] { state }, ct, transferId, release, producer).ConfigureAwait(false);
            return results[state.CharId];
        }
        catch { _saved.Clear(); throw; }
        finally { _saveGate.Release(); }
    }

    private static async Task<bool> LockProducerAsync(MySqlConnection conn, MySqlTransaction tx, ProducerIdentity? producer, CancellationToken ct)
    {
        if (producer == null) return true;
        var epoch = await conn.QuerySingleOrDefaultAsync<ulong?>(new CommandDefinition(
            "SELECT instance_epoch FROM producer_identity WHERE server_id = @Server AND instance_id = @Instance FOR UPDATE",
            new { Server = producer.ServerId.ToString("N"), Instance = producer.InstanceId.ToString("N") }, tx, cancellationToken: ct)).ConfigureAwait(false);
        return epoch == producer.InstanceEpoch;
    }

    private static async Task<bool> MatchesProducerAsync(MySqlConnection conn, MySqlTransaction tx, ulong charId, ProducerIdentity? producer, CancellationToken ct)
    {
        var binding = await conn.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT CONCAT(server_id, ':', instance_epoch, ':', instance_id) FROM player_ownership_producer WHERE char_id = @CharId FOR UPDATE",
            new { CharId = charId }, tx, cancellationToken: ct)).ConfigureAwait(false);
        return producer == null ? binding == null : binding == FormattableString.Invariant($"{producer.ServerId:N}:{producer.InstanceEpoch}:{producer.InstanceId:N}");
    }

    // Administrative CAS only. A successful read is not a write fence.
    public async Task<ProducerIdentity?> AdvanceProducerAsync(Guid serverId, ulong expectedEpoch, Guid instanceId, CancellationToken ct)
    {
        ulong next = checked(expectedEpoch + 1);
        var identity = new ProducerIdentity(serverId, next, instanceId);
        identity.Validate();
        var args = new { Server = serverId.ToString("N"), Expected = expectedEpoch, Next = next, Instance = instanceId.ToString("N") };
        ProducerIdentity? result = null;
        await _db.InTransactionAsync("producer.advance", async (conn, tx, t) =>
        {
            result = null;
            if (expectedEpoch == 0)
                await conn.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO producer_identity (server_id, instance_epoch, instance_id) VALUES (@Server, @Next, @Instance) ON DUPLICATE KEY UPDATE server_id = server_id",
                    args, tx, cancellationToken: t)).ConfigureAwait(false);
            else
                await conn.ExecuteAsync(new CommandDefinition(
                    "UPDATE producer_identity SET instance_epoch = @Next, instance_id = @Instance WHERE server_id = @Server AND instance_epoch = @Expected AND instance_id <> @Instance",
                    args, tx, cancellationToken: t)).ConfigureAwait(false);
            int matches = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM producer_identity WHERE server_id = @Server AND instance_epoch = @Next AND instance_id = @Instance",
                args, tx, cancellationToken: t)).ConfigureAwait(false);
            if (matches == 1) result = identity;
        }, ct, IsolationLevel.ReadCommitted).ConfigureAwait(false);
        return result;
    }

    public async Task<bool> IsCurrentProducerAsync(ProducerIdentity identity, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(identity);
        identity.Validate();
        return await _db.QueryWithRetryAsync("producer.current", async (conn, t) =>
        {
            int matches = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM producer_identity WHERE server_id = @Server AND instance_epoch = @Epoch AND instance_id = @Instance",
                new { Server = identity.ServerId.ToString("N"), Epoch = identity.InstanceEpoch, Instance = identity.InstanceId.ToString("N") }, cancellationToken: t)).ConfigureAwait(false);
            return matches == 1;
        }, ct).ConfigureAwait(false);
    }

    // Historical commit evidence only; never authorizes a link or ownership change.
    public async Task<bool> HasCommittedFinalAsync(PlayerState state, Guid transferId, CancellationToken ct)
    {
        byte[] hash = FinalSaveReceiptHash.Compute(state, transferId);
        return await _db.QueryWithRetryAsync("player.final-receipt", async (conn, t) =>
        {
            byte[]? stored = await conn.QuerySingleOrDefaultAsync<byte[]>(new CommandDefinition(
                "SELECT payload_hash FROM player_final_save_receipt WHERE char_id = @CharId AND ownership_epoch = @Epoch AND transfer_id = @Id AND save_revision = @Revision AND hash_version = 1",
                new { state.CharId, Epoch = state.OwnershipEpoch, Id = transferId.ToString("N"), Revision = state.SaveRevision }, cancellationToken: t)).ConfigureAwait(false);
            return stored != null && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(stored, hash);
        }, ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyDictionary<ulong, PlayerSaveResult>> SaveBatchCoreAsync(IReadOnlyList<PlayerState> states, CancellationToken ct, Guid? transferId = null, bool release = false, ProducerIdentity? producer = null)
    {
        if (release && (!transferId.HasValue || states.Count != 1))
            throw new ArgumentException("Final save requires exactly one owned snapshot.");
        byte[]? finalHash = release ? FinalSaveReceiptHash.Compute(states[0], transferId!.Value) : null;
        Dictionary<ulong, PlayerSaveResult> results = new Dictionary<ulong, PlayerSaveResult>(states.Count);
        if (states.Count == 0)
            return results;

        Dictionary<ulong, PlayerState> last = new Dictionary<ulong, PlayerState>(states.Count);
        foreach (PlayerState s in states)
            if (!last.TryGetValue(s.CharId, out PlayerState? previous) || PlayerState.CompareVersion(s, previous) >= 0)
                last[s.CharId] = s;
        // 키 순서로 잠그면 서로 겹치는 두 배치가 서로를 기다리는 교착이 줄어든다.
        List<PlayerState> ordered = new List<PlayerState>(last.Values);
        ordered.Sort((x, y) => x.CharId.CompareTo(y.CharId));

        List<KeyValuePair<ulong, ulong[]>> toCommit = new List<KeyValuePair<ulong, ulong[]>>();
        long tablesWritten = 0;
        bool versionedWritten = false;
        await _db.InTransactionAsync("player.save", async (conn, tx, t) =>
        {
            results.Clear();
            if (!await LockProducerAsync(conn, tx, producer, t).ConfigureAwait(false))
            {
                foreach (var state in ordered) results[state.CharId] = PlayerSaveResult.InvalidOwnership;
                return;
            }
            tablesWritten = 0;
            versionedWritten = false;
            List<object?[]> players = new List<object?[]>();
            List<object?[]> wallet = new List<object?[]>(), skills = new List<object?[]>(), items = new List<object?[]>(), pets = new List<object?[]>(), shopBuys = new List<object?[]>(), packages = new List<object?[]>(), mails = new List<object?[]>(), quests = new List<object?[]>(), attendance = new List<object?[]>(), growth = new List<object?[]>(), equip = new List<object?[]>(), enhance = new List<object?[]>();
            List<object> walletKeys = new List<object>(), skillKeys = new List<object>(), itemKeys = new List<object>(), petKeys = new List<object>(), shopBuyKeys = new List<object>(), packageKeys = new List<object>(), mailKeys = new List<object>(), questKeys = new List<object>(), attendanceKeys = new List<object>(), growthKeys = new List<object>(), equipKeys = new List<object>(), enhanceKeys = new List<object>();
            toCommit = new List<KeyValuePair<ulong, ulong[]>>(ordered.Count);
            foreach (PlayerState s in ordered)
            {
                var key = new { CharId = s.CharId };
                await conn.ExecuteAsync(new CommandDefinition("INSERT INTO player_save_version (char_id) VALUES (@CharId) ON DUPLICATE KEY UPDATE char_id = char_id", key, tx, cancellationToken: t)).ConfigureAwait(false);
                PlayerRow version = await conn.QuerySingleAsync<PlayerRow>(new CommandDefinition("SELECT ownership_epoch AS OwnershipEpoch, save_revision AS SaveRevision FROM player_save_version WHERE char_id = @CharId FOR UPDATE", key, tx, cancellationToken: t)).ConfigureAwait(false);
                if (transferId.HasValue)
                {
                    if (!await MatchesProducerAsync(conn, tx, s.CharId, producer, t).ConfigureAwait(false))
                    {
                        results[s.CharId] = PlayerSaveResult.InvalidOwnership;
                        continue;
                    }
                    var ownerKey = new { s.CharId, Epoch = s.OwnershipEpoch, Id = transferId.Value.ToString("N") };
                    byte? phase = await conn.QuerySingleOrDefaultAsync<byte?>(new CommandDefinition("SELECT phase FROM player_ownership WHERE char_id = @CharId AND ownership_epoch = @Epoch AND transfer_id = @Id FOR UPDATE", ownerKey, tx, cancellationToken: t)).ConfigureAwait(false);
                    if (version.OwnershipEpoch != s.OwnershipEpoch || !phase.HasValue)
                    {
                        results[s.CharId] = PlayerSaveResult.InvalidOwnership;
                        continue;
                    }
                    if (release && phase == (byte)PlayerOwnershipPhase.Released && version.SaveRevision == s.SaveRevision)
                    {
                        byte[]? committedHash = await conn.QuerySingleOrDefaultAsync<byte[]>(new CommandDefinition(
                            "SELECT payload_hash FROM player_final_save_receipt WHERE char_id = @CharId AND ownership_epoch = @Epoch AND transfer_id = @Id AND save_revision = @Revision AND hash_version = 1",
                            new { s.CharId, Epoch = s.OwnershipEpoch, Id = transferId.Value.ToString("N"), Revision = s.SaveRevision }, tx, cancellationToken: t)).ConfigureAwait(false);
                        results[s.CharId] = committedHash != null && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(committedHash, finalHash!)
                            ? PlayerSaveResult.DuplicateVersion : PlayerSaveResult.InvalidOwnership;
                        continue;
                    }
                    if (phase != (byte)(release ? PlayerOwnershipPhase.Releasing : PlayerOwnershipPhase.Active))
                    {
                        results[s.CharId] = PlayerSaveResult.InvalidOwnership;
                        continue;
                    }
                    // A final snapshot must advance the revision, never release on an old save.
                    if (release && s.SaveRevision <= version.SaveRevision)
                    {
                        results[s.CharId] = PlayerSaveResult.StaleVersion;
                        continue;
                    }
                }
                else if (await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM player_ownership WHERE char_id = @CharId", key, tx, cancellationToken: t)).ConfigureAwait(false) != 0)
                {
                    results[s.CharId] = PlayerSaveResult.InvalidOwnership;
                    continue;
                }
                bool versioned = s.OwnershipEpoch != 0;
                if (s.OwnershipEpoch > version.OwnershipEpoch || (versioned && s.SaveRevision == 0) || (!versioned && s.SaveRevision != 0))
                {
                    results[s.CharId] = PlayerSaveResult.InvalidOwnership;
                    continue;
                }
                if (version.OwnershipEpoch > s.OwnershipEpoch || (versioned && version.SaveRevision > s.SaveRevision))
                {
                    results[s.CharId] = PlayerSaveResult.StaleVersion;
                    continue;
                }
                if (versioned && version.SaveRevision == s.SaveRevision)
                {
                    results[s.CharId] = PlayerSaveResult.DuplicateVersion;
                    continue;
                }
                if (versioned)
                    await conn.ExecuteAsync(new CommandDefinition("UPDATE player_save_version SET ownership_epoch = @OwnershipEpoch, save_revision = @SaveRevision WHERE char_id = @CharId", new { s.CharId, s.OwnershipEpoch, s.SaveRevision }, tx, cancellationToken: t)).ConfigureAwait(false);
                ulong[]? h = versioned ? null : PlayerStateFingerprint.Compute(s);
                uint changed = h == null ? uint.MaxValue : _saved.Changed(s.CharId, h);
                if (changed == 0)
                {
                    results[s.CharId] = PlayerSaveResult.Unchanged;
                    Interlocked.Increment(ref _skipped);
                    continue;
                }
                results[s.CharId] = PlayerSaveResult.Applied;
                if (h != null)
                    toCommit.Add(new KeyValuePair<ulong, ulong[]>(s.CharId, h));
                else
                    versionedWritten = true;
                if ((changed & PlayerStateFingerprint.PlayerBit) != 0)
                    players.Add(new object?[] { s.CharId, s.HeroId, s.HasVitals, s.Hp, s.Mp, s.ArrivalZone, s.ArrivalX, s.ArrivalY, s.Level, s.Exp, s.Rank, s.Merit, s.BagStep });
                if ((changed & PlayerStateFingerprint.WalletBit) != 0)
                {
                    walletKeys.Add(s.CharId);
                    foreach (KeyValuePair<uint, uint> w in s.Wallet)
                        wallet.Add(new object?[] { s.CharId, w.Key, w.Value });
                }
                if ((changed & PlayerStateFingerprint.SkillsBit) != 0)
                {
                    skillKeys.Add(s.CharId);
                    foreach (KeyValuePair<uint, byte> k in s.Skills)
                        skills.Add(new object?[] { s.CharId, k.Key, k.Value });
                }
                if ((changed & PlayerStateFingerprint.ItemsBit) != 0)
                {
                    itemKeys.Add(s.CharId);
                    for (int i = 0; i < s.Items.Count; ++i)
                        items.Add(new object?[] { s.CharId, (ushort)i, s.Items[i].Key, s.Items[i].Value });
                }
                if ((changed & PlayerStateFingerprint.PetsBit) != 0)
                {
                    petKeys.Add(s.CharId);
                    foreach (PetRecord r in s.Pets)
                        pets.Add(new object?[] { s.CharId, r.Tier, r.Level, r.Exp, r.Tier == s.EquippedPet });
                }
                if ((changed & PlayerStateFingerprint.ShopBuysBit) != 0)
                {
                    shopBuyKeys.Add(s.CharId);
                    foreach (ShopBuyRecord r in s.ShopBuys)
                        shopBuys.Add(new object?[] { s.CharId, r.ProductId, r.Day, r.Count });
                }
                if ((changed & PlayerStateFingerprint.PackagesBit) != 0)
                {
                    packageKeys.Add(s.CharId);
                    foreach (PackageRecord r in s.Packages)
                        packages.Add(new object?[] { s.CharId, r.PackageId, r.ClaimedMask });
                }
                if ((changed & PlayerStateFingerprint.MailsBit) != 0)
                {
                    mailKeys.Add(s.CharId);
                    foreach (MailRecord r in s.Mails)
                        mails.Add(new object?[] { s.CharId, r.MailId, (byte)r.Kind, r.Read, r.Title, r.Body, r.RewardText(), r.ReceivedAt, r.ExpireAt, r.ClaimedAt });
                }
                if ((changed & PlayerStateFingerprint.AttendanceBit) != 0)
                {
                    attendanceKeys.Add(s.CharId);
                    foreach (AttendanceRecord r in s.Attendance)
                        attendance.Add(new object?[] { s.CharId, r.EventId, r.DaysDone, r.LastDay });
                }
                if ((changed & PlayerStateFingerprint.GrowthBit) != 0)
                {
                    growthKeys.Add(s.CharId);
                    foreach (GrowthRecord r in s.Growth)
                        growth.Add(new object?[] { s.CharId, r.EventId, r.StartDay, r.DaysDone, r.LastDay, r.ClaimedMask });
                }
                if ((changed & PlayerStateFingerprint.EquipBit) != 0)
                {
                    equipKeys.Add(s.CharId);
                    for (int slot = 0; slot < PlayerState.EquipSlots; ++slot)          // 입은 것도 갖고 있는 것도 없는 칸은 행을 만들지 않는다
                        if (s.Equip[slot] != 0 || s.EquipOwned[slot] != 0)
                            equip.Add(new object?[] { s.CharId, (byte)1, (byte)slot, s.Equip[slot], s.EquipOwned[slot] });
                    for (int kind = 0; kind < PlayerState.AccessoryKinds; ++kind)
                    {
                        byte worn = s.AccTier != 0 && s.AccKind == kind ? s.AccTier : (byte)0;
                        if (worn != 0 || s.AccOwned[kind] != 0)
                            equip.Add(new object?[] { s.CharId, (byte)2, (byte)kind, worn, s.AccOwned[kind] });
                    }
                }
                if ((changed & PlayerStateFingerprint.EnhanceBit) != 0)
                {
                    enhanceKeys.Add(s.CharId);
                    for (int slot = 0; slot < PlayerState.EnhanceSlots; ++slot)
                        if (s.EnhanceLevel[slot] != 0 || s.EnhanceFail[slot] != 0)
                            enhance.Add(new object?[] { s.CharId, (byte)slot, s.EnhanceLevel[slot], s.EnhanceFail[slot] });
                }
                if ((changed & PlayerStateFingerprint.QuestsBit) != 0)
                {
                    questKeys.Add(s.CharId);
                    foreach (QuestRecord r in s.Quests)
                    {
                        byte[] progress = new byte[PlayerState.MaxQuestObjectives * 2];
                        for (int k = 0; k < PlayerState.MaxQuestObjectives; ++k)
                        {
                            progress[k * 2] = (byte)r.Progress[k];
                            progress[k * 2 + 1] = (byte)(r.Progress[k] >> 8);
                        }
                        quests.Add(new object?[] { s.CharId, (uint)r.QuestId, false, (uint)r.Day, progress });
                    }
                    foreach (QuestDoneRecord r in s.QuestsDone)
                        quests.Add(new object?[] { s.CharId, (uint)r.QuestId, true, (uint)r.Day, new byte[PlayerState.MaxQuestObjectives * 2] });
                }
            }
            if (toCommit.Count == 0) return;
            SqlBatch b = new SqlBatch();
            if (players.Count != 0)
                b.AddUpsertRows("players", PlayerCols, PlayerKey, players);
            // 재화/스킬/가방/펫/구매 기록/패키지 기록은 바뀐 표만 통째로 갈아 끼운다(칸 수가 작아 변경분 비교보다 단순하고, 같은 트랜잭션이라 중간 상태는 보이지 않는다).
            b.AddReplaceRows("player_currency", "char_id", walletKeys, WalletCols, wallet);
            b.AddReplaceRows("player_skill", "char_id", skillKeys, SkillCols, skills);
            b.AddReplaceRows("player_items", "char_id", itemKeys, ItemCols, items);
            b.AddReplaceRows("player_pet", "char_id", petKeys, PetCols, pets);
            b.AddReplaceRows("player_shop_buy", "char_id", shopBuyKeys, ShopBuyCols, shopBuys);
            b.AddReplaceRows("player_package", "char_id", packageKeys, PackageCols, packages);
            b.AddReplaceRows("player_mail", "char_id", mailKeys, MailCols, mails);
            b.AddReplaceRows("player_quest", "char_id", questKeys, QuestCols, quests);
            b.AddReplaceRows("player_attendance", "char_id", attendanceKeys, AttendanceCols, attendance);
            b.AddReplaceRows("player_growth", "char_id", growthKeys, GrowthCols, growth);
            b.AddReplaceRows("player_equip", "char_id", equipKeys, EquipCols, equip);
            b.AddReplaceRows("player_enhance", "char_id", enhanceKeys, EnhanceCols, enhance);
            await MySqlDb.ExecuteBatchAsync(conn, tx, b, t).ConfigureAwait(false);
            if (release && results[ordered[0].CharId] == PlayerSaveResult.Applied)
            {
                PlayerState final = ordered[0];
                var args = new { final.CharId, Epoch = final.OwnershipEpoch, Id = transferId!.Value.ToString("N"), From = (byte)PlayerOwnershipPhase.Releasing, To = (byte)PlayerOwnershipPhase.Released };
                if (await conn.ExecuteAsync(new CommandDefinition("UPDATE player_ownership SET phase = @To WHERE char_id = @CharId AND ownership_epoch = @Epoch AND transfer_id = @Id AND phase = @From", args, tx, cancellationToken: t)).ConfigureAwait(false) != 1)
                    throw new InvalidOperationException("Final ownership release failed.");
                await conn.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO player_final_save_receipt (char_id, ownership_epoch, transfer_id, save_revision, hash_version, payload_hash) VALUES (@CharId, @Epoch, @Id, @Revision, 1, @Hash)",
                    new { final.CharId, Epoch = final.OwnershipEpoch, Id = transferId.Value.ToString("N"), Revision = final.SaveRevision, Hash = finalHash }, tx, cancellationToken: t)).ConfigureAwait(false);
                if (producer != null)
                    await conn.ExecuteAsync(new CommandDefinition("INSERT INTO player_final_receipt_producer (char_id, ownership_epoch, transfer_id, save_revision, server_id, instance_epoch, instance_id) VALUES (@CharId, @Ownership, @Transfer, @Revision, @Server, @Epoch, @Instance)", new { final.CharId, Ownership = final.OwnershipEpoch, Transfer = transferId.Value.ToString("N"), Revision = final.SaveRevision, Server = producer.ServerId.ToString("N"), Epoch = producer.InstanceEpoch, Instance = producer.InstanceId.ToString("N") }, tx, cancellationToken: t)).ConfigureAwait(false);
            }
            tablesWritten = (players.Count != 0 ? 1 : 0) + (walletKeys.Count != 0 ? 1 : 0) + (skillKeys.Count != 0 ? 1 : 0) + (itemKeys.Count != 0 ? 1 : 0) + (petKeys.Count != 0 ? 1 : 0) + (shopBuyKeys.Count != 0 ? 1 : 0) + (packageKeys.Count != 0 ? 1 : 0) + (mailKeys.Count != 0 ? 1 : 0) + (questKeys.Count != 0 ? 1 : 0) + (attendanceKeys.Count != 0 ? 1 : 0) + (growthKeys.Count != 0 ? 1 : 0) + (equipKeys.Count != 0 ? 1 : 0) + (enhanceKeys.Count != 0 ? 1 : 0);
        }, ct, System.Data.IsolationLevel.ReadCommitted).ConfigureAwait(false);

        if (versionedWritten)
            _saved.Clear();
        foreach (KeyValuePair<ulong, ulong[]> c in toCommit)
            _saved.Commit(c.Key, c.Value);
        Interlocked.Add(ref _tablesWritten, tablesWritten);
        return results;
    }
}
