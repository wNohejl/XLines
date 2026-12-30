using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using XLines.Desk.Primitives;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// What the Gamecast's three scrubbed graphics — the field (<see cref="FieldGraphic"/>), the court
/// (<see cref="CourtGraphic"/>) and the game flow (<see cref="GameFlow"/>) — share, written once
/// (the review of 9 December, §4.4): each is one Tab stop, a slider over its plays, answering the
/// pointer and the keyboard alike.
///
/// <para>
/// <b>The pointer.</b> Each mark points at its play on the window's <see cref="PlayPointer"/>
/// (<see cref="Pointer"/>, or the graphic's own), and a graphic redraws for the pointer only when the
/// play pointed at, or the one it had lit, is among its marks (<see cref="Shows"/>). Each mark's
/// handlers are made once and kept (<see cref="Hands"/>), so a redraw registers nothing again.
/// </para>
///
/// <para>
/// <b>The keyboard.</b> Right and Up move the slider to the next play and Left and Down to the one
/// before, as a slider's arrows do, Home and End to the ends (<see cref="SliderStep"/>), and Enter or
/// Space presses the play it is on. fieldmap.js holds those keys from the page beneath
/// (<see cref="KeysModule"/>). What the keys point at is let go when focus leaves; the slider's
/// place goes back to the latest then, except while the graphic is watching back
/// (<see cref="HoldsPlaceOnBlur"/>), where the place is the step it paused on.
/// </para>
///
/// <para>
/// <b>Pressing.</b> A press hands the play's sequence to <see cref="OnPlay"/> and brings its row in
/// the log into view once the render reaches the browser (<see cref="RevealAttribute"/>).
/// </para>
///
/// <para>
/// <b>Watching back.</b> <see cref="Autoplay"/> and its timer, <see cref="Runner"/>, driven by one
/// engine (GraphicScrubber.WatchBack.cs: <see cref="StartWatching"/>, <see cref="PauseWatching"/>,
/// <see cref="StopWatching"/>) that each graphic steers through its hooks; a step that throws puts
/// the stepper back at rest and is logged (<see cref="AutoplayStopped"/>).
/// </para>
///
/// <para>
/// <b>Redrawing.</b> The window stamps its lists with <see cref="Version"/>; see
/// <see cref="RenderGate"/>. Without it every update redraws, as before.
/// </para>
/// </summary>
public abstract partial class GraphicScrubber : ComponentBase, IDisposable
{
    /// <summary>The browser module that holds the slider's keys from the page beneath it.</summary>
    public const string KeysModule = "./js/fieldmap.js";

    /// <summary>
    /// The stamp of the lists and dictionaries handed in: while it is the same they are the same, and
    /// the graphic does not redraw for its window's render unless one of its values changed. Null
    /// (a window that stamps nothing) redraws on every render of the window, as before.
    /// </summary>
    [Parameter] public long? Version { get; set; }

    /// <summary>The play pointed at, shared with the play log; null keeps the graphic's own.</summary>
    [Parameter] public PlayPointer? Pointer { get; set; }

    /// <summary>Called with a play's <see cref="XLines.Data.Gamecast.GamecastPlay.Sequence"/> when its mark is pressed, or Enter or Space is pressed on it.</summary>
    [Parameter] public EventCallback<long> OnPlay { get; set; }

    /// <summary>The attribute the log marks each play's row with, so a pressed play's row is scrolled into view; null leaves the page where it is.</summary>
    [Parameter] public string? RevealAttribute { get; set; } = "data-seq";

    [Inject] private IJSRuntime JS { get; set; } = default!;

    [Inject] private ILoggerFactory Loggers { get; set; } = default!;

    /// <summary>Whether the graphic redraws for its window's render (<see cref="Version"/>).</summary>
    protected RenderGate Gate { get; } = new();

    private readonly PlayPointer _own = new();
    private PlayPointer? _listening;

    /// <summary>The pointer in use: the window's, else the graphic's own.</summary>
    protected PlayPointer Pointed { get; private set; } = default!;

    /// <summary>Where the keyboard is among the plays; null until it has moved, which is the latest.</summary>
    protected int? Cursor { get; set; }

    /// <summary>The play the keyboard last pointed at, let go when focus leaves; null when it has pointed at none.</summary>
    protected long? Keyed { get; set; }

    /// <summary>The play drawn lit at the last render (pointed at and among the marks); null when none was.</summary>
    protected long? Lit { get; set; }

    /// <summary>A play just pressed, whose row is to be brought into view once this render reaches the browser.</summary>
    private long? _reveal;

    /// <summary>The slider: the graphic's svg.</summary>
    protected ElementReference Slider;

    /// <summary>Set when a step disabled the button pressed: focus goes to the slider once the render reaches the browser.</summary>
    protected bool FocusSliderAfterRender { get; set; }

    private bool _held;

    /// <summary>Each mark's handlers, made once a play rather than three lambdas a play a render.</summary>
    private readonly Dictionary<long, MarkHands> _hands = [];

    /// <summary>A mark's pointer and press handlers.</summary>
    protected sealed record MarkHands(Action Enter, Action Leave, Func<Task> Press);

    /// <summary>Watching back, where it stands (the field's drive, the court's shots).</summary>
    protected Autoplay Autoplay { get; } = new();

    /// <summary>The timer that steps <see cref="Autoplay"/>; cancelled with it, and when the graphic goes.</summary>
    protected AutoplayRunner Runner { get; } = new();

    /// <summary>
    /// How watching back waits on each step: <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.
    /// Not a parameter: a render test hands in its own, so it can step without waiting.
    /// </summary>
    public Func<TimeSpan, CancellationToken, Task> AutoplayWait
    {
        get => Runner.Wait;
        set => Runner.Wait = value;
    }

    /// <summary>The run of watching back under way, finished once it ends; a test awaits it.</summary>
    public Task AutoplayRun => Runner.Run;

    protected GraphicScrubber()
    {
        Runner.Failed = OnAutoplayFailedAsync;
    }

    // ---- What each graphic says about itself ---------------------------------------------------

    /// <summary>How many plays the slider moves over.</summary>
    protected abstract int Steps { get; }

    /// <summary>The sequence of the play at <paramref name="index"/> on the slider.</summary>
    protected abstract long SequenceAt(int index);

    /// <summary>Whether the play at <paramref name="sequence"/> has a mark drawn here, so the pointer at it concerns this graphic.</summary>
    protected abstract bool Shows(long sequence);

    /// <summary>The slider's place among the plays: the keyboard's, else the last.</summary>
    protected virtual int Value => Math.Max(0, Cursor ?? Steps - 1);

    /// <summary>
    /// The window's replay, which runs its lists of plays on this graphic and on the next it puts here;
    /// null where the graphic stands alone and plays back by itself (<see cref="Autoplay"/>).
    /// </summary>
    [Parameter] public ReplayTransport? Transport { get; set; }

    /// <summary>Something asked of <see cref="Transport"/>.</summary>
    [Parameter] public EventCallback<ReplayAsk> OnTransport { get; set; }

    private int? _takeSeen;

    /// <summary>
    /// Whether the window has put a play up to be played out since this was last asked. A graphic built
    /// under a replay takes the play it is built on; one built at rest shows it as it stands.
    /// </summary>
    protected bool TakeRaised()
    {
        if (Transport is not { } transport)
            return false;

        var raised = _takeSeen is { } seen ? seen != transport.Take : transport.Playing;
        _takeSeen = transport.Take;
        return raised;
    }

    /// <summary>A key asked for the play after the last the slider holds: nothing, but for a game watched unspoiled, where the window has it.</summary>
    protected virtual Task PastEndAsync() => Task.CompletedTask;

    /// <summary>The keyboard moved the slider to <paramref name="index"/>; by default its place is all that moves.</summary>
    protected virtual void Slide(int index) => Cursor = index;

    /// <summary>A play is about to be pressed, by the pointer or the keyboard.</summary>
    protected virtual void Pressing(long sequence)
    {
    }

    /// <summary>Whether the slider is drawn, so its keys can be held; the court draws it only once a shot is placed.</summary>
    protected virtual bool SliderDrawn => true;

    /// <summary>Whether the slider keeps its place when focus leaves: while watching back, which stands on a step.</summary>
    protected virtual bool HoldsPlaceOnBlur => Autoplay.Active;

    // ---- Redrawing -----------------------------------------------------------------------------

    public override Task SetParametersAsync(ParameterView parameters)
    {
        Gate.Read(parameters);
        Gate.Begin();
        try
        {
            return base.SetParametersAsync(parameters);
        }
        finally
        {
            Gate.End();
        }
    }

    protected override bool ShouldRender() => Gate.ShouldRender();

    protected override void OnParametersSet()
    {
        Pointed = Pointer ?? _own;
        if (ReferenceEquals(_listening, Pointed))
            return;

        if (_listening is not null)
            _listening.Changed -= OnPointed;
        Pointed.Changed += OnPointed;
        _listening = Pointed;
    }

    /// <summary>The pointer moved: the graphic redraws only when the play pointed at is, or the one it had lit was, among its marks.</summary>
    private void OnPointed() => InvokeAsync(() =>
    {
        var now = Pointed.Sequence is { } s && Shows(s) ? s : (long?)null;
        if (now == Lit)
            return;

        Lit = now;
        StateHasChanged();
    });

    // ---- The keyboard and the pointer ------------------------------------------------------------

    /// <summary>
    /// Where a key moves the slider from <paramref name="current"/> among <paramref name="count"/>
    /// plays: Right and Up to the next, Left and Down to the one before — a slider's arrows, which
    /// rise on Up, not <see cref="Roving"/>'s radiogroup order, where Up is the previous option — and
    /// Home and End to the ends, stopping at each end. Null for any other key, or no plays.
    /// </summary>
    internal static int? SliderStep(int current, int count, string key)
    {
        if (count < 1)
            return null;

        return key switch
        {
            "ArrowRight" or "ArrowUp" => Math.Min(current + 1, count - 1),
            "ArrowLeft" or "ArrowDown" => Math.Max(current - 1, 0),
            "Home" => 0,
            "End" => count - 1,
            _ => null
        };
    }

    protected async Task OnKeyDownAsync(KeyboardEventArgs e)
    {
        var count = Steps;
        if (count == 0 || Roving.IsShortcut(e))
            return;

        var current = Value;
        if (e.Key is "Enter" or " ")
        {
            await PressAsync(SequenceAt(current));
            return;
        }

        if (SliderStep(current, count, e.Key) is not { } next)
            return;

        if (next == current)
        {
            if (e.Key is "ArrowRight" or "ArrowUp")
                await PastEndAsync();
            return;
        }

        Slide(next);
        Keyed = SequenceAt(next);
        Pointed.Point(Keyed);
    }

    /// <summary>The keyboard leaves the slider: the play it pointed at is let go, and its place goes back to the latest unless it is held.</summary>
    protected void OnBlur()
    {
        ReleaseKeyed();
        if (!HoldsPlaceOnBlur)
            Cursor = null;
    }

    /// <summary>Lets go of the play the keyboard pointed at, unless the pointer has moved on from it since.</summary>
    protected void ReleaseKeyed()
    {
        if (Keyed is { } keyed)
            Pointed.Leave(keyed);
        Keyed = null;
    }

    /// <summary>A mark's handlers, made the first time it is drawn. They read the pointer when called, so a new pointer needs none.</summary>
    protected MarkHands Hands(long sequence)
    {
        if (!_hands.TryGetValue(sequence, out var hands))
        {
            hands = new MarkHands(
                () => Pointed.Point(sequence),
                () => Pointed.Leave(sequence),
                () => PressAsync(sequence));
            _hands[sequence] = hands;
        }

        return hands;
    }

    /// <summary>Lets go of every mark's handlers: the plays drawn are another set now.</summary>
    protected void ForgetHands() => _hands.Clear();

    protected async Task PressAsync(long sequence)
    {
        Pressing(sequence);
        _reveal = sequence;
        await OnPlay.InvokeAsync(sequence);
    }

    // ---- The browser ------------------------------------------------------------------------------

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_held && SliderDrawn)
        {
            _held = true;
            await CallAsync(KeysModule, "holdKeys", Slider);
        }

        if (FocusSliderAfterRender)
        {
            FocusSliderAfterRender = false;
            await FocusSliderAsync();
        }

        if (_reveal is not { } sequence)
            return;

        _reveal = null;
        if (string.IsNullOrWhiteSpace(RevealAttribute))
            return;

        var selector = $"[{RevealAttribute}=\"{sequence.ToString(CultureInfo.InvariantCulture)}\"]";
        await CallAsync(DriveChart.RevealModule, "revealNear", Slider, selector, "center");
    }

    /// <summary>Focus to the slider; a page that is not there (prerendering, a circuit gone) is let be.</summary>
    private async Task FocusSliderAsync()
    {
        try
        {
            await Slider.FocusAsync();
        }
        catch (JSDisconnectedException)
        {
            // The circuit went: there is no page.
        }
        catch (InvalidOperationException)
        {
            // Prerendering, or the element went with the component.
        }
        catch (JSException)
        {
            // The element was not there to focus.
        }
        catch (OperationCanceledException)
        {
            // The interop call timed out or was called off.
        }
    }

    /// <summary>One call into a browser module; a nicety either way, so a page that is not there or will not load it is let be.</summary>
    private async Task CallAsync(string path, string function, params object?[] args)
    {
        try
        {
            var module = await JS.InvokeAsync<IJSObjectReference>("import", path);

            // A runtime with no browser behind it (a render test that set nothing up) hands back no module.
            if (module is null)
                return;

            await using (module)
                await module.InvokeVoidAsync(function, args);
        }
        catch (JSDisconnectedException)
        {
            // The circuit went: there is no page.
        }
        catch (InvalidOperationException)
        {
            // Prerendering, or the runtime or the module went with the component.
        }
        catch (JSException)
        {
            // The module would not load (a stale asset after a deploy) or threw.
        }
        catch (OperationCanceledException)
        {
            // The interop call timed out or was called off.
        }
    }

    public void Dispose()
    {
        // Watching back would go on stepping a graphic that is gone.
        Runner.Dispose();
        Autoplay.Stop();

        if (_listening is not null)
            _listening.Changed -= OnPointed;

        // Gone, its keyboard's play would stay pointed, its row lit, with nothing to let it go.
        if (Keyed is { } keyed)
            _listening?.Leave(keyed);

        GC.SuppressFinalize(this);
    }
}
