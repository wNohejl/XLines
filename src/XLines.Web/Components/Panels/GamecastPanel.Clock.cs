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

/// <summary>The title's clock: the readings held, the browser's ticking clock, and the window's disposal of it.</summary>
public partial class GamecastPanel
{
    /// <summary>One clock reading: the period, the seconds left in it, and when the feed read them.</summary>
    public sealed record ClockReading(int? Period, int Seconds, DateTimeOffset At)
    {
        public static ClockReading? Of(Game game)
            => game.ClockSeconds is { } seconds && game.LiveUpdatedAt is { } at ? new(game.Period, seconds, at) : null;
    }

    // The last two readings, for whether the clock is running (see ClockRun).
    private ClockReading? _reading;
    private ClockReading? _previousReading;

    private ElementReference _clockEl;
    private bool _clockStarted;
    private Task<IJSObjectReference>? _import;
    private bool _disposing;

    /// <summary>Whether the title is drawing the clock tag this render, so there is an element to hand the browser.</summary>
    private bool ClockShown => _game is not null && GamecastText.ClockParts(_game).Clock is not null;

    /// <summary>
    /// Hands the browser the clock after a render that drew a new reading (gameclock.js, once per
    /// <see cref="ClockKey"/>), and never in prerender —
    /// there is no browser to hand it to. Whether it runs, from where and for how long is
    /// <see cref="ClockRun"/>'s.
    ///
    /// <para>
    /// The import is held as a task: a window closed while it is in flight disposes the module
    /// when it arrives (<see cref="DisposeAsync"/>) rather than leaking it.
    /// </para>
    ///
    /// <para>
    /// Nothing the browser says here escapes: an exception out of this method ends the whole
    /// desk circuit, and a clock that does not tick is the lesser loss. An import that failed is
    /// let go so a later render may ask once more (<see cref="ClockImportAttempts"/>), and after
    /// that the clock is given up quietly; the tag still shows the server's reading.
    /// </para>
    /// </summary>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!RendererInfo.IsInteractive || _disposing || _game is null)
            return;

        _viewDrawn = GamecastSports.Covers(_header?.SportKey) && ViewDrawn(_game.Status == GameStatus.Live);

        await HandClockAsync();

        // The live tag's count rides the module the clock imported; it starts none of its own.
        if (!_disposing)
            await HandFreshAsync(FreshAt, _freshCounting);

        if (!_disposing)
            await RevealWagerAsync();

        if (!_disposing)
            await WatchKeysAsync();
    }

    /// <summary>Whether this render drew the live tag's "updated Ns ago" for the browser to count up.</summary>
    private bool _freshCounting;

    private async Task HandClockAsync()
    {
        if (!ClockShown || _game is null)
            return;

        var game = _game;
        var previous = _previousReading;
        var element = _clockEl;

        // Handed once per reading: a render that changes nothing about the clock — a play
        // appended, a drive opened — leaves the browser counting from the reading it has. The same
        // reading drawn again draws the same text, which the renderer leaves alone, so the tick
        // the browser wrote stays.
        var reading = new ClockKey(game.Status, game.StatusDetail, game.Period, game.ClockSeconds, game.DisplayClock,
            game.LiveUpdatedAt, previous?.At, element.Id);
        if (reading == _clockHanded)
            return;

        if (Module() is not { } import)
            return;

        try
        {
            var module = await import;

            if (_disposing)
                return;

            var (seconds, running, limit) = ClockRun(game, previous, Now);
            await module.InvokeVoidAsync("startClock", element, seconds, running, limit);
            _clockStarted = true;
            _clockHanded = reading;
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException
                                       or TaskCanceledException or ObjectDisposedException)
        {
            ForgetFailedImport();
            Log.LogDebug(ex, "Gamecast {GameId}: the browser clock did not start; the tag shows the server's reading", GameId);
        }
    }

    /// <summary>
    /// The window's one import of gameclock.js, shared by the clock and the freshness count: asked
    /// by whichever needs it first, at most <see cref="ClockImportAttempts"/> times. Null once those
    /// are spent.
    /// </summary>
    private Task<IJSObjectReference>? Module()
    {
        if (_import is null)
        {
            if (_clockImports >= ClockImportAttempts)
                return null;

            _clockImports++;
            _import = JS.InvokeAsync<IJSObjectReference>("import", "./js/gameclock.js").AsTask();
        }

        return _import;
    }

    /// <summary>A faulted import cached would fail every render after; let it go so one more may try.</summary>
    private void ForgetFailedImport()
    {
        if (_import is { IsCompleted: true, IsCompletedSuccessfully: false })
            _import = null;
    }

    /// <summary>Everything the browser's clock is started from: a new value of any is a new reading to hand it.</summary>
    private readonly record struct ClockKey(
        GameStatus Status, string? Detail, int? Period, int? Seconds, string? Display,
        DateTimeOffset? At, DateTimeOffset? PreviousAt, string? Element);

    /// <summary>The reading last handed to the browser; null until one has been, and kept only when it took.</summary>
    private ClockKey? _clockHanded;

    /// <summary>Imports of gameclock.js a window asks for before it gives the ticking clock up.</summary>
    private const int ClockImportAttempts = 2;

    private int _clockImports;

    /// <summary>
    /// What the browser's clock starts from, whether it runs, and for how many seconds at most.
    ///
    /// <para>
    /// ESPN does not say whether the clock is running, so the last two readings are asked: it
    /// runs only when the seconds dropped between them by about the wall-clock time between
    /// them (within <see cref="ClockTolerance"/>), in one period. A reading that repeats the
    /// last one's seconds is a stopped clock; one reading alone says nothing. A live game, a
    /// period not over, and a reading under <see cref="ClockRunsFor"/> old, besides.
    /// </para>
    ///
    /// <para>
    /// It starts from the reading less its age and may run for what is left of
    /// <see cref="ClockRunsFor"/>, never past 0:00. So the title's tag may run ahead of the rail
    /// chip — which reports the server's reading, as every pulse does — by at most that bound,
    /// and the next reading puts the two back together. That disagreement is accepted: the chip
    /// is a status line, redrawn on each notice, and cannot tick.
    /// </para>
    /// </summary>
    public static (int Seconds, bool Running, int Limit) ClockRun(Game game, ClockReading? previous, DateTimeOffset now)
    {
        var seconds = game.ClockSeconds ?? 0;
        var stopped = (seconds, false, 0);

        if (game.Status != GameStatus.Live || seconds <= 0 || GamecastText.IsBreak(game) || game.LiveUpdatedAt is not { } at)
            return stopped;

        if (previous is null || previous.Period != game.Period || previous.At >= at)
            return stopped;

        var drop = previous.Seconds - seconds;
        var between = (at - previous.At).TotalSeconds;
        if (drop <= 0 || Math.Abs(drop - between) > ClockTolerance.TotalSeconds)
            return stopped;

        var age = now - at;
        if (age < TimeSpan.Zero)
            age = TimeSpan.Zero;

        if (age >= ClockRunsFor)
            return stopped;

        var left = Math.Max(0, seconds - (int)age.TotalSeconds);
        if (left == 0)
            return (0, false, 0);

        return (left, true, Math.Min((int)(ClockRunsFor - age).TotalSeconds, left));
    }

    public async ValueTask DisposeAsync()
    {
        _disposing = true;
        Dispose();
        await ReleaseKeysAsync();
        _self?.Dispose();

        if (_import is not { } import)
            return;

        // Still in flight: dispose the module when it arrives, without holding the window's
        // disposal open on the browser.
        if (!import.IsCompleted)
        {
            _ = ReleaseAsync(import, stop: false);
            return;
        }

        await ReleaseAsync(import, _clockStarted);
    }

    private async Task ReleaseAsync(Task<IJSObjectReference> import, bool stop)
    {
        try
        {
            var module = await import;
            if (stop)
                await module.InvokeVoidAsync("stopClock", _clockEl);
            await module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
        }
        catch (TaskCanceledException)
        {
        }
        catch (JSException)
        {
            // The import itself failed: there is no module to release.
        }
    }
}
