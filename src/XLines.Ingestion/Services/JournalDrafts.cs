using XLines.Core.Entities;

namespace XLines.Ingestion.Services;

/// <summary>A straight bet or a parlay leg as the form holds it.</summary>
public sealed record EntryDraft(
    int? GameId,
    string Market,
    string? FreeTextMarket,
    string Outcome,
    decimal? LineTaken,
    decimal PriceTaken,
    decimal Stake,
    string Book,
    string? Note,
    bool ManualPrice = false);

/// <summary>A parlay as the form holds it: the money on the parlay, the selections on the legs.</summary>
public sealed record ParlayDraft(string Book, decimal Stake, decimal? PriceQuoted, string? Note, IReadOnlyList<EntryDraft> Legs);

/// <summary>
/// What the Journal's edit form changes on a logged parlay: its money, its book and note, and
/// the price taken on a leg, by the leg's id. A leg left out keeps its price. The legs'
/// selections are not here: a different side is a different bet, and is logged as one.
/// </summary>
public sealed record ParlayEdit(
    string Book,
    decimal Stake,
    decimal? PriceQuoted,
    string? Note,
    IReadOnlyDictionary<int, decimal>? LegPrices = null);

/// <summary>What the Journal is showing.</summary>
public sealed record JournalFilter(
    JournalStatus Status = JournalStatus.All,
    string? SportKey = null,
    string? Book = null,
    DateTimeOffset? Since = null,
    int Take = 100);

public enum JournalStatus { All, Pending, Settled }

/// <summary>What the Performance window is looking at.</summary>
public sealed record PerformanceFilter(
    string? SportKey = null,
    int? SeasonYear = null,
    string? Book = null,
    string? Market = null,
    DateTimeOffset? Since = null);

/// <summary>Bets for the money, selections for the close.</summary>
public sealed record PerformanceSet(IReadOnlyList<JournalEntry> Ledger, IReadOnlyList<JournalEntry> Selections);
