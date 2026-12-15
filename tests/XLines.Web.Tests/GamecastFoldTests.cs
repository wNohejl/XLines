using XLines.Web.Components.Panels;

namespace XLines.Web.Tests;

/// <summary>
/// The play log's open group, kept once for drives and periods: the default until the operator
/// chooses, one group at a time, the open one closed by pressing it, a play's group opened only
/// when it is not already open, and back to the default on a reset.
/// </summary>
public class GamecastFoldTests
{
    [Fact]
    public void Until_the_operator_chooses_the_open_group_is_the_default_and_follows_it()
    {
        var fold = new GamecastFold();

        Assert.False(fold.Chosen);
        Assert.Equal(3, fold.Open(3));
        Assert.Equal(4, fold.Open(4));
        Assert.Null(fold.Open(null));
    }

    [Fact]
    public void Pressing_a_closed_group_opens_it_and_the_default_no_longer_moves_it()
    {
        var fold = new GamecastFold();

        fold.Toggle(1, fallback: 2);

        Assert.True(fold.Chosen);
        Assert.Equal(1, fold.Open(2));
        Assert.Equal(1, fold.Open(5));
    }

    [Fact]
    public void Pressing_the_open_group_closes_it_whether_it_was_chosen_or_the_default()
    {
        var chosen = new GamecastFold();
        chosen.Toggle(1, fallback: 2);
        chosen.Toggle(1, fallback: 2);
        Assert.True(chosen.Chosen);
        Assert.Null(chosen.Open(2));

        // The default, pressed, closes too: every group closed is a choice, kept as the default moves.
        var defaulted = new GamecastFold();
        defaulted.Toggle(2, fallback: 2);
        Assert.Null(defaulted.Open(2));
        Assert.Null(defaulted.Open(3));
    }

    [Fact]
    public void Opening_to_a_group_already_open_leaves_the_fold_following_the_default()
    {
        var fold = new GamecastFold();

        fold.OpenTo(2, fallback: 2);

        Assert.False(fold.Chosen);
        Assert.Equal(3, fold.Open(3));
    }

    [Fact]
    public void Opening_to_another_group_chooses_it_and_never_closes_one()
    {
        var fold = new GamecastFold();

        fold.OpenTo(1, fallback: 2);
        Assert.Equal(1, fold.Open(2));

        fold.OpenTo(1, fallback: 2);
        Assert.Equal(1, fold.Open(2));
    }

    [Fact]
    public void Choose_puts_a_group_open_or_every_group_closed_whatever_was_open()
    {
        var fold = new GamecastFold();

        fold.Choose(7);
        Assert.Equal(7, fold.Key);
        Assert.Equal(7, fold.Open(2));

        fold.Choose(null);
        Assert.True(fold.Chosen);
        Assert.Null(fold.Open(2));
    }

    [Fact]
    public void Reset_goes_back_to_the_default()
    {
        var fold = new GamecastFold();
        fold.Toggle(1, fallback: 2);

        fold.Reset();

        Assert.False(fold.Chosen);
        Assert.Null(fold.Key);
        Assert.Equal(2, fold.Open(2));
    }
}
