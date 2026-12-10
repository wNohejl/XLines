using System.Text.RegularExpressions;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// One way to do each job (architecture review 2026-12-09 §4.1). Each job had several
/// implementations that drifted apart — four money formatters with two minus signs, three date
/// formats outside DisplayTime — and each check here reads this application's source, as the
/// Mud-name test does for icons, so a second implementation cannot come back unseen.
/// </summary>
public class OneWayConventionTests
{
    private static readonly string Web = Path.Combine(Repo.Root(), "src", "XLines.Web");

    /// <summary>Every .razor and .cs file under src/XLines.Web, by its path from there with '/'.</summary>
    private static IEnumerable<(string Path, string Text)> Sources() =>
        Directory.EnumerateFiles(Web, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Select(f => (Path: Path.GetRelativePath(Web, f).Replace('\\', '/'), File: f))
            .Where(f => !f.Path.StartsWith("bin/", StringComparison.Ordinal) && !f.Path.StartsWith("obj/", StringComparison.Ordinal))
            .Select(f => (f.Path, WithoutComments(File.ReadAllText(f.File))));

    /// <summary>
    /// The source with its comments blanked (Razor's <c>@* *@</c>, C#'s block and line comments),
    /// newlines kept so a line number still points at the source: a comment that says why "C0" was
    /// left is not a second formatter.
    /// </summary>
    private static string WithoutComments(string text)
    {
        static string Blank(Match m) => new(m.Value.Where(c => c == '\n').ToArray());

        text = Regex.Replace(text, @"@\*.*?\*@", Blank, RegexOptions.Singleline);
        text = Regex.Replace(text, @"(?<![:""\w])/\*.*?\*/", Blank, RegexOptions.Singleline);
        return Regex.Replace(text, @"(?m)(?<=^|\s)//.*$", "");
    }

    /// <summary>
    /// The Gamecast's own files, by name: its panel, text and graphics were being rewritten while
    /// these checks were written (review §4.4), so they are not read here yet. Narrow this to
    /// nothing once that rewrite lands and the files pass.
    /// </summary>
    private static bool IsGamecast(string path)
        => Regex.IsMatch(Path.GetFileName(path),
            @"^(Gamecast|FieldGraphic|FieldTurf|FieldPlayOut|FieldDeck|CourtGraphic|CourtShotFlight|GameFlow|DriveChart|PlayLog|PlayCall|Autoplay|Court\w*\.cs$|GraphicScrubber|RenderGate)");

    private static string Line(string text, int index) => (text[..index].Count(c => c == '\n') + 1).ToString();

    private static void AssertNone(IEnumerable<string> offences, string message)
    {
        var list = offences.ToList();
        Assert.True(list.Count == 0, message + "\n" + string.Join("\n", list));
    }

    // ---- Money ------------------------------------------------------------------------------

    private const string MoneyHome = "Components/OddsText.cs";

    /// <summary>
    /// Money is written by OddsText alone: a dollar format string ("$#,0"), a culture currency
    /// format ("C0", ":C2"), or a call to a formatter elsewhere is a second one. There were four,
    /// with the minus a hyphen in one and U+2212 in another.
    /// </summary>
    [Fact]
    public void Money_is_written_only_by_OddsText()
    {
        var pattern = new Regex(@"""[^""\n]*\$#[^""\n]*""|""C\d""|ToString\(""C""|\{[^{}\n]*:C\d?\}|\bOddsMath\.Money\b");

        AssertNone(
            Sources()
                .Where(s => s.Path != MoneyHome && !IsGamecast(s.Path))
                .SelectMany(s => pattern.Matches(s.Text).Select(m => $"{s.Path}:{Line(s.Text, m.Index)}  {m.Value}")),
            "Format money with OddsText (Dollars, Money, Signed, SignedToTheCent):");

        // The scan reads the source it means to: OddsText is where the dollar format is written.
        Assert.Contains(Sources(), s => s.Path == MoneyHome && s.Text.Contains("$#,0", StringComparison.Ordinal));
    }

    // ---- Dates ------------------------------------------------------------------------------

    private const string TimeHome = "Components/DisplayTime.cs";

    /// <summary>
    /// A date or time is written by DisplayTime: a raw pattern (<c>ToString("MMM yyyy")</c>,
    /// <c>{at:d MMM yyyy}</c>) reads the instant in the host's zone and culture, so a fight at 10pm
    /// Eastern read as the next day in the UTC container. <c>ToLocalTime()</c> is the same mistake.
    /// </summary>
    [Fact]
    public void Dates_are_written_only_by_DisplayTime()
    {
        var pattern = new Regex(
            @"\b(ToString|Format)\(""[^""\n]*\b(y{2,4}|M{2,4}|d{1,4}|H{1,2}|h{1,2}|mm|ss|tt)\b[^""\n]*""" +
            @"|\{[^{}""\n]*:[^{}\n]*\b(yy|yyyy|MMM|MM|dd|ddd|HH|mm)\b[^{}\n]*\}" +
            @"|\bTo(Short|Long)(Date|Time)String\(|\bToLocalTime\(");

        AssertNone(
            Sources()
                .Where(s => s.Path != TimeHome && !IsGamecast(s.Path))
                // DisplayTime.Format(at, "MMM d") passes: its pattern is not the call's first argument.
                .SelectMany(s => pattern.Matches(s.Text).Select(m => $"{s.Path}:{Line(s.Text, m.Index)}  {m.Value}")),
            "Format a date or time with DisplayTime (Stamp, Day, Format, Iso):");

        Assert.Contains(Sources(), s => s.Path == TimeHome && s.Text.Contains("yyyy-MM-dd", StringComparison.Ordinal));
    }

    // ---- Sport picker -----------------------------------------------------------------------

    private static readonly string[] SportHome = ["Components/Desk/SportPicker.razor", "Components/Desk/SportChoice.cs"];

    // Files that ask for a league for another job than narrowing a window, each with its reason.
    private static readonly Dictionary<string, string> LeagueAskedForAnotherJob = new()
    {
        ["Components/Desk/RangePullPopover.razor"] =
            "A form row asking which league a pull addresses (RangePull's ESPN-addressable leagues, with a pop-up past five), not a window's filter.",
    };

    /// <summary>
    /// A window narrows to a sport with SportPicker and spells no sport control or option list of
    /// its own: a control named "Sport" or "League", its folded label, or the "All" position's
    /// "Every sport" is a second picker. There were five, a pop-up among them.
    /// </summary>
    [Fact]
    public void A_sport_is_picked_only_with_SportPicker()
    {
        var pattern = new Regex(
            @"\b(aria-)?[Ll]abel=""(Sport|League)""|ptoolbar__label""[^>]*>\s*(Sport|League)\s*<|""Every sport""|""All sports");

        AssertNone(
            Sources()
                .Where(s => !SportHome.Contains(s.Path) && !LeagueAskedForAnotherJob.ContainsKey(s.Path) && !IsGamecast(s.Path))
                .SelectMany(s => pattern.Matches(s.Text).Select(m => $"{s.Path}:{Line(s.Text, m.Index)}  {m.Value}")),
            "Pick a sport with <SportPicker>, its options from SportChoice:");

        // The windows that narrow to a sport do it with the picker.
        foreach (var panel in new[] { "BoardPanel", "JournalPanel", "PerformancePanel", "PlayersPanel", "TeamsPanel" })
            Assert.Contains(Sources(), s => s.Path == $"Components/Panels/{panel}.razor" && s.Text.Contains("<SportPicker ", StringComparison.Ordinal));
    }

    // ---- Season picker ----------------------------------------------------------------------

    private const string SeasonHome = "Components/Desk/SeasonPicker.razor";

    /// <summary>
    /// A window offers seasons with SeasonPicker: a switch or a select named for a season, or one
    /// handed a window's season options, is the select-or-switch pair copied again. It was in
    /// Team, Player and Teams, with Performance's select alone and Game's switch alone beside them.
    /// </summary>
    [Fact]
    public void A_season_is_picked_only_with_SeasonPicker()
    {
        var pattern = new Regex(
            @"<Desk(Switch|Select)\b[^>]*?(\b(aria-)?[Ll]abel=""[^""]*Season|Options=""_?[Ss]eason)|""All seasons""",
            RegexOptions.Singleline);

        AssertNone(
            Sources()
                .Where(s => s.Path != SeasonHome && !IsGamecast(s.Path))
                .SelectMany(s => pattern.Matches(s.Text).Select(m => $"{s.Path}:{Line(s.Text, m.Index)}  {m.Value[..Math.Min(m.Value.Length, 80)]}")),
            "Offer seasons with <SeasonPicker>:");

        foreach (var panel in new[] { "TeamPanel", "PlayerPanel", "TeamsPanel", "PerformancePanel", "GamePanel" })
            Assert.Contains(Sources(), s => s.Path == $"Components/Panels/{panel}.razor" && s.Text.Contains("<SeasonPicker ", StringComparison.Ordinal));
    }

    // ---- Section card -----------------------------------------------------------------------

    /// <summary>
    /// The section cards still spelled by hand, each with what FormGroup cannot yet say for it. A
    /// list that may only shrink: a card converted comes off it, and a new hand-spelled card fails.
    /// </summary>
    private static readonly Dictionary<string, string> CardsSpelledByHand = new()
    {
        ["Components/Panels/HistoryPanel.razor"] =
            "Under the Run card come a warning, the footer and what the last walk did, in that order: more than FormGroup's one Notice and one footer.",
        ["Components/Panels/OpsPanel.razor"] =
            "Scanning's price is several paragraphs under its card; Odds feeds' footer is a block with a tooltip; the drill's key row follows its footer.",
        ["Components/Panels/OpsStatsSource.razor"] =
            "Its footer is three paragraphs; FormGroup's is one.",
        ["Components/Panels/SlipPanel.razor"] =
            "The wagers list inside the card is named by the bar's heading id (aria-labelledby), which FormGroup keeps to itself.",
        ["Components/Snippets/TaleOfTheTape.razor"] =
            "A snippet's groups under a window's section: h4 headings and aria-label, and a Compact form of the same list that draws no card.",
    };

    /// <summary>
    /// The windows that still draw a section as PanelSection's rule rather than a card, with why. The
    /// rule-to-card move is a visual change, made window by window with a look at each.
    /// </summary>
    private static readonly Dictionary<string, string> RulesNotYetCards = new()
    {
        ["Components/Panels/BoardForm.razor"] = "Each side's roster under a rule led by its crest: FormGroup's title is words, not markup.",
        ["Components/Panels/GamePanel.razor"] = "The box score and each side's roster under rules led by crests, the rosters two columns inside one block.",
        ["Components/Panels/HeadToHeadPanel.razor"] = "The meetings grid under a rule; as a card it is a grid in a card, to be looked at first.",
        ["Components/Panels/OddsPanel.razor"] = "Recent form: each club a .psection the sheet draws as a card (.oddsform > .psection), crest in the rule.",
        ["Components/Panels/TeamsPanel.razor"] = "A conference's rule over its division cards: as a card it would be a box around boxes.",
        ["Components/Snippets/BoxScoreSide.razor"] = "A side's box score under a rule led by its crest.",
    };

    /// <summary>
    /// Every section card through FormGroup: a <c>wgroup__bar</c> written by hand is the card's
    /// spelling copied again, and it drifted (17 sites). Allowed only where
    /// <see cref="CardsSpelledByHand"/> says why.
    /// </summary>
    [Fact]
    public void A_section_card_is_drawn_by_FormGroup()
    {
        var spelled = Sources()
            .Where(s => !IsGamecast(s.Path) && Regex.IsMatch(s.Text, @"class=""[^""]*\bwgroup__bar\b"))
            .Select(s => s.Path)
            .ToList();

        AssertNone(spelled.Where(p => !CardsSpelledByHand.ContainsKey(p)),
            "Draw the section card with <FormGroup Title=… Keys=… Footer=…>, not a hand-spelled wgroup__bar:");
        AssertNone(CardsSpelledByHand.Keys.Where(p => !spelled.Contains(p)),
            "No longer spelled by hand — take it off CardsSpelledByHand:");
    }

    /// <summary>The PanelSection rules left, by window, on a list that may only shrink.</summary>
    [Fact]
    public void No_new_section_is_a_PanelSection_rule()
    {
        var rules = Sources()
            .Where(s => !IsGamecast(s.Path) && s.Text.Contains("<PanelSection", StringComparison.Ordinal))
            .Select(s => s.Path)
            .ToList();

        AssertNone(rules.Where(p => !RulesNotYetCards.ContainsKey(p)),
            "A section is a FormGroup card; a PanelSection rule is the old shape:");
        AssertNone(RulesNotYetCards.Keys.Where(p => !rules.Contains(p)),
            "No PanelSection left — take it off RulesNotYetCards:");
    }

    // ---- Tables -----------------------------------------------------------------------------

    /// <summary>
    /// The raw tables left, each with why DeskGrid does not draw it yet. A list that may only
    /// shrink: a table converted comes off it, and a new raw table fails.
    /// </summary>
    private static readonly Dictionary<string, string> RawTables = new()
    {
        ["Components/Panels/TeamOverviewCards.razor"] =
            "League stats and Top players are label-and-figure lists with no heading row, which DeskGrid always draws; Schedule and Injury report " +
            "are expressible, but a sortable Mud heading in a team card is a visual change not yet looked at.",
        ["Components/Panels/TeamsPanel.razor"] =
            "A division's standings read in rank order — GB is measured from the leader, who reads \"—\" — so a sortable column would undo the table's meaning.",
        ["Components/Snippets/BookMatrix.razor"] =
            "Grouped headings: a market spans its two sides (colspan) over a Book and Best-on column that span both heading rows (rowspan). DeskGrid has one heading row.",
        ["Components/Snippets/HeadToHeadSnippet.razor"] =
            "Drawn inside a Board row's open snippet, itself a DeskGrid row: a MudDataGrid nested in one, with its row press, is not yet tried.",
        ["Components/Snippets/Linescore.razor"] =
            "A scoreboard figure, not a data table: a caption, row-header teams (th scope=row) and period columns, which DeskGrid has none of.",
        ["Components/Snippets/MarketMovement.razor"] =
            "Drawn inside a market's disclosure in the Game window and in the odds snippet under a Board row: a grid nested in a grid, not yet tried.",
        ["Components/Snippets/MatchupTapeView.razor"] =
            "The form snippet under a Board row's open strip: a grid nested in a grid, not yet tried.",
        ["Components/Snippets/PlayerRecentSnippet.razor"] =
            "Drawn under a roster row (a DeskGrid's child row) in the Game and Team windows: a grid nested in a grid, not yet tried.",
    };

    /// <summary>
    /// Every table through DeskGrid (sortable headings, one row rhythm, the empty sentence): a raw
    /// <c>&lt;table&gt;</c> is the desk's table hand-written again. Allowed only where
    /// <see cref="RawTables"/> says why.
    /// </summary>
    [Fact]
    public void A_table_is_a_DeskGrid()
    {
        var raw = Sources()
            .Where(s => !IsGamecast(s.Path) && Regex.IsMatch(s.Text, @"<table\b"))
            .Select(s => s.Path)
            .ToList();

        AssertNone(raw.Where(p => !RawTables.ContainsKey(p)),
            "Draw the table with <DeskGrid> and DeskColumn, not a raw <table>:");
        AssertNone(RawTables.Keys.Where(p => !raw.Contains(p)),
            "No raw table left — take it off RawTables:");
    }
}
