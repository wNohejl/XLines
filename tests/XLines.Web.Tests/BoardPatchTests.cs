using System.Reflection;
using Bunit;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Data.Changes;
using XLines.Data.CrossReference;
using XLines.Desk.Windowing;
using XLines.Ingestion.Services;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static XLines.Web.Tests.Support.Eventually;

namespace XLines.Web.Tests;

/// <summary>
/// The Board's one-row patch (architecture review 2026-12-09 §2.3): a <c>games:{id}</c> notice for a
/// game on the slate reads that row alone and puts it in place, the grid's lists and the open row
/// kept; a bare topic, an odds notice or a game not on the slate reads the whole board as before.
/// The reads are counted through a fake of the Board's data seam.
/// </summary>
public class BoardPatchTests : WagerTestContext
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private readonly CountingBoard _board = new();

    public BoardPatchTests()
    {
        Services.AddSingleton<IDbContextFactory<XLinesDbContext>>(new UnreachableFactory());
        Services.AddSingleton<RangePull>();
        Services.AddScoped<XLines.Desk.DeskJobRunner>();
        Services.AddSingleton<IBoardData>(_board);
    }

    private static BoardRow Row(int id, GameStatus status = GameStatus.Scheduled, int? away = null, int? home = null)
    {
        var row = BoardRows.Row();
        var game = BoardRows.Game();
        game.Id = id;
        game.Status = status;
        game.AwayScore = away;
        game.HomeScore = home;
        game.HomeTeam!.Name = $"Home {id}";
        game.AwayTeam!.Name = $"Away {id}";

        return row with { Game = game };
    }

    private IRenderedComponent<BoardPanel> Render()
    {
        _board.Rows = [Row(1, GameStatus.Live, 3, 7), Row(2, GameStatus.Live, 0, 0), Row(3)];
        var panel = RenderComponent<BoardPanel>();
        WaitFor(() => _board.Reads == 1 && Rows(panel).Count == 3);
        return panel;
    }

    private static List<BoardRow> Rows(IRenderedComponent<BoardPanel> panel)
        => (List<BoardRow>)typeof(BoardPanel).GetField("_rows", Hidden)!.GetValue(panel.Instance)!;

    private static BoardRow? Open(IRenderedComponent<BoardPanel> panel)
        => (BoardRow?)typeof(BoardPanel).GetField("_open", Hidden)!.GetValue(panel.Instance);

    private void Publish(params string[] tokens)
        => Services.GetRequiredService<DeskSignals>().Publish(tokens.ToHashSet());

    [Fact]
    public void A_live_score_on_one_game_reads_that_row_alone_and_keeps_the_grid_s_rows_and_the_open_row()
    {
        var panel = Render();
        var rows = Rows(panel);
        var first = rows[0];

        // The row is open, as an operator would have it while following the game.
        var toggle = typeof(BoardPanel).GetMethod("Toggle", Hidden)!;
        panel.InvokeAsync(() => toggle.Invoke(panel.Instance, [rows[1]]));
        Assert.Equal(2, Open(panel)!.Game.Id);

        var scored = Row(2, GameStatus.Live, 7, 3);
        _board.Next = scored;

        Publish(DataTopics.Address(DataTopics.Games, "2"));

        WaitFor(() => _board.RowReads.Count == 1, () => $"row reads {_board.RowReads.Count}");
        panel.WaitForAssertion(() => Assert.Same(scored, Rows(panel)[1]));
        Thread.Sleep(300);

        // One row read, no second load of the board.
        Assert.Equal([2], _board.RowReads);
        Assert.Equal(1, _board.Reads);

        // The same list, in the same order, the other rows untouched; the open row is the new one.
        Assert.Same(rows, Rows(panel));
        Assert.Same(first, rows[0]);
        Assert.Equal([1, 2, 3], rows.Select(r => r.Game.Id));
        Assert.Same(scored, Open(panel));

        // And the score cell says the new score.
        panel.WaitForAssertion(() => Assert.Contains("7", panel.FindAll(".board__scores")[1].TextContent));
    }

    [Fact]
    public void A_bare_games_notice_reads_the_whole_board_again()
    {
        var panel = Render();

        Publish(DataTopics.Games);

        WaitFor(() => _board.Reads == 2, () => $"reads {_board.Reads}");
        Assert.Empty(_board.RowReads);
        Assert.NotNull(panel.Instance);
    }

    [Fact]
    public void A_game_not_on_the_slate_or_an_odds_notice_reads_the_whole_board_again()
    {
        Render();

        // A game that may have just come into the window.
        Publish(DataTopics.Address(DataTopics.Games, "99"));
        WaitFor(() => _board.Reads == 2, () => $"reads {_board.Reads}");

        // Prices move the tiles too: today's moves, the best numbers.
        Publish(DataTopics.Address(DataTopics.Games, "2"), DataTopics.Address(DataTopics.Odds, "2"));
        WaitFor(() => _board.Reads == 3, () => $"reads {_board.Reads}");

        Assert.Empty(_board.RowReads);
    }

    [Fact]
    public void More_games_than_a_patch_is_worth_read_the_whole_board_again()
    {
        Render();

        Publish([.. Enumerable.Range(1, BoardPanel.MostPatched + 1).Select(id => DataTopics.Address(DataTopics.Games, id.ToString()))]);

        WaitFor(() => _board.Reads == 2, () => $"reads {_board.Reads}");
        Assert.Empty(_board.RowReads);
    }

    [Fact]
    public void A_patch_regroups_only_when_the_row_can_change_what_is_in_view()
    {
        var scheduled = Row(1);

        Assert.False(BoardPanel.Regroups(scheduled, Row(1), valueOnly: false));
        Assert.True(BoardPanel.Regroups(scheduled, Row(1, GameStatus.Live), valueOnly: false));
        Assert.True(BoardPanel.Regroups(Row(1, GameStatus.Live), Row(1, GameStatus.Final), valueOnly: false));
    }

    /// <summary>The Board's reads, counted: a load hands back <see cref="Rows"/>, a row read <see cref="Next"/>.</summary>
    private sealed class CountingBoard : IBoardData
    {
        private int _reads;

        public List<BoardRow> Rows { get; set; } = [];

        public BoardRow? Next { get; set; }

        public int Reads => Volatile.Read(ref _reads);

        public List<int> RowReads { get; } = [];

        public Task<BoardRead> ReadAsync(string? sport, TimeSpan window, TimeSpan lookback, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _reads);

            return Task.FromResult(new BoardRead(
                [.. Rows], null, 0, new AlertCounts(0, 0), new Dictionary<string, string>(), [], [], BoardPassing.None));
        }

        public Task<AlertCounts> AlertCountsAsync(CancellationToken ct = default) => Task.FromResult(new AlertCounts(0, 0));

        public Task<BoardRow?> RowAsync(int gameId, BoardPassing passing, CancellationToken ct = default)
        {
            lock (RowReads)
                RowReads.Add(gameId);

            return Task.FromResult(Next?.Game.Id == gameId ? Next : Rows.FirstOrDefault(r => r.Game.Id == gameId));
        }
    }
}
