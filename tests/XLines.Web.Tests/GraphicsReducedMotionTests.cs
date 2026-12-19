using System.Text.RegularExpressions;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The Gamecast's graphics keep still under reduced motion, by rule rather than by memory:
/// every selector in a graphic's sheet that sets an animation or a transition going has a
/// counterpart under <c>prefers-reduced-motion: reduce</c> that stops it — the same selector with
/// <c>animation: none</c> (or <c>transition: none</c>), or hidden outright with <c>display: none</c>.
/// A new animated class with no counterpart fails here, named. The few kept on purpose are named in
/// <see cref="Kept"/>, each with why; the parts the field and the court are drawn in (their turf,
/// their flights, the field's deck) are read as well as the graphics' own sheets.
/// </summary>
public class GraphicsReducedMotionTests
{
    /// <summary>
    /// Motion deliberately kept under reduced motion, by sheet and selector: each is a change of
    /// colour alone there, not of place, so its counterpart sets a lesser animation rather than none.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Kept = new Dictionary<string, IReadOnlySet<string>>
    {
        // A play just landed is washed in the raised fill, which fades back: the drop into place
        // goes, the wash stays, so the row still says it is new.
        ["PlayLog.razor.css"] = new HashSet<string> { ".gc__play--arrived" },

        // The title's "+7" fades out where it stood: under reduced motion it neither rises nor slides
        // its place shut, it only fades (opacity, not movement) and then gives the place back at once.
        // The title's "Interception · MIN ball" behaves as the "+7" does, for the same reason: it
        // only fades, and then gives its place back at once.
        ["../Panels/GamecastPanel.razor.css"] = new HashSet<string> { ".gc__delta", ".gc__turn" },
    };

    [Theory]
    [InlineData("FieldGraphic.razor.css")]
    [InlineData("FieldTurf.razor.css")]
    [InlineData("FieldPlayOut.razor.css")]
    [InlineData("FieldMoment.razor.css")]
    [InlineData("FieldStage.razor.css")]
    [InlineData("CourtGraphic.razor.css")]
    [InlineData("CourtShotFlight.razor.css")]
    [InlineData("GameFlow.razor.css")]
    [InlineData("PlayLog.razor.css")]
    [InlineData("PlayWheel.razor.css")]
    [InlineData("../Panels/GamecastPanel.razor.css")]
    [InlineData("../Panels/GamecastTicker.razor.css")]
    public void Every_animated_selector_has_a_reduced_motion_counterpart(string sheet)
    {
        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Snippets", sheet));
        var (motion, reduced) = Read(css);
        var kept = Kept.TryGetValue(sheet, out var named) ? named : new HashSet<string>();

        Assert.NotEmpty(motion);
        Assert.NotEmpty(reduced);

        var missing = new List<string>();
        foreach (var (selector, property) in motion)
        {
            var stopped = kept.Contains(selector) || reduced.Any(r => r.Selectors.Contains(selector)
                && (Stops(r.Body, property) || Regex.IsMatch(r.Body, @"(?<![-\w])display\s*:\s*none")));
            if (!stopped)
                missing.Add($"{selector} ({property})");
        }

        Assert.True(missing.Count == 0, $"{sheet}: no reduced-motion counterpart for {string.Join(", ", missing)}");

        // An allowance names something that is there, and still has its own reduced-motion rule.
        foreach (var selector in kept)
        {
            Assert.Contains(motion, m => m.Selector == selector);
            Assert.Contains(reduced, r => r.Selectors.Contains(selector));
        }
    }

    /// <summary>The still sheets set nothing moving: a first animation there needs this test's theory too.</summary>
    [Theory]
    [InlineData("GamecastDeck.razor.css")]
    [InlineData("DriveChart.razor.css")]
    [InlineData("../Panels/GamecastPlayGroups.razor.css")]
    [InlineData("../Panels/GamecastScoring.razor.css")]
    public void A_still_sheet_sets_nothing_moving(string sheet)
    {
        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Snippets", sheet));
        Assert.Empty(Read(css).Motion);
    }

    /// <summary>The court's ring breathes a set number of times, never on and on (WCAG 2.2.2), and so does the field's.</summary>
    [Theory]
    [InlineData("CourtGraphic.razor.css", ".court__pulse")]
    [InlineData("FieldTurf.razor.css", ".fieldgraphic__pulse")]
    public void A_pulse_stops(string sheet, string selector)
    {
        var css = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Snippets", sheet));
        var rule = Regex.Match(css, Regex.Escape(selector) + @"\s*\{(?<body>[^}]*)\}");
        Assert.True(rule.Success);
        Assert.DoesNotContain("infinite", rule.Groups["body"].Value);
        Assert.Matches(@"animation:[^;]*\s\d+\s*;", rule.Groups["body"].Value);
    }

    /// <summary>The guard reads what it should: a sheet's animated selectors are found, nested in a container query too.</summary>
    [Fact]
    public void The_reader_finds_motion_in_nested_blocks_and_skips_keyframes()
    {
        const string css = """
            /* .commented { animation: x 1s; } */
            .a { animation: spin 1s; }
            .b, .c .d { transition: opacity 1s; }
            .e { animation-delay: 1s; }
            @keyframes spin { from { opacity: 0; } }
            @container (max-width: 480px) { .f { animation: spin 1s; } }
            @media (prefers-reduced-motion: reduce) { .a, .b { animation: none; transition: none; } }
            """;

        var (motion, reduced) = Read(css);

        Assert.Equal(
            new[] { (".a", "animation"), (".b", "transition"), (".c .d", "transition"), (".f", "animation") },
            motion.ToArray());
        var rule = Assert.Single(reduced);
        Assert.Equal(new[] { ".a", ".b" }, rule.Selectors.ToArray());
    }

    private static bool Stops(string body, string property)
        => Regex.IsMatch(body, $@"(?<![-\w]){property}\s*:\s*none\b");

    /// <summary>
    /// The sheet's rules outside the reduced-motion block that start motion — an <c>animation</c> or
    /// <c>animation-name</c> other than none, a <c>transition</c> other than none — by selector; and
    /// the rules inside it.
    /// </summary>
    private static (List<(string Selector, string Property)> Motion, List<(IReadOnlyList<string> Selectors, string Body)> Reduced) Read(string css)
    {
        css = Regex.Replace(css, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        var motion = new List<(string, string)>();
        var reduced = new List<(IReadOnlyList<string>, string)>();
        Walk(css, inReduced: false, motion, reduced);
        return (motion, reduced);
    }

    private static void Walk(string css, bool inReduced, List<(string, string)> motion, List<(IReadOnlyList<string>, string)> reduced)
    {
        var i = 0;
        while (i < css.Length)
        {
            var open = css.IndexOf('{', i);
            if (open < 0)
                return;

            var prelude = css[i..open].Trim();
            var close = Matching(css, open);
            var body = css[(open + 1)..close];
            i = close + 1;

            if (prelude.StartsWith("@keyframes", StringComparison.Ordinal))
                continue;

            if (prelude.StartsWith('@'))
            {
                Walk(body, inReduced || prelude.Contains("prefers-reduced-motion: reduce", StringComparison.Ordinal), motion, reduced);
                continue;
            }

            var selectors = prelude.Split(',').Select(s => Regex.Replace(s.Trim(), @"\s+", " ")).ToList();
            if (inReduced)
            {
                reduced.Add((selectors, body));
                continue;
            }

            foreach (var property in new[] { "animation", "transition" })
            {
                var starts = Regex.IsMatch(body, $@"(?<![-\w]){property}(-name)?\s*:\s*(?!none\b)");
                if (starts)
                    motion.AddRange(selectors.Select(s => (s, property)));
            }
        }
    }

    private static int Matching(string css, int open)
    {
        var depth = 0;
        for (var i = open; i < css.Length; i++)
        {
            if (css[i] == '{')
                depth++;
            else if (css[i] == '}' && --depth == 0)
                return i;
        }

        throw new FormatException("Unbalanced braces in the sheet.");
    }
}
