using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace XLines.Desk.Windowing;

/// <summary>
/// Shared plumbing for a windowed panel.
///
/// A panel is an ordinary component — it does not know how it is displayed. Its only
/// coupling to the window system is the cascaded id, which lets it push its own state
/// onto its title bar and rail chip. That inversion is what makes "any sub-page can be
/// a window" true: panels are hostable anywhere, and the chrome reads from them.
///
/// <para>
/// A panel that names the data it draws from (<see cref="Watches"/>) is refreshed when that data
/// changes, whichever process wrote it: <see cref="DeskSignals"/> carries the host's change
/// notices, and the panel reloads through <see cref="RefreshAsync(IReadOnlySet{string})"/>. That is what makes a
/// minimised window's pulse mean something — before it, every window showed the data as of the
/// last click.
/// </para>
/// </summary>
public abstract class DeskPanelBase : ComponentBase, IDisposable
{
    /// <summary>
    /// How long a panel waits after a change before reloading. An import or a live poll writes
    /// in bursts; one reload per burst is the point, and a second's lag is invisible. Virtual so
    /// a test bench can settle at once.
    /// </summary>
    protected virtual TimeSpan RefreshSettle => TimeSpan.FromSeconds(1);

    private readonly object _gate = new();
    private bool _subscribed;
    private bool _refreshQueued;
    private bool _disposed;

    // What the queued refresh will be told it heard; null once a tokenless request has asked for
    // everything, until that refresh runs.
    private HashSet<string>? _heard = [];

    [CascadingParameter(Name = "WindowId")]
    protected string? WindowId { get; set; }

    /// <summary>
    /// The window a floating follow-up dialog sits over, when this panel is hosted in one
    /// (FollowUpLayer). The dialog has no window of its own, so <see cref="WindowId"/> is null
    /// there and status goes nowhere; unsaved input still goes to the host, because closing the
    /// host takes the dialog — and what was typed in it — with it.
    /// </summary>
    [CascadingParameter(Name = "HostWindowId")]
    protected string? HostWindowId { get; set; }

    /// <summary>The host this panel last marked as holding its unsaved input, cleared on disposal.</summary>
    private string? _markedHost;

    /// <summary>Whether this panel last marked its own window as holding unsaved input, cleared on disposal.</summary>
    private bool _markedOwn;

    [Inject] protected WindowManager Manager { get; set; } = default!;

    [Inject] private DeskSignals Signals { get; set; } = default!;

    [Inject] private ILoggerFactory Loggers { get; set; } = default!;

    private ILogger? _log;

    // The last load, kept so Try again repeats exactly what failed — filters and all — rather
    // than each panel remembering which of its loads it was in.
    private Func<Task>? _lastWork;
    private Func<PulseState>? _lastSettle;
    private Func<string?>? _lastStatus;
    private int _generation;

    /// <summary>The panel's own log, named after the panel, for what the operator is not shown.</summary>
    protected ILogger Log => _log ??= Loggers.CreateLogger(GetType());

    /// <summary>
    /// What the panel holds, as the subject of a sentence — "The list", "The runs". The failure
    /// line is built from it, so it names what did not arrive rather than reporting an absence.
    /// </summary>
    protected virtual string LoadSubject => "This window";

    /// <summary>
    /// The sentence the panel shows when its last load failed, or null. Never the exception's
    /// own text: that is written for whoever reads the log, and it goes there.
    /// </summary>
    protected string? LoadError { get; private set; }

    /// <summary>The last load failed. The panel shows <see cref="LoadError"/> and a retry.</summary>
    protected bool Failed => LoadError is not null;

    /// <summary>
    /// A load has completed at least once. Before it the panel holds its shape with placeholders:
    /// an empty result means "nothing here" only once there has been a result.
    /// </summary>
    protected bool Loaded { get; private set; }

    /// <summary>
    /// The topics this panel draws from, as published to <see cref="DeskSignals"/>. Empty: never
    /// refreshed. A topic watched here hears its bare notice (<c>orders</c>) and every addressed
    /// one (<c>orders:4123</c>), unless <see cref="WatchesIds"/> narrows it.
    /// </summary>
    protected virtual IReadOnlySet<string> Watches { get; } = new HashSet<string>();

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> NoIds =
        new Dictionary<string, IReadOnlySet<string>>();

    /// <summary>
    /// For a topic in <see cref="Watches"/>, the ids this panel is about — the one order an
    /// order's window shows. A topic named here hears its bare notice and its own ids only, so a
    /// change to some other order does not reload the window; a topic not named here hears all of its ids. Empty
    /// by default: every panel hears everything under the topics it watches.
    ///
    /// <para>
    /// Read each time a notice arrives, on the publisher's thread rather than the renderer, so a
    /// panel can follow whichever thing it is showing now; it should return a value it has
    /// already built rather than work one out.
    /// </para>
    /// </summary>
    protected virtual IReadOnlyDictionary<string, IReadOnlySet<string>> WatchesIds => NoIds;

    /// <summary>
    /// Reloads the panel's data after a change it watches, or one it asked for with
    /// <see cref="RequestRefresh"/>. The re-render is done for it.
    /// </summary>
    protected virtual Task RefreshAsync() => Task.CompletedTask;

    /// <summary>
    /// Reloads after the settle, told which of the tokens it watches arrived during it —
    /// <c>{ "orders:4123" }</c>, <c>{ "prices", "orders" }</c> — so a panel can reload only the
    /// part a change touched. Empty when the panel asked for the refresh itself with
    /// <see cref="RequestRefresh"/>: it did not say what changed, so take it as everything.
    /// The default ignores what was heard and calls <see cref="RefreshAsync()"/>.
    /// </summary>
    protected virtual Task RefreshAsync(IReadOnlySet<string> heard) => RefreshAsync();

    /// <summary>For a panel with its own subscriptions to release. Called once, on disposal.</summary>
    protected virtual void OnDispose()
    {
    }

    public override Task SetParametersAsync(ParameterView parameters)
    {
        // Here rather than in OnInitialized, which every panel overrides and would have to
        // remember to pass on.
        if (!_subscribed && Watches.Count > 0)
        {
            Signals.Changed += OnSignal;
            _subscribed = true;
        }

        if (!_hearsRefresh)
        {
            Manager.RefreshRequested += OnRefreshRequested;
            _hearsRefresh = true;
        }

        return base.SetParametersAsync(parameters);
    }

    private bool _hearsRefresh;

    // The Refresh key on the window's bar. Every window hears every request; only the one named
    // reloads, and a panel hosted outside a window (no id) never does.
    private void OnRefreshRequested(string id)
    {
        if (_disposed || WindowId is null || id != WindowId)
            return;

        _ = InvokeAsync(async () =>
        {
            if (_disposed)
                return;

            try
            {
                await RefreshNowAsync();
                StateHasChanged();
            }
            catch (Exception ex) when (!_disposed)
            {
                // As a refresh nobody asked for: the circuit stays up and the pulse says it failed.
                Log.LogError(ex, "{Panel} did not refresh", GetType().Name);
                Report(PulseState.Warn, "refresh failed");
            }
        });
    }

    /// <summary>
    /// Reloads the panel because its window's Refresh key was pressed. A panel that watches
    /// topics reloads as it does when one changes, told everything changed; one that does not
    /// repeats its last load, filters and all. Override for a panel that loads some other way.
    /// </summary>
    protected virtual Task RefreshNowAsync()
        => Watches.Count > 0 ? RefreshAsync(new HashSet<string>()) : RetryAsync();

    private void OnSignal(IReadOnlySet<string> tokens)
    {
        var watches = Watches;
        var ids = WatchesIds;
        List<string>? heard = null;

        foreach (var token in tokens)
        {
            if (Hears(token, watches, ids))
                (heard ??= []).Add(token);
        }

        if (heard is not null)
            Queue(heard);
    }

    /// <summary>
    /// A bare topic reaches every panel watching it; <c>topic:id</c> reaches those that watch the
    /// topic without naming ids, and those that name this one.
    /// </summary>
    private static bool Hears(
        string token, IReadOnlySet<string> watches, IReadOnlyDictionary<string, IReadOnlySet<string>> ids)
    {
        if (watches.Contains(token))
            return true;

        var at = token.IndexOf(DeskSignals.AddressSeparator);
        if (at <= 0)
            return false;

        var topic = token[..at];
        if (!watches.Contains(topic))
            return false;

        return !ids.TryGetValue(topic, out var mine) || mine.Contains(token[(at + 1)..]);
    }

    /// <summary>
    /// Asks for a <see cref="RefreshAsync(IReadOnlySet{string})"/> after the settle, as a database
    /// change notice does. For a panel that hears of changes some other way — a service's own
    /// event — and would otherwise reload once per notice in a burst. Safe from any thread:
    /// requests inside the settle fold into the one reload already queued, and the reload runs on
    /// the renderer. It does not say what changed, so the refresh it joins is told nothing was
    /// heard — everything.
    /// </summary>
    protected void RequestRefresh() => Queue(null);

    private void Queue(IEnumerable<string>? tokens)
    {
        if (_disposed)
            return;

        lock (_gate)
        {
            if (tokens is null)
                _heard = null;
            else
                _heard?.UnionWith(tokens);

            if (_refreshQueued)
                return;

            _refreshQueued = true;
        }

        _ = RefreshSoonAsync();
    }

    private async Task RefreshSoonAsync()
    {
        await Task.Delay(RefreshSettle);

        IReadOnlySet<string> heard;

        lock (_gate)
        {
            _refreshQueued = false;
            heard = _heard ?? new HashSet<string>();
            _heard = [];
        }

        if (_disposed)
            return;

        try
        {
            await InvokeAsync(async () =>
            {
                if (_disposed)
                    return;

                await RefreshAsync(heard);
                StateHasChanged();
            });
        }
        catch (Exception ex) when (!_disposed)
        {
            Log.LogError(ex, "{Panel} did not refresh", GetType().Name);

            // A refresh nobody asked for must not take the circuit down; the pulse says it
            // failed, and the next change or a click tries again.
            Report(PulseState.Warn, "refresh failed");
        }
        catch (Exception)
        {
            // Disposed while the reload was in flight: nothing left to show it on.
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        if (_subscribed)
            Signals.Changed -= OnSignal;

        if (_hearsRefresh)
            Manager.RefreshRequested -= OnRefreshRequested;

        // A dialog closed with its input still unsaved takes the input with it; the host it
        // marked has nothing left to protect.
        if (_markedHost is not null)
            Manager.SetUnsaved(_markedHost, false);

        // So does a window's own panel: a panel gone — its window's body torn down by a fault or
        // its host — took the input with it, and a flag left behind would guard nothing while
        // making every close of the window ask about input that is not there.
        if (_markedOwn && WindowId is not null)
            Manager.SetUnsaved(WindowId, false);

        OnDispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Reports this panel's state to its chrome. No-op when hosted outside a window.</summary>
    protected void Report(PulseState state, string? status = null)
    {
        if (WindowId is not null)
            Manager.SetPulse(WindowId, state, status);
    }

    /// <summary>
    /// Says whether the panel holds input that has not been saved, and what to call it —
    /// "this draft". While it does, its window's close key (or its tab's) asks before discarding
    /// it, and so do Close all and a workspace. Call it as the input changes, and with false once it is
    /// saved or cleared. In a follow-up dialog it marks the window the dialog sits over
    /// (<see cref="HostWindowId"/>). No-op when hosted outside any window.
    /// </summary>
    protected void MarkUnsaved(bool dirty, string? label = null)
    {
        if (WindowId is not null)
        {
            Manager.SetUnsaved(WindowId, dirty, label);
            _markedOwn = dirty;
        }
        else if (HostWindowId is not null)
        {
            Manager.SetUnsaved(HostWindowId, dirty, label);
            _markedHost = dirty ? HostWindowId : null;
        }
    }

    /// <summary>
    /// Runs a load with the pulse showing activity, then settles it on the outcome.
    /// Wrapping it here means every panel reports progress the same way rather than each
    /// remembering to.
    ///
    /// <para>
    /// A failure is caught, logged and kept: the pulse goes Critical, <see cref="LoadError"/>
    /// holds a sentence for the operator, and <see cref="RetryAsync"/> repeats the load. It is
    /// not rethrown, because an exception escaping a lifecycle method ends the circuit — the
    /// whole desk, not this window. So this is for reads only: a write whose caller must know it
    /// failed handles its own failure.
    /// </para>
    /// </summary>
    protected async Task WithActivityAsync(Func<Task> work, Func<PulseState> settle, Func<string?>? status = null)
    {
        _lastWork = work;
        _lastSettle = settle;
        _lastStatus = status;

        // Loads overlap — a filter changed while a refresh was in flight — and the one that
        // finishes last is not always the one asked for last. Only the latest started may say
        // how the panel stands; an older one that lands after it is logged and ignored.
        var generation = Interlocked.Increment(ref _generation);

        Report(PulseState.Active);

        try
        {
            await work();

            if (generation != Volatile.Read(ref _generation))
                return;

            LoadError = null;
            Loaded = true;
            Report(settle(), status?.Invoke());
        }
        catch (Exception ex)
        {
            Log.LogError(ex, "{Panel} did not load", GetType().Name);

            if (generation != Volatile.Read(ref _generation))
                return;

            LoadError = $"{LoadSubject} did not load.";
            Report(PulseState.Critical, "load failed");
        }
    }

    /// <summary>
    /// Repeats the last load. The failure line clears first, so what shows while it runs is the
    /// placeholders, or the rows already held, rather than the sentence about the last attempt.
    /// </summary>
    protected Task RetryAsync()
    {
        if (_lastWork is null || _lastSettle is null)
            return Task.CompletedTask;

        LoadError = null;
        return WithActivityAsync(_lastWork, _lastSettle, _lastStatus);
    }
}
