using XLines.Core.Analytics;
using XLines.Core.Entities;

namespace XLines.Web.Services;

/// <summary>
/// A side named the way the desk writes it: "ML · Chiefs", "Spread · Bills +2.5". One
/// definition, because the chip that picked it, the slip card that holds it and the sentence
/// that says it was already logged must all read the same.
/// </summary>
public static class SelectionText
{
    public static string MarketName(string market) => market switch
    {
        Markets.Moneyline => "ML",
        Markets.Spread => "Spread",
        Markets.Total => "Total",
        // A bet in the operator's own words is filed under no market the desk prices.
        "other" => "Other",
        _ => market
    };

    /// <summary>
    /// A market in full, as a heading or a sentence names it: "Moneyline", where a chip says "ML"
    /// (<see cref="MarketName"/>). A market the desk has no word for is said as it is keyed.
    /// </summary>
    public static string MarketWord(string market) => market switch
    {
        Markets.Moneyline => "Moneyline",
        Markets.Spread => "Spread",
        Markets.Total => "Total",
        _ => market
    };

    /// <summary>
    /// Team names are long and these are buttons: a club goes by its nickname ("Red Sox", not
    /// "Sox") and a fighter by his surname, as the Board names them (<see cref="TeamNames"/>).
    /// "Over" and "Under" are one word and stay as they are.
    /// </summary>
    public static string Short(string outcome) => TeamNames.Short(outcome);

    public static string Of(string market, string outcome, decimal? line)
        => $"{MarketName(market)} · {Short(outcome)}{(line is { } l ? " " + OddsMath.FormatLine(l, outcome) : "")}";
}
