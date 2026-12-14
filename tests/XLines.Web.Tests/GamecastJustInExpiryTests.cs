using Bunit;
using Microsoft.Extensions.DependencyInjection;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// "Just in" taken down on the minute it expires (review, 2026-12-11, fault c): the expiry was read
/// only on a render, so a scoreboard play the summary never brought stayed up until the next play
/// arrived — at a break, minutes later. On a clock the test moves by hand.
/// </summary>
public sealed class GamecastJustInExpiryTests : DeskTestContext
{
    /// <summary>A clock a test moves by hand, firing whatever timers fall due.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
                return _now;
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (_gate)
            {
                var timer = new ManualTimer(this, callback, state, dueTime == Timeout.InfiniteTimeSpan ? null : _now + dueTime);
                _timers.Add(timer);
                return timer;
            }
        }

        public void Advance(TimeSpan by)
        {
            List<ManualTimer> due;

            lock (_gate)
            {
                _now += by;
                due = _timers.Where(t => t.Due is { } at && at <= _now).ToList();
                foreach (var timer in due)
                    timer.Due = null;
            }

            foreach (var timer in due)
                timer.Fire();
        }

        private sealed class ManualTimer(ManualTime owner, TimerCallback callback, object? state, DateTimeOffset? due) : ITimer
        {
            public DateTimeOffset? Due { get; set; } = due;

            public void Fire() => callback(state);

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (owner._gate)
                    Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime;
                return true;
            }

            public void Dispose()
            {
                lock (owner._gate)
                    owner._timers.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private readonly ManualTime _time = new();
    private readonly FakeGamecastData _data = new();

    public GamecastJustInExpiryTests()
    {
        Services.AddSingleton<TimeProvider>(_time);
        Services.AddSingleton<IGamecastData>(_data);
        Services.AddSingleton<IGameWindowData>(new FakeGameWindowData());

        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
        var clock = JSInterop.SetupModule("./js/gameclock.js");
        clock.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void Just_in_is_taken_down_when_it_expires_without_a_play_arriving()
    {
        for (var s = 1; s <= 3; s++)
            _data.Plays.Add(FakeGamecastData.Play(s, null, $"Play {s}"));
        _data.Header = FakeGamecastData.Live() with { LastPlay = "J.Hurts pass short left intended for A.Brown INTERCEPTED by K.Joseph at WSH 40." };

        var cut = RenderComponent<GamecastPanelLiveTests.Bench>(p => p.Add(g => g.GameId, BoardRows.GameId));
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".gc__ticker-justin")));

        // A moment short of the expiry: still just in.
        _time.Advance(GamecastJustIn.ExpireAfter - TimeSpan.FromSeconds(1));
        Assert.Single(cut.FindAll(".gc__ticker-justin"));

        // The minute passes and nothing else moves: no play, no notice. The window draws itself again.
        _time.Advance(TimeSpan.FromSeconds(2));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".gc__ticker-justin")), TimeSpan.FromSeconds(5));
        Assert.Equal("1003", cut.Find(".gc__ticker-lead").GetAttribute("data-play"));
    }
}
