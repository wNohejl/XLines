using Bunit;
using XLines.Desk.Primitives;
using Microsoft.AspNetCore.Components;

namespace XLines.Desk.Tests;

/// <summary>
/// The two pages a host shows when the desk cannot: a request that failed, and an address that
/// opens nothing. Each says what happened in a heading and a sentence, and offers the one way
/// back — the desk's home, loaded fresh.
/// </summary>
public class DeskErrorPageTests : DeskTestContext
{
    [Fact]
    public void Error_page_says_what_happened_and_offers_the_way_back()
    {
        var cut = RenderComponent<DeskErrorPage>();

        Assert.Equal("Something went wrong", cut.Find("main.deskpage h1.deskpage__title").TextContent.Trim());

        var empty = cut.Find(".deskpage .empty.empty--error");
        Assert.Contains("The desk could not finish that request. Going back to it usually works.", empty.TextContent);
        Assert.Equal("Back to the desk", empty.QuerySelector(".empty__action a")!.TextContent.Trim());
    }

    [Fact]
    public void The_reference_shows_only_when_known()
    {
        var without = RenderComponent<DeskErrorPage>();
        Assert.Empty(without.FindAll(".deskpage__ref"));

        var with = RenderComponent<DeskErrorPage>(p => p.Add(x => x.RequestId, "00-abc-01"));
        var reference = with.Find(".deskpage__ref");
        Assert.Contains("Reference", reference.TextContent);
        Assert.Equal("00-abc-01", reference.QuerySelector("code")!.TextContent);
    }

    [Fact]
    public void Not_found_names_no_such_address()
    {
        var cut = RenderComponent<DeskNotFound>();

        Assert.Equal("Nothing here", cut.Find("main.deskpage h1.deskpage__title").TextContent.Trim());

        var empty = cut.Find(".deskpage .empty.empty--filtered");
        Assert.Contains("That address does not open anything on this desk.", empty.TextContent);
        Assert.Equal("Back to the desk", empty.QuerySelector(".empty__action a")!.TextContent.Trim());
    }

    [Fact]
    public void The_way_back_is_a_link_the_browser_follows_without_the_circuit()
    {
        foreach (var back in new[]
        {
            RenderComponent<DeskErrorPage>().Find(".empty__action a"),
            RenderComponent<DeskNotFound>().Find(".empty__action a")
        })
        {
            Assert.Equal("/", back.GetAttribute("href"));
            Assert.Contains("desk-btn--tinted", back.ClassList);

            // Blazor's router takes over a link only when it has no target or "_self".
            Assert.Equal("_top", back.GetAttribute("target"));
        }
    }

    [Fact]
    public void Copy_and_destination_can_be_named()
    {
        var cut = RenderComponent<DeskErrorPage>(p => p
            .Add(x => x.Title, "That did not finish")
            .Add(x => x.HomeHref, "/start")
            .Add(x => x.HomeLabel, "Start again")
            .Add(x => x.ChildContent, (RenderFragment)(b => b.AddContent(0, "Try the start page."))));

        Assert.Equal("That did not finish", cut.Find("h1").TextContent.Trim());
        Assert.Contains("Try the start page.", cut.Find(".empty").TextContent);
        Assert.DoesNotContain("Going back to it usually works.", cut.Markup);

        var back = cut.Find(".empty__action a");
        Assert.Equal("Start again", back.TextContent.Trim());
        Assert.Equal("/start", back.GetAttribute("href"));
    }
}
