using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Desk;
using XLines.Desk.Primitives;
using XLines.Ingestion.Services;
using XLines.Web.Services;

namespace XLines.Web.Components.Panels;

/// <summary>
/// What the Journal's rows say, as functions of the row alone: a result's tag state, why a parlay
/// is stuck, the club a selection backs, a bet in words, the close its CLV was measured against,
/// when it was placed, and a ledger's totals. No component state, so each is tested on its own (JournalDisplayTests); the Journal
/// and its parlays ledger read them through <c>using static</c>.
/// </summary>
public static class JournalDisplay
{
    /// <summary>Why a pending parlay whose legs are all in has not settled, if that is the case.</summary>
    public static string? Stuck(Parlay parlay)
        => parlay.Legs.All(l => l.Result != EntryResult.Pending)
            ? ParlayGrading.Grade(parlay, parlay.Legs).Reason
            : null;

    /// <summary>
    /// The club a selection names, when it names one: a moneyline or a spread on a tracked game
    /// is a side, and its outcome is that side's name. A total names no club, and a bout's
    /// fighters carry no crest, so both answer null. Read off the row's own game, which the
    /// journal's read already brings with its teams and sport.
    /// </summary>
    public static Team? SelectedClub(JournalEntry e)
    {
        if (e.Game is not { } game || FightSports.IsFight(game.Sport?.Key))
            return null;

        return string.Equals(e.Outcome, game.AwayTeam?.Name, StringComparison.OrdinalIgnoreCase) ? game.AwayTeam
            : string.Equals(e.Outcome, game.HomeTeam?.Name, StringComparison.OrdinalIgnoreCase) ? game.HomeTeam
            : null;
    }

    /// <summary>The side as a row names it: a total's is stored "over", and reads "Over".</summary>
    public static string SideText(JournalEntry e)
        => e.Market == Markets.Total && e.Outcome.Length > 0
            ? char.ToUpperInvariant(e.Outcome[0]) + e.Outcome[1..]
            : e.Outcome;

    /// <summary>
    /// The line taken: a handicap signed ("-3", "+2.5"), a total as its number ("47.5"), since a
    /// sign on a total reads as a handicap. Null for a bet with no line.
    /// </summary>
    public static string? LineText(JournalEntry e)
        => e.LineTaken is not { } line ? null
            : e.Market == Markets.Total ? OddsText.Total(line)
            : OddsText.Line(line);

    public static string Describe(JournalEntry e)
        => e.FreeTextMarket ?? $"{SideText(e)}{(LineText(e) is { } l ? " " + l : "")} {SelectionText.MarketName(e.Market)}";

    public static ClvResult? Clv(JournalEntry entry) => PerformanceAnalytics.ComputeClv(entry);

    /// <summary>A CLV that prints as no change at all, whichever side of zero it rounded from.</summary>
    private static bool ClvIsLevel(ClvResult clv) => clv.SameNumber && Math.Abs(clv.CentsPercent) < 0.05;

    /// <summary>The CLV as a row prints it; level with the close is "0.0%", with no sign to claim a side.</summary>
    public static string ClvText(ClvResult clv) => ClvIsLevel(clv) ? "0.0%" : OddsText.Clv(clv);

    /// <summary>The figure's colour: up, down, or none where it is level with the close.</summary>
    public static string? ClvClass(ClvResult clv) => ClvIsLevel(clv) ? null : clv.BeatClose ? "up" : "down";

    /// <summary>
    /// "Took -1.5 -110; closed -2.5 -110 at FanDuel (no close for DraftKings)", or on a total
    /// "Took Over 47.5 -110; closed 48.5 -110" — what was compared.
    /// </summary>
    public static string ClvTitle(JournalEntry e)
    {
        var total = e.Market == Markets.Total;

        string At(decimal? points, decimal price)
            => points is not { } p ? OddsText.Price(price)
                : total ? $"{OddsText.Total(p)} {OddsText.Price(price)}"
                : $"{p:+0.#;-0.#} {OddsText.Price(price)}";

        var close = At(e.ClosingPoints, e.ClosingPrice!.Value);
        var book = string.Equals(e.ClosingBook, e.Book, StringComparison.OrdinalIgnoreCase) || e.ClosingBook is null
            ? ""
            : $" at {BookNames.Display(e.ClosingBook)} (no close for {BookNames.Display(e.Book)})";

        var fair = PerformanceAnalytics.ComputeClv(e) is { EvAtClose: { } ev }
            ? $". Worth {ev * 100:+0.0;−0.0}% at the fair close ({(e.ClosingFairBasis == FairValue.SharpBook ? "Pinnacle" : "consensus")}, no-vig)"
            : "";

        return $"Took {(total ? SideText(e) + " " : "")}{At(e.LineTaken, e.PriceTaken)}; closed {close}{book}{fair}";
    }

    public static DeskState ResultState(EntryResult result) => result switch
    {
        EntryResult.Win => DeskState.Positive,
        EntryResult.Loss => DeskState.Negative,
        EntryResult.Push => DeskState.Info,
        EntryResult.Void => DeskState.Neutral,
        _ => DeskState.Warning
    };

    /// <summary>
    /// What a result picked by hand did, said back with the bet's name: "Buffalo Bills ML settled
    /// as a win.", or "… back to pending." when the result was cleared. The toast that carries it
    /// also carries Undo, so the sentence names the bet: a row that moved or left the filter under
    /// the menu is still the one the operator can find again.
    /// </summary>
    public static string Settled(string bet, EntryResult result) => result switch
    {
        EntryResult.Pending => $"{bet} back to pending.",
        EntryResult.Void => $"{bet} settled as void.",
        _ => $"{bet} settled as a {result.ToString().ToLowerInvariant()}."
    };

    /// <summary>
    /// A ledger's totals, under its card: "14 bets · $700 staked · 11 settled, net +$84.20 ·
    /// 3 pending". The settled and pending clauses go when there are none. The net is the settled
    /// rows' alone, since a pending bet has no net yet and counting it as zero would hide nothing
    /// and mean nothing.
    ///
    /// <para>
    /// The ledger reads a page at a time (Show more), so a full page is not the whole journal:
    /// when <paramref name="capped"/> the line says "The latest N: " first, and a page of a
    /// winning month never reads as the month.
    /// </para>
    /// </summary>
    /// <param name="noun">What a row is, singular — "bet", "parlay"; an "s" makes the plural.</param>
    public static string Ledger(IReadOnlyCollection<(decimal Stake, decimal Net, bool Settled)> rows, bool capped, string noun = "bet")
    {
        var count = rows.Count;
        var settled = rows.Where(r => r.Settled).ToList();
        var pending = count - settled.Count;

        var clauses = new List<string>
        {
            $"{count} {(count == 1 ? noun : noun + "s")}",
            $"{OddsText.Money(rows.Sum(r => r.Stake))} staked"
        };

        if (settled.Count > 0)
            clauses.Add($"{settled.Count} settled, net {OddsText.SignedToTheCent(settled.Sum(r => r.Net))}");

        if (pending > 0)
            clauses.Add($"{pending} pending");

        var line = string.Join(" · ", clauses);
        return capped ? $"The latest {count}: {line}" : line;
    }

    /// <summary>
    /// The placement, the dim second line under a row's close: "placed 14:05" when it was placed
    /// on the day the bet closes, else "placed Sep 21". The full stamp twice, one under the other,
    /// made the Closes column the widest figure in the row and repeated the day and the zone the
    /// line above already says; the full stamp is the line's tooltip.
    /// </summary>
    public static string Placed(DateTimeOffset placed, DateTimeOffset closes)
        => DisplayTime.Format(placed, "yyyy-MM-dd") == DisplayTime.Format(closes, "yyyy-MM-dd")
            ? $"placed {DisplayTime.Format(placed, "HH:mm")}"
            : $"placed {DisplayTime.Day(placed)}";
}
