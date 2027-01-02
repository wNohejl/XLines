using Microsoft.EntityFrameworkCore;
using XLines.Core.Entities;
using XLines.Data;

namespace XLines.Ingestion.Services;

/// <summary>
/// What the journal here holds that no journal file written from here does: the bets and parlays
/// added, changed, settled or deleted since the last export, and when the first of them was.
/// </summary>
/// <param name="ExportedAtUtc">The last export from this database; null when it has made none.</param>
public sealed record JournalAhead(int Bets, int Parlays, DateTime OldestChangeUtc, DateTime? ExportedAtUtc)
{
    /// <summary>
    /// Read from the audit, not from <c>UpdatedAtUtc</c>: a row an import brought keeps the time the
    /// other machine gave it, which can be later than the last export here, yet it is in that
    /// machine's file already. The audit marks it <see cref="JournalAuditAction.Imported"/>.
    ///
    /// <para>
    /// Null when nothing is ahead, and on a desk whose data has never travelled (no row in
    /// <c>DataTransfers</c>): it has no other machine and no private repository to be behind.
    /// Operator settings are not audited, so a changed setting is not counted.
    /// </para>
    /// </summary>
    public static async Task<JournalAhead?> ReadAsync(XLinesDbContext db, CancellationToken ct = default)
    {
        if (!await db.DataTransfers.AnyAsync(ct))
            return null;

        var exported = await db.DataTransfers
            .Where(t => t.Kind == DataTransferKind.JournalExported)
            .MaxAsync(t => (DateTime?)t.AtUtc, ct);

        var changed = await db.JournalAudit
            .Where(a => a.Action != JournalAuditAction.Imported && (exported == null || a.AtUtc >= exported))
            .GroupBy(a => a.Entity)
            .Select(g => new { Entity = g.Key, Rows = g.Select(a => a.EntrySyncId).Distinct().Count(), Oldest = g.Min(a => a.AtUtc) })
            .ToListAsync(ct);

        return changed.Count == 0
            ? null
            : new JournalAhead(
                changed.Where(c => c.Entity == JournalTombstone.EntryKind).Sum(c => c.Rows),
                changed.Where(c => c.Entity == JournalTombstone.ParlayKind).Sum(c => c.Rows),
                changed.Min(c => c.Oldest),
                exported);
    }
}
