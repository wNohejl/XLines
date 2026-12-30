using XLines.Core.Entities;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// A final watched unspoiled: the game as it had been played by the cursor's play, so that every
/// reader in the window is handed that game and none has to hide anything itself. The Vue desk's
/// <c>lib/gamecast/unspoiled.js</c>.
/// </summary>
public static class UnspoiledGame
{
    /// <summary>
    /// The plays at or before <paramref name="sequence"/> and the drives begun by it. A drive is over
    /// once no play the field draws is left in it: a timeout filed after its last snap does not keep it
    /// open. Null, with no play to stand on, holds nothing.
    /// </summary>
    /// <param name="driveOf">The drive each play is filed under, by <see cref="GamecastPlay.Id"/>; one under none is absent.</param>
    public static (List<GamecastPlay> Plays, IReadOnlyList<GamecastDrive> Drives) Until(
        IReadOnlyList<GamecastPlay> plays, IReadOnlyList<GamecastDrive> drives, IReadOnlyDictionary<long, int> driveOf, long? sequence)
    {
        if (sequence is not { } until)
            return ([], []);

        var known = drives.Select(d => d.Sequence).ToHashSet();

        // A play filed by its place between two snaps keeps its drive though the later one is cut.
        var cut = plays.Where(p => p.Sequence <= until)
            .Select(p => driveOf.TryGetValue(p.Id, out var drive) && known.Contains(drive) && p.DriveSeq != drive ? p with { DriveSeq = drive } : p)
            .ToList();
        var toCome = plays.Where(p => p.Sequence > until && GamecastTelemetry.Draws(p) && driveOf.ContainsKey(p.Id))
            .Select(p => driveOf[p.Id]).ToHashSet();

        var begun = cut.ToLookup(p => p.DriveSeq);
        var held = drives.Where(d => begun.Contains(d.Sequence))
            .Select(d => toCome.Contains(d.Sequence) ? UnderWay(d, begun[d.Sequence]) : d)
            .ToList();
        return (cut, GamecastDrives.WithSpans(held, cut));
    }

    /// <summary>
    /// A drive the cursor is still inside, as it stood then: what it came to, how far it went and how
    /// long it took are ESPN's word on the whole of it, so they wait until it is over.
    /// </summary>
    private static GamecastDrive UnderWay(GamecastDrive drive, IEnumerable<GamecastPlay> plays) => drive with
    {
        IsCurrent = true,
        IsScore = false,
        Description = null,
        Result = null,
        Yards = null,
        TimeElapsed = null,
        EndPeriod = null,
        EndClock = null,
        EndYardLine = null,
        OffensivePlays = plays.Count(p => GamecastTelemetry.Draws(p) && !GamecastTelemetry.IsKick(p.Type ?? string.Empty)),
    };

    /// <summary>Each side's points by period, from the score the last play of each left.</summary>
    public static (IReadOnlyList<int> Home, IReadOnlyList<int> Away) LinescoreOf(IReadOnlyList<GamecastPlay> plays)
    {
        var ends = new SortedDictionary<int, (int Home, int Away)>();
        foreach (var play in plays)
        {
            if (play is { Period: > 0 and { } period, HomeScore: { } home, AwayScore: { } away })
                ends[period] = (home, away);
        }

        var last = ends.Count > 0 ? ends.Keys.Last() : 0;
        var (homeLine, awayLine) = (new List<int>(last), new List<int>(last));
        var before = (Home: 0, Away: 0);
        for (var period = 1; period <= last; period++)
        {
            var now = ends.TryGetValue(period, out var end) ? end : before;
            homeLine.Add(now.Home - before.Home);
            awayLine.Add(now.Away - before.Away);
            before = now;
        }

        return (homeLine, awayLine);
    }

    /// <summary>
    /// The header as of a play: its score, its line, its clock and its words. That the game is over is
    /// known to whoever chose to watch it, so the status stands; the close was set before it began.
    /// </summary>
    /// <param name="plays">Cut already (<see cref="Until"/>).</param>
    public static GamecastHeader HeaderAsOf(GamecastHeader header, IReadOnlyList<GamecastPlay> plays, GamecastAsOf? asOf)
    {
        var last = plays.Count > 0 ? plays[^1] : null;
        var (home, away) = LinescoreOf(plays);
        return header with
        {
            HomeScore = asOf?.Home,
            AwayScore = asOf?.Away,
            HomeLinescore = home,
            AwayLinescore = away,
            Period = asOf?.Period,
            DisplayClock = asOf?.Clock,
            ClockSeconds = last?.ClockSeconds,
            StatusDetail = null,
            LastPlay = last?.Text ?? last?.Type,
            LastPlayAthletes = [],
            PossessionTeamId = null,
            PossessionText = null,
            Down = null,
            Distance = null,
            DownDistanceText = null,
            YardLine = last?.End?.YardLine,
            IsRedZone = null,
            HomeTimeouts = null,
            AwayTimeouts = null,
        };
    }

    /// <summary>
    /// The bets as they stood: open, whatever they came to. Copies, since the panel's own rows are the
    /// journal's; where each stands is then worded by <c>BetStanding</c> against the score at the play,
    /// as for a game that is on.
    /// </summary>
    public static IReadOnlyList<JournalEntry> BetsAsOf(IReadOnlyList<JournalEntry> bets) => bets.Select(bet => new JournalEntry
    {
        Id = bet.Id,
        SyncId = bet.SyncId,
        GameId = bet.GameId,
        Game = bet.Game,
        Market = bet.Market,
        Outcome = bet.Outcome,
        PlayerId = bet.PlayerId,
        Player = bet.Player,
        FreeTextMarket = bet.FreeTextMarket,
        Book = bet.Book,
        LineTaken = bet.LineTaken,
        PriceTaken = bet.PriceTaken,
        ManualPrice = bet.ManualPrice,
        Stake = bet.Stake,
        PlacedAt = bet.PlacedAt,
        Result = EntryResult.Pending,
        ClosingPrice = bet.ClosingPrice,
        ClosingPoints = bet.ClosingPoints,
        ClosingBook = bet.ClosingBook,
        ClosingSnapshotId = bet.ClosingSnapshotId,
        ClosingCapturedAt = bet.ClosingCapturedAt,
        ClosingFairProbability = bet.ClosingFairProbability,
        ClosingFairBasis = bet.ClosingFairBasis,
        Note = bet.Note,
        KeptMoments = bet.KeptMoments,
        ParlayGroupId = bet.ParlayGroupId,
        Parlay = bet.Parlay,
    }).ToList();
}
