using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Data.Changes;
using XLines.Desk;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Ingestion.Services;
using XLines.Web.Components.Desk;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Windowing;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The Gamecast window's state, its load, its refresh and its append: what the panel reads and
/// holds. The plays merged and indexed are <c>GamecastPanel.Plays.cs</c>; how the plays are
/// arriving and the feed's interest, <c>GamecastPanel.Feed.cs</c>; the field and the drive log,
/// <c>GamecastPanel.Drives.cs</c>; the probability chart, <c>GamecastPanel.Chart.cs</c>; the
/// ticking clock, <c>GamecastPanel.Clock.cs</c>; pure words, <see cref="GamecastText"/>; the
/// markup, <c>GamecastPanel.razor</c>.
/// </summary>
public partial class GamecastPanel : PanelBase, IAsyncDisposable
{
    [Inject] private IGamecastData Data { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    /// <summary>The window's clock, which <see cref="Now"/> reads.</summary>
    [Inject] private TimeProvider Clock { get; set; } = default!;

    /// <summary>Past this many rows an open drive's plays are virtualised (spec §6.4).</summary>
    public const int VirtualizeAt = 150;

    /// <summary>
    /// No play newer than this while the game is live: the feed is not following it. The feed
    /// reads every fifteen seconds, and a play lands at least every minute or so outside the
    /// breaks the clock already says.
    /// </summary>
    public static readonly TimeSpan QuietAfter = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How far past a reading the browser may count the clock: one feed poll (fifteen seconds)
    /// and a little slack. A stoppage the feed has not read yet costs at most this much, and the
    /// next reading corrects it, rather than the clock running half a minute ahead.
    /// </summary>
    public static readonly TimeSpan ClockRunsFor = TimeSpan.FromSeconds(18);

    /// <summary>
    /// How far the clock's drop between two readings may differ from the wall-clock time between
    /// them and still count as a clock that ran: the feed's own timing jitters by a second or two.
    /// </summary>
    public static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(5);

    /// <summary>The flat 50% line the cover and over series are read against.</summary>
    public const string EvenSeries = "Cover and over at even";

    /// <summary>A live game's box score is read at most this often; the feed writes it about once a minute.</summary>
    public static readonly TimeSpan BoxEvery = TimeSpan.FromSeconds(30);

    /// <summary>The time the window reads by. Virtual so a test bench can step past the box score's throttle.</summary>
    protected virtual DateTimeOffset Now => Clock.GetUtcNow();

    /// <summary>
    /// Whether a game has a gamecast to open: an NFL or NBA game (<see cref="GamecastSports.Covers"/>)
    /// once it has started. A final keeps it, because its plays stay stored. Asked by the Game
    /// window's keys and the Board's row actions, which only have the game, so it costs no query: a
    /// final the feed never followed opens onto the window's own empty state.
    /// </summary>
    public static bool Offered(Game game)
        => GamecastSports.Covers(game.Sport?.Key) && game.Status is GameStatus.Live or GameStatus.Final;

    /// <summary>Whether the game on the window is basketball's: the court and the game flow, not the field and the drives.</summary>
    private bool Basketball => GamecastSports.IsBasketball(_header?.SportKey);

    [Parameter, EditorRequired] public int GameId { get; set; }

    protected override string LoadSubject => "The gamecast";

    protected override IReadOnlySet<string> Watches { get; } = new HashSet<string> { DataTopics.Games, DataTopics.Plays };

    /// <summary>
    /// <c>games</c> and <c>plays</c> for this game only: thirteen NFL games on a Sunday afternoon
    /// each write a play every half minute, and none but this one is this window's business.
    /// Built when the game is set, since the Desk reads it on the publisher's thread.
    /// </summary>
    protected override IReadOnlyDictionary<string, IReadOnlySet<string>> WatchesIds => _ids;

    private IReadOnlyDictionary<string, IReadOnlySet<string>> _ids = new Dictionary<string, IReadOnlySet<string>>();
    private string _gameKey = string.Empty;

    private GamecastHeader? _header;

    /// <summary>The header as a <see cref="Game"/>, so the title reads through PlayState and Scoreboard as the Game window's does.</summary>
    private Game? _game;

    /// <summary>
    /// The plays drawn, in sequence order (ties by id), each id once. Never changed in place: a
    /// load or an append builds the next list aside and swaps it in (see <see cref="Merge"/>).
    /// </summary>
    private List<GamecastPlay> _plays = [];

    private IReadOnlyList<GamecastDrive> _drives = [];
    private GameBoxScore? _box;

    /// <summary>When the box score was last read; a live game's is read again once <see cref="BoxEvery"/> has passed.</summary>
    private DateTimeOffset? _boxReadAt;

    // Generations. Every full load, append and header read takes the next number of its kind when
    // it starts, and applies what it read only if no later one of its kind (and, for an append, no
    // load) has started since. The renderer runs one continuation at a time, so these need no lock;
    // what they guard against is two reads interleaving at their awaits.
    private int _loads;
    private int _appends;
    private int _headerReads;

    /// <summary>A full load is in flight. An append asked for meanwhile waits for it, then runs.</summary>
    private bool _loading;
    private bool _appendWaiting;

    protected override async Task OnParametersSetAsync()
    {
        var key = GameId.ToString(CultureInfo.InvariantCulture);
        if (key != _gameKey)
        {
            var mine = new HashSet<string> { key };
            _ids = new Dictionary<string, IReadOnlySet<string>> { [DataTopics.Games] = mine, [DataTopics.Plays] = mine };
            _gameKey = key;
            await LoadAsync();
        }
    }

    /// <summary>
    /// Everything, once: when the window opens, on Try again, and on a refresh that does not say
    /// what changed.
    ///
    /// <para>
    /// The reads land in locals and are swapped in at the end, and only by the latest load to
    /// start: Try again pressed during a refresh's load starts a second one, and the two
    /// interleave at their awaits. An append asked for while a load is in flight waits for it
    /// (<see cref="_appendWaiting"/>) and then runs against what the load drew.
    /// </para>
    /// </summary>
    private async Task LoadAsync()
    {
        await WithActivityAsync(async () =>
        {
            var generation = ++_loads;
            _loading = true;

            try
            {
                var headerRead = ++_headerReads;
                var header = await Data.HeaderAsync(GameId);

                // The title first, so the window has its shape while the plays are read.
                if (generation == _loads && headerRead == _headerReads)
                {
                    SetHeader(header);
                    Follow(renew: false);
                }

                List<GamecastPlay> plays = [];
                IReadOnlyList<GamecastDrive> drives = [];
                DateTimeOffset? watermark = null;
                GameBoxScore? box = null;
                DateTimeOffset? boxAt = null;
                GamecastMiss? miss = null;

                if (header is not null && GamecastSports.Covers(header.SportKey))
                {
                    // The game's shared snapshot: a final's is held for hours, so a second window
                    // on it reads no play or drive at all.
                    var rows = await Data.SnapshotAsync(GameId, settled: header.Status == GameStatus.Final);
                    plays = Merge([], rows.Plays);
                    drives = GamecastDrives.WithSpans(rows.Drives, plays);
                    watermark = rows.Watermark;
                    boxAt = Now;
                    box = await Data.BoxScoreAsync(GameId);

                    // A final with no plays says why, when the backport knows; nothing else asks.
                    if (header.Status == GameStatus.Final && plays.Count == 0)
                        miss = await Data.BackportMissAsync(GameId);
                }

                // A later load started while this one read: it draws, and this one is dropped.
                if (generation != _loads)
                    return;

                _miss = miss;
                _freshPlay = null;
                _plays = plays;
                _drives = drives;
                _watermark = watermark;
                Reindex();
                _box = box;
                _boxReadAt = boxAt;
                RebuildChart();
                RebuildComparison();
            }
            finally
            {
                if (generation == _loads)
                    _loading = false;
            }

            if (_appendWaiting && GamecastSports.Covers(_header?.SportKey))
            {
                _appendWaiting = false;
                try
                {
                    await AppendAsync();
                }
                catch (Exception ex)
                {
                    // The load itself landed; the plays notice it held back did not. The next
                    // notice asks again.
                    Log.LogWarning(ex, "The gamecast's append after a load failed");
                }
            }
        },
        settle: () => _game is null ? PulseState.Idle : PulseState.Healthy,
        status: () => _game is null ? "not found" : Pulse(_game));
    }

    /// <summary>
    /// What a notice touched, and only that (spec §6.4).
    ///
    /// <para>
    /// <c>games:{id}</c> — or a bare <c>games</c> from the fallback poll — reads the header, and
    /// the box score while the game is live (at most once per <see cref="BoxEvery"/>) or final:
    /// the feed writes the box from the summary about once a minute while the game is on.
    /// <c>plays:{id}</c>, or a bare <c>plays</c>, appends. A refresh that says nothing (Try again,
    /// a reconnect) reloads.
    /// </para>
    ///
    /// <para>
    /// The two are independent: a header read that throws does not cost the append, nor the
    /// append the header. A read that fails leaves what is drawn where it is, is logged, and the
    /// pulse says which part did not refresh.
    /// </para>
    /// </summary>
    protected override async Task RefreshAsync(IReadOnlySet<string> heard)
    {
        try
        {
            await RefreshPartsAsync(heard);
        }
        finally
        {
            // Every notice renews the window's interest while the game is one to hold, and the
            // one that brings the final whistle gives it back.
            Follow(renew: true);
        }
    }

    private async Task RefreshPartsAsync(IReadOnlySet<string> heard)
    {
        if (_header is null || Failed || heard.Count == 0)
        {
            await LoadAsync();
            return;
        }

        var failed = new List<string>(2);
        var moved = false;

        if (heard.Contains(DataTopics.Games) || heard.Contains(DataTopics.Address(DataTopics.Games, _gameKey)))
        {
            try
            {
                var headerRead = ++_headerReads;
                var header = await Data.HeaderAsync(GameId);
                if (header is null)
                {
                    await LoadAsync();
                    return;
                }

                if (headerRead == _headerReads)
                {
                    SetHeader(header);
                    await ReadBoxIfDueAsync(header);
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning(ex, "The gamecast's header did not refresh");
                failed.Add("score");
            }
        }

        if (GamecastSports.Covers(_header?.SportKey)
            && (heard.Contains(DataTopics.Plays) || heard.Contains(DataTopics.Address(DataTopics.Plays, _gameKey))))
        {
            try
            {
                moved = await AppendAsync();
            }
            catch (Exception ex)
            {
                Log.LogWarning(ex, "The gamecast's plays did not refresh");
                failed.Add("plays");
            }
        }

        if (failed.Count > 0)
            Report(PulseState.Warn, failed.Count == 2 ? "refresh failed" : $"{failed[0]} did not refresh");
        else if (_game is not null)
            Report(moved ? PulseState.Active : PulseState.Healthy, Pulse(_game));
    }

    /// <summary>
    /// The box score again, when it can have moved: every notice of a final, and a live game's
    /// once <see cref="BoxEvery"/> has passed since the last read.
    /// </summary>
    private async Task ReadBoxIfDueAsync(GamecastHeader header)
    {
        if (!GamecastSports.Covers(header.SportKey))
            return;

        var now = Now;
        var due = header.Status switch
        {
            GameStatus.Final => true,
            GameStatus.Live => _boxReadAt is not { } at || now - at >= BoxEvery,
            _ => false
        };

        if (!due)
            return;

        _boxReadAt = now;
        _box = await Data.BoxScoreAsync(GameId);
        RebuildComparison();
    }

    /// <summary>
    /// Every play and drive written since the newest stamp held (<see cref="_watermark"/>), in one
    /// read: a new play, and a play ESPN rewrote — a review, a spot corrected, a probability that
    /// landed after its play, a play renumbered — in any drive, however long closed. True when a
    /// play was added.
    ///
    /// <para>
    /// Everything read is merged by id (<see cref="Merge"/>, <see cref="MergeDrives"/>), never by
    /// sequence: GamecastWriter updates a stored play's sequence, and a play inserted late at or
    /// below the last sequence held is added, not skipped. The read overlaps the last one a little
    /// (GamecastService.ChangeOverlap), so a row stamped at the watermark is never missed and the
    /// few read twice are drawn once. The drives' play counts and ranges are then derived from the
    /// plays held (GamecastDrives.WithSpans), not grouped in the database.
    /// </para>
    ///
    /// <para>
    /// The merge is built aside and swapped in only if no later append, and no load, started
    /// while this one read; one asked for during a load waits for it.
    /// </para>
    /// </summary>
    private async Task<bool> AppendAsync()
    {
        if (_loading)
        {
            _appendWaiting = true;
            return false;
        }

        var generation = ++_appends;
        var loads = _loads;
        var held = _plays;
        var heldDrives = _drives;
        var wasCurrent = CurrentDrive;

        var changes = await Data.ChangesSinceAsync(GameId, _watermark);

        if (generation != _appends || loads != _loads)
            return false;

        _plays = Merge(held, changes.Plays);
        var drives = GamecastDrives.WithSpans(MergeDrives(heldDrives, changes.Drives), _plays);
        var current = CurrentOf(drives);
        _drives = drives;
        _watermark = Later(_watermark, changes.Watermark);
        Reindex();

        // The operator left the drive in progress open; when the next one starts, follow it.
        if (_driveChosen && _openDrive == wasCurrent?.Sequence && current?.Sequence != wasCurrent?.Sequence)
            _driveChosen = false;

        RebuildChart();
        RebuildComparison();

        var added = _plays.Count > held.Count;
        if (added)
            Announce(held);

        return added;
    }

    /// <summary>
    /// The newest stamp read: the watermark the next change read starts from. The database's own
    /// <c>UpdatedAt</c>, never this host's clock, so a host whose clock runs fast or slow neither
    /// skips a correction nor reads the game again.
    /// </summary>
    private DateTimeOffset? _watermark;
    private void SetHeader(GamecastHeader? header)
    {
        _header = header;
        _game = header is null ? null : AsGame(header);

        // The clock's last two readings: a new reading shifts the last one back; the same
        // reading read again (another notice, the same feed write) leaves both where they are.
        var reading = _game is null ? null : ClockReading.Of(_game);
        if (reading is null)
        {
            (_previousReading, _reading) = (null, null);
        }
        else if (reading.At != _reading?.At)
        {
            (_previousReading, _reading) = (_reading, reading);
        }
    }

    /// <summary>
    /// The header as the entity PlayState and Scoreboard read. Built rather than read a second
    /// time, so the clock, the situation and the last play are worded exactly as the Game window's
    /// title words them, from one query.
    /// </summary>
    public static Game AsGame(GamecastHeader h) => new()
    {
        Id = h.GameId,
        Sport = new Sport { Key = h.SportKey, Name = h.SportName },
        HomeTeamId = h.Home.Id,
        HomeTeam = new Team { Id = h.Home.Id, Name = h.Home.Name, Abbrev = h.Home.Abbrev },
        AwayTeamId = h.Away.Id,
        AwayTeam = new Team { Id = h.Away.Id, Name = h.Away.Name, Abbrev = h.Away.Abbrev },
        StartsAt = h.StartsAt,
        Status = h.Status,
        HomeScore = h.HomeScore,
        AwayScore = h.AwayScore,
        Period = h.Period,
        DisplayClock = h.DisplayClock,
        ClockSeconds = h.ClockSeconds,
        StatusDetail = h.StatusDetail,
        PossessionTeamId = h.PossessionTeamId,
        Down = h.Down,
        Distance = h.Distance,
        YardLine = h.YardLine,
        DownDistanceText = h.DownDistanceText,
        PossessionText = h.PossessionText,
        IsRedZone = h.IsRedZone,
        HomeTimeouts = h.HomeTimeouts,
        AwayTimeouts = h.AwayTimeouts,
        LastPlay = h.LastPlay,
        LiveUpdatedAt = h.LiveUpdatedAt
    };

    /// <summary>The rail chip as a mini-scoreboard: "Q3 4:12 · CHI ball", else where the game stands.</summary>
    private static string Pulse(Game game)
    {
        var side = PlayState.Situation(game) is { } s ? s.Split(',')[0] : null;
        return PlayState.Clock(game) is { } clock
            ? side is null ? clock : $"{clock} · {side}"
            : StateStatus(game);
    }
}
