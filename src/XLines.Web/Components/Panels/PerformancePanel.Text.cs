using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MudBlazor;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.Changes;
using XLines.Desk;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Ingestion.Services;
using XLines.Web.Services;

namespace XLines.Web.Components.Panels;

public partial class PerformancePanel
{
    /// <summary>
    /// "from Sep 4 to Oct 26", with the year only when the span leaves this one:
    /// "from Sep 4, 2025 to Oct 26". This year is the one <paramref name="now"/> falls in.
    /// </summary>
    private static string Span(DateTimeOffset from, DateTimeOffset to, DateTimeOffset now)
    {
        var thisYear = DisplayTime.Format(now, "yyyy");

        string Day(DateTimeOffset at) => DisplayTime.Format(at, "yyyy") == thisYear
            ? DisplayTime.Day(at)
            : DisplayTime.Format(at, "MMM d, yyyy");

        var first = Day(from);
        var last = Day(to);

        return first == last ? $"on {first}" : $"from {first} to {last}";
    }

    // ---- How this window writes money and rates -------------------------------------------
    // A figure that can fall below zero carries its sign: a plus when it gained, a true minus
    // (U+2212) when it lost, thousands separators always. "C0" followed the machine's regional
    // format, which on Windows writes a loss as "($20)" — the accountant's parentheses, read by
    // most people as "about $20" or a footnote. An amount that is only ever an amount (staked,
    // a starting bankroll) has no plus.

    /// <summary>"+$1,240", "−$20", "$0".</summary>
    public static string Signed(decimal amount) => amount.ToString("+$#,0;−$#,0;$0");

    /// <summary>
    /// One bet's money, signed as <see cref="Signed"/> is, with its cents when it has them:
    /// "+$521.75", "−$20", "+$500". A bet at +104.35 nets cents, and the Journal's row says what
    /// the book paid; the summaries here stay whole dollars.
    /// </summary>
    public static string SignedToTheCent(decimal amount)
    {
        var cents = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        return cents == decimal.Truncate(cents) ? Signed(cents) : cents.ToString("+$#,0.00;−$#,0.00;$0");
    }

    /// <summary>"$1,240", "−$20", "$0".</summary>
    public static string Money(decimal amount) => amount.ToString("$#,0;−$#,0;$0");

    /// <summary>"+12.3%", "−4.0%", "0.0%".</summary>
    public static string Percent(decimal rate) => rate.ToString("+0.0%;−0.0%;0.0%");

    /// <summary>
    /// A market by the name the desk gives it — "ML", "Spread", "Total", as the Journal writes
    /// them (<see cref="SelectionText.MarketName"/>) — and any other key capitalised: "Parlay",
    /// "Other".
    /// </summary>
    public static string MarketLabel(string market) => Capitalised(SelectionText.MarketName(market));

    private static string Capitalised(string text)
        => text.Length > 0 && char.IsLower(text[0]) ? char.ToUpperInvariant(text[0]) + text[1..] : text;
}
