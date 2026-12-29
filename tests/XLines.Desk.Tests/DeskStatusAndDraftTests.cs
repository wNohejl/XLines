using Bunit;
using Microsoft.Extensions.DependencyInjection;
using XLines.Desk.Tests.Support;
using XLines.Desk.Windowing;

namespace XLines.Desk.Tests;

/// <summary>
/// The application's reading on the footer (<see cref="IDeskStatus"/>), a tab's title among
/// others, and a panel's draft carried by the layout without redrawing the desk.
/// </summary>
public class DeskStatusAndDraftTests : SampleDeskTestContext
{
    private sealed class Status(Func<DeskStatusReading?> read) : IDeskStatus
    {
        public Task<DeskStatusReading?> ReadAsync(CancellationToken ct = default) => Task.FromResult(read());
    }

    private WindowManager Manager => Services.GetRequiredService<WindowManager>();

    [Fact]
    public void The_footer_shows_what_the_application_says()
    {
        Services.AddSingleton<IDeskStatus>(new Status(() => new("Last sync Dec 9", "19 days ago", Attention: true)));

        var stat = RenderComponent<DeskFooter>().Find(".ftr__stat--attention");

        Assert.Equal("Last sync Dec 9", stat.TextContent);
        Assert.Equal("19 days ago", stat.GetAttribute("title"));
    }

    [Fact]
    public void A_source_that_fails_or_has_nothing_to_say_leaves_the_footer_standing()
    {
        Services.AddSingleton<IDeskStatus>(new Status(() => null));
        Services.AddSingleton<IDeskStatus>(new Status(() => throw new InvalidOperationException()));

        Assert.Equal(4, RenderComponent<DeskFooter>().FindAll(".ftr__stat").Count);
    }

    [Theory]
    [InlineData(null, "Notes")]
    [InlineData("Acme", "Notes · Acme")]
    [InlineData("Notes · Acme", "Notes · Acme")]
    [InlineData("Edit note · Acme", "Edit note · Acme")]
    [InlineData("Notes", "Notes")]
    public void Among_tabs_a_window_leads_with_its_kind(string? title, string expected)
    {
        var window = Manager.Open(SampleCatalog.Find(SampleCatalog.Notes), titleOverride: title);

        Assert.Equal(expected, window.TabTitle);
    }

    [Fact]
    public void A_draft_is_saved_with_the_layout_and_redraws_nothing()
    {
        var window = Manager.Open(SampleCatalog.Find(SampleCatalog.Notes));
        var (changed, kept) = (0, 0);
        Manager.Changed += () => changed++;
        Manager.DraftKept += () => kept++;

        Manager.KeepDraft(window.Id, "half a note");
        Manager.KeepDraft(window.Id, "half a note");

        Assert.Equal((0, 1), (changed, kept));

        var layout = DeskLayout.Parse(Manager.Capture().Serialise())!;
        Manager.CloseAll();
        Manager.Restore(layout);

        Assert.Equal("half a note", Manager.Windows.Single().Draft);
    }
}
