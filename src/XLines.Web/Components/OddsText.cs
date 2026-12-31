using System.Globalization;
using XLines.Core.Analytics;

namespace XLines.Web.Components;

/// <summary>
/// A price, a line, a CLV reading and money as the desk prints them, in one place. Panels, snippets
/// and chips each carried a copy, and one of them printed a journal line as "-3.00".
///
/// <para>
/// Money is written here and nowhere else (a convention test holds it). Every amount is in dollars
/// on any host, written out rather than "C0", which follows the process culture: a Linux container
/// has none and printed a stake key as "¤25", and Windows wrote a loss as the accountant's "($20)".
/// A loss carries a true minus (U+2212), as Performance, the value check and the Journal's net
/// always have; a figure that can gain carries a plus when it did.
/// </para>
/// </summary>
public static class OddsText
{
    /// <summary>The minus a figure that fell below zero carries: U+2212, not the hyphen.</summary>
    public const string Minus = "−";

    /// <summary>An American price: "+145", "-110", "0".</summary>
    public static string Price(int american) => american > 0 ? $"+{american}" : american.ToString(CultureInfo.InvariantCulture);

    /// <summary>A price taken to the cent: "+104", "+104.35" (<see cref="OddsMath.FormatPrice(decimal)"/>).</summary>
    public static string Price(decimal american) => OddsMath.FormatPrice(american);

    /// <summary>
    /// A line as a book prints it: "-3", "+4.5". A line read back from the journal carries the
    /// column's scale, and decimal's own ToString printed it as "-3.00".
    /// </summary>
    public static string Line(decimal value) => value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture);

    /// <summary>A total as the Board writes the number: "47.5", "47", never "47.50".</summary>
    public static string Total(decimal value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>How a side did against the closing spread, in the word every log and tape uses.</summary>
    public static string Cover(XLines.Core.Entities.EntryResult ats) => ats switch
    {
        XLines.Core.Entities.EntryResult.Win => "Covered",
        XLines.Core.Entities.EntryResult.Loss => "Missed",
        _ => "Push"
    };

    /// <summary>
    /// How a game did against its closing total: "O 47.5", "U 8". Graded from the over's point of
    /// view, so a win is an over and a loss an under.
    /// </summary>
    public static string OverUnder(XLines.Core.Entities.EntryResult total, decimal line)
        => (total switch
        {
            XLines.Core.Entities.EntryResult.Win => "O ",
            XLines.Core.Entities.EntryResult.Loss => "U ",
            _ => "P "
        }) + Total(line);

    // ---- Money ----------------------------------------------------------------------------

    /// <summary>A whole-dollar amount: "$25", "$1,000", "−$20", "$0".</summary>
    public static string Dollars(decimal amount)
        => amount.ToString($"$#,0;{Minus}$#,0;$0", CultureInfo.InvariantCulture);

    /// <summary>
    /// Money to the cent, with the cents only when it has them: "$520", "$521.75", "$1,021.75",
    /// "−$20". A payout the book pays to the cent is shown to the cent; "C0" rounded $521.75 to "$522".
    /// </summary>
    public static string Money(decimal amount)
    {
        var cents = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        return cents == decimal.Truncate(cents)
            ? Dollars(cents)
            : cents.ToString($"$#,0.00;{Minus}$#,0.00;$0", CultureInfo.InvariantCulture);
    }

    /// <summary>A whole-dollar figure that can gain or lose: "+$1,240", "−$20", "$0".</summary>
    public static string Signed(decimal amount)
        => amount.ToString($"+$#,0;{Minus}$#,0;$0", CultureInfo.InvariantCulture);

    /// <summary>
    /// One bet's money, signed as <see cref="Signed"/> is, with its cents when it has them:
    /// "+$521.75", "−$20", "+$500". A bet at +104.35 nets cents, and a row says what the book paid.
    /// </summary>
    public static string SignedToTheCent(decimal amount)
    {
        var cents = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        return cents == decimal.Truncate(cents)
            ? Signed(cents)
            : cents.ToString($"+$#,0.00;{Minus}$#,0.00;$0", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// What a bet gained on the close: cents in percent where it closed at the number taken
    /// ("+2.4%"), points where the line moved ("−1.5 pts"). Signed with the minus money carries.
    /// </summary>
    public static string Clv(ClvResult clv)
        => clv.SameNumber
            ? clv.CentsPercent.ToString($"+0.0;{Minus}0.0", CultureInfo.InvariantCulture) + "%"
            : clv.PointsGained!.Value.ToString($"+0.#;{Minus}0.#", CultureInfo.InvariantCulture) + " pts";
}
