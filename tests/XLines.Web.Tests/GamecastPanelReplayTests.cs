using Bunit;
using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Web.Tests;

/// <summary>
/// The Gamecast opened from Replays stands on the first play, a final alone, and once; and its Save key
/// keeps the game on that window's list (ADR 0036).
/// </summary>
public partial class GamecastPanelTests
{
    private FakeReplays Saves => (FakeReplays)Services.GetRequiredService<IReplays>();

    private GamecastCue Cue => Services.GetRequiredService<GamecastCue>();

    private static string FieldCount(IRenderedFragment cut) => cut.Find(".gamecastdeck__count").TextContent.Trim();

    /// <summary>The play the cursor is on, by its sequence.</summary>
    private static string? Lit(IRenderedFragment cut) => cut.Find(".gamecastdeck__seg--at").GetAttribute("data-seg");

    private void TwoDrives(GameStatus status)
    {
        static GamecastPlay Snap(long sequence, int drive, int start) => FakeGamecastData.Play(sequence, drive, $"Play {sequence}") with
        {
            Start = new GamecastSituation(1, 10, start, null, null, null, FakeGamecastData.AwayId),
            End = new GamecastSituation(2, 5, start - 5, null, null, null, FakeGamecastData.AwayId)
        };

        _data.Header = FakeGamecastData.Live(status: status);
        _data.Drives.AddRange([
            FakeGamecastData.Drive(1, 1, 2, current: false, result: "Punt"),
            FakeGamecastData.Drive(2, 3, 5, current: status == GameStatus.Live, result: status == GameStatus.Live ? null : "Touchdown", score: true)
        ]);
        _data.Plays.AddRange([Snap(1, 1, 70), Snap(2, 1, 65), Snap(3, 2, 60), Snap(4, 2, 55), Snap(5, 2, 50)]);
    }

    [Fact]
    public void A_final_asked_for_from_the_start_opens_on_its_first_play()
    {
        TwoDrives(GameStatus.Final);
        Cue.FromTheStart(BoardRows.GameId);

        var cut = Render();

        cut.WaitForAssertion(() => Assert.StartsWith("Play 1 of", FieldCount(cut)));
        Assert.Equal("1", Lit(cut));
        Assert.False(Cue.Take(BoardRows.GameId));
    }

    [Fact]
    public void A_final_already_on_the_desk_goes_back_to_its_first_play_when_asked()
    {
        TwoDrives(GameStatus.Final);
        var cut = Render();
        Assert.NotEqual("1", Lit(cut));

        Cue.FromTheStart(BoardRows.GameId);

        cut.WaitForAssertion(() => Assert.Equal("1", Lit(cut)));
    }

    [Fact]
    public void An_nba_final_asked_for_from_the_start_opens_on_its_first_shot()
    {
        NbaGame(GameStatus.Final);
        Cue.FromTheStart(BoardRows.GameId);

        var cut = Render();

        cut.WaitForAssertion(() => Assert.StartsWith("Shot 1 of", FieldCount(cut)));
    }

    [Fact]
    public void The_save_key_saves_the_game_and_then_lets_it_go()
    {
        var cut = Render();
        cut.WaitForAssertion(() => Assert.Equal("Save game", cut.Find(".savegame").TextContent.Trim()));

        cut.Find(".savegame").Click();
        cut.WaitForAssertion(() => Assert.Equal("Saved", cut.Find(".savegame").TextContent.Trim()));
        Assert.Equal([BoardRows.GameId], Saves.Saves);

        cut.Find(".savegame").Click();
        cut.WaitForAssertion(() => Assert.Equal("Save game", cut.Find(".savegame").TextContent.Trim()));
        Assert.Equal([BoardRows.GameId], Saves.Removals);
    }
}
