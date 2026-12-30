using Bunit;
using Microsoft.AspNetCore.Components.Web;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The five Gamecast graphics handed a <c>Version</c> (RenderGate): a render of the window that
/// hands in the same stamp and the same values does not redraw a graphic; a stamp moved redraws it
/// once; a value changed redraws it; and what a graphic asks for itself (the pointer, a key) still
/// draws. Every set hands in every parameter, as a window's render does.
/// </summary>
public class GraphicVersionTests : DeskTestContext
{
    private readonly PlayPointer _pointer = new();

    private static GamecastPlay Run(long sequence, int start, int end)
        => FakeGamecastData.Play(sequence, 1, "play") with
        {
            Type = "Rush",
            Start = new GamecastSituation(1, 10, start, null, null, null, FakeGamecastData.AwayId),
            End = new GamecastSituation(2, 10, end, null, null, null, FakeGamecastData.AwayId),
        };

    private static readonly List<GamecastPlay> Drive = [Run(1, 75, 71), Run(2, 71, 66)];

    private static readonly List<GamecastPlay> Hoop =
    [
        Hoops.Shot(1, Hoops.Away, made: true, 11, 14, clock: "11:00", away: 2),
        Hoops.Shot(2, Hoops.Home, made: true, 25, 26, clock: "10:00", home: 2, away: 2),
    ];

    private void Field(ComponentParameterCollectionBuilder<FieldGraphic> p, long version, int yardLine = 66)
        => p.Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
            .Add(s => s.Label, "Field").Add(s => s.HomeBall, false).Add(s => s.YardLine, yardLine).Add(s => s.Distance, 10)
            .Add(s => s.DriveStartYardLine, 75).Add(s => s.DrivePlays, new List<GamecastPlay>(Drive))
            .Add(s => s.Pointer, _pointer).Add(s => s.Version, version);

    private void Court(ComponentParameterCollectionBuilder<CourtGraphic> p, long version, bool live = false)
        => p.Add(c => c.Plays, new List<GamecastPlay>(Hoop)).Add(c => c.HomeTeamId, Hoops.Home).Add(c => c.AwayTeamId, Hoops.Away)
            .Add(c => c.HomeAbbrev, "WSH").Add(c => c.AwayAbbrev, "PHI")
            .Add(c => c.Live, live).Add(c => c.Pointer, _pointer).Add(c => c.Version, version);

    private void Flow(ComponentParameterCollectionBuilder<GameFlow> p, long version, bool final = true)
        => p.Add(g => g.Plays, new List<GamecastPlay>(Hoop)).Add(g => g.HomeAbbrev, "WSH").Add(g => g.AwayAbbrev, "PHI")
            .Add(g => g.Final, final).Add(g => g.Pointer, _pointer).Add(g => g.Version, version);

    private void Log(ComponentParameterCollectionBuilder<PlayLog> p, long version, long? chosen = null)
        => p.Add(l => l.Plays, new List<GamecastPlay>(Drive)).Add(l => l.Sport, "nfl").Add(l => l.Chosen, chosen)
            .Add(l => l.Pointer, _pointer).Add(l => l.Version, version);

    private static void Drives(ComponentParameterCollectionBuilder<DriveChart> p, long version, int? selected = null)
        => p.Add(s => s.Drives, new List<GamecastDrive> { FakeGamecastData.Drive(1, 1, 2, current: false, "Punt") })
            .Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
            .Add(s => s.Selected, selected).Add(s => s.OnSelect, (int _) => { }).Add(s => s.Version, version);

    [Fact]
    public async Task The_field_redraws_for_a_new_stamp_or_value_and_for_itself_only()
    {
        var cut = RenderComponent<FieldGraphic>(p => Field(p, 1));
        var renders = cut.RenderCount;

        cut.SetParametersAndRender(p => Field(p, 1));
        Assert.Equal(renders, cut.RenderCount);

        cut.SetParametersAndRender(p => Field(p, 2));
        Assert.Equal(renders + 1, cut.RenderCount);

        cut.SetParametersAndRender(p => Field(p, 2, yardLine: 60));
        Assert.Equal(renders + 2, cut.RenderCount);

        await cut.InvokeAsync(() => _pointer.Point(1));
        Assert.Equal(renders + 3, cut.RenderCount);
    }

    [Fact]
    public async Task The_court_redraws_for_a_new_stamp_or_value_and_for_itself_only()
    {
        var cut = RenderComponent<CourtGraphic>(p => Court(p, 1));
        var renders = cut.RenderCount;

        cut.SetParametersAndRender(p => Court(p, 1));
        Assert.Equal(renders, cut.RenderCount);

        cut.SetParametersAndRender(p => Court(p, 2));
        Assert.Equal(renders + 1, cut.RenderCount);

        cut.SetParametersAndRender(p => Court(p, 2, live: true));
        Assert.Equal(renders + 2, cut.RenderCount);

        await cut.Find("svg").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowLeft" });
        Assert.Equal(renders + 3, cut.RenderCount);
        Assert.Equal("1", cut.Find("svg").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public async Task The_game_flow_redraws_for_a_new_stamp_or_value_and_for_itself_only()
    {
        var cut = RenderComponent<GameFlow>(p => Flow(p, 1));
        var renders = cut.RenderCount;

        cut.SetParametersAndRender(p => Flow(p, 1));
        Assert.Equal(renders, cut.RenderCount);

        cut.SetParametersAndRender(p => Flow(p, 2));
        Assert.Equal(renders + 1, cut.RenderCount);

        cut.SetParametersAndRender(p => Flow(p, 2, final: false));
        Assert.Equal(renders + 2, cut.RenderCount);

        await cut.InvokeAsync(() => _pointer.Point(1));
        Assert.Equal(renders + 3, cut.RenderCount);
    }

    [Fact]
    public async Task The_log_redraws_for_a_new_stamp_or_value_and_for_itself_only()
    {
        var cut = RenderComponent<PlayLog>(p => Log(p, 1));
        var renders = cut.RenderCount;

        cut.SetParametersAndRender(p => Log(p, 1));
        Assert.Equal(renders, cut.RenderCount);

        cut.SetParametersAndRender(p => Log(p, 2));
        Assert.Equal(renders + 1, cut.RenderCount);

        cut.SetParametersAndRender(p => Log(p, 2, chosen: 2));
        Assert.Equal(renders + 2, cut.RenderCount);

        await cut.InvokeAsync(() => _pointer.Point(1));
        Assert.Equal(renders + 3, cut.RenderCount);
    }

    [Fact]
    public void The_drive_chart_redraws_for_a_new_stamp_or_value_only()
    {
        var cut = RenderComponent<DriveChart>(p => Drives(p, 1));
        var renders = cut.RenderCount;

        cut.SetParametersAndRender(p => Drives(p, 1));
        Assert.Equal(renders, cut.RenderCount);

        cut.SetParametersAndRender(p => Drives(p, 2));
        Assert.Equal(renders + 1, cut.RenderCount);

        cut.SetParametersAndRender(p => Drives(p, 2, selected: 1));
        Assert.Equal(renders + 2, cut.RenderCount);
    }

    /// <summary>With no stamp, every render of the window redraws the graphic, as before.</summary>
    [Fact]
    public void Without_a_stamp_every_set_redraws()
    {
        void Unstamped(ComponentParameterCollectionBuilder<GameFlow> p)
            => p.Add(g => g.Plays, new List<GamecastPlay>(Hoop)).Add(g => g.HomeAbbrev, "WSH").Add(g => g.AwayAbbrev, "PHI");

        var cut = RenderComponent<GameFlow>(Unstamped);
        var renders = cut.RenderCount;

        cut.SetParametersAndRender(Unstamped);
        Assert.Equal(renders + 1, cut.RenderCount);
    }

    /// <summary>A gate read with the same stamp keeps the data; a value changed is a change but not new data.</summary>
    [Fact]
    public void The_gate_tells_new_data_from_a_changed_value()
    {
        var gate = new RenderGate();
        Microsoft.AspNetCore.Components.ParameterView Set(long? version, string label)
            => Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Version"] = version,
                ["Label"] = label,
                ["Plays"] = new List<int>(),
                ["OnPlay"] = (Action)(() => { }),
            });

        gate.Read(Set(1, "a"));
        Assert.True(gate.DataChanged);

        gate.Read(Set(1, "a"));
        Assert.False(gate.Changed);

        gate.Read(Set(1, "b"));
        Assert.True(gate.Changed);
        Assert.False(gate.DataChanged);

        gate.Read(Set(2, "b"));
        Assert.True(gate.DataChanged);

        gate.Read(Set(null, "b"));
        Assert.True(gate.DataChanged);

        // Outside a set of parameters, a render is always the graphic's own.
        Assert.True(gate.ShouldRender());
    }
}
