namespace XLines.Core.Entities;

public enum EntryResult
{
    Pending,
    Win,
    Loss,
    Push,
    Void
}

/// <summary>
/// A record of a wager the user placed elsewhere, logged here for performance analytics.
/// XLines does not place wagers and has no integration with any wagering system —
/// this entity is a ledger row, never an instruction.
/// </summary>
public class JournalEntry
{
    /// <summary>This database's row id. Not portable: another machine numbers its rows itself.</summary>
    public int Id { get; set; }

    /// <summary>
    /// The entry's identity on every machine (ADR 0025). <see cref="Id"/> is this database's
    /// counter, so one bet is row 12 on the desktop and row 40 on the laptop; a journal file
    /// matches entries by this instead. Given at creation and never changed.
    /// </summary>
    public Guid SyncId { get; set; } = Guid.NewGuid();

    /// <summary>
    /// When the entry last changed, by any writer: the form, settlement, an import. Stamped by
    /// the context's journal interceptor (<c>JournalAuditInterceptor</c>), never by a caller,
    /// and what a merge orders two versions of the entry by: the newer wins.
    /// </summary>
    public DateTime UpdatedAtUtc { get; set; }

    /// <summary>Null when the entry references something we don't have a game row for (e.g. a future).</summary>
    public int? GameId { get; set; }
    public Game? Game { get; set; }

    public string Market { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;

    /// <summary>Set for player-based entries once props are ingested.</summary>
    public int? PlayerId { get; set; }
    public Player? Player { get; set; }

    /// <summary>
    /// Lets any bet be logged today — props, parlay legs, futures — before those markets
    /// have an odds feed. CLV simply stays null until a matching feed exists.
    /// </summary>
    public string? FreeTextMarket { get; set; }

    public string Book { get; set; } = string.Empty;

    /// <summary>The handicap/total taken, as it stood at placement.</summary>
    public decimal? LineTaken { get; set; }

    /// <summary>
    /// The American price taken, to four places. Books quote +104.35 and pay on the price behind
    /// it (+104.348 from its decimal odds 2.04348), so a whole number — or a cent — would pay the
    /// wrong amount. The close (<see cref="ClosingPrice"/>) is a feed's price and stays whole.
    /// </summary>
    public decimal PriceTaken { get; set; }

    /// <summary>
    /// The price was typed by the operator rather than taken from a fetched book price: a number
    /// got earlier, or at a book the desk does not scan. Said in the Journal so a manual number is
    /// never mistaken for one the desk observed.
    /// </summary>
    public bool ManualPrice { get; set; }
    public decimal Stake { get; set; }
    public DateTimeOffset PlacedAt { get; set; }

    public EntryResult Result { get; set; } = EntryResult.Pending;

    /// <summary>Total returned including stake. Null while pending.</summary>
    public decimal? Payout { get; set; }

    /// <summary>
    /// When the result was recorded. The bankroll moves when a bet settles, not when it is
    /// placed, so this — not <see cref="PlacedAt"/> — orders the curve.
    /// </summary>
    public DateTimeOffset? SettledAt { get; set; }

    /// <summary>
    /// The <c>ClosingLine</c> this entry was priced against — the line at first pitch for the
    /// same book, market and outcome.
    ///
    /// Still a plain identifier rather than a navigation property. It used to point at an
    /// <c>OddsSnapshot</c>, which could not be a foreign-key target because that table is
    /// partitioned; it now points at <c>ClosingLines</c>, which could be. The reference is
    /// left unenforced anyway because <see cref="ClosingPrice"/> below is what CLV actually
    /// reads, and an FK would tie the retention of a settled entry to a table it no longer
    /// depends on.
    /// </summary>
    public long? ClosingSnapshotId { get; set; }

    /// <summary>When the closing observation was taken.</summary>
    public DateTimeOffset? ClosingCapturedAt { get; set; }

    /// <summary>The closing price, denormalised at resolution time so CLV survives pruning.</summary>
    public int? ClosingPrice { get; set; }

    /// <summary>
    /// The handicap or total the close was quoted at, for the same outcome. A price only means
    /// something at its number: -110 at -2.5 is not -110 at -1.5, and comparing the two as if
    /// they were scored a point of line value as zero. Null for a moneyline.
    /// </summary>
    public decimal? ClosingPoints { get; set; }

    /// <summary>
    /// The book whose close this entry was compared with. Usually the entry's own; when that
    /// book was not tracked, whichever close settlement fell back to — a weaker comparison,
    /// and one the desk should say it made.
    /// </summary>
    public string? ClosingBook { get; set; }

    /// <summary>
    /// The closing market's fair chance of this side at the number it was taken on — the close
    /// with the margin taken out (<see cref="Analytics.FairValue"/>), Pinnacle's where it closed.
    ///
    /// <para>
    /// Comparing the price taken with one book's closing price counts that book's margin as the
    /// bettor's loss: -110 into a -110 close reads as zero, though the fair price was +100 and
    /// the bet cost 4.5 cents. Valuing the price taken at the fair close is the reading that
    /// does not flatter or punish the book's cut, and summed over a journal it is the best
    /// available estimate of edge long before the results can say. Null where the close had no
    /// fair price at the entry's number — one book, or a line that moved off it.
    /// </para>
    /// </summary>
    public double? ClosingFairProbability { get; set; }

    /// <summary>What <see cref="ClosingFairProbability"/> was read from: "pinnacle" or "consensus".</summary>
    public string? ClosingFairBasis { get; set; }

    public string? Note { get; set; }

    /// <summary>
    /// The plays of the entry's game kept against it on the Gamecast, in play order. A column of
    /// the entry (jsonb) and not a table of its own, so that they are part of the row: keeping or
    /// letting go of one stamps <see cref="UpdatedAtUtc"/> and is audited like any other edit, and
    /// they travel and merge with the entry (ADR 0025).
    /// </summary>
    public List<KeptMoment> KeptMoments { get; set; } = [];

    /// <summary>
    /// The parlay this entry is a leg of. Null for a straight bet. A leg carries no money of its
    /// own — its stake is zero and the parlay holds the stake and the payout — but it is graded,
    /// and priced against the close, like any other selection.
    /// </summary>
    public Guid? ParlayGroupId { get; set; }
    public Parlay? Parlay { get; set; }

    public bool IsParlayLeg => ParlayGroupId is not null;

    /// <summary>Profit relative to stake. Negative on a loss, zero on push, void and pending.</summary>
    public decimal NetReturn => Result switch
    {
        EntryResult.Win => (Payout ?? 0m) - Stake,
        EntryResult.Loss => -Stake,
        _ => 0m
    };

    /// <summary>
    /// No longer waiting on anything: graded, or voided. A void used to be left out, so a voided
    /// entry kept its "Settle…" menu and was counted as pending for ever.
    /// </summary>
    public bool IsSettled => IsGraded || Result == EntryResult.Void;

    /// <summary>
    /// Settled with action — won, lost or pushed — and therefore counted toward ROI. A void is
    /// settled but had no action: its stake came back and was never really risked, so counting
    /// it as staked would dilute the return on the bets that were.
    /// </summary>
    public bool IsGraded => Result is EntryResult.Win or EntryResult.Loss or EntryResult.Push;
}

/// <summary>
/// A play kept against a bet: which it was, and what was said of it when it was kept.
///
/// <para>
/// <see cref="Sequence"/> is the provider's own order of play within the entry's game
/// (<see cref="GamePlay.Sequence"/>), so it names the play on every machine, as a row id would not.
/// The rest is a copy, so the journal can say the moment on a machine that has not pulled the plays.
/// </para>
/// </summary>
public sealed record KeptMoment
{
    /// <summary>The most of a play's sentence that is kept.</summary>
    public const int WordsLength = 400;

    public long Sequence { get; init; }
    public int? Period { get; init; }
    public string? Clock { get; init; }

    /// <summary>The play in the provider's sentence, else its type.</summary>
    public string Words { get; init; } = string.Empty;

    /// <summary>The score the play left; null where the provider stated none.</summary>
    public int? AwayScore { get; init; }
    public int? HomeScore { get; init; }

    public DateTimeOffset KeptAt { get; init; }

    public static KeptMoment Of(GamePlay play, DateTimeOffset keptAt)
    {
        ArgumentNullException.ThrowIfNull(play);

        var words = (string.IsNullOrWhiteSpace(play.Text) ? play.Type : play.Text)?.Trim() ?? string.Empty;

        return new()
        {
            Sequence = play.Sequence,
            Period = play.Period,
            Clock = string.IsNullOrWhiteSpace(play.Clock) ? null : play.Clock.Trim(),
            Words = words.Length <= WordsLength ? words : words[..(WordsLength - 1)].TrimEnd() + "…",
            AwayScore = play.AwayScore,
            HomeScore = play.HomeScore,
            KeptAt = keptAt.ToUniversalTime()
        };
    }
}

/// <summary>
/// A parlay logged in the journal: one stake, one payout, several legs.
///
/// <para>
/// Its own row rather than a convention over its legs. The legs used to share a group id and
/// nothing else, which left nowhere to put the stake without copying it onto every leg — and
/// then every reader that summed stakes would have had to know to fold them back together.
/// </para>
/// </summary>
public class Parlay
{
    /// <summary>Made here, not by the database, so it is already the parlay's identity on every machine.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>When the parlay last changed; stamped as <see cref="JournalEntry.UpdatedAtUtc"/> is.</summary>
    public DateTime UpdatedAtUtc { get; set; }

    public string Book { get; set; } = string.Empty;
    public decimal Stake { get; set; }

    /// <summary>
    /// The combined price the book quoted, when it did. Books price correlated and boosted
    /// parlays their own way, so where it is known it is what a clean win pays; the product of
    /// the legs' prices is the fallback, and the only way to reprice after a push.
    /// </summary>
    public decimal? PriceQuoted { get; set; }

    public DateTimeOffset PlacedAt { get; set; }

    public EntryResult Result { get; set; } = EntryResult.Pending;

    /// <summary>Total returned including stake. Null while pending.</summary>
    public decimal? Payout { get; set; }

    public DateTimeOffset? SettledAt { get; set; }

    public string? Note { get; set; }

    public List<JournalEntry> Legs { get; set; } = [];

    public decimal NetReturn => Result switch
    {
        EntryResult.Win => (Payout ?? 0m) - Stake,
        EntryResult.Loss => -Stake,
        _ => 0m
    };

    public bool IsGraded => Result is EntryResult.Win or EntryResult.Loss or EntryResult.Push;

    public bool IsSettled => IsGraded || Result == EntryResult.Void;
}

/// <summary>A named setting the operator owns, such as the starting bankroll. Travels with the data.</summary>
public class AppSetting
{
    public const string StartingBankroll = "journal.starting_bankroll";

    /// <summary>
    /// Whether the scheduler may spend on lines by itself: <see cref="LinePollingScheduled"/> or
    /// <see cref="LinePollingManual"/>. Absent, configuration decides. Stored with the data so the
    /// web host and the worker obey the one choice, and an operator can make it from Ops.
    /// </summary>
    public const string LinePolling = "odds.line_polling";

    public const string LinePollingScheduled = "Scheduled";
    public const string LinePollingManual = "Manual";

    /// <summary>
    /// Whose database this is (ADR 0035): the id and name from the owner file, written by the first
    /// signed journal export or import. A journal file stamped with another id is refused. Neither
    /// travels as a setting (<c>JournalFile.OwnerSettings</c>), and the signing key is never stored.
    /// </summary>
    public const string OwnerId = "owner.id";

    public const string OwnerName = "owner.name";

    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;

    /// <summary>When the value was last written; a journal import keeps the newer of two.</summary>
    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>
/// A journal row that was deleted, kept so a merge can tell "deleted here" from "never seen
/// here" (ADR 0025). Without it, an import would bring a deleted bet back from the other
/// machine's file every time.
/// </summary>
public class JournalTombstone
{
    public const string EntryKind = "entry";
    public const string ParlayKind = "parlay";

    /// <summary>The <see cref="JournalEntry.SyncId"/> or <see cref="Parlay.Id"/> that was deleted.</summary>
    public Guid SyncId { get; set; }

    /// <summary><see cref="EntryKind"/> or <see cref="ParlayKind"/>.</summary>
    public string Kind { get; set; } = EntryKind;

    public DateTime DeletedAtUtc { get; set; }
}

public enum JournalAuditAction
{
    Created,
    Updated,
    Deleted,
    Imported
}

/// <summary>
/// One change to a journal row, as it was before and after (ADR 0025). Append-only, written by
/// the context's interceptor on every save, so no writer can forget it. Nothing on the desk
/// reads it yet: it is there for the day an entry is not what the operator remembers.
/// </summary>
public class JournalAudit
{
    public long Id { get; set; }

    /// <summary>The row's portable identity: an entry's <see cref="JournalEntry.SyncId"/> or a parlay's id.</summary>
    public Guid EntrySyncId { get; set; }

    /// <summary><see cref="JournalTombstone.EntryKind"/> or <see cref="JournalTombstone.ParlayKind"/>.</summary>
    public string Entity { get; set; } = JournalTombstone.EntryKind;

    public JournalAuditAction Action { get; set; }
    public DateTime AtUtc { get; set; }

    /// <summary>The machine that made the change: <see cref="Environment.MachineName"/>.</summary>
    public string Machine { get; set; } = string.Empty;

    /// <summary>The row's columns before the change, as JSON; null for a row just created.</summary>
    public string? Before { get; set; }

    /// <summary>The row's columns after the change, as JSON; null for a row deleted.</summary>
    public string? After { get; set; }
}

public enum DataTransferKind
{
    SnapshotPublished,
    SnapshotRestored,
    JournalExported,
    JournalImported
}

/// <summary>
/// A time this machine sent data to, or took data from, its other machine: a snapshot published
/// or restored, a journal file written or read (ADR 0025). The journal jobs write it; the
/// snapshot scripts add theirs where the table exists.
/// </summary>
public class DataTransfer
{
    public long Id { get; set; }
    public DataTransferKind Kind { get; set; }
    public DateTime AtUtc { get; set; }
    public string Machine { get; set; } = string.Empty;

    /// <summary>What moved, as JSON: counts, the snapshot's <c>takenAtUtc</c>, the file name.</summary>
    public string? Detail { get; set; }
}
