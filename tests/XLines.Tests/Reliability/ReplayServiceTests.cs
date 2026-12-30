using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using XLines.Core.Contracts;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Data.Changes;
using XLines.Data.Gamecast;
using XLines.Tests.Support;

namespace XLines.Tests.Reliability;

/// <summary>
/// Which games are held for review, against real Postgres: one saved, until it is let go; one with
/// a bet on it, for a week from its start; and nothing else. The database is shared with the other
/// suites, so each test asks only after the games it made.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresCollection.Name)]
public class ReplayServiceTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);

    // The contexts announce their saves, as the host's do.
    private ReplayService Service(IDataTier? tier = null, DateTimeOffset? now = null)
        => new(new FixtureContexts(fixture, new ChangeNotifier(NullLogger<ChangeNotifier>.Instance)), new PinnedClock(now ?? Now), tier);

    /// <summary>One game per start given, in that order, between the same two sides.</summary>
    private async Task<int[]> GamesAsync(params (DateTimeOffset Start, GameStatus Status)[] games)
    {
        await using var db = fixture.CreateContext();
        var made = await TestGames.AddAsync(db, games.Select(g => new Game { StartsAt = g.Start, Status = g.Status }));
        return [.. made.Games.Select(g => g.Id)];
    }

    private async Task<int> GameAsync(TimeSpan ago, GameStatus status = GameStatus.Final)
        => (await GamesAsync((Now - ago, status)))[0];

    private static JournalEntry Bet(int gameId) => new()
    {
        GameId = gameId,
        Market = Markets.Moneyline,
        Outcome = "Home",
        Book = "draftkings",
        PriceTaken = -110,
        Stake = 10m,
        PlacedAt = Now
    };

    private async Task AddAsync(params object[] rows)
    {
        await using var db = fixture.CreateContext();
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private async Task<int[]> ListedAsync(int[] mine, bool withWagers = true)
        => [.. (await Service().ListAsync(withWagers)).Select(g => g.Game.Id).Where(mine.Contains)];

    [Fact]
    public async Task The_list_holds_what_was_saved_and_a_week_of_what_was_bet_on_the_latest_start_first()
    {
        var ids = await GamesAsync(
            (Now.AddDays(-90), GameStatus.Final),       // 0 saved, long ago
            (Now.AddDays(-6.9), GameStatus.Final),      // 1 bet on, within the week
            (Now.AddDays(-7.1), GameStatus.Final),      // 2 bet on, past it
            (Now.AddDays(-1), GameStatus.Final),        // 3 neither
            (Now.AddHours(3), GameStatus.Scheduled),    // 4 saved and bet on, not started
            (Now.AddHours(-1), GameStatus.Live),        // 5 bet on, under way
            (Now.AddMinutes(5), GameStatus.Live));      // 6 bet on, began ahead of its time
        await AddAsync(Bet(ids[1]), Bet(ids[2]), Bet(ids[4]), Bet(ids[5]), Bet(ids[6]));
        await Service().SaveAsync(ids[0]);
        await Service().SaveAsync(ids[4]);

        Assert.Equal([ids[6], ids[5], ids[1], ids[0]], await ListedAsync(ids));

        // The week over, saving it is what keeps it.
        await Service().SaveAsync(ids[2]);
        Assert.Equal([ids[6], ids[5], ids[1], ids[2], ids[0]], await ListedAsync(ids));
    }

    [Fact]
    public async Task A_bet_holds_its_game_to_the_moment_seven_days_from_the_start()
    {
        var id = await GameAsync(TimeSpan.Zero);
        await AddAsync(Bet(id));
        var ends = Now.AddDays(7);

        var last = await Service(now: ends.AddSeconds(-1)).GameAsync(id, withWagers: true);
        Assert.Equal((true, (DateTimeOffset?)ends), (last!.Held, last.HeldUntil));
        Assert.Contains(await Service(now: ends.AddSeconds(-1)).ListAsync(true), g => g.Game.Id == id);

        var after = await Service(now: ends).GameAsync(id, withWagers: true);
        Assert.Equal((false, null, 1), (after!.Held, after.HeldUntil, after.Wagers));
        Assert.DoesNotContain(await Service(now: ends).ListAsync(true), g => g.Game.Id == id);
    }

    [Fact]
    public async Task A_game_counts_its_straight_bets_its_legs_and_its_plays()
    {
        var ids = await GamesAsync((Now.AddDays(-1), GameStatus.Final), (Now.AddDays(-2), GameStatus.Final));
        var source = new Source { Key = $"rp-{Guid.NewGuid():N}"[..20], Name = "TEST" };
        await AddAsync(source, Bet(ids[0]), Bet(ids[1]),
            new Parlay { Book = "draftkings", Stake = 5m, PlacedAt = Now, Legs = [Bet(ids[0]), Bet(ids[1])] });
        await AddAsync(
            new GamePlay { GameId = ids[0], SourceId = source.Id, SourcePlayId = "a", Sequence = 1 },
            new GamePlay { GameId = ids[0], SourceId = source.Id, SourcePlayId = "b", Sequence = 2 },
            new GamePlay { GameId = ids[0], SourceId = source.Id, SourcePlayId = "c", Sequence = 3 });

        var held = (await Service().ListAsync(true)).Where(g => ids.Contains(g.Game.Id)).ToList();

        Assert.Equal([(ids[0], 2, 3), (ids[1], 2, 0)], held.Select(g => (g.Game.Id, g.Wagers, g.Plays)));
        Assert.All(held, g => Assert.NotNull(g.Game.HomeTeam));
    }

    [Fact]
    public async Task A_reader_without_the_journal_sees_the_saved_games_and_no_sign_of_a_bet()
    {
        var ids = await GamesAsync((Now.AddDays(-1), GameStatus.Final), (Now.AddDays(-2), GameStatus.Final));
        await AddAsync(Bet(ids[0]), Bet(ids[1]));
        await Service().SaveAsync(ids[1]);

        Assert.Equal([ids[1]], await ListedAsync(ids, withWagers: false));
        var bet = await Service().GameAsync(ids[0], withWagers: false);
        Assert.Equal((0, false, null), (bet!.Wagers, bet.Held, bet.HeldUntil));
    }

    [Fact]
    public async Task A_visitor_is_not_told_of_plays_they_are_not_served()
    {
        var id = await GameAsync(TimeSpan.FromDays(1));
        var source = new Source { Key = $"rp-{Guid.NewGuid():N}"[..20], Name = "TEST", Licence = SourceLicence.PersonalUse };
        await AddAsync(source);
        await AddAsync(new GamePlay { GameId = id, SourceId = source.Id, SourcePlayId = "a", Sequence = 1 });

        Assert.Equal(1, (await Service().GameAsync(id, true))!.Plays);
        Assert.Equal(0, (await Service(new Visitor()).GameAsync(id, false))!.Plays);
    }

    [Fact]
    public async Task Saving_twice_keeps_the_first_moment_and_letting_go_leaves_the_bet_s_hold()
    {
        var id = await GameAsync(TimeSpan.FromDays(1));
        await AddAsync(Bet(id));

        Assert.True(await Service().SaveAsync(id));
        Assert.True(await Service(now: Now.AddHours(2)).SaveAsync(id));
        var saved = await Service().GameAsync(id, true);
        Assert.Equal((true, (DateTimeOffset?)Now, null), (saved!.Saved, saved.SavedAt, saved.HeldUntil));

        await Service().UnsaveAsync(id);
        await Service().UnsaveAsync(id);
        var after = await Service().GameAsync(id, true);
        Assert.Equal((false, true, (DateTimeOffset?)Now.AddDays(6)), (after!.Saved, after.Held, after.HeldUntil));
    }

    [Fact]
    public async Task A_game_that_does_not_exist_is_neither_read_nor_saved()
    {
        Assert.Null(await Service().GameAsync(int.MaxValue, true));
        Assert.False(await Service().SaveAsync(int.MaxValue));
        await Service().UnsaveAsync(int.MaxValue);
    }

    [Fact]
    public async Task Two_desks_saving_one_game_at_once_both_have_it_saved()
    {
        var id = await GameAsync(TimeSpan.FromDays(1));

        // The first desk's insert is in and not committed: the second has looked, found nothing, and
        // waits on the key. Committed, it is refused, and what it was asked for is so.
        await using var first = fixture.CreateContext();
        await using var held = await first.Database.BeginTransactionAsync();
        first.SavedGames.Add(new SavedGame { GameId = id, SavedAt = Now });
        await first.SaveChangesAsync();

        var second = Service(now: Now.AddMinutes(1)).SaveAsync(id);
        await Task.Delay(400);
        Assert.False(second.IsCompleted, "the second desk waits on the key");

        await held.CommitAsync();
        Assert.True(await second);
        Assert.Equal(Now, (await Service().GameAsync(id, true))!.SavedAt);
    }

    [Fact]
    public async Task Two_desks_letting_one_game_go_at_once_both_find_it_gone()
    {
        var id = await GameAsync(TimeSpan.FromDays(1));
        await Service().SaveAsync(id);

        await using var first = fixture.CreateContext();
        await using var held = await first.Database.BeginTransactionAsync();
        first.SavedGames.Remove(await first.SavedGames.FirstAsync(s => s.GameId == id));
        await first.SaveChangesAsync();

        var second = Service().UnsaveAsync(id);
        await Task.Delay(400);
        Assert.False(second.IsCompleted, "the second desk waits on the row");

        await held.CommitAsync();
        await second;
        Assert.False((await Service().GameAsync(id, true))!.Saved);
    }

    [Fact]
    public async Task Letting_a_game_go_deletes_none_of_its_plays_and_deleting_the_game_takes_its_save()
    {
        var id = await GameAsync(TimeSpan.FromDays(30));
        var source = new Source { Key = $"rp-{Guid.NewGuid():N}"[..20], Name = "TEST" };
        await AddAsync(source);
        await AddAsync(new GamePlay { GameId = id, SourceId = source.Id, SourcePlayId = "a", Sequence = 1 });

        await Service().SaveAsync(id);
        await Service().UnsaveAsync(id);
        var let = await Service().GameAsync(id, true);
        Assert.Equal((false, 1), (let!.Held, let.Plays));

        await Service().SaveAsync(id);
        await using var db = fixture.CreateContext();
        await db.Games.Where(g => g.Id == id).ExecuteDeleteAsync();
        Assert.False(await db.SavedGames.AnyAsync(s => s.GameId == id));
    }

    [Fact]
    public async Task Saving_and_letting_go_are_each_announced_to_the_open_pages()
    {
        var id = await GameAsync(TimeSpan.FromDays(1));
        var heard = new List<string>();
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        connection.Notification += (_, e) => heard.Add(e.Payload);
        await using (var listen = new NpgsqlCommand($"LISTEN {DataTopics.Channel}", connection))
            await listen.ExecuteNonQueryAsync();

        await Service().SaveAsync(id);
        await Service().SaveAsync(id);
        await Service().UnsaveAsync(id);

        while (await connection.WaitAsync(TimeSpan.FromSeconds(1)))
        {
        }

        Assert.Equal([DataTopics.Journal, DataTopics.Journal], heard);
    }
}
