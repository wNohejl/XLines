using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// Basketball's state: the log grouped by period rather than by drive, which period is open, and
/// the live region's words for a play just landed. The court and the game flow read the plays held
/// themselves (CourtGraphic, GameFlow); nothing here is football's.
/// </summary>
public partial class GamecastPanel
{
    /// <summary>The key of the plays no period holds; no period is numbered this.</summary>
    private const int NoPeriod = 0;

    /// <summary>Each period's plays held, in sequence order, by period (<see cref="NoPeriod"/> for a play without one).</summary>
    private Dictionary<int, List<GamecastPlay>> _byPeriod = [];

    /// <summary>The periods held, in order, <see cref="NoPeriod"/> last.</summary>
    private IReadOnlyList<int> _periods = [];

    /// <summary>Whether a play held carries a score, so the game flow has a line to draw.</summary>
    private bool _hasFlow;

    /// <summary>The period the operator opened; until they open one, the latest.</summary>
    private int? _openPeriod;
    private bool _periodChosen;

    /// <summary>
    /// Rebuilds the period index from <see cref="_plays"/>, with the drive indexes (a load, an
    /// append): a render looks a period's plays up rather than filtering the game's four hundred.
    /// </summary>
    private void ReindexPeriods()
    {
        var byPeriod = new Dictionary<int, List<GamecastPlay>>();
        var scored = false;

        foreach (var play in _plays)
        {
            var period = PeriodKey(play);
            if (!byPeriod.TryGetValue(period, out var list))
                byPeriod[period] = list = [];
            list.Add(play);
            scored |= play.HomeScore is not null && play.AwayScore is not null;
        }

        _byPeriod = byPeriod;
        _periods = byPeriod.Keys.OrderBy(k => k == NoPeriod ? int.MaxValue : k).ToList();
        _hasFlow = scored;
    }

    /// <summary>The timeouts an NBA side starts a game with: the strip's pips, where the provider states how many are left.</summary>
    private const int CourtTimeouts = 7;

    /// <summary>Each side's team fouls in the period being played, held per list of plays, which is swapped whole.</summary>
    private (List<GamecastPlay> Of, TeamFouls? Fouls) _courtFouls;

    private TeamFouls? CourtFouls()
    {
        if (!ReferenceEquals(_courtFouls.Of, _plays) && _header is { } header)
            _courtFouls = (_plays, CourtTelemetry.Fouls(_plays, header.Home.Id, header.Away.Id));

        return _courtFouls.Fouls;
    }

    /// <summary>The shots the court places, by sequence, held per list of plays: what the court can pin.</summary>
    private (List<GamecastPlay>? Of, HashSet<long> Shots) _placed = (null, []);

    /// <summary>Whether a play is a shot the court places (CourtTelemetry.Shots), so choosing it pins the court.</summary>
    private bool PlacedShot(long sequence)
    {
        if (!ReferenceEquals(_placed.Of, _plays) && _header is { } header)
            _placed = (_plays, CourtTelemetry.Shots(_plays, header.Home.Id, header.Away.Id).Select(s => s.Sequence).ToHashSet());

        return _placed.Shots.Contains(sequence);
    }

    /// <summary>The period a play is filed under in the log: its own, else <see cref="NoPeriod"/>.</summary>
    private static int PeriodKey(GamecastPlay play) => play.Period is int p && p > 0 ? p : NoPeriod;

    /// <summary>The latest period with a play held: the one open until another is chosen.</summary>
    private int? LatestPeriod
    {
        get
        {
            for (var i = _periods.Count - 1; i >= 0; i--)
            {
                if (_periods[i] != NoPeriod)
                    return _periods[i];
            }

            return _periods.Count > 0 ? _periods[0] : null;
        }
    }

    /// <summary>The period open in the log: the operator's, else the latest — the quarter being played, or a final's last.</summary>
    private int? OpenPeriod => _periodChosen ? _openPeriod : LatestPeriod;

    /// <summary>One period open at a time, as one drive is; pressing the open one closes it.</summary>
    private void TogglePeriod(int period)
    {
        var open = OpenPeriod;
        _periodChosen = true;
        _openPeriod = open == period ? null : period;
    }

    /// <summary>A play chosen on the court or the chart: its period opens in the log, if it is not already open.</summary>
    private void OpenPeriodOf(GamecastPlay play)
    {
        var period = PeriodKey(play);
        if (OpenPeriod == period)
            return;

        _periodChosen = true;
        _openPeriod = period;
    }

    /// <summary>A period's heading in the log: "1st quarter", "Overtime", or "Other plays".</summary>
    private string PeriodName(int period)
        => period == NoPeriod ? "Other plays" : Periods.Name(_header?.SportKey, period);

    /// <summary>The score a period left, away first as the title has it: "PHI 28–24 WSH". Null until a play of it carries one.</summary>
    private string? PeriodTally(List<GamecastPlay> held) => DriveTally(held);

    /// <summary>
    /// A basketball play in one sentence for the live region: who, its headline (else its
    /// sentence), and the score — "Derrick White: 3PT made, 23 ft. PHI 54, WSH 50." — so a make, a
    /// miss and the score it left are heard without looking.
    /// </summary>
    public static string CourtAnnouncement(GamecastPlay play, Game game)
    {
        ArgumentNullException.ThrowIfNull(play);
        ArgumentNullException.ThrowIfNull(game);

        var what = (CourtHeadline.For(play)?.Replace(" · ", ", ", StringComparison.Ordinal)
                    ?? play.Text ?? play.Type ?? "Play").Trim().TrimEnd('.');
        var who = CourtHeadline.Who(play);
        var line = who is null ? $"{what}." : $"{who}: {what}.";

        return play.AwayScore is { } a && play.HomeScore is { } h
            ? $"{line} {game.AwayTeam?.Abbrev} {a}, {game.HomeTeam?.Abbrev} {h}."
            : line;
    }
}
