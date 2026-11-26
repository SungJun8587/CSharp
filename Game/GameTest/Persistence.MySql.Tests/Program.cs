// MySqlPlayerStore 통합 시험(실제 MySQL 필요).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Core.Data;
using Game.Persistence.MySql;
using Game.ZoneCommon;
using MySqlConnector;

namespace Game.Persistence.MySql.Tests;

public static class Program
{
    private static int s_pass, s_fail;

    private static void Check(bool ok, string what)
    {
        if (ok) { ++s_pass; return; }
        ++s_fail;
        Console.WriteLine("  FAIL: " + what);
    }

    public static async Task<int> Main()
    {
        string? cs = Environment.GetEnvironmentVariable("CORE_DATA_TEST_DB");
        if (string.IsNullOrEmpty(cs))
        {
            Console.WriteLine("CORE_DATA_TEST_DB 가 없어 시험을 건너뜁니다.");
            return 0;
        }
        try { await Run(cs); }
        catch (Exception e) { ++s_fail; Console.WriteLine("  FAIL (exception): " + e); }
        Console.WriteLine("passed " + s_pass + ", failed " + s_fail);
        return s_fail == 0 ? 0 : 1;
    }

    private static async Task<long> Scalar(MySqlConnection c, string sql)
    {
        await using MySqlCommand cmd = new MySqlCommand(sql, c);
        object? r = await cmd.ExecuteScalarAsync();
        return r == null || r is DBNull ? -1 : Convert.ToInt64(r);
    }

    private static async Task Exec(MySqlConnection c, string sql)
    {
        await using MySqlCommand cmd = new MySqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string FindSchemaDir()
    {
        for (string? d = AppContext.BaseDirectory; d != null; d = Path.GetDirectoryName(d))
        {
            string p = Path.Combine(d, "Persistence", "Schema");
            if (Directory.Exists(p)) return p;
        }
        throw new DirectoryNotFoundException("Persistence/Schema not found above " + AppContext.BaseDirectory);
    }

    private static PlayerState Make(ulong id, int hp)
    {
        PlayerState s = new PlayerState { CharId = id, HeroId = 3, HasVitals = true, Hp = hp, Mp = 7, ArrivalZone = 2, ArrivalX = 12.5f, ArrivalY = 33.25f, Level = 9, Exp = 120, Rank = 4, Merit = 987654 };
        s.Equip[0] = 3; s.Equip[3] = 6; s.EquipOwned[0] = (1 << 1) | (1 << 3); s.EquipOwned[3] = 1 << 6;
        s.Wallet.Add(new KeyValuePair<uint, uint>(1, 5000));
        s.Wallet.Add(new KeyValuePair<uint, uint>(2, 30));
        s.Skills.Add(new KeyValuePair<uint, byte>(11, 1));
        s.Skills.Add(new KeyValuePair<uint, byte>(12, 2));
        s.Items.Add(new KeyValuePair<uint, uint>(1001, 3));
        s.Items.Add(new KeyValuePair<uint, uint>(1002, 1));
        s.Pets.Add(new PetRecord(1, 3, 40));
        s.Pets.Add(new PetRecord(2, 1, 0));
        s.ShopBuys.Add(new ShopBuyRecord(1, 20000, 3));
        s.Packages.Add(new PackageRecord(2, 0b101));
        MailRecord mail = new MailRecord { MailId = 4, Kind = MailKind.Item, Read = true, Title = "점검 보상", Body = "받으세요", ReceivedAt = 1_800_000_000, ExpireAt = 1_800_000_000 + 7 * 86400, ClaimedAt = 1_800_000_100 };
        mail.Rewards.Add(new KeyValuePair<uint, uint>(1001, 5)); mail.Rewards.Add(new KeyValuePair<uint, uint>(1002, 30));
        s.Mails.Add(mail);
        MailRecord pm = new MailRecord { MailId = 5, Kind = MailKind.Package, Title = "패키지", ReceivedAt = 1_800_000_000 };
        pm.Rewards.Add(new KeyValuePair<uint, uint>(1, 1)); pm.Rewards.Add(new KeyValuePair<uint, uint>(3, 1));
        s.Mails.Add(pm);
        s.EquippedPet = 2;
        return s;
    }

    private static async Task Run(string cs)
    {
        using MySqlDb admin = new MySqlDb(cs, null, new DbMetrics(new Core.Util.MetricRegistry(), 0, null, "t_admin"));
        await using (MySqlConnection c = await admin.OpenAsync(CancellationToken.None))
        {
            string name = (await new MySqlCommand("SELECT DATABASE()", c).ExecuteScalarAsync())?.ToString() ?? "";
            if (name.IndexOf("test", StringComparison.OrdinalIgnoreCase) < 0)
            {
                ++s_fail;
                Console.WriteLine("  FAIL: refusing to run, database '" + name + "' does not look like a test database (name must contain 'test')");
                return;
            }
            foreach (string t in new[] { "player_items", "player_currency", "player_skill", "players", "schema_version" })
                await Exec(c, "DROP TABLE IF EXISTS `" + t + "`");
        }

        // 실제 스키마 스크립트(001~)를 새 데이터베이스에 적용한다. 002 의 조건부 ALTER(사용자 변수)도 여기서 확인된다.
        string schemaDir = FindSchemaDir();
        int files = Directory.GetFiles(schemaDir, "*.sql").Length;
        Check(await MigrationRunner.MigrateAsync(admin, schemaDir, CancellationToken.None) == files, "real schema scripts apply on a fresh database");
        Check(await MigrationRunner.MigrateAsync(admin, schemaDir, CancellationToken.None) == 0, "real schema scripts are idempotent");

        using MySqlPlayerStore store = new MySqlPlayerStore(cs);
        Check(await store.LoadAsync(424242, CancellationToken.None) == null, "unknown character loads as null");

        // 저장 -> 읽기
        PlayerState a = Make(1, 500);
        await store.SaveAsync(a, CancellationToken.None);
        PlayerState? back = await store.LoadAsync(1, CancellationToken.None);
        Check(back != null && back.HeroId == 3 && back.HasVitals && back.Hp == 500 && back.Mp == 7 && back.ArrivalZone == 2 && back.ArrivalX == 12.5f && back.ArrivalY == 33.25f && back.Level == 9 && back.Exp == 120 && back.Rank == 4 && back.Merit == 987654 && back.Equip[0] == 3 && back.Equip[3] == 6 && back.Equip[1] == 0 && back.EquipOwned[0] == ((1 << 1) | (1 << 3)) && back.EquipOwned[3] == 1 << 6, "player row round trip (rank, merit, equipment)");
        Check(back != null && back.Wallet.SequenceEqual(a.Wallet) && back.Skills.SequenceEqual(a.Skills) && back.Items.SequenceEqual(a.Items), "wallet / skills / items round trip");
        Check(back != null && back.Pets.SequenceEqual(a.Pets) && back.EquippedPet == 2, "pets round trip (levels, exp, equipped tier)");
        Check(back != null && back.ShopBuys.SequenceEqual(a.ShopBuys), "shop buys round trip");
        Check(back != null && back.Packages.SequenceEqual(a.Packages), "packages round trip (claimed mask)");
        Check(back != null && back.Mails.Count == 2 && back.Mails[0].MailId == 4 && back.Mails[0].Kind == MailKind.Item && back.Mails[0].Read && back.Mails[0].Title == "점검 보상" && back.Mails[0].Body == "받으세요" && back.Mails[0].ReceivedAt == 1_800_000_000u
            && back.Mails[0].ExpireAt == 1_800_000_000u + 7 * 86400 && back.Mails[0].ClaimedAt == 1_800_000_100u && back.Mails[0].RewardText() == "1001,5;1002,30" && back.Mails[1].Kind == MailKind.Package && back.Mails[1].ClaimedAt == 0 && back.Mails[1].RewardText() == "1;3", "mails round trip (kind, times, claimed time, reward text)");
        Check(store.TablesWritten == 8 && store.SkippedSaves == 0, "first save writes every table");

        // 그대로 다시 저장 -> DB 에 가지 않는다
        await store.SaveAsync(Make(1, 500), CancellationToken.None);
        Check(store.SkippedSaves == 1 && store.TablesWritten == 8, "unchanged save is skipped");

        // hp 만 바뀜 -> players 한 표만 쓴다. 자식 표는 건드리지 않는다는 것을 DB 를 직접 고쳐 둔 값이 남는 것으로 확인한다.
        await using (MySqlConnection c = await admin.OpenAsync(CancellationToken.None))
            await Exec(c, "UPDATE player_currency SET amount = 1 WHERE char_id = 1 AND currency_id = 1");
        await store.SaveAsync(Make(1, 400), CancellationToken.None);
        await using (MySqlConnection c = await admin.OpenAsync(CancellationToken.None))
        {
            Check(store.TablesWritten == 9, "hp change writes only the players row (tables written " + store.TablesWritten + ")");
            Check(await Scalar(c, "SELECT hp FROM players WHERE char_id = 1") == 400, "hp was saved");
            Check(await Scalar(c, "SELECT amount FROM player_currency WHERE char_id = 1 AND currency_id = 1") == 1, "unchanged child table was not rewritten");
        }

        // 캐시를 비우면 모두 다시 쓴다(밖에서 고친 값이 덮어써진다)
        store.InvalidateSavedCache();
        await store.SaveAsync(Make(1, 400), CancellationToken.None);
        await using (MySqlConnection c = await admin.OpenAsync(CancellationToken.None))
            Check(await Scalar(c, "SELECT amount FROM player_currency WHERE char_id = 1 AND currency_id = 1") == 5000, "after invalidation everything is rewritten");

        // 가방에서 아이템 제거 -> 가방 표만 갈아 끼운다
        PlayerState b = Make(1, 400);
        b.Items.RemoveAt(1);
        await store.SaveAsync(b, CancellationToken.None);
        await using (MySqlConnection c = await admin.OpenAsync(CancellationToken.None))
            Check(await Scalar(c, "SELECT COUNT(*) FROM player_items WHERE char_id = 1") == 1, "removed item row is gone");

        // 재화를 모두 비움 -> 행이 모두 지워진다
        PlayerState e = Make(1, 400);
        e.Items.RemoveAt(1);
        e.Wallet.Clear();
        await store.SaveAsync(e, CancellationToken.None);
        await using (MySqlConnection c = await admin.OpenAsync(CancellationToken.None))
            Check(await Scalar(c, "SELECT COUNT(*) FROM player_currency WHERE char_id = 1") == 0, "emptied wallet deletes its rows");

        // 배치: 같은 캐릭터가 여럿이면 마지막 것, 여러 명을 한꺼번에
        List<PlayerState> batch = new List<PlayerState>();
        for (ulong id = 100; id < 220; ++id) batch.Add(Make(id, 10));
        batch.Add(Make(100, 77));
        await store.SaveBatchAsync(batch, CancellationToken.None);
        await using (MySqlConnection c = await admin.OpenAsync(CancellationToken.None))
        {
            Check(await Scalar(c, "SELECT COUNT(*) FROM players WHERE char_id >= 100") == 120, "batch of 120 players saved");
            Check(await Scalar(c, "SELECT hp FROM players WHERE char_id = 100") == 77, "duplicate in a batch: the last state wins");
            Check(await Scalar(c, "SELECT COUNT(*) FROM player_items WHERE char_id >= 100") == 240 && await Scalar(c, "SELECT COUNT(*) FROM player_skill WHERE char_id >= 100") == 240, "child rows of the batch saved");
        }

        // 서로 다른 캐릭터를 저장하는 배치 여럿이 동시에 돌아도(키 범위가 이웃) 교착 없이 끝난다(같은 캐릭터를 동시에 저장하는 것은 지원하지 않는다)
        Task[] many = new Task[8];
        for (int i = 0; i < many.Length; ++i)
        {
            int k = i;
            many[i] = Task.Run(async () =>
            {
                List<PlayerState> l = new List<PlayerState>();
                for (ulong id = 1000; id < 1050; ++id) l.Add(Make(id + (ulong)k * 50, 20 + k));
                await store.SaveBatchAsync(l, CancellationToken.None);
            });
        }
        await Task.WhenAll(many);
        await using (MySqlConnection c = await admin.OpenAsync(CancellationToken.None))
            Check(await Scalar(c, "SELECT COUNT(*) FROM players WHERE char_id >= 1000") == 400, "concurrent batches with neighbouring key ranges all complete (players " + await Scalar(c, "SELECT COUNT(*) FROM players WHERE char_id >= 1000") + ")");

        foreach (string t in new[] { "player_items", "player_currency", "player_skill", "players", "schema_version" })
            await using (MySqlConnection c = await admin.OpenAsync(CancellationToken.None))
                await Exec(c, "DROP TABLE IF EXISTS `" + t + "`");
    }
}
