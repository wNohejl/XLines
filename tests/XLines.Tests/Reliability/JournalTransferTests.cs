using XLines.Core.Entities;
using XLines.Core.Sync;
using XLines.Data;
using XLines.Ingestion.Services;
using XLines.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace XLines.Tests.Reliability;

/// <summary>
/// The journal file between two machines (ADR 0025), against two real Postgres databases that
/// number their games differently: a game is found by its provider id, not its row id; a game
/// the other database lacks is named, not guessed; an edit on both sides is a conflict; a
/// deletion beats an older edit and loses to a newer one; and importing the same file twice
/// changes nothing the second time. Also the audit and tombstones every journal write leaves.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresCollection.Name)]
public class JournalTransferTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Kickoff = new(2025, 9, 7, 17, 0, 0, TimeSpan.Zero);

    /// <summary>A fresh, migrated database in the fixture's server: the laptop beside the desktop.</summary>
    private async Task<string> NewDatabaseAsync()
    {
        var name = "jt_" + Guid.NewGuid().ToString("N")[..12];
        await using (var admin = fixture.CreateContext())
        {
            // The name is made here, not taken from anywhere: nothing to inject.
            var create = "CREATE DATABASE \"" + name + "\"";
            await admin.Database.ExecuteSqlRawAsync(create);
        }

        var cs = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name }.ConnectionString;
        await using var db = TestDatabases.Context(cs);
        await db.Database.MigrateAsync();
        return cs;
    }

    private static JournalService Journal(XLinesDbContext db)
        => new(db, new SettlementService(db, NullLogger<SettlementService>.Instance, TimeProvider.System), TimeProvider.System);

    /// <summary>
    /// The NFL, its two sides and the one game, with <paramref name="fillers"/> other games added
    /// first so this database numbers the game differently from the other.
    /// </summary>
    private static async Task<int> SeedGameAsync(string cs, int fillers, string? espnId = "401772918", DateTimeOffset? startsAt = null)
    {
        await using var db = TestDatabases.Context(cs);

        var sport = await db.Sports.FirstOrDefaultAsync(s => s.Key == "nfl");
        if (sport is null)
        {
            sport = new Sport { Key = "nfl", Name = "NFL" };
            db.Sports.Add(sport);
            await db.SaveChangesAsync();
        }

        var bills = await db.Teams.FirstOrDefaultAsync(t => t.Name == "Buffalo Bills")
                    ?? db.Teams.Add(new Team { SportId = sport.Id, Name = "Buffalo Bills", Abbrev = "BUF", ExternalIds = new() { ["espn"] = "2" } }).Entity;
        var ravens = await db.Teams.FirstOrDefaultAsync(t => t.Name == "Baltimore Ravens")
                     ?? db.Teams.Add(new Team { SportId = sport.Id, Name = "Baltimore Ravens", Abbrev = "BAL", ExternalIds = new() { ["espn"] = "33" } }).Entity;
        await db.SaveChangesAsync();

        for (var i = 0; i < fillers; i++)
            db.Games.Add(new Game
            {
                SportId = sport.Id,
                HomeTeamId = ravens.Id,
                AwayTeamId = bills.Id,
                SeasonYear = 2024,
                StartsAt = Kickoff.AddDays(-400 - i),
                ExternalIds = new() { ["espn"] = $"filler-{i}" }
            });
        await db.SaveChangesAsync();

        var game = new Game
        {
            SportId = sport.Id,
            HomeTeamId = bills.Id,
            AwayTeamId = ravens.Id,
            SeasonYear = 2025,
            StartsAt = startsAt ?? Kickoff,
            Status = GameStatus.Final,
            HomeScore = 41,
            AwayScore = 40,
            ExternalIds = espnId is null ? new() : new() { ["espn"] = espnId }
        };
        db.Games.Add(game);
        await db.SaveChangesAsync();
        return game.Id;
    }

    private static EntryDraft Bet(int? gameId, string? note = null)
        => new(gameId, Markets.Moneyline, null, "Buffalo Bills", null, -150m, 75m, "draftkings", note);

    private static async Task<JournalFile> ExportAsync(string cs)
    {
        await using var db = TestDatabases.Context(cs);
        return await new JournalTransfer(db).ReadAsync();
    }

    private static async Task<JournalImportPlan> ImportAsync(string cs, JournalFile file, bool dryRun = false)
    {
        await using var db = TestDatabases.Context(cs);
        return await new JournalTransfer(db).MergeAsync(file, "journal.json", dryRun);
    }

    [Fact]
    public async Task The_journal_is_ahead_by_what_changed_here_since_its_last_export_and_not_by_what_an_import_brought()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var dir = Directory.CreateTempSubdirectory("journal-ahead-").FullName;
        var path = Path.Combine(dir, "journal.json");

        async Task<JournalAhead?> AheadAsync(string cs)
        {
            await using var db = TestDatabases.Context(cs);
            return await JournalAhead.ReadAsync(db);
        }

        async Task Export(string cs)
        {
            await using var db = TestDatabases.Context(cs);
            await new JournalTransfer(db).ExportAsync(path);
        }

        try
        {
            int kept, dropped;
            await using (var db = TestDatabases.Context(desktop))
            {
                kept = (await Journal(db).SaveEntryAsync(Bet(null) with { FreeTextMarket = "one" })).Id;
                dropped = (await Journal(db).SaveEntryAsync(Bet(null) with { FreeTextMarket = "two" })).Id;
            }

            // A desk whose journal has never travelled has nothing to be behind.
            Assert.Null(await AheadAsync(desktop));

            await Export(desktop);
            Assert.Null(await AheadAsync(desktop));

            // A new bet, a deletion, and a parlay with its two legs; a bet changed twice is one bet.
            await using (var db = TestDatabases.Context(desktop))
            {
                var journal = Journal(db);
                await journal.DeleteEntryAsync(dropped);
                await journal.SaveEntryAsync(Bet(null, "first note") with { FreeTextMarket = "one" }, kept);
                await journal.SaveEntryAsync(Bet(null, "second note") with { FreeTextMarket = "one" }, kept);
                await journal.SaveParlayAsync(new ParlayDraft("fanduel", 20m, 450m, null,
                    [Bet(null) with { FreeTextMarket = "a" }, Bet(null) with { FreeTextMarket = "b" }]));
            }

            var ahead = await AheadAsync(desktop);
            Assert.Equal((4, 1), (ahead!.Bets, ahead.Parlays));
            Assert.True(ahead.OldestChangeUtc >= ahead.ExportedAtUtc);

            await Export(desktop);
            Assert.Null(await AheadAsync(desktop));

            // The laptop takes the file and is ahead of nothing, though it has never exported; then a bet of its own.
            await using (var db = TestDatabases.Context(laptop))
                await new JournalTransfer(db).ImportAsync(path, dryRun: false);
            Assert.Null(await AheadAsync(laptop));

            await using (var db = TestDatabases.Context(laptop))
                await Journal(db).SaveEntryAsync(Bet(null) with { FreeTextMarket = "three" });
            var onLaptop = await AheadAsync(laptop);
            Assert.Equal((1, 0, (DateTime?)null), (onLaptop!.Bets, onLaptop.Parlays, onLaptop.ExportedAtUtc));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Moments_kept_travel_with_their_bet_and_an_older_file_that_knows_of_none_erases_none()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var onDesktop = await SeedGameAsync(desktop, fillers: 0);
        await SeedGameAsync(laptop, fillers: 5);

        int id;
        await using (var db = TestDatabases.Context(desktop))
        {
            var source = new Source { Key = "kept", Name = "TEST" };
            db.Sources.Add(source);
            await db.SaveChangesAsync();
            db.GamePlays.Add(new GamePlay { GameId = onDesktop, SourceId = source.Id, SourcePlayId = "a", Sequence = 40, Period = 4, Clock = "0:02", Text = "The winning kick", HomeScore = 41, AwayScore = 40 });
            await db.SaveChangesAsync();
            id = (await Journal(db).SaveEntryAsync(Bet(onDesktop))).Id;
        }
        await ImportAsync(laptop, await ExportAsync(desktop));

        // Kept on the desktop after the laptop took the bet: the stamp makes the desktop's the newer copy.
        await using (var db = TestDatabases.Context(desktop))
            Assert.Equal(MomentKept.Kept, (await Journal(db).KeepMomentAsync(id, 40)).Outcome);
        var file = JournalFile.Parse((await ExportAsync(desktop)).Serialize());
        Assert.Equal(1, (await ImportAsync(laptop, file)).Entries.Updated);
        Assert.Equal(1, (await ImportAsync(laptop, file)).Entries.Unchanged);

        // The laptop holds no plays at all, and still says the moment.
        await using (var db = TestDatabases.Context(laptop))
        {
            var moment = Assert.Single((await db.JournalEntries.AsNoTracking().SingleAsync()).KeptMoments);
            Assert.Equal((40L, (int?)4, "0:02", "The winning kick", (int?)41, (int?)40),
                (moment.Sequence, moment.Period, moment.Clock, moment.Words, moment.HomeScore, moment.AwayScore));
        }

        // A newer edit from a build that wrote no moments: its note is taken, the moment stays.
        var older = file with
        {
            Entries = [.. file.Entries.Select(e => e with { KeptMoments = null, Note = "from the old build", UpdatedAtUtc = e.UpdatedAtUtc.AddHours(1) })]
        };
        Assert.Equal(1, (await ImportAsync(laptop, older)).Entries.Updated);
        await using (var db = TestDatabases.Context(laptop))
        {
            var entry = await db.JournalEntries.AsNoTracking().SingleAsync();
            Assert.Equal("from the old build", entry.Note);
            Assert.Single(entry.KeptMoments);
        }

        // Let go on the laptop, then taken back: a list with nothing in it is a word, and not silence.
        await using (var db = TestDatabases.Context(laptop))
        {
            var entry = await db.JournalEntries.SingleAsync();
            Assert.True(await Journal(db).DropMomentAsync(entry.Id, 40));
            entry.UpdatedAtUtc = older.Entries[0].UpdatedAtUtc.AddHours(1);
            db.ImportingJournal = true;
            await db.SaveChangesAsync();
        }
        await ImportAsync(desktop, await ExportAsync(laptop));
        await using (var db = TestDatabases.Context(desktop))
            Assert.Empty((await db.JournalEntries.AsNoTracking().SingleAsync()).KeptMoments);
    }

    [Fact]
    public async Task A_play_kept_while_a_file_is_merged_is_not_written_over_by_it()
    {
        var cs = await NewDatabaseAsync();
        var gameId = await SeedGameAsync(cs, fillers: 0);

        int id;
        await using (var db = TestDatabases.Context(cs))
        {
            var source = new Source { Key = "race", Name = "TEST" };
            db.Sources.Add(source);
            await db.SaveChangesAsync();
            db.GamePlays.Add(new GamePlay { GameId = gameId, SourceId = source.Id, SourcePlayId = "a", Sequence = 20, Type = "Kickoff" });
            await db.SaveChangesAsync();
            id = (await Journal(db).SaveEntryAsync(Bet(gameId))).Id;
        }

        // A copy a moment newer than the bet here, with a play of its own: read now, it wins.
        var exported = await ExportAsync(cs);
        var file = exported with
        {
            Entries = [.. exported.Entries.Select(e => e with
            {
                Note = "from the file",
                KeptMoments = [new KeptMoment { Sequence = 40, Words = "The winning kick" }],
                UpdatedAtUtc = e.UpdatedAtUtc.AddMilliseconds(1)
            })]
        };
        await Task.Delay(50);

        // A desk is keeping a play as the import starts. Its write is the newest of the three.
        await using var desk = TestDatabases.Context(cs);
        await using (var held = await desk.Database.BeginTransactionAsync())
        {
            Assert.Equal(MomentKept.Kept, (await Journal(desk).KeepMomentAsync(id, 20)).Outcome);
            var import = ImportAsync(cs, file);
            await Task.Delay(1000);
            Assert.False(import.IsCompleted, "the import waits for the desk");

            await held.CommitAsync();
            Assert.Equal(0, (await import).Entries.Updated);
        }

        await using var read = TestDatabases.Context(cs);
        var entry = await read.JournalEntries.AsNoTracking().SingleAsync();
        Assert.Equal(20, Assert.Single(entry.KeptMoments).Sequence);
        Assert.Null(entry.Note);
    }

    [Fact]
    public async Task A_game_is_found_by_its_provider_id_where_the_other_database_numbers_it_differently()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var onDesktop = await SeedGameAsync(desktop, fillers: 0);
        var onLaptop = await SeedGameAsync(laptop, fillers: 5);
        Assert.NotEqual(onDesktop, onLaptop);

        Guid syncId;
        await using (var db = TestDatabases.Context(desktop))
            syncId = (await Journal(db).SaveEntryAsync(Bet(onDesktop, "on the Bills"))).SyncId;

        var plan = await ImportAsync(laptop, await ExportAsync(desktop));

        Assert.Equal(1, plan.Entries.New);
        Assert.Empty(plan.Unresolved);

        await using var check = TestDatabases.Context(laptop);
        var entry = await check.JournalEntries.SingleAsync();
        Assert.Equal(syncId, entry.SyncId);
        Assert.Equal(onLaptop, entry.GameId);
        Assert.Equal("on the Bills", entry.Note);
    }

    [Fact]
    public async Task A_game_with_no_shared_provider_id_is_found_by_its_sides_and_start()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var onDesktop = await SeedGameAsync(desktop, fillers: 0, espnId: "401772918");
        var onLaptop = await SeedGameAsync(laptop, fillers: 3, espnId: null, startsAt: Kickoff.AddMinutes(20));

        await using (var db = TestDatabases.Context(desktop))
            await Journal(db).SaveEntryAsync(Bet(onDesktop));

        await ImportAsync(laptop, await ExportAsync(desktop));

        await using var check = TestDatabases.Context(laptop);
        Assert.Equal(onLaptop, (await check.JournalEntries.SingleAsync()).GameId);
    }

    [Fact]
    public async Task A_game_the_other_database_lacks_is_named_not_guessed_and_linked_once_it_is_pulled()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var onDesktop = await SeedGameAsync(desktop, fillers: 0);

        // The laptop holds a game between the same sides a week earlier, under another ESPN id: not this one.
        await SeedGameAsync(laptop, fillers: 1, espnId: "401000000", startsAt: Kickoff.AddDays(-7));

        await using (var db = TestDatabases.Context(desktop))
            await Journal(db).SaveEntryAsync(Bet(onDesktop));

        var file = await ExportAsync(desktop);
        var plan = await ImportAsync(laptop, file);

        Assert.Equal(1, plan.Entries.New);
        Assert.Equal(1, plan.Entries.Unresolved);
        var said = Assert.Single(plan.Unresolved);
        Assert.Contains("Baltimore Ravens at Buffalo Bills", said);
        Assert.Contains("espn 401772918", said);

        await using (var check = TestDatabases.Context(laptop))
            Assert.Null((await check.JournalEntries.SingleAsync()).GameId);

        // The day is pulled; the same file now links the entry, and says nothing is missing.
        var pulled = await SeedGameAsync(laptop, fillers: 0);
        var again = await ImportAsync(laptop, file);

        Assert.Equal(1, again.Entries.Updated);
        Assert.Empty(again.Unresolved);
        await using (var check = TestDatabases.Context(laptop))
            Assert.Equal(pulled, (await check.JournalEntries.SingleAsync()).GameId);
    }

    [Fact]
    public async Task Importing_the_same_file_twice_changes_nothing_the_second_time()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var onDesktop = await SeedGameAsync(desktop, fillers: 0);
        await SeedGameAsync(laptop, fillers: 2);

        await using (var db = TestDatabases.Context(desktop))
        {
            var journal = Journal(db);
            await journal.SaveEntryAsync(Bet(onDesktop, "straight"));
            await journal.SaveParlayAsync(new ParlayDraft("fanduel", 20m, 450m, "a parlay", [Bet(onDesktop), Bet(null) with { FreeTextMarket = "Allen over 1.5 TDs" }]));
            await journal.SetStartingBankrollAsync(1000m);
        }

        var file = await ExportAsync(desktop);
        var first = await ImportAsync(laptop, file);
        Assert.Equal(3, first.Entries.New);
        Assert.Equal(1, first.Parlays.New);
        Assert.Equal(1, first.Settings.New);

        long audits;
        await using (var db = TestDatabases.Context(laptop))
            audits = await db.JournalAudit.LongCountAsync();

        var second = await ImportAsync(laptop, file);

        Assert.False(second.Writes);
        Assert.Equal(3, second.Entries.Unchanged);
        Assert.Equal(1, second.Parlays.Unchanged);
        Assert.Equal(1, second.Settings.Unchanged);
        Assert.Empty(second.Conflicts);

        await using (var db = TestDatabases.Context(laptop))
        {
            Assert.Equal(audits, await db.JournalAudit.LongCountAsync());
            Assert.Equal(2, await db.DataTransfers.CountAsync(t => t.Kind == DataTransferKind.JournalImported));
            Assert.All(await db.JournalAudit.ToListAsync(), a => Assert.Equal(JournalAuditAction.Imported, a.Action));
        }

        // And the laptop's own export, read back on the desktop, is the desktop's journal again.
        var back = await ImportAsync(desktop, await ExportAsync(laptop));
        Assert.False(back.Writes);
    }

    [Fact]
    public async Task A_dry_run_says_what_it_would_do_and_writes_nothing()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var onDesktop = await SeedGameAsync(desktop, fillers: 0);
        await SeedGameAsync(laptop, fillers: 0);

        await using (var db = TestDatabases.Context(desktop))
            await Journal(db).SaveEntryAsync(Bet(onDesktop));

        var plan = await ImportAsync(laptop, await ExportAsync(desktop), dryRun: true);

        Assert.Equal(1, plan.Entries.New);
        await using var check = TestDatabases.Context(laptop);
        Assert.Equal(0, await check.JournalEntries.CountAsync());
        Assert.Equal(0, await check.DataTransfers.CountAsync());
        Assert.Equal(0, await check.JournalAudit.CountAsync());
    }

    [Fact]
    public async Task An_edit_on_both_machines_is_won_by_the_newer_and_a_tie_is_left_as_a_conflict()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var onDesktop = await SeedGameAsync(desktop, fillers: 0);
        var onLaptop = await SeedGameAsync(laptop, fillers: 4);

        int desktopId;
        await using (var db = TestDatabases.Context(desktop))
            desktopId = (await Journal(db).SaveEntryAsync(Bet(onDesktop))).Id;
        await ImportAsync(laptop, await ExportAsync(desktop));

        int laptopId;
        await using (var db = TestDatabases.Context(laptop))
            laptopId = (await db.JournalEntries.SingleAsync()).Id;

        // The laptop edits first, the desktop after: the desktop's is newer and wins.
        await using (var db = TestDatabases.Context(laptop))
            await Journal(db).SaveEntryAsync(Bet(onLaptop, "laptop's note"), laptopId);
        await using (var db = TestDatabases.Context(desktop))
            await Journal(db).SaveEntryAsync(Bet(onDesktop, "desktop's note"), desktopId);

        var newer = await ImportAsync(laptop, await ExportAsync(desktop));
        Assert.Equal(1, newer.Entries.Updated);
        await using (var db = TestDatabases.Context(laptop))
            Assert.Equal("desktop's note", (await db.JournalEntries.SingleAsync()).Note);

        // Both edit again, and the two edits carry the same moment: neither can be ordered.
        await using (var db = TestDatabases.Context(laptop))
            await Journal(db).SaveEntryAsync(Bet(onLaptop, "laptop again"), laptopId);
        await using (var db = TestDatabases.Context(desktop))
            await Journal(db).SaveEntryAsync(Bet(onDesktop, "desktop again"), desktopId);

        var tie = new DateTime(2026, 11, 15, 20, 0, 0, DateTimeKind.Utc);
        foreach (var cs in new[] { desktop, laptop })
        {
            await using var db = TestDatabases.Context(cs);
            await db.JournalEntries.ExecuteUpdateAsync(s => s.SetProperty(e => e.UpdatedAtUtc, tie));
        }

        var conflicted = await ImportAsync(laptop, await ExportAsync(desktop));

        Assert.Equal(1, conflicted.Entries.Conflicts);
        Assert.Contains("changed on both machines", Assert.Single(conflicted.Conflicts));
        await using (var db = TestDatabases.Context(laptop))
            Assert.Equal("laptop again", (await db.JournalEntries.SingleAsync()).Note);
    }

    [Fact]
    public async Task A_deletion_beats_an_older_edit_and_loses_to_a_newer_one()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var onDesktop = await SeedGameAsync(desktop, fillers: 0);
        var onLaptop = await SeedGameAsync(laptop, fillers: 2);

        int kept, gone;
        await using (var db = TestDatabases.Context(desktop))
        {
            kept = (await Journal(db).SaveEntryAsync(Bet(onDesktop, "kept"))).Id;
            gone = (await Journal(db).SaveEntryAsync(Bet(onDesktop, "gone"))).Id;
        }
        await ImportAsync(laptop, await ExportAsync(desktop));

        Dictionary<string, int> onLaptopIds;
        await using (var db = TestDatabases.Context(laptop))
            onLaptopIds = await db.JournalEntries.ToDictionaryAsync(e => e.Note!, e => e.Id);

        // "gone": edited on the laptop, then deleted on the desktop — the deletion is newer.
        await using (var db = TestDatabases.Context(laptop))
            await Journal(db).SaveEntryAsync(Bet(onLaptop, "gone, edited"), onLaptopIds["gone"]);
        await using (var db = TestDatabases.Context(desktop))
            await Journal(db).DeleteEntryAsync(gone);

        // "kept": deleted on the desktop, then edited on the laptop — the edit is newer.
        await using (var db = TestDatabases.Context(desktop))
            await Journal(db).DeleteEntryAsync(kept);
        await using (var db = TestDatabases.Context(laptop))
            await Journal(db).SaveEntryAsync(Bet(onLaptop, "kept, edited after"), onLaptopIds["kept"]);

        var plan = await ImportAsync(laptop, await ExportAsync(desktop));

        Assert.Equal(1, plan.Entries.Deleted);
        await using (var db = TestDatabases.Context(laptop))
        {
            var left = await db.JournalEntries.SingleAsync();
            Assert.Equal("kept, edited after", left.Note);
            Assert.Equal(1, await db.JournalTombstones.CountAsync());
        }

        // Back the other way: the desktop gets the surviving edit back, and keeps the deletion.
        var back = await ImportAsync(desktop, await ExportAsync(laptop));
        Assert.Equal(1, back.Entries.New);
        await using (var db = TestDatabases.Context(desktop))
        {
            Assert.Equal("kept, edited after", (await db.JournalEntries.SingleAsync()).Note);
            Assert.Equal(1, await db.JournalTombstones.CountAsync());
        }
    }

    [Fact]
    public async Task A_parlay_deleted_on_one_machine_is_deleted_with_its_legs_on_the_other()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var onDesktop = await SeedGameAsync(desktop, fillers: 0);
        await SeedGameAsync(laptop, fillers: 1);

        Guid parlayId;
        await using (var db = TestDatabases.Context(desktop))
            parlayId = (await Journal(db).SaveParlayAsync(new ParlayDraft("fanduel", 10m, null, null,
                [Bet(onDesktop), Bet(null) with { FreeTextMarket = "Henry 100+ yards" }]))).Id;
        await ImportAsync(laptop, await ExportAsync(desktop));

        await using (var db = TestDatabases.Context(desktop))
            await Journal(db).DeleteParlayAsync(parlayId);

        var plan = await ImportAsync(laptop, await ExportAsync(desktop));

        Assert.Equal(1, plan.Parlays.Deleted);
        Assert.Equal(2, plan.Entries.Deleted);
        await using var check = TestDatabases.Context(laptop);
        Assert.Equal(0, await check.Parlays.CountAsync());
        Assert.Equal(0, await check.JournalEntries.CountAsync());
        Assert.Equal(3, await check.JournalTombstones.CountAsync());
    }

    [Fact]
    public async Task Every_journal_write_is_stamped_audited_and_a_deletion_leaves_a_tombstone()
    {
        var cs = await NewDatabaseAsync();
        var gameId = await SeedGameAsync(cs, fillers: 0);

        await using var db = TestDatabases.Context(cs);
        var journal = Journal(db);

        var entry = await journal.SaveEntryAsync(Bet(gameId));
        var created = entry.UpdatedAtUtc;
        Assert.NotEqual(default, created);
        Assert.NotEqual(Guid.Empty, entry.SyncId);

        // Saved again with nothing changed: no new stamp, no audit row.
        await journal.SaveEntryAsync(Bet(gameId), entry.Id);
        Assert.Equal(created, (await db.JournalEntries.AsNoTracking().SingleAsync()).UpdatedAtUtc);

        await journal.SaveEntryAsync(Bet(gameId, "a note"), entry.Id);
        // Settlement grades it (the game is final): a write too, through the same interceptor.
        await new SettlementService(db, NullLogger<SettlementService>.Instance, TimeProvider.System).SettleAsync();
        await journal.DeleteEntryAsync(entry.Id);

        var audit = await db.JournalAudit.AsNoTracking().Where(a => a.EntrySyncId == entry.SyncId).OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(
            [JournalAuditAction.Created, JournalAuditAction.Updated, JournalAuditAction.Updated, JournalAuditAction.Deleted],
            audit.Select(a => a.Action));
        Assert.Null(audit[0].Before);
        Assert.Contains("\"Note\": null", audit[1].Before!.Replace("\":null", "\": null"));
        Assert.Contains("a note", audit[1].After!);
        Assert.Contains("Win", audit[2].After!);
        Assert.Null(audit[3].After);
        Assert.All(audit, a => Assert.Equal(Environment.MachineName, a.Machine));

        var stone = await db.JournalTombstones.AsNoTracking().SingleAsync();
        Assert.Equal(entry.SyncId, stone.SyncId);
        Assert.Equal(JournalTombstone.EntryKind, stone.Kind);
    }

    [Fact]
    public void A_journal_file_git_would_commit_is_refused()
    {
        var root = Repo.Root();

        Assert.NotNull(RepositoryGuard.Refusal(Path.Combine(root, "docs", "journal.json")));
        Assert.Null(RepositoryGuard.Refusal(Path.Combine(root, "data", "personal", "journal.json")));
        Assert.Null(RepositoryGuard.Refusal(Path.Combine(Path.GetTempPath(), "xlines-" + Guid.NewGuid().ToString("N"), "journal.json")));
    }

    [Fact]
    public void A_private_repository_in_an_ignored_folder_may_hold_the_journal()
    {
        // The operator's arrangement: the public repository ignores a folder, and that folder is
        // a repository of its own which tracks the journal on purpose.
        var outer = Path.Combine(Path.GetTempPath(), "xlines-" + Guid.NewGuid().ToString("N"));
        var inner = Path.Combine(outer, "private");
        Directory.CreateDirectory(inner);

        try
        {
            Git(outer, "init", "-q");
            File.WriteAllText(Path.Combine(outer, ".gitignore"), "private/\n");
            Git(inner, "init", "-q");

            Assert.Null(RepositoryGuard.Refusal(Path.Combine(inner, "journal.json")));
            Assert.NotNull(RepositoryGuard.Refusal(Path.Combine(outer, "journal.json")));

            // A nested repository the outer one does not ignore is no shelter: asked on its own
            // terms, it would commit the file.
            var open = Path.Combine(outer, "open");
            Directory.CreateDirectory(open);
            Git(open, "init", "-q");
            Assert.NotNull(RepositoryGuard.Refusal(Path.Combine(open, "journal.json")));
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(outer, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(outer, recursive: true);
        }
    }

    [Fact]
    public void A_worktree_in_an_ignored_folder_is_no_shelter()
    {
        // An agent's worktree sits under a folder the repository ignores, and still commits to
        // that repository: a journal written into it is one `git add` from published.
        var outer = Path.Combine(Path.GetTempPath(), "xlines-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outer);

        try
        {
            Git(outer, "init", "-q");
            File.WriteAllText(Path.Combine(outer, ".gitignore"), "trees/\npersonal/\n");
            Git(outer, "add", ".gitignore");
            Git(outer, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "ignore");
            Git(outer, "worktree", "add", "-q", "--detach", Path.Combine("trees", "one"));

            var tree = Path.Combine(outer, "trees", "one");

            Assert.NotNull(RepositoryGuard.Refusal(Path.Combine(tree, "journal.json")));
            Assert.Null(RepositoryGuard.Refusal(Path.Combine(tree, "personal", "journal.json")));
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(outer, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(outer, recursive: true);
        }
    }

    // ---- Owner (ADR 0035) ----------------------------------------------------------------------

    private static JournalOwner NewOwner(string name) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        CreatedAtUtc = DateTime.UtcNow,
        Key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
    };

    /// <summary>A folder outside every repository, as the private clone is to this one.</summary>
    private static string NewFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "xlines-owner-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task<string?> SettingAsync(string cs, string key)
    {
        await using var db = TestDatabases.Context(cs);
        return (await db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key))?.Value;
    }

    [Fact]
    public async Task A_signed_export_is_verified_on_import_and_stamps_both_databases_without_travelling_as_a_setting()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        await SeedGameAsync(laptop, fillers: 2);
        var game = await SeedGameAsync(desktop, fillers: 0);
        await using (var db = TestDatabases.Context(desktop))
            await Journal(db).SaveEntryAsync(Bet(game));

        var owner = NewOwner("Sam");
        var dir = NewFolder();
        try
        {
            var path = Path.Combine(dir, "journal.json");
            await using (var db = TestDatabases.Context(desktop))
                Assert.Contains("Signed by Sam", await new JournalTransfer(db).ExportAsync(path, owner));

            // CRLF, as git may check the file out in the private clone: the signature still holds.
            var text = (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\r\n");
            await File.WriteAllTextAsync(path, text);

            var file = JournalFile.Parse(text);
            Assert.Equal(owner.Stamp, file.Owner);
            Assert.StartsWith(JournalOwner.Algorithm + ":", file.Signature);
            Assert.DoesNotContain(owner.Key, text);
            Assert.DoesNotContain(file.Settings, s => JournalFile.OwnerSettings.Contains(s.Key));

            JournalImportPlan dry, plan;
            await using (var db = TestDatabases.Context(laptop))
                dry = await new JournalTransfer(db).ImportAsync(path, dryRun: true, owner, allowUnsigned: false);
            Assert.Null(await SettingAsync(laptop, AppSetting.OwnerId));
            Assert.Contains(dry.Owner, l => l.Contains("would be stamped"));

            await using (var db = TestDatabases.Context(laptop))
                plan = await new JournalTransfer(db).ImportAsync(path, dryRun: false, owner, allowUnsigned: false);

            Assert.Equal(1, plan.Entries.New);
            Assert.Contains(plan.Owner, l => l.Contains("signature verified"));
            Assert.Equal(owner.Id.ToString(), await SettingAsync(desktop, AppSetting.OwnerId));
            Assert.Equal(owner.Id.ToString(), await SettingAsync(laptop, AppSetting.OwnerId));
            Assert.Equal("Sam", await SettingAsync(laptop, AppSetting.OwnerName));

            // The owner file beside the journal is found without being named.
            await File.WriteAllTextAsync(Path.Combine(dir, JournalOwner.FileName), System.Text.Json.JsonSerializer.Serialize(owner, JournalFile.Json));
            await using (var db = TestDatabases.Context(laptop))
            {
                var again = await new JournalTransfer(db).ImportAsync(path, dryRun: false);
                Assert.Equal(1, again.Entries.Unchanged);
                Assert.Contains(again.Owner, l => l.Contains("signature verified"));
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task A_file_changed_after_signing_another_owners_file_and_an_unsigned_one_are_refused_and_merge_nothing()
    {
        var desktop = await NewDatabaseAsync();
        var laptop = await NewDatabaseAsync();
        var game = await SeedGameAsync(desktop, fillers: 0);
        await SeedGameAsync(laptop, fillers: 1);
        await using (var db = TestDatabases.Context(desktop))
            await Journal(db).SaveEntryAsync(Bet(game));

        var owner = NewOwner("Sam");
        var other = NewOwner("Alex");
        var dir = NewFolder();
        try
        {
            var path = Path.Combine(dir, "journal.json");
            await using (var db = TestDatabases.Context(desktop))
                await new JournalTransfer(db).ExportAsync(path, owner);
            var signed = await File.ReadAllTextAsync(path);

            async Task<InvalidOperationException> RefusedAsync(JournalOwner with, bool allowUnsigned = false)
            {
                await using var db = TestDatabases.Context(laptop);
                return await Assert.ThrowsAsync<InvalidOperationException>(
                    () => new JournalTransfer(db).ImportAsync(path, dryRun: false, with, allowUnsigned));
            }

            // A stake edited in the file after it was signed.
            await File.WriteAllTextAsync(path, signed.Replace("\"stake\": 75", "\"stake\": 7500"));
            Assert.Contains("signature is not", (await RefusedAsync(owner)).Message);

            // Someone else's desk, holding their own owner file.
            await File.WriteAllTextAsync(path, signed);
            Assert.Contains("Sam", (await RefusedAsync(other)).Message);

            // The same id with another key: a stamp alone does not make the file the owner's.
            Assert.Contains("signature is not", (await RefusedAsync(owner with { Key = other.Key })).Message);

            // An unsigned file, as an older build wrote it: refused unless asked for.
            var unsigned = JournalFile.Parse(signed) with { Owner = null, Signature = null };
            await File.WriteAllTextAsync(path, unsigned.Serialize());
            Assert.Contains("not signed", (await RefusedAsync(owner)).Message);

            await using (var db = TestDatabases.Context(laptop))
            {
                Assert.Empty(await db.JournalEntries.ToListAsync());
                Assert.Empty(await db.AppSettings.Where(s => s.Key == AppSetting.OwnerId).ToListAsync());

                var plan = await new JournalTransfer(db).ImportAsync(path, dryRun: false, owner, allowUnsigned: true);
                Assert.Equal(1, plan.Entries.New);
            }

            // The laptop is Sam's now: Alex's owner file can neither export from it nor merge into it.
            await using (var db = TestDatabases.Context(laptop))
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => new JournalTransfer(db).ExportAsync(Path.Combine(dir, "theirs.json"), other));
                Assert.Contains("one database holds one person's journal", ex.Message);
                Assert.False(File.Exists(Path.Combine(dir, "theirs.json")));
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void Git(string directory, params string[] args)
    {
        var start = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        using var git = System.Diagnostics.Process.Start(start)!;
        git.WaitForExit(15_000);
        Assert.Equal(0, git.ExitCode);
    }
}
