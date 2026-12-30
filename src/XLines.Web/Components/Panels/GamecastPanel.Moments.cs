using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The plays that mattered to the operator's bets on this game (<see cref="BetMoments"/>): those that
/// turned one, worked out from the score each play left, and those kept against one in the journal. A
/// visitor's window holds no bets, so it has none of either (ADR 0018).
/// </summary>
public partial class GamecastPanel
{
    private (object Bets, int Game, IReadOnlyList<OwnBet> Own)? _ownBets;

    private IReadOnlyList<OwnBet> OwnBets()
    {
        if (_header is not { } header || _bets.Count == 0)
            return [];

        if (_ownBets is not { } kept || !ReferenceEquals(kept.Bets, _bets) || kept.Game != header.GameId)
            _ownBets = kept = (_bets, header.GameId, _bets.Select(b => OwnBet.Of(b, _game)).ToList());
        return kept.Own;
    }

    private static readonly IReadOnlyDictionary<long, IReadOnlyList<BetMoment>> NoMoments = new Dictionary<long, IReadOnlyList<BetMoment>>();

    private (object Bets, object Walk, IReadOnlyDictionary<long, IReadOnlyList<BetMoment>> Placed)? _own;

    /// <summary>The moments of the whole game, each by the play the graphic can show it on.</summary>
    private IReadOnlyDictionary<long, IReadOnlyList<BetMoment>> OwnMoments()
    {
        var bets = OwnBets();
        if (bets.Count == 0 || _header is not { } header)
            return NoMoments;

        object walk = Shape.HasDrives ? Steppable() : CourtShots();
        if (_own is { } kept && ReferenceEquals(kept.Bets, bets) && ReferenceEquals(kept.Walk, walk))
            return kept.Placed;

        var on = Shape.HasDrives ? Steppable().Select(p => p.Sequence).ToList() : CourtShots().Select(s => s.Sequence).ToList();
        var (home, away) = (header.Home.Abbrev, header.Away.Abbrev);
        var placed = BetMoments.Place([.. BetMoments.Of(bets, WholePlays, home, away), .. BetMoments.KeptOf(bets, home, away)], on);
        _own = (bets, walk, placed);
        return placed;
    }

    private (object Placed, long Until, IReadOnlyDictionary<long, bool> Marks)? _ownMarks;

    /// <summary>The operator's own marks on the timeline, true for a play kept, of what the game has come to.</summary>
    private IReadOnlyDictionary<long, bool> OwnMarks()
    {
        var placed = OwnMoments();
        if (_ownMarks is { } kept && ReferenceEquals(kept.Placed, placed) && kept.Until == Until)
            return kept.Marks;

        var marks = new Dictionary<long, bool>();
        foreach (var (sequence, moments) in placed)
        {
            var known = moments.Where(m => m.Sequence <= Until).ToList();
            if (known.Count > 0)
                marks[sequence] = known.Any(m => m.Kept);
        }

        _ownMarks = (placed, Until, marks);
        return marks;
    }

    private (object Bets, IReadOnlyList<JournalEntry> Open)? _betsAsOf;

    /// <summary>The bets the window shows: as they stood, all open, while the game is watched unspoiled.</summary>
    private IReadOnlyList<JournalEntry> BetsShown()
    {
        if (!Unspoiled)
            return _bets;

        if (_betsAsOf is not { } kept || !ReferenceEquals(kept.Bets, _bets))
            _betsAsOf = kept = (_bets, UnspoiledGame.BetsAsOf(_bets));
        return kept.Open;
    }

    /// <summary>The play stood on, where the journal can keep it: one of this game's, held here.</summary>
    private long? KeepablePlay => _chosenPlay is { } chosen && _playsOf == GameId && _plays.Any(p => p.Sequence == chosen) ? chosen : null;

    /// <summary>
    /// A play was kept on a bet or let go: shown now, before the journal's own notice comes round. The list is
    /// swapped, as every list here is, so what is worked out from it is worked out again.
    /// </summary>
    private void OnMomentKept((int Bet, IReadOnlyList<KeptMoment> Moments) kept)
    {
        foreach (var bet in _bets.Where(b => b.Id == kept.Bet))
            bet.KeptMoments = [.. kept.Moments];
        _bets = [.. _bets];
    }

    /// <summary>The bets held here are behind the journal.</summary>
    private async Task RereadBetsAsync()
    {
        try
        {
            _bets = await Data.BetsAsync(GameId);
        }
        catch (Exception ex)
        {
            Log.LogWarning(ex, "The gamecast's bets did not refresh");
        }
    }
}
