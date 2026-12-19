using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The play-call wheel beside the play under the field, and the cache its calls are read through:
/// the cursor's call stands in the middle, a wheel's notch turns it a play (and a trackpad's long
/// swipe does not run through the drive), a call pressed moves the cursor there, and a play's words
/// are read once per play, by value, afresh when ESPN corrects it.
/// </summary>
public class PlayWheelTests : DeskTestContext
{
    private static readonly IReadOnlyList<FieldSegment> Drive =
    [
        new(10, "run", "1st & 10 at KC 25 · 4-yard run", "4-yard run"),
        new(11, "pass", "2nd & 6 at KC 29 · Incomplete pass", "Incomplete pass"),
        new(12, "score", "3rd & 6 at KC 29 · Touchdown, 71-yard pass", "Touchdown, 71-yard pass"),
    ];

    private (IRenderedComponent<PlayWheel> Cut, List<string> Heard) Wheel(int value)
    {
        var heard = new List<string>();
        var cut = RenderComponent<PlayWheel>(p => p
            .Add(w => w.Segments, Drive)
            .Add(w => w.Value, value)
            .Add(w => w.OnSeek, EventCallback.Factory.Create<long>(this, s => heard.Add($"seek {s}")))
            .Add(w => w.OnBack, EventCallback.Factory.Create(this, () => heard.Add("back")))
            .Add(w => w.OnNext, EventCallback.Factory.Create(this, () => heard.Add("next"))));
        return (cut, heard);
    }

    [Fact]
    public void The_cursor_s_call_stands_in_the_middle_in_its_kind_s_ink_and_the_strip_is_slid_to_it()
    {
        var (cut, _) = Wheel(2);

        var at = cut.Find(".playwheel__call--at");
        Assert.Equal("Touchdown, 71-yard pass", at.TextContent);
        Assert.Contains("playwheel__call--score", at.ClassName);
        Assert.Equal("--wheel-at: 2", cut.Find(".playwheel__track").GetAttribute("style"));

        // Out of the accessibility tree, and nothing in it takes the focus: "Play n of m" says it there.
        Assert.Equal("true", cut.Find(".playwheel").GetAttribute("aria-hidden"));
        Assert.Empty(cut.FindAll(".playwheel button"));
    }

    [Fact]
    public void A_notch_turns_it_a_play_either_way_and_a_long_swipe_does_not_run_through_the_drive()
    {
        var (cut, heard) = Wheel(1);
        var wheel = cut.Find(".playwheel");

        wheel.TriggerEvent("onwheel", new WheelEventArgs { DeltaY = 20 });
        Assert.Empty(heard);

        wheel.TriggerEvent("onwheel", new WheelEventArgs { DeltaY = 30 });
        Assert.Equal(["next"], heard);

        // Straight after, within the settle, the swipe going on steps nothing more.
        wheel.TriggerEvent("onwheel", new WheelEventArgs { DeltaY = 100 });
        Assert.Equal(["next"], heard);

        Thread.Sleep(PlayWheel.Settle + TimeSpan.FromMilliseconds(40));
        wheel.TriggerEvent("onwheel", new WheelEventArgs { DeltaX = -100 });
        Assert.Equal(["next", "back"], heard);
    }

    [Fact]
    public void A_call_pressed_moves_the_cursor_to_its_play()
    {
        var (cut, heard) = Wheel(0);

        cut.Find("[data-call='12']").Click();

        Assert.Equal(["seek 12"], heard);
    }

    [Fact]
    public void One_play_draws_no_wheel()
    {
        var cut = RenderComponent<PlayWheel>(p => p.Add(w => w.Segments, Drive.Take(1).ToList()));

        Assert.Empty(cut.FindAll(".playwheel"));
    }

    [Fact]
    public void A_play_s_words_are_read_once_by_value_and_afresh_when_the_play_is_corrected()
    {
        var play = FakeGamecastData.Play(901, 901, "J.Cook up the middle to BUF 31 for 4 yards.") with { Type = "Rush", Yardage = 4 };
        var same = play with { };

        var first = PlayHeadline.For(play);
        Assert.Equal("4-yard run", first);
        Assert.Same(first, PlayHeadline.For(same));
        Assert.Same(GamecastTelemetry.PlayWords(play), GamecastTelemetry.PlayWords(same));

        // ESPN corrects the yards: a record that differs, read afresh.
        Assert.Equal("6-yard run", PlayHeadline.For(play with { Text = "J.Cook up the middle to BUF 33 for 6 yards.", Yardage = 6 }));
    }

    [Fact]
    public void Many_circuits_reading_the_same_plays_at_once_agree()
    {
        var plays = Enumerable.Range(0, 200)
            .Select(i => FakeGamecastData.Play(5000 + i, 5000 + i, $"J.Cook up the middle for {i % 9 + 1} yards.") with { Type = "Rush", Yardage = i % 9 + 1 })
            .ToList();

        var read = new string?[8][];
        Parallel.For(0, 8, c => read[c] = plays.Select(PlayHeadline.For).ToArray());

        for (var c = 1; c < 8; c++)
            Assert.Equal(read[0], read[c]);
        Assert.Equal($"{plays[3].Yardage}-yard run", read[0][3]);
    }

    [Fact]
    public void A_bounded_cache_reads_a_key_once_and_starts_again_at_its_capacity()
    {
        var cache = new BoundedCache<int, string>(capacity: 3);
        var reads = 0;
        string Read(int key) { reads++; return $"v{key}"; }

        Assert.Equal("v1", cache.Get(1, Read));
        Assert.Equal("v1", cache.Get(1, Read));
        Assert.Equal(1, reads);

        cache.Get(2, Read);
        cache.Get(3, Read);
        Assert.Equal(3, cache.Count);

        // Full: the next new key starts it again, and what was held is read afresh when asked for.
        cache.Get(4, Read);
        Assert.Equal(1, cache.Count);
        Assert.Equal("v1", cache.Get(1, Read));
        Assert.Equal(5, reads);
    }
}
