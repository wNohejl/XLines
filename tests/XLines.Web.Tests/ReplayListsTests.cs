using XLines.Web.Components.Snippets;

namespace XLines.Web.Tests;

/// <summary>What can be replayed and in what words and time: the cases of the Vue desk's replay.spec.js.</summary>
public sealed class ReplayListsTests
{
    // Three drives: the first scores on its last play, the second ends on a turnover.
    private static readonly ReplayItem[] Items =
    [
        new(1, 10), new(2, 10), new(3, 10, Scoring: true),
        new(4, 20), new(5, 20, Turnover: true),
        new(6, 30), new(7, 30, Scoring: true),
    ];

    [Fact]
    public void The_operators_own_list_is_offered_only_where_asked_for_between_the_turnovers_and_the_game()
    {
        var own = Items.Select(i => i with { Mine = i.Sequence is 3 or 5 }).ToArray();
        Assert.DoesNotContain(ReplayLists.Rows(own), r => r.Kind == ReplayList.Mine);

        var rows = ReplayLists.Rows(own, mine: true);
        Assert.Equal([ReplayList.Group, ReplayList.Scoring, ReplayList.Turnovers, ReplayList.Mine, ReplayList.Game], rows.Select(r => r.Kind));
        Assert.Equal(new ReplayRow(ReplayList.Mine, "My moments", "2 moments", false), rows[3]);
        Assert.Equal([3L, 5L], ReplayLists.PlaylistOf(ReplayList.Mine, own).Sequences);
        Assert.Equal("Moment 2 of 2", ReplayLists.RunningWords(ReplayList.Mine, 1, 2));
    }

    [Fact]
    public void Unspoiled_it_counts_what_has_come_and_shuts_no_list_for_holding_none_yet()
    {
        var rows = ReplayLists.Rows(Items[..2], group: 10, unspoiled: true);
        Assert.Equal(["2 plays so far", "No scores so far", "No turnovers so far", "2 plays so far"], rows.Select(r => r.Detail));
        Assert.DoesNotContain(rows, r => r.Disabled);
        Assert.Equal("The game from here", rows[^1].Label);
    }

    [Fact]
    public void Unspoiled_it_says_which_of_a_list_a_play_is_and_not_how_many_there_are()
    {
        Assert.Equal("Scoring play 3", ReplayLists.RunningWords(ReplayList.Scoring, 2, 9, open: true));
        Assert.Null(ReplayLists.RunningWords(ReplayList.Group, 0, 7, open: true));
        // A shot is placed in its quarter too, where the deck's own count would say how many.
        Assert.Equal("Shot 3", ReplayLists.RunningWords(ReplayList.Group, 2, 7, court: true, open: true));
        Assert.Null(ReplayLists.RunningWords(ReplayList.Group, 2, 7, court: true));
    }

    [Fact]
    public void A_list_starts_at_its_first_play_after_the_cursor_or_from_its_top()
    {
        var group = ReplayLists.PlaylistOf(ReplayList.Group, Items, group: 20);
        Assert.Equal([4L, 5L], group.Sequences);
        Assert.Equal(0, group.Start);

        Assert.Equal(1, ReplayLists.PlaylistOf(ReplayList.Group, Items, 1, 10).Start);
        Assert.Equal(4, ReplayLists.PlaylistOf(ReplayList.Game, Items, 4).Start);

        // On the last of the list it starts over.
        Assert.Equal(0, ReplayLists.PlaylistOf(ReplayList.Group, Items, 3, 10).Start);
        Assert.Equal(0, ReplayLists.PlaylistOf(ReplayList.Game, Items, 7).Start);

        // The next score is found from a play that is not one.
        var scores = ReplayLists.PlaylistOf(ReplayList.Scoring, Items, 4);
        Assert.Equal([3L, 7L], scores.Sequences);
        Assert.Equal(1, scores.Start);

        Assert.Equal([5L], ReplayLists.PlaylistOf(ReplayList.Turnovers, Items).Sequences);
    }

    [Fact]
    public void A_list_is_known_to_hold_a_play_without_being_read_through()
    {
        Assert.True(ReplayLists.HoldsAny(ReplayList.Group, Items, 20));
        Assert.False(ReplayLists.HoldsAny(ReplayList.Group, Items, 40));
        Assert.False(ReplayLists.HoldsAny(ReplayList.Scoring, Items[..2]));
    }

    [Fact]
    public void The_menu_offers_every_list_with_how_many_it_holds()
    {
        Assert.Equal(
            [("This drive", "3 plays"), ("Scoring plays", "2 scores"), ("Turnovers", "1 turnover"), ("The whole game", "7 plays")],
            ReplayLists.Rows(Items, group: 10).Select(r => (r.Label, r.Detail)));

        Assert.Equal("The game from here", ReplayLists.Rows(Items, midway: ReplayLists.IsMidway(Items, 2), group: 10)[^1].Label);
        Assert.False(ReplayLists.IsMidway(Items, 7));
        Assert.False(ReplayLists.IsMidway(Items, null));
        Assert.False(ReplayLists.IsMidway([], 2));

        var scores = ReplayLists.Rows(Items[..2], group: 10)[1];
        Assert.True(scores.Disabled);
        Assert.Equal("No scores", scores.Detail);
    }

    [Fact]
    public void The_menu_speaks_the_courts_words_and_leaves_turnovers_out()
    {
        var rows = ReplayLists.Rows(Items, group: 10, court: true);
        Assert.Equal(["This quarter", "Made shots", "The whole game"], rows.Select(r => r.Label));
        Assert.Equal("2 shots", rows[1].Detail);

        // Where the filters keep only some, it is the shots shown and not the game.
        Assert.Equal("The shots shown", ReplayLists.Rows(Items, court: true, filtered: true)[^1].Label);
        Assert.Equal("The shots shown from here", ReplayLists.Rows(Items, court: true, filtered: true, midway: true)[^1].Label);
    }

    [Fact]
    public void The_menu_says_why_nothing_can_be_replayed_only_where_nothing_can()
    {
        const string None = "Only quarters that are over";
        Assert.All(ReplayLists.Rows([], none: None), r => Assert.Equal(None, r.Detail));
        Assert.Equal("No scores", ReplayLists.Rows(Items[..2], group: 10, none: None)[1].Detail);
    }

    [Fact]
    public void The_courts_shots_can_be_watched_of_a_final_and_of_the_periods_over()
    {
        int?[] shown = [1, 1, 2], plays = [1, 1, 2, 2];
        Assert.Equal(3, ReplayLists.WatchableShots(shown, plays, live: false, final: true, whole: true));
        Assert.Equal(0, ReplayLists.WatchableShots(shown, plays, live: false, final: false, whole: true));
        Assert.Equal(2, ReplayLists.WatchableShots(shown, plays, live: true, final: false, whole: false));
        Assert.Equal(0, ReplayLists.WatchableShots(shown, plays, live: true, final: false, whole: true));
    }

    [Theory]
    [InlineData(1.5, 1, 1, 2500)]
    [InlineData(1.5, 1, 0.5, 5000)]
    // Never cut off in the air.
    [InlineData(2, 0.5, 2, 2250)]
    public void A_play_is_given_its_flight_and_its_hold_at_the_pace(double flight, double hold, double speed, double ms)
        => Assert.Equal(ms, ReplayLists.Dwell(new ReplayTime(flight, hold), speed).TotalMilliseconds);

    [Fact]
    public void The_running_words_say_where_a_replay_stands()
    {
        Assert.Equal("Scoring play 3 of 9", ReplayLists.RunningWords(ReplayList.Scoring, 2, 9));
        Assert.Equal("Turnover 1 of 3", ReplayLists.RunningWords(ReplayList.Turnovers, 0, 3));
        Assert.Equal("Play 41 of 132", ReplayLists.RunningWords(ReplayList.Game, 40, 132));
        Assert.Equal("Shot 5 of 80", ReplayLists.RunningWords(ReplayList.Game, 4, 80, court: true));
        Assert.Equal("Made shot 1 of 30", ReplayLists.RunningWords(ReplayList.Scoring, 0, 30, court: true));
        Assert.Null(ReplayLists.RunningWords(ReplayList.Group, 2, 7));
        Assert.Equal("0.5×", ReplayLists.SpeedLabel(0.5));
    }
}
