using Bunit;
using XLines.Desk.Primitives;

namespace XLines.Desk.Tests;

/// <summary>
/// The skeleton is a busy status a screen reader hears once — "Loading" — while its shapes stay
/// hidden from it; one passed an empty label (the second of several for the same content) is
/// hidden outright.
/// </summary>
public class DeskSkeletonTests : DeskTestContext
{
    [Fact]
    public void A_skeleton_is_a_busy_status_that_says_loading_and_hides_its_shapes()
    {
        var cut = RenderComponent<DeskSkeleton>(p => p.Add(s => s.Lines, 3));
        var root = cut.Find(".skel");

        Assert.Equal("status", root.GetAttribute("role"));
        Assert.Equal("true", root.GetAttribute("aria-busy"));
        Assert.Null(root.GetAttribute("aria-hidden"));
        Assert.Equal("Loading", cut.Find(".sr-only").TextContent);
        Assert.Equal(3, cut.FindAll(".skel__line").Count);
        Assert.All(cut.FindAll(".skel__line"), l => Assert.Equal("true", l.GetAttribute("aria-hidden")));
    }

    [Fact]
    public void A_block_says_its_own_label()
    {
        var cut = RenderComponent<DeskSkeleton>(p => p.Add(s => s.Shape, DeskSkeletonShape.Block).Add(s => s.Label, "Loading the board"));

        Assert.Equal("Loading the board", cut.Find(".sr-only").TextContent);
        Assert.Equal("true", cut.Find(".skel__block").GetAttribute("aria-hidden"));
    }

    [Fact]
    public void A_skeleton_with_no_label_is_hidden_outright()
    {
        var cut = RenderComponent<DeskSkeleton>(p => p.Add(s => s.Label, ""));
        var root = cut.Find(".skel");

        Assert.Equal("true", root.GetAttribute("aria-hidden"));
        Assert.Null(root.GetAttribute("role"));
        Assert.Empty(cut.FindAll(".sr-only"));
    }
}
