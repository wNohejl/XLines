using System.Globalization;
using Microsoft.AspNetCore.Components;
using XLines.Data.Gamecast;
using XLines.Desk.Primitives;

namespace XLines.Web.Components.Snippets;

/// <summary>The court's parameters and state: the shots, the filters, what is being played out, and watching back.</summary>
public partial class CourtGraphic
{
    /// <summary>Every play held, in any order. Stamped by <see cref="GraphicScrubber.Version"/>.</summary>
    [Parameter, EditorRequired] public IReadOnlyList<GamecastPlay> Plays { get; set; } = [];

    [Parameter] public int HomeTeamId { get; set; }

    [Parameter] public int AwayTeamId { get; set; }

    [Parameter] public string HomeAbbrev { get; set; } = "HOME";

    /// <summary>The league's key, for the home club's crest at centre court; a league with no crests draws none.</summary>
    [Parameter] public string? Sport { get; set; } = "nba";

    [Parameter] public string AwayAbbrev { get; set; } = "AWAY";

    /// <summary>The home club's colour, six hex digits: its lane is tinted with it (<see cref="GamecastTelemetry.ZoneStyle"/>).</summary>
    [Parameter] public string? HomeColor { get; set; }

    /// <inheritdoc cref="HomeColor"/>
    [Parameter] public string? AwayColor { get; set; }

    /// <summary>Whether the game is on: the latest shot is ringed and the line under the court follows it, and each play is played out as it lands.</summary>
    [Parameter] public bool Live { get; set; }

    /// <summary>Whether the game is over: its shots can then be watched back (Play).</summary>
    [Parameter] public bool Final { get; set; }

    /// <summary>
    /// Every play's swing in the home side's win probability, by <see cref="GamecastPlay.Id"/>, measured
    /// once by the window; null measures the plays here. Stamped by <see cref="GraphicScrubber.Version"/>.
    /// </summary>
    [Parameter] public IReadOnlyDictionary<long, double>? Swings { get; set; }

    /// <summary>
    /// The play the window's cursor is on (GamecastPanel.Cursor.cs): where it is a shot the court
    /// places, the court stands on it — the filters opening to it if they hid it — and null lets it
    /// go. A play the court does not place leaves the court as it is.
    /// </summary>
    [Parameter] public long? Chosen { get; set; }

    /// <summary>Called with a shot's sequence when Previous or Next steps to it: the window's cursor goes there.</summary>
    [Parameter] public EventCallback<long> OnCursor { get; set; }

    /// <summary>Called when the court lets its pinned shot go — Next past the newest of a live game, or a change of filter.</summary>
    [Parameter] public EventCallback OnLive { get; set; }

    /// <summary>Called with the two filters as they change.</summary>
    [Parameter] public EventCallback<CourtFilter> OnFilter { get; set; }

    /// <summary>Called for the shot after the last held, in a game watched unspoiled.</summary>
    [Parameter] public EventCallback OnStepPast { get; set; }

    /// <summary>A mark's radius in feet; a narrow card sets it larger in the sheet, so a mark stays a mark.</summary>
    public const double MarkRadius = 0.75;

    /// <summary>The pointer's aim round a mark, never painted.</summary>
    public const double HitRadius = 1.5;

    /// <summary>The ring round a live game's latest shot.</summary>
    public const double PulseRadius = 1.5;

    /// <summary>The ball in the air (<see cref="CourtShotFlight.BallRadius"/>).</summary>
    public const double BallRadius = CourtShotFlight.BallRadius;

    /// <summary>The play being played out: a shot's flight, else null.</summary>
    private CourtFlight? _flight;

    /// <summary>The play called on the court, else null.</summary>
    private CourtCall? _call;

    /// <summary>The shot whose mark settles as its flight lands.</summary>
    private long? _landing;

    /// <summary>A lead change or tie just made, marked under the court until the next play.</summary>
    private FlowMoment? _turn;

    /// <summary>
    /// A count of animations started: part of each animated element's key — the flight, the call,
    /// the turn, the latest shot's ring and the settling mark's own circle — so a replay of the same
    /// play is a new element and runs again, the field's run count (FieldGraphic's _run) by another
    /// name.
    /// </summary>
    private int _take;

    /// <summary>The highest sequence read; null before the first read, whose plays are history and not played out.</summary>
    private long? _maxSequence;

    /// <summary>The latest period a play is held for: the periods before it are over and can be watched back while the game is on.</summary>
    private int _latestPeriod;

    private GameFlowModel _flow = GameFlowModel.Empty;

    private static readonly IReadOnlyList<CourtGeometry.CourtEnd> Ends = [CourtGeometry.Left, CourtGeometry.Right];

    private static readonly IReadOnlyList<DeskSwitchOption<ShotFilter>> OutcomeOptions =
    [
        new(ShotFilter.All, "All", "Every shot"),
        new(ShotFilter.Made, "Made", "Shots that went in"),
        new(ShotFilter.Missed, "Missed", "Shots that did not"),
    ];

    private object? _readPlays;
    private object? _readSwings;
    private IReadOnlyList<CourtShot> _all = [];
    private IReadOnlyList<CourtShot> _shown = [];
    private HashSet<long> _shownSet = [];
    private Dictionary<long, GamecastPlay> _bySequence = [];
    private IReadOnlyDictionary<long, double> _swings = new Dictionary<long, double>();
    private (ShotTotals Away, ShotTotals Home) _totals = (new(0, 0, 0, 0, 0, 0), new(0, 0, 0, 0, 0, 0));
    private IReadOnlyList<DeskSwitchOption<int>> _periodOptions = [];

    /// <summary>The newest play and the newest shot placed (<see cref="GamecastNow"/>): what the line under a live court names.</summary>
    private GamecastNow _now = GamecastNow.None;

    /// <summary>
    /// The game's newest play when the court does not place it — a substitution, a timeout, a
    /// rebound, a free throw — and nothing is pointed at: the line under the court names it, as the
    /// window's card does ("Substitution · BOS"), and the shot placed last is said as the one before.
    /// </summary>
    private GamecastPlay? UndrawnNewest(long? pointed)
        => Live && pointed is null && Cursor is null ? _now.Undrawn : null;

    /// <summary>A play the court does not place, in the card's words.</summary>
    private string? EventWords(GamecastPlay play)
        => GamecastNow.EventWords(play, play.TeamId == HomeTeamId ? HomeAbbrev : play.TeamId == AwayTeamId ? AwayAbbrev : null);

    private int _period = CourtTelemetry.AllPeriods;
    private ShotFilter _outcome = ShotFilter.All;

    protected override void OnParametersSet()
    {
        base.OnParametersSet();

        // The plays are swapped whole by the window on a load or an append, never changed in
        // place, so the shots are placed again only when they are new: by the window's stamp when
        // it hands one in, else when the list or the swings are another object.
        var fresh = Version is null
            ? !ReferenceEquals(_readPlays, Plays) || !ReferenceEquals(_readSwings, Swings)
            : Gate.Changed;
        if (fresh)
            Reread();

        ReadChosen();
        PlayPutUp();
    }

    /// <summary>The plays are new: the shots are placed again, and what has just landed is played out.</summary>
    private void Reread()
    {
        _readPlays = Plays;
        _readSwings = Swings;
        _swings = Swings ?? GamecastTelemetry.WinSwings(Plays);
        _all = CourtTelemetry.Shots(Plays, HomeTeamId, AwayTeamId);
        _bySequence = new Dictionary<long, GamecastPlay>(Plays.Count);
        foreach (var play in Plays)
            _bySequence.TryAdd(play.Sequence, play);

        var placed = _all.Select(s => s.Sequence).ToHashSet();
        _now = GamecastNow.Of(Plays, p => placed.Contains(p.Sequence));

        _periodOptions = CourtTelemetry.PeriodOptions(Plays).Select(o => new DeskSwitchOption<int>(o.Value, o.Label, o.Title)).ToList();
        if (!_periodOptions.Any(o => o.Value == _period))
        {
            _period = CourtTelemetry.AllPeriods;
            _ = InvokeAsync(TellFilterAsync);
        }

        _flow = GameFlowModel.Build(Plays, final: false);
        _latestPeriod = Plays.Count > 0 ? Plays.Max(p => p.Period ?? 0) : 0;

        var watched = Autoplay.Active ? _shown.Take(Autoplay.Count).ToList() : null;
        Filter();

        // The shots being watched back changed under it (a correction to a period that was over: a
        // shot moved, its outcome changed, or one taken away), compared shot by shot (CourtShot is a record):
        // stop. A shot of the period under way appended after them is not a change to them.
        if (watched is not null && !watched.SequenceEqual(_shown.Take(watched.Count)))
            StopReplay();

        var before = _maxSequence;
        long? max = Plays.Count > 0 ? Plays.Max(p => p.Sequence) : null;
        _maxSequence = max ?? before;

        // Only what lands after the first read, while the game is on, is played out; and not over
        // shots being watched back, whose flight it would take — Replay plays it out after.
        // Nor over a pinned shot: the court is reviewing, and the card's bar counts what has landed.
        if (Live && !Autoplay.Active && !_pinned && before is { } seen && max > seen)
            Arrive(Plays.Where(p => p.Sequence > seen).OrderBy(p => p.Sequence).ThenBy(p => p.Id).ToList(), seen);
    }

    // ---- The slider (GraphicScrubber) -------------------------------------------------------------

    protected override int Steps => _shown.Count;

    protected override long SequenceAt(int index) => _shown[index].Sequence;

    protected override bool Shows(long sequence) => _shownSet.Contains(sequence);

    protected override bool SliderDrawn => _all.Count > 0;

    /// <summary>The slider keeps its place while watching back and while a shot is pinned.</summary>
    protected override bool HoldsPlaceOnBlur => Autoplay.Active || _pinned;

    /// <summary>A key moved the slider: watching back pauses on that shot.</summary>
    protected override void Slide(int index)
    {
        PauseAt(index);
        Cursor = index;

        // Pinned, the keys move the pin, and the window's cursor with it, so "Reviewing · Q2 9:10"
        // names the shot that is ringed.
        if (_pinned && index < _shown.Count)
        {
            var sequence = _shown[index].Sequence;
            _pinnedSequence = sequence;
            _ = InvokeAsync(() => OnCursor.InvokeAsync(sequence));
        }
    }

    /// <summary>A shot pressed while watching back: it pauses on that shot.</summary>
    protected override void Pressing(long sequence)
    {
        if (!Autoplay.Active)
            return;

        for (var i = 0; i < _shown.Count; i++)
        {
            if (_shown[i].Sequence == sequence)
            {
                PauseAt(i);
                break;
            }
        }
    }

    /// <summary>A step of watching back broke: the court whole, the slider on the latest, nothing being played out.</summary>
    protected override void AutoplayStopped()
    {
        Cursor = null;
        ClearAnimation();
        Repin();
    }

    private string AccessibleName()
    {
        var made = _shown.Count(s => s.Made);
        var shots = _shown.Count == 1 ? "1 shot" : $"{Count(_shown.Count)} shots";
        return $"Shot chart: {AwayAbbrev} shooting at the left basket, {HomeAbbrev} at the right; {shots} shown, {Count(made)} made";
    }

    private string ValueText(int index)
    {
        var count = $"Shot {Count(index + 1)} of {Count(_shown.Count)}";
        return index < _shown.Count && Words(_shown[index].Sequence) is { } words ? $"{count}: {words}" : count;
    }

    private string? Words(long sequence)
        => _bySequence.TryGetValue(sequence, out var play)
            ? CourtTelemetry.ShotWords(play, _swings.TryGetValue(play.Id, out var swing) ? swing : null, HomeAbbrev, AwayAbbrev)
            : null;

    // ---- The filters --------------------------------------------------------------------------------

    /// <summary>The shots the two filters keep, their labels and the totals under the court, worked out once a change.</summary>
    private void Filter()
    {
        _shown = _all.Where(s => CourtTelemetry.InPeriod(s.Period, _period) && CourtTelemetry.Kept(s, _outcome)).ToList();
        _shownSet = _shown.Select(s => s.Sequence).ToHashSet();
        _totals = CourtTelemetry.Totals(Plays, HomeTeamId, AwayTeamId, _period);

        if (Cursor >= _shown.Count)
            Cursor = null;
        Repin();
        if (Keyed is { } keyed && !_shownSet.Contains(keyed))
            ReleaseKeyed();
    }

    private async Task SetPeriod(int period)
    {
        _period = period;
        StopReplay();
        Cursor = null;
        Filter();
        await TellFilterAsync();
        await UnpinAsync();
    }

    private async Task SetOutcome(ShotFilter outcome)
    {
        _outcome = outcome;
        StopReplay();
        Cursor = null;
        Filter();
        await TellFilterAsync();
        await UnpinAsync();
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
