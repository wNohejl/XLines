using System.Runtime.CompilerServices;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The Gamecast window's lists as its graphics are handed them (review 2026-12-09 §2.2): a list read
/// newest first, built once per list rather than once per render, and the <c>Version</c> a graphic is
/// stamped with (Snippets/RenderGate), which moves exactly when one of the lists behind it does.
///
/// <para>
/// Both rest on one rule of the window's: a list it holds is never changed in place. A load or an
/// append builds the next list aside and swaps it in, and an append replaces only the lists it
/// touched (the open drive's plays, the quarter being played), so a list's identity is its content.
/// The reversed copy is therefore keyed by the list itself, and lives exactly as long as it; and a
/// stamp is the identities of the lists it covers, so a render that swapped none of them hands a
/// graphic the stamp it already has and the graphic does not redraw.
/// </para>
/// </summary>
public static class GamecastLists
{
    private static readonly ConditionalWeakTable<List<GamecastPlay>, List<GamecastPlay>> Reversed = new();
    private static readonly ConditionalWeakTable<object, StrongBox<long>> Ids = new();
    private static long _next;

    /// <summary>The plays newest first: the same copy for the same list, however often it is drawn.</summary>
    public static List<GamecastPlay> NewestFirst(List<GamecastPlay> plays)
    {
        ArgumentNullException.ThrowIfNull(plays);
        return plays.Count < 2 ? plays : Reversed.GetValue(plays, static p => Enumerable.Reverse(p).ToList());
    }

    /// <summary>
    /// A stamp for the lists given: the same while every one of them is the same object, and a new
    /// value once any is replaced. A null counts as itself.
    /// </summary>
    public static long Stamp(params ReadOnlySpan<object?> lists)
    {
        // FNV-1a over the lists' numbers: an object is numbered once, the first time it is stamped.
        var hash = 14695981039346656037UL;
        foreach (var list in lists)
        {
            hash ^= (ulong)IdOf(list);
            hash *= 1099511628211UL;
        }

        return (long)hash;
    }

    private static long IdOf(object? list)
        => list is null ? 0 : Ids.GetValue(list, static _ => new StrongBox<long>(Interlocked.Increment(ref _next))).Value;
}
