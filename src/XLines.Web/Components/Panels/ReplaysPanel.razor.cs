using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using XLines.Core.Entities;
using XLines.Data.Changes;
using XLines.Data.Gamecast;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Web.Components.Desk;
using XLines.Web.Services;
using XLines.Web.Windowing;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The games held for review: the ones the operator saved, and for seven days the ones they have a
/// wager on. Pressing one opens its Gamecast beside the list at the first play, the whole game ready
/// to run, or watched unspoiled; the Gamecast is the only player there is. A game with nothing to
/// replay stays on the list and says why.
///
/// <para>
/// A visitor's list is the saved games, and says nothing of wagers (ADR 0018): the journal is not
/// read for them (<see cref="IReplays"/>), and the column, the filter and the words are not drawn.
/// </para>
/// </summary>
public partial class ReplaysPanel
{
    [Inject] private IReplays Replays { get; set; } = default!;

    [Inject] private GamecastCue Cue { get; set; } = default!;

    [Inject] private DeskToasts Toasts { get; set; } = default!;

    /// <summary>Which of the games held the list shows.</summary>
    private enum Kept { All, Saved, Wagered }

    private static readonly IReadOnlyList<DeskSwitchOption<Kept>> KeptOptions =
    [
        new(Kept.All, "All"),
        new(Kept.Saved, "Saved", "Games you saved"),
        new(Kept.Wagered, "Wagered", "Games you have a wager on")
    ];

    /// <summary>
    /// What there is no room for folds as the list narrows (ReplaysPanel.razor.css), and is said in
    /// a line under the matchup: the extras first, then when it was played and why it is kept.
    /// </summary>
    private const string Extra = "replays__extra";
    private const string Fact = "replays__fact";

    private bool Operator => Manager.Access.CanOperate;

    // ---- The read ------------------------------------------------------------------------------

    // Saving a game, here or in its Gamecast, and logging a wager on one are journal notices; a game
    // that starts, scores or ends is a games notice. Any game's is heard: one saved ahead of its
    // start is on no list until it starts, and that notice is what brings it. Plays filled in later
    // are of a game already here.
    protected override IReadOnlySet<string> Watches { get; } =
        new HashSet<string> { DataTopics.Journal, DataTopics.Games, DataTopics.Plays };

    protected override IReadOnlyDictionary<string, IReadOnlySet<string>> WatchesIds => _listed;

    private IReadOnlyDictionary<string, IReadOnlySet<string>> _listed = NoticeTokens.Narrow([], DataTopics.Plays);

    private readonly LatestRead _reads = new();

    private IReadOnlyList<ReplayGame> _games = [];

    /// <summary>Counts the saves and lettings go, so a read that began before one is not believed after it.</summary>
    private int _writes;

    protected override string LoadSubject => "The saved games";

    protected override Task OnInitializedAsync() => LoadAsync();

    protected override Task RefreshAsync() => LoadAsync();

    protected override void OnDispose() => _reads.Cancel();

    private Task LoadAsync() => WithActivityAsync(ReadAsync, () => Pulse, () => Status);

    private PulseState Pulse => _games.Count == 0 ? PulseState.Idle : PulseState.Healthy;

    private string Status => _games.Count == 0 ? "nothing saved" : ReplayText.Counted(_games.Count, "game");

    private async Task ReadAsync()
    {
        var ct = _reads.Next();
        var writes = _writes;

        await LatestRead.HandOverAsync(ct, () => Replays.ListAsync(withWagers: Operator, ct), games =>
        {
            if (writes == _writes)
                Take(games);
            else
                RequestRefresh();
        });
    }

    private void Take(IReadOnlyList<ReplayGame> games)
    {
        _games = games;
        _listed = NoticeTokens.Narrow(games.Select(g => g.Game.Id), DataTopics.Plays);
        Narrow();
    }

    // ---- Filters -------------------------------------------------------------------------------

    private Kept _kept;
    private string _sport = SportPicker.All;
    private bool _scoresHidden;

    private IReadOnlyList<Row> _rows = [];
    private IReadOnlyList<SportChoice> _leagues = [];

    private bool Filtered => _kept != Kept.All || _sport != SportPicker.All;

    private string? Message => _games.Count == 0
        ? null
        : Filtered ? $"{_rows.Count:N0} of {ReplayText.Counted(_games.Count, "game")}" : ReplayText.Counted(_games.Count, "game");

    private void Filter(Action change)
    {
        change();
        Narrow();
    }

    private void ShowEveryGame() => Filter(() =>
    {
        _kept = Kept.All;
        _sport = SportPicker.All;
    });

    /// <summary>What is on the list, worked out once a read, a write or a filter rather than on each render.</summary>
    private void Narrow()
    {
        _rows =
        [
            .. _games
                .Where(g => _sport == SportPicker.All || g.Game.Sport?.Key == _sport)
                .Where(g => _kept switch { Kept.Saved => g.Saved, Kept.Wagered => g.Wagers > 0, _ => true })
                .Select(g => Row.Of(g, _scoresHidden))
        ];

        // The leagues on the list, and the one asked for even once its last game has gone. One league
        // alone is no choice, so nothing is offered.
        var leagues = _games.Select(g => g.Game.Sport).OfType<Sport>().DistinctBy(s => s.Key)
            .Select(s => new SportChoice(s.Key, s.Name)).ToList();
        if (_sport != SportPicker.All && leagues.TrueForAll(l => l.Key != _sport))
            leagues.Add(new SportChoice(_sport));

        _leagues = leagues.Count > 1 || _sport != SportPicker.All ? leagues : [];
    }

    // ---- The list ------------------------------------------------------------------------------

    /// <summary>One side as its row draws it: a final's loser stands back, unless scores are hidden.</summary>
    private sealed record Lined(ReplaySide Side, int? Score, bool Lost);

    /// <summary>A game shown, with what its row says of it.</summary>
    private sealed record Row(
        ReplayGame Replay, string Matchup, bool Playable, string? Why, IReadOnlyList<Lined> Lines, string Extras, string? Kept, bool Unspoiled)
    {
        public Game Game => Replay.Game;

        public bool Live => Game.Status == GameStatus.Live;

        public bool Final => Game.Status == GameStatus.Final;

        /// <summary>One still on is followed, since it has no end yet to replay to.</summary>
        public string Verb => Live ? "Follow" : "Replay";

        /// <summary>What the first key opens.</summary>
        public string Opens => Live
            ? "Follow this game live in the Gamecast"
            : Unspoiled
                ? "Open the Gamecast at the first play, with nothing later shown until you reach it"
                : "Open the Gamecast at the first play, the whole game ready to run";

        public static Row Of(ReplayGame replay, bool scoresHidden)
        {
            var sides = ReplayText.SidesOf(replay.Game);
            var decided = !scoresHidden && replay.Game.Status == GameStatus.Final && sides.All(s => s.Score is not null);
            var best = sides.Max(s => s.Score);

            string?[] extras =
            [
                replay.Game.Sport?.Name,
                replay.Plays > 0 ? ReplayText.Counted(replay.Plays, "play") : null,
                replay.Wagers > 0 ? ReplayText.Counted(replay.Wagers, "wager") : null
            ];

            return new(
                replay,
                ReplayText.MatchupOf(replay.Game),
                ReplayText.IsPlayable(replay),
                ReplayText.UnplayableReason(replay),
                [.. sides.Select(s => new Lined(s, scoresHidden ? null : s.Score, decided && s.Score < best))],
                string.Join(" · ", extras.OfType<string>()),
                ReplayText.KeptText(replay),
                // With scores hidden here, a final opened from here gives nothing away there either.
                scoresHidden && replay.Game.Status == GameStatus.Final);
        }
    }

    private void Open(Row row, bool unspoiled)
    {
        if (!row.Playable)
            return;

        var id = row.Game.Id;

        // Asked before the window opens: one already on the game takes the cue where it stands, and a
        // new one finds it waiting. A game still on is followed, so nothing is asked.
        if (!row.Live)
            Cue.Ask(id, unspoiled);

        Manager.OpenGamecast(id, WindowShortcuts.Describe(row.Game), WindowId);

        // A desk holding all it can opens nothing, and a cue left waiting would start the replay
        // whenever that game's Gamecast was next opened from anywhere.
        if (!Manager.Windows.Any(w => w.Definition.Key == WindowCatalog.Gamecast && Equals(w.Parameters.GetValueOrDefault("GameId"), id)))
            Cue.Take(id);
    }

    // ---- Saving and letting go -------------------------------------------------------------------

    /// <summary>The game being asked about, and the one being written, by id. One write at a time.</summary>
    private int? _asking;
    private int? _writing;

    private Task SaveAsync(Row row) => WriteAsync(
        row, () => Replays.SaveAsync(row.Game.Id), now => $"{ReplayText.MatchupOf(now.Game)} is saved.", $"{row.Matchup} was not saved.");

    private Task LetGoAsync(Row row) => WriteAsync(
        row,
        async () =>
        {
            await Replays.UnsaveAsync(row.Game.Id);
            return true;
        },
        ReplayText.UnsavedText,
        $"{row.Matchup} is still saved.");

    /// <summary>
    /// Writes, and puts the game's own standing after it in the list at once: one nothing holds any
    /// longer leaves it. The list is read again for the journal's notice, not for this, so a list
    /// that failed to load still says so. The keys are the operator's, and so is this.
    /// </summary>
    private async Task WriteAsync(Row row, Func<Task<bool>> write, Func<ReplayGame, string> said, string failed)
    {
        if (!Operator || _writing is not null)
            return;

        var id = row.Game.Id;
        _writing = id;

        try
        {
            var now = await write() ? await Replays.GameAsync(id, withWagers: true) : null;
            _writes++;

            Take([.. _games.Select(g => g.Game.Id == id ? now : g).OfType<ReplayGame>().Where(g => g.Held)]);

            if (!Failed)
                Report(Pulse, Status);

            if (now is null)
                Toasts.Fail($"{row.Matchup} is no longer on the desk.");
            else
                Toasts.Success(said(now));
        }
        catch (Exception ex)
        {
            Log.LogError(ex, "Game {Id} could not be saved or let go", id);
            Toasts.Fail($"{failed} Try again.");
        }
        finally
        {
            _writing = null;
            _asking = null;
        }
    }
}
