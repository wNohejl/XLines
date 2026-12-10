using System.Globalization;
using Microsoft.AspNetCore.Components;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>The field's parameters and state: which drive, which plays, where the slider is, and what is flying.</summary>
public partial class FieldGraphic
{
    [Parameter] public string HomeAbbrev { get; set; } = "HOME";

    [Parameter] public string AwayAbbrev { get; set; } = "AWAY";

    /// <summary>
    /// The home club's colour, six hex digits (<see cref="GamecastTeam.Color"/>): its end zone is
    /// tinted with it (<see cref="GamecastTelemetry.ZoneStyle"/>). Null, or anything that is not six
    /// hex digits, leaves the end zone its token fill.
    /// </summary>
    [Parameter] public string? HomeColor { get; set; }

    /// <inheritdoc cref="HomeColor"/>
    [Parameter] public string? AwayColor { get; set; }

    /// <summary>Yards from the home goal line; null draws no ball, plays or lines. Ignored in <see cref="Replay"/>.</summary>
    [Parameter] public int? YardLine { get; set; }

    /// <summary>Yards to go for a first down; null draws no line to gain. Ignored in <see cref="Replay"/>.</summary>
    [Parameter] public int? Distance { get; set; }

    /// <summary>
    /// True when the home side has the ball, false for the away side, null when nobody does. In
    /// <see cref="Replay"/>, the side whose drive it was; null draws the field alone.
    /// </summary>
    [Parameter] public bool? HomeBall { get; set; }

    /// <summary>The field in words, for a reader who cannot see it: "Field: PHI ball, 2nd and 6 at WSH 34".</summary>
    [Parameter, EditorRequired] public string Label { get; set; } = string.Empty;

    /// <summary>The league's key, for the crest beside the side with the ball in the caption.</summary>
    [Parameter] public string? Sport { get; set; }

    /// <summary>The plays of the drive on the field, in sequence order; empty draws no plays. Stamped by <see cref="GraphicScrubber.Version"/>.</summary>
    [Parameter] public IReadOnlyList<GamecastPlay> DrivePlays { get; set; } = [];

    /// <summary>Where the drive on the field started, on the home-goal frame; null draws no start mark and no covered ground.</summary>
    [Parameter] public int? DriveStartYardLine { get; set; }

    /// <summary>The last play in words, under the field.</summary>
    [Parameter] public string? LastPlay { get; set; }

    /// <summary>The down and the spot in words, "2nd &amp; 6 at PHI 34", under the field.</summary>
    [Parameter] public string? Situation { get; set; }

    /// <summary>
    /// True for a drive that is over: its plays, start and end, with no ball, scrimmage line or
    /// line to gain, and <see cref="YardLine"/> and <see cref="Distance"/> ignored.
    /// </summary>
    [Parameter] public bool Replay { get; set; }

    /// <summary>Where the finished drive ended, on the home-goal frame (a touchdown's is 0 or 100); null draws no end mark. Replay only.</summary>
    [Parameter] public int? DriveEndYardLine { get; set; }

    /// <summary>What the finished drive came to — "Touchdown", "Punt", "Field Goal", "Interception", "Downs" — named at its end. Replay only.</summary>
    [Parameter] public string? DriveResult { get; set; }

    /// <summary>
    /// Which drive is on the field (its <see cref="GamecastDrive.Sequence"/>): the stepper goes back
    /// to the whole drive, and the keyboard to the latest play, letting go of what it pointed at,
    /// when it changes. Null tells drives apart by their first play.
    /// </summary>
    [Parameter] public int? Drive { get; set; }

    /// <summary>
    /// Every play's swing in the home side's win probability, in points, by <see cref="GamecastPlay.Id"/>
    /// (<see cref="GamecastTelemetry.WinSwings"/> over the whole game, so a drive's first play
    /// measures from the drive before); null measures <see cref="DrivePlays"/> alone. Stamped by
    /// <see cref="GraphicScrubber.Version"/>.
    /// </summary>
    [Parameter] public IReadOnlyDictionary<long, double>? Swings { get; set; }

    private FieldMarks? _marks;
    private bool _drawn;
    private IReadOnlyList<DriveArc> _all = [];
    private Dictionary<long, GamecastPlay> _bySequence = [];

    /// <summary>Each of the drive's plays' swing, home's way in points, by sequence; a play with none is absent.</summary>
    private Dictionary<long, double> _swingOf = [];

    /// <summary>The plays whose swing is marked on the field (<see cref="GamecastTelemetry.FlaggedSwings"/>), by sequence.</summary>
    private HashSet<long> _flagged = [];

    /// <summary>The play a finished drive is stepped to, an index into its plays; null for the whole drive.</summary>
    private int? _step;

    /// <summary>The drive the stepper was set for, so a new one opens whole.</summary>
    private long? _stepDrive;

    /// <summary>The play set flying (<see cref="Fly"/>), by sequence: it flies while it is the latest drawn. Null when none is.</summary>
    private long? _flight;

    /// <summary>
    /// How many times a play has been set flying: part of the latest play's key and of every
    /// flight mark's, so each flight's elements are made anew and their animations run once, and
    /// a redraw for any other reason (the pointer, the feed) keeps them as they are.
    /// </summary>
    private int _run;

    /// <summary>The latest play a live field has drawn, so a play landing after it is set flying and the field's first draw is not.</summary>
    private long? _seenLatest;

    /// <summary>The run whose flight the ball and the two lines last waited for (<see cref="_run"/>): they wait only on the render that sets a play flying.</summary>
    private int _moversWaited;

    /// <summary>Whether a finished drive is playing back by itself.</summary>
    private bool Playing => Autoplay.Playing;

    protected override void OnParametersSet()
    {
        base.OnParametersSet();

        // Nothing handed in has changed (the window stamped the same plays and its values are the
        // same): what is drawn, the stepper and the flight stand as they are.
        if (!Gate.Changed)
            return;

        var side = HomeBall;
        _marks = !Replay && side is { } home ? FieldGeometry.Marks(YardLine, Distance, home) : null;
        _drawn = side is not null && (Replay || _marks is not null);
        _all = _drawn ? GamecastTelemetry.DriveArcs(DrivePlays, side!.Value) : [];

        _bySequence = new Dictionary<long, GamecastPlay>();
        foreach (var play in DrivePlays)
            _bySequence.TryAdd(play.Sequence, play);

        // Each drawn play's swing, home's way, and the ones the field marks.
        var swings = Swings ?? GamecastTelemetry.WinSwings(DrivePlays);
        _swingOf = new Dictionary<long, double>();
        foreach (var (sequence, play) in _bySequence)
        {
            if (swings.TryGetValue(play.Id, out var swing))
                _swingOf[sequence] = swing;
        }

        // Among the plays that can carry a label: a spike's swing is not the drive's biggest play.
        _flagged = GamecastTelemetry.FlaggedSwings(_all.Where(GamecastTelemetry.CarriesSwing).Select(a => (a.Sequence, SwingAt(a.Sequence))));

        // A new drive on the field, or the field gone from replay to live, opens on the whole drive.
        // A new drive also sets the keyboard back to its latest play and lets go of the play it
        // pointed at, which is another drive's now and would stay lit in the log.
        long? drive = Drive is { } d ? d : _all.Count > 0 ? _all[0].Sequence : null;
        if (drive != _stepDrive || !Replay)
            _step = null;
        if (drive != _stepDrive)
        {
            Cursor = null;
            ReleaseKeyed();
            ForgetHands();
            _flight = null;
        }

        // Playing back is a finished drive's, and that drive's only.
        if (drive != _stepDrive || !Replay)
            StopAutoplay();

        _stepDrive = drive;

        // A play that lands on a live drive after the field has drawn one flies. The first draw,
        // and a return from replaying an earlier drive, show the drive as it stands.
        if (!Replay)
        {
            if (_all.Count > 0)
            {
                var landed = _all[^1].Sequence;
                if (_seenLatest is { } seen && landed > seen)
                    Fly(landed);
                _seenLatest = landed;
            }
        }
        else
        {
            _seenLatest = null;
        }

        if (_step >= _all.Count)
            _step = null;
        if (Cursor >= _all.Count)
            Cursor = null;
    }

    /// <summary>The plays drawn: a finished drive as far as it is stepped, else the whole of it.</summary>
    private IReadOnlyList<DriveArc> Shown
        => Replay && _step is { } k ? GamecastTelemetry.Through(_all, k) : _all;

    // ---- The slider (GraphicScrubber) -------------------------------------------------------------

    protected override int Steps => _all.Count;

    protected override long SequenceAt(int index) => _all[index].Sequence;

    protected override bool Shows(long sequence) => Shown.Any(a => a.Sequence == sequence);

    /// <summary>The slider's place among the plays: the step of a finished drive, the keyboard's of a live one, else the last.</summary>
    protected override int Value => Math.Max(0, (Replay ? _step : Cursor) ?? _all.Count - 1);

    /// <summary>A key moved the slider: a drive playing back pauses there.</summary>
    protected override void Slide(int index)
    {
        PauseAutoplay();
        MoveTo(index);
    }

    /// <summary>The keyboard leaves a finished drive: its step stands, and a live drive's slider goes back to the latest.</summary>
    protected override bool HoldsPlaceOnBlur => false;

    private string ValueText(int index)
    {
        var count = $"Play {Count(index + 1)} of {Count(_all.Count)}";
        return index < _all.Count && Words(_all[index].Sequence) is { } words
            ? $"{count}: {words}"
            : count;
    }

    private double? SwingAt(long sequence) => _swingOf.TryGetValue(sequence, out var swing) ? swing : null;

    /// <summary>A play in a line, its notable swing after it: "3rd &amp; 4 at PHI 34 · 16-yard pass · WSH +14 win".</summary>
    private string? Words(long sequence)
        => _bySequence.TryGetValue(sequence, out var play)
            ? GamecastTelemetry.PlayWords(play, SwingAt(sequence), HomeAbbrev, AwayAbbrev)
            : null;

    /// <summary>
    /// The slider to a play: a finished drive is shown as far as it, that play flying; a live
    /// drive's keyboard only points, so nothing flies.
    /// </summary>
    private void MoveTo(int index)
    {
        if (Replay)
        {
            _step = index >= _all.Count - 1 ? null : index;
            if (index >= 0 && index < _all.Count)
                Fly(_all[index].Sequence);
        }
        else
        {
            Cursor = index;
        }
    }

    /// <summary>
    /// Previous and Next, which pause a drive playing back. A step that reaches an end disables the
    /// button just pressed, and a disabled button cannot hold focus — the browser would drop it to
    /// the page — so focus moves to the field, the slider that answers the same arrows.
    /// </summary>
    private void StepBack()
    {
        PauseAutoplay();
        MoveTo(Math.Max(0, Value - 1));
        FocusSliderAfterRender = Value <= 0;
    }

    /// <inheritdoc cref="StepBack"/>
    private void StepOn()
    {
        PauseAutoplay();
        MoveTo(Math.Min(_all.Count - 1, Value + 1));
        FocusSliderAfterRender = Value >= _all.Count - 1;
    }

    /// <summary>Sets a play flying: its marks are made anew (<see cref="_run"/>), so its flight and its call run once more.</summary>
    private void Fly(long sequence)
    {
        _flight = sequence;
        _run++;
    }

    /// <summary>Replay under a live field: the latest play flies again.</summary>
    private void ReplayLatest()
    {
        if (Shown is { Count: > 0 } shown)
            Fly(shown[^1].Sequence);
    }

    // ---- Playing a drive back ---------------------------------------------------------------------

    /// <summary>
    /// Play and Pause. Play starts on the play after the one the stepper is at, or the drive's
    /// first when it is shown whole (<see cref="Autoplay.Play"/>), and goes on by itself.
    /// </summary>
    private void TogglePlay()
    {
        if (Playing)
        {
            PauseAutoplay();
            return;
        }

        if (Autoplay.Play(_all.Count, Value) is not { } first)
            return;

        MoveTo(first);
        if (Autoplay.AtLast)
        {
            Autoplay.Stop();
            return;
        }

        Runner.Start(PaceAt(first), PlayOnAsync);
    }

    /// <summary>
    /// One step of the drive playing back, once the play before has flown and been called
    /// (<see cref="GamecastTelemetry.Pace"/>): the next is shown; the drive's last shown, playing
    /// back is over and Play is offered again.
    /// </summary>
    private async Task<TimeSpan?> PlayOnAsync(CancellationToken stop)
    {
        TimeSpan? wait = null;
        await InvokeAsync(() =>
        {
            if (stop.IsCancellationRequested)
                return;

            if (Autoplay.Advance() is { } next)
            {
                MoveTo(next);
                if (Autoplay.AtLast)
                    Autoplay.Stop();
                else
                    wait = PaceAt(next);
            }

            StateHasChanged();
        });

        return wait;
    }

    /// <summary>How long playing back stays on the play at <paramref name="index"/>.</summary>
    private TimeSpan PaceAt(int index)
    {
        if (index < 0 || index >= _all.Count)
            return TimeSpan.Zero;

        var arc = _all[index];
        var called = HomeBall is { } offence && CallOf(arc.Sequence, offence) is not null;
        return GamecastTelemetry.Pace(GamecastTelemetry.FlightOf(arc), called);
    }

    /// <summary>Holds a drive playing back where it is: Pause, or a step by hand.</summary>
    private void PauseAutoplay()
    {
        Runner.Cancel();
        Autoplay.Pause();
    }

    /// <summary>Stops a drive playing back: a new drive, or the field gone from replay to live.</summary>
    private void StopAutoplay()
    {
        Runner.Cancel();
        Autoplay.Stop();
    }

    // ---- What is drawn ---------------------------------------------------------------------------

    /// <summary>The call for the play at <paramref name="sequence"/>, null when it is not one the field calls.</summary>
    private PlayCall? CallOf(long sequence, bool homeOffence)
        => _bySequence.TryGetValue(sequence, out var play) ? PlayCalls.For(play, homeOffence) : null;

    /// <summary>A play group's key: the latest's carries the run, so a play set flying is drawn anew and draws in again.</summary>
    private string PlayKey(DriveArc arc)
        => arc.Latest ? FlyKey(arc.Sequence) : arc.Sequence.ToString(CultureInfo.InvariantCulture);

    private string FlyKey(long sequence)
        => string.Create(CultureInfo.InvariantCulture, $"{sequence}~{_run}");

    /// <summary>The flight's times, handed to the sheet on the field: the whole, the throw (or the whole play), the run after the catch.</summary>
    private static string? FlightVars(PlayFlight? flight)
        => flight is null ? null
            : $"--fly: {GamecastTelemetry.Seconds(flight.Seconds)}; --throw: {GamecastTelemetry.Seconds(flight.Throw)}; "
              + $"--after-catch: {GamecastTelemetry.Seconds(flight.AfterCatch)}";

    /// <summary>Where a play ended on the home-goal frame, for the ground covered as far as a stepped drive has gone.</summary>
    private int? EndYardLineOf(DriveArc? arc)
        => arc is not null && _bySequence.TryGetValue(arc.Sequence, out var play) ? play.End?.YardLine : null;

    /// <summary>The end mark's weight: a score strong and positive, a turnover negative, anything else the side's ink.</summary>
    private string EndClass => GamecastTelemetry.Outcome(DriveResult, isScore: false) switch
    {
        DriveOutcome.Score => "fieldgraphic__end--score",
        DriveOutcome.Turnover => "fieldgraphic__end--turnover",
        _ => HomeBall == true ? "fieldgraphic__end--home" : "fieldgraphic__end--away",
    };

    /// <summary>The label, with the finished drive's result after it when the label does not already say it.</summary>
    private string AccessibleName(string? result)
        => result is null || Label.Contains(result, StringComparison.OrdinalIgnoreCase)
            ? Label
            : string.IsNullOrWhiteSpace(Label) ? $"Result: {result}" : $"{Label.TrimEnd('.', ' ')}. Result: {result}";

    /// <summary>Only the latest solid path draws in: a dashed or dotted one keeps its dashes in its own units.</summary>
    private static bool DrawsIn(DriveArc arc)
        => arc.Latest && arc.Path is not null && arc.Kind is not (DriveArcKind.Penalty or DriveArcKind.Kick or DriveArcKind.Incomplete);

    /// <summary>
    /// An away drive's solid path — a pass, a carry, a loss, a run across for nothing — is drawn
    /// hollow, so the sides part by shape and not by tone alone; a penalty's dashes, a kick's dots and
    /// an incompletion's dashes already say what they are, and a dot is ringed by its own rule.
    /// </summary>
    private static bool Hollow(DriveArc arc, bool? homeBall)
        => homeBall == false && arc.Path is not null
           && arc.Kind is DriveArcKind.Pass or DriveArcKind.Run or DriveArcKind.Loss or DriveArcKind.NoGain;

    private static string CoreClasses(DriveArc arc)
        => Classes("fieldgraphic__core", arc.Latest ? "fieldgraphic__core--latest" : null, DrawsIn(arc) ? "fieldgraphic__core--draw" : null);

    private string ArcClasses(DriveArc arc, string? side)
        => Classes("fieldgraphic__arc", $"fieldgraphic__arc--{Kind(arc.Kind)}", side,
            Hollow(arc, HomeBall) ? "fieldgraphic__arc--hollow" : null,
            arc.Score ? "fieldgraphic__arc--score" : null,
            arc.Turnover ? "fieldgraphic__arc--turnover" : null,
            arc.Latest ? "fieldgraphic__arc--latest" : null,
            DrawsIn(arc) ? "fieldgraphic__arc--draw" : null);

    /// <summary>
    /// The run after a catch: a carry's line (its kind's classes are the run's), in the side's ink
    /// or the play's state, hollow for the away side, heavier when latest, and drawing in after the
    /// throw (<c>--after</c>).
    /// </summary>
    private string AfterClasses(DriveArc arc, string? side)
        => Classes("fieldgraphic__arc", "fieldgraphic__arc--run", "fieldgraphic__arc--after", side,
            Hollow(arc, HomeBall) ? "fieldgraphic__arc--hollow" : null,
            arc.Score ? "fieldgraphic__arc--score" : null,
            arc.Latest ? "fieldgraphic__arc--latest" : null,
            DrawsIn(arc) ? "fieldgraphic__arc--draw" : null);

    /// <summary>The catch's dot: filled in the side's ink (or the play's state), a ring for the away side, appearing as the throw lands when it draws in.</summary>
    private static string CatchClasses(DriveArc arc, string? side)
        => Classes("fieldgraphic__catch", side, arc.Score ? "fieldgraphic__arc--score" : null, DrawsIn(arc) ? "fieldgraphic__catch--draw" : null);

    /// <summary>A mark is the side's ink, or its play's state, as its path is.</summary>
    private static string StopClasses(DriveArc arc, string? side)
        => Classes(side, arc.Score ? "fieldgraphic__arc--score" : null, arc.Turnover ? "fieldgraphic__arc--turnover" : null);

    private static string Classes(params string?[] classes) => string.Join(' ', classes.Where(c => c is not null));

    private static string Kind(DriveArcKind kind) => kind switch
    {
        DriveArcKind.Pass => "pass",
        DriveArcKind.Run => "run",
        DriveArcKind.Loss => "loss",
        DriveArcKind.Penalty => "penalty",
        DriveArcKind.NoGain => "nogain",
        DriveArcKind.Kick => "kick",
        DriveArcKind.Incomplete => "incomplete",
        _ => "run",
    };

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
