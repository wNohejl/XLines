using XLines.Core.Entities;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The game timeline and the readings as of the play stood on (the Vue desk's <c>useGameTimeline.js</c>).
/// Under the graphic the whole game is one strip (GameTimeline.razor), with the cursor among its plays;
/// while the window stands on an earlier play the scoreboard, the win probability and the game flow show
/// the game as of it (<see cref="GamecastAsOf"/>), and say so.
/// </summary>
public partial class GamecastPanel
{
    private (object Walk, IReadOnlyList<TimelineItem> Items)? _timeline;

    /// <summary>
    /// The whole game's plays or shots, whatever the court's filters show: the strip is the game. Watched
    /// unspoiled it is as long as ever, for how many plays a game had says nothing of who won it, and
    /// its marks and its periods stop at the cursor (<see cref="TimelineKnown"/>).
    /// </summary>
    private IReadOnlyList<TimelineItem> TimelineItems()
    {
        object walk = Shape.HasDrives ? Steppable() : CourtShots();
        if (_timeline is { } kept && ReferenceEquals(kept.Walk, walk))
            return kept.Items;

        IReadOnlyList<TimelineItem> items = Shape.HasDrives
            ? Steppable().Select(p => new TimelineItem(p.Sequence, WholeDriveOf(p), p.Period, GameTimelineModel.MarkOf(p))).ToList()
            : CourtShots().Select(s => new TimelineItem(s.Sequence, s.Period, s.Period, s.Made ? TimelineMark.Score : TimelineMark.None)).ToList();
        _timeline = (walk, items);
        return items;
    }

    private int? TimelineKnown(IReadOnlyList<TimelineItem> items) => Unspoiled ? items.Count(i => i.Sequence <= Until) : null;

    /// <summary>A live game being followed is at its end, whatever row is marked in the log.</summary>
    private bool Following => _game?.Status == GameStatus.Live && !Reviewing;

    private int TimelineAt(IReadOnlyList<TimelineItem> items)
        => Following ? GameTimelineModel.StandingAt(items)
            : GameTimelineModel.StandingAt(items, Unspoiled ? Until : _chosenPlay, _fieldChosen ? _fieldDrive : null);

    private string? TimelineWords(long sequence)
    {
        if (sequence > Until)
            return "still to come";

        var words = new[]
        {
            GameTimelineModel.WordsOf(_plays.FirstOrDefault(p => p.Sequence == sequence), _header?.SportKey),
            BetMoments.WordsAt(OwnMoments(), sequence, Until),
        };
        var said = string.Join(" · ", words.Where(w => w is not null));
        return said.Length > 0 ? said : null;
    }

    /// <summary>A press or a step on the timeline; onto a live game's latest play is following the game.</summary>
    private void OnTimeline((long Sequence, bool Latest) to)
    {
        Replay.Pause();
        if (to.Latest && _game?.Status == GameStatus.Live)
            FollowLiveDrive();
        else
            PinPlay(to.Sequence);
    }

    /// <summary>
    /// The game as of the play stood on: a final's chosen play, or a live game's while reviewing, where a
    /// drive on the field whole is stood on at its last play. Null shows the game as it is.
    /// </summary>
    private GamecastAsOf? AsOf
    {
        get
        {
            if (_playsOf != GameId || _game is null || Following)
                return null;

            var at = Unspoiled ? _chosenPlay ?? FirstPlay : _chosenPlay;
            if (at is null && _game.Status == GameStatus.Live && Frame.Replay is { } drive && PlaysOf(drive.Sequence) is { Count: > 0 } plays)
                at = plays[^1].Sequence;
            return GamecastAsOf.Of(_plays, at, _header?.SportKey);
        }
    }

    /// <summary>
    /// The scoreboard's game: as it stood at the play, as a game still on, since the side behind then
    /// has not lost. With no score yet held it says none.
    /// </summary>
    private Game ScoreboardGame(Game game, GamecastAsOf? asOf)
    {
        if (asOf is null && !Unspoiled)
            return game;

        var then = AsGame(_header! with { HomeScore = asOf?.Home, AwayScore = asOf?.Away });
        then.Status = asOf is { Home: not null, Away: not null } ? GameStatus.Live : GameStatus.Scheduled;
        return then;
    }
}
