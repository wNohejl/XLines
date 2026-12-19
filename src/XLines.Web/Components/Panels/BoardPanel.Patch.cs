using XLines.Core.Analytics;
using XLines.Data.Changes;
using XLines.Data.CrossReference;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The Board's one-row patch (architecture review 2026-12-09 §2.3). A live poll that moves a score
/// writes the game and raises <c>games:{id}</c>; the whole board — seven to eleven reads, one of
/// them a scan of every stat line — used to be read again for it, about four times a minute while
/// games were on. Now the rows named are read alone (<see cref="IBoardData.RowAsync"/>) and put in
/// place of their old selves, so the grid keeps its rows, its sort, the open row and its take.
/// </summary>
public partial class BoardPanel
{
    /// <summary>
    /// The most games one notice may name and still be patched: each row is four to six reads, so
    /// past three the full load is as cheap and reads the tiles again too.
    /// </summary>
    public const int MostPatched = 3;

    /// <summary>
    /// The passing lines the last load named the quarterbacks from, read to this window's tier
    /// (ADR 0024) and handed back only to this window's own reads. Null before a load.
    /// </summary>
    private BoardPassing? _passing;

    /// <summary>The paid-only books of the last load, which the main-books tile is counted against after a patch.</summary>
    private IReadOnlyList<string>? _paidOnly;

    /// <summary>Full loads out and not yet back. A games notice heard meanwhile reloads rather than patches.</summary>
    private int _loadsOut;

    /// <summary>Counts the loads handed over, so a patch can tell one landed while it read.</summary>
    private int _handOvers;

    /// <summary>
    /// The games a refresh can be answered by patching, or null for the full load. Patchable when
    /// every token but the alerts addresses a game (<c>games:{id}</c>), no more than
    /// <see cref="MostPatched"/>, each already on the slate, after a load has handed over and with
    /// none in flight. A bare <c>games</c>, any odds notice (today's moves and every price tile
    /// follow the odds), a game not on the slate (it may have just come into the window) or a load
    /// still out all read the board again.
    /// </summary>
    private int[]? Patchable(IReadOnlySet<string> heard)
    {
        if (_loadsOut > 0 || _passing is null || _rows.Count == 0)
            return null;

        var rowsHeard = heard.Where(t => NoticeTokens.TopicOf(t) != DataTopics.Alerts).ToHashSet();

        return NoticeTokens.Addressed(rowsHeard, DataTopics.Games, MostPatched) is { } ids
               && ids.All(id => _rows.Exists(r => r.Game.Id == id))
            ? ids
            : null;
    }

    /// <summary>
    /// Reads the rows named and puts each where its game's row stands, in <c>_rows</c> and in the
    /// view, the lists themselves kept: the grid sorts them as before, so a row moves only when the
    /// value its sort column reads has changed. A status that moves a row between the phase gate's
    /// groups, or value that changes whether it is under the Value filter, refilters the rows in
    /// hand — no read. Outside <c>WithActivityAsync</c>, as the alert recount is: it neither cancels
    /// a load nor becomes the load Try again repeats.
    /// </summary>
    private async Task PatchAsync(int[] ids, bool alerts)
    {
        var at = _handOvers;
        var passing = _passing!;

        var reads = ids.Select(id => Data.RowAsync(id, passing, _reads.Gone)).ToList();
        var counted = alerts ? Data.AlertCountsAsync(_reads.Gone) : null;

        var rows = await Task.WhenAll(reads);

        if (counted is not null)
            (_alerts, _criticalAlerts) = await counted;

        // A load that handed over while these were read went out after the notice, so it already
        // holds what the notice was about; patching it with these could only take it back.
        if (_handOvers != at)
            return;

        // A game gone, or one a load has since taken off the slate: the board as a whole is the answer.
        if (rows.Any(r => r is null || !_rows.Exists(old => old.Game.Id == r.Game.Id)))
        {
            await LoadAsync();
            return;
        }

        var regroup = false;

        foreach (var row in rows)
        {
            var i = _rows.FindIndex(r => r.Game.Id == row!.Game.Id);
            var old = _rows[i];

            regroup |= Regroups(old, row!, _valueOnly);
            _rows[i] = row!;

            if (!ReferenceEquals(_visible, _rows) && _visible.FindIndex(r => r.Game.Id == row!.Game.Id) is var j and >= 0)
                _visible[j] = row!;
        }

        Recount();

        if (regroup)
        {
            BuildPhaseOptions();
            ApplyFilter();
            return;
        }

        _closing = _visible.Count(r => r.PricesAreClosing);
        _open = StillOpen(_open, _visible);
    }

    /// <summary>
    /// Whether a patched row can change which rows are in view, not only what one says: its game
    /// moved between the phase gate's groups, it gained or lost value (the Value key's count), or
    /// its value changed while the board is narrowed to value and ordered by it.
    /// </summary>
    public static bool Regroups(BoardRow old, BoardRow now, bool valueOnly)
        => old.Game.Status != now.Game.Status
           || old.BestEv > 0 != now.BestEv > 0
           || (valueOnly && old.BestEv != now.BestEv);
}
