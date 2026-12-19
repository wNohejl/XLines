using System.Text.RegularExpressions;

namespace XLines.Desk.Tests;

/// <summary>
/// A row's own keys stay in reach at any width (user report, 13 December): a grid too wide for its
/// window scrolls inside itself, and the column that left first was the last one, the one holding
/// Settle and Actions. <c>col--pin</c> holds that column at the grid's trailing edge, opaque in the
/// ground it stands on, so what scrolls under it does not show through.
/// </summary>
public class DeskGridPinnedColumnCssTests
{
    private static string Css => DeskConventions.WithoutComments(Support.DeskCss.Sheet("mud-bridge.css"));

    private static string Rule(string selector)
    {
        var match = Regex.Match(Css, @"(?m)^" + Regex.Escape(selector) + @"\s*\{[^}]*\}");
        Assert.True(match.Success, $"{selector} is not declared");
        return match.Value;
    }

    [Fact]
    public void The_pinned_column_holds_the_trailing_edge_on_an_opaque_ground()
    {
        var pin = Rule(".deskgrid .col--pin");

        Assert.Contains("position: sticky", pin);
        Assert.Contains("right: 0", pin);
        Assert.Contains("background-color: var(--deskgrid-ground)", pin);
    }

    [Fact]
    public void The_ground_is_the_window_s_and_a_card_s_inside_a_card()
    {
        Assert.Contains("--deskgrid-ground: var(--surface-1)", Rule(".deskgrid"));
        Assert.Contains("--deskgrid-ground: var(--surface-2)", Rule(".wgroup .deskgrid"));
    }

    [Fact]
    public void A_row_with_a_menu_open_stands_above_the_rows_after_it()
        => Assert.Contains("z-index: 3", Rule(".deskgrid .mud-table-body .mud-table-row:has([aria-expanded=\"true\"]) > .col--pin"));
}
