using System.Text.Json;
using XLines.Core.Entities;
using XLines.Core.Sync;
using XLines.Data;
using XLines.Data.Changes;
using Microsoft.EntityFrameworkCore;

namespace XLines.Ingestion.Services;

/// <summary>Counts for one kind of row in an import's plan.</summary>
public sealed class MergeTally
{
    public int New { get; set; }
    public int Updated { get; set; }
    public int Deleted { get; set; }
    public int Unchanged { get; set; }
    public int Conflicts { get; set; }
    public int Unresolved { get; set; }

    public void Count(MergeAction action)
    {
        switch (action)
        {
            case MergeAction.Insert: New++; break;
            case MergeAction.Update: Updated++; break;
            case MergeAction.Delete: Deleted++; break;
            case MergeAction.Conflict: Conflicts++; break;
            default: Unchanged++; break;
        }
    }

    public override string ToString()
        => $"{New} new, {Updated} updated, {Deleted} deleted, {Unchanged} unchanged, {Conflicts} conflicts, {Unresolved} unresolved";
}

/// <summary>What an import did, or with <c>--dry-run</c> would do, and every row it could not decide or place.</summary>
public sealed class JournalImportPlan
{
    public MergeTally Entries { get; } = new();
    public MergeTally Parlays { get; } = new();
    public MergeTally Settings { get; } = new();

    /// <summary>Rows changed on both machines at the same moment, left as they are here.</summary>
    public List<string> Conflicts { get; } = [];

    /// <summary>Games and players the file names that this database does not hold, and what was done about each.</summary>
    public List<string> Unresolved { get; } = [];

    /// <summary>What the import found about the file's owner and signature (ADR 0035).</summary>
    public List<string> Owner { get; } = [];

    public bool Writes => new[] { Entries, Parlays, Settings }.Any(t => t.New + t.Updated + t.Deleted > 0);

    public IEnumerable<string> Lines()
    {
        foreach (var owner in Owner)
            yield return $"owner:    {owner}";

        yield return $"entries:  {Entries}";
        yield return $"parlays:  {Parlays}";
        yield return $"settings: {Settings}";

        foreach (var conflict in Conflicts)
            yield return $"conflict: {conflict}";

        foreach (var unresolved in Unresolved)
            yield return $"unresolved: {unresolved}";
    }
}

/// <summary>
/// The journal written to a file and merged back from one (ADR 0025): <c>--job journal:export</c>
/// and <c>--job journal:import</c>.
///
/// <para>
/// The export is every entry, parlay, deletion and travelling setting, with games and players
/// named by provider (<see cref="JournalFile"/>). The import resolves those names against this
/// database, decides each row with <see cref="JournalMerge"/>, and writes the result in one
/// transaction: a file that cannot be merged whole changes nothing. A game this database does
/// not hold is not guessed at; the entry comes in without one, and the report names the game,
/// so the operator can pull that day and import again, which then links it.
/// </para>
/// </summary>
public class JournalTransfer(XLinesDbContext db, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public const string ExportJob = "journal:export";
    public const string ImportJob = "journal:import";

    public const string Usage =
        "The journal travels as a file: --job journal:export --out data/personal/journal.json, then on the other machine "
        + "--job journal:import --in data/personal/journal.json [--dry-run true]. The file must not be one git would commit. "
        + "With an owner.json beside the file (or --owner <file>) the export is signed and the import checks it; "
        + "--allow-unsigned true takes a file from before signing.";

    /// <summary>A fallback match may move this far from the file's start: a rescheduled first pitch, not another day's game.</summary>
    public static readonly TimeSpan FallbackStartTolerance = TimeSpan.FromHours(12);

    // ---- Export --------------------------------------------------------------------------------

    public async Task<JournalFile> ReadAsync(CancellationToken ct = default)
    {
        // The moment before the first read, so a bet logged while the file is read is later than it
        // and still counts as not exported (JournalAhead).
        var exportedAt = JournalAuditInterceptor.At(_clock.GetUtcNow());

        var entries = await db.JournalEntries.AsNoTracking()
            .Include(e => e.Game).ThenInclude(g => g!.Sport)
            .Include(e => e.Game).ThenInclude(g => g!.HomeTeam)
            .Include(e => e.Game).ThenInclude(g => g!.AwayTeam)
            .Include(e => e.Player).ThenInclude(p => p!.Sport)
            .Include(e => e.Player).ThenInclude(p => p!.Team)
            .AsSplitQuery()
            .OrderBy(e => e.PlacedAt).ThenBy(e => e.SyncId)
            .ToListAsync(ct);

        var parlays = await db.Parlays.AsNoTracking().OrderBy(p => p.PlacedAt).ThenBy(p => p.Id).ToListAsync(ct);
        var tombstones = await db.JournalTombstones.AsNoTracking().OrderBy(t => t.DeletedAtUtc).ThenBy(t => t.SyncId).ToListAsync(ct);
        var settings = await db.AppSettings.AsNoTracking().OrderBy(s => s.Key).ToListAsync(ct);

        return new JournalFile
        {
            ExportedAtUtc = exportedAt,
            Machine = Environment.MachineName,
            Entries = entries.Select(ToFile).ToList(),
            Parlays = parlays.Select(p => new JournalFileParlay
            {
                Id = p.Id,
                UpdatedAtUtc = p.UpdatedAtUtc,
                Book = p.Book,
                Stake = p.Stake,
                PriceQuoted = p.PriceQuoted,
                PlacedAt = p.PlacedAt,
                Result = p.Result,
                Payout = p.Payout,
                SettledAt = p.SettledAt,
                Note = p.Note
            }).ToList(),
            Tombstones = tombstones.Select(t => new JournalFileTombstone(t.SyncId, t.Kind, t.DeletedAtUtc)).ToList(),
            Owner = OwnerOf(settings),
            Settings = settings.Where(s => JournalFile.Travels(s.Key))
                .Select(s => new JournalFileSetting(s.Key, s.Value, s.UpdatedAtUtc)).ToList()
        };
    }

    /// <summary>Writes the journal to <paramref name="path"/>, refusing a path git would commit, and logs the transfer.</summary>
    public Task<string> ExportAsync(string path, CancellationToken ct = default) => ExportAsync(path, null, ct);

    /// <summary>
    /// The same, signed by <paramref name="owner"/> (ADR 0035), or by the owner file beside
    /// <paramref name="path"/> when none is given. With neither, the file is written unsigned, as
    /// a desk with no owner file always has. A database stamped as someone else's is refused; one
    /// not yet stamped takes the owner's id and name.
    /// </summary>
    public async Task<string> ExportAsync(string path, JournalOwner? owner, CancellationToken ct = default)
    {
        if (RepositoryGuard.Refusal(path) is { } refusal)
            throw new InvalidOperationException(refusal);

        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        owner ??= JournalOwner.Beside(full);
        if (owner is not null)
            await ClaimAsync(owner, "exported", ct);

        var file = await ReadAsync(ct);

        // Written beside itself and moved, so a failed write never replaces the last good file.
        var partial = full + ".partial";
        await File.WriteAllTextAsync(partial, owner is null ? file.Serialize() : file.SerializeSigned(owner), ct);
        File.Move(partial, full, overwrite: true);

        db.DataTransfers.Add(Transfer(DataTransferKind.JournalExported, new
        {
            file = Path.GetFileName(full),
            owner = owner?.Id,
            signed = owner is not null,
            entries = file.Entries.Count,
            parlays = file.Parlays.Count,
            tombstones = file.Tombstones.Count,
            settings = file.Settings.Count
        }, file.ExportedAtUtc));
        await db.SaveChangesAsync(ct);

        return $"Journal written: {full}. {file.Entries.Count} entries, {file.Parlays.Count} parlays, "
               + $"{file.Tombstones.Count} deletions, {file.Settings.Count} settings. "
               + (owner is null ? "Unsigned: no owner file." : $"Signed by {owner.Stamp}.");
    }

    // ---- Owner (ADR 0035) ----------------------------------------------------------------------

    private static OwnerStamp? OwnerOf(IEnumerable<AppSetting> settings)
    {
        var byKey = settings.Where(s => JournalFile.OwnerSettings.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Value);
        return byKey.TryGetValue(AppSetting.OwnerId, out var id) && Guid.TryParse(id, out var parsed)
            ? new OwnerStamp(parsed, byKey.GetValueOrDefault(AppSetting.OwnerName) ?? string.Empty)
            : null;
    }

    private async Task<OwnerStamp?> DatabaseOwnerAsync(CancellationToken ct)
        => OwnerOf(await db.AppSettings.AsNoTracking()
            .Where(s => s.Key == AppSetting.OwnerId || s.Key == AppSetting.OwnerName).ToListAsync(ct));

    /// <summary>
    /// Stages this database's stamp as <paramref name="owner"/>'s where it has none, and refuses
    /// where it is someone else's. Returns whether the stamp is new. The caller saves.
    /// </summary>
    private async Task<bool> StageClaimAsync(JournalOwner owner, string done, CancellationToken ct)
    {
        var held = await DatabaseOwnerAsync(ct);

        if (held is not null && held.Id != owner.Id)
            throw new InvalidOperationException(
                $"This database is {held}'s, and the owner file is {owner.Stamp}'s. Nothing was {done}: "
                + "one database holds one person's journal. Point the job at your own database, or use your own owner file.");

        if (held is not null)
            return false;

        db.AppSettings.Add(new AppSetting { Key = AppSetting.OwnerId, Value = owner.Id.ToString() });
        db.AppSettings.Add(new AppSetting { Key = AppSetting.OwnerName, Value = owner.Name });
        return true;
    }

    private async Task ClaimAsync(JournalOwner owner, string done, CancellationToken ct)
    {
        if (await StageClaimAsync(owner, done, ct))
            await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Whether the file may be merged here, decided before any row is looked at: with an owner
    /// file, the journal must be that owner's and signed with their key; without one, it must at
    /// least not be stamped as someone else's than this database. Throws the refusal; returns
    /// what to say otherwise.
    /// </summary>
    private async Task<string> AdmitAsync(string text, JournalFile file, JournalOwner? owner, bool allowUnsigned, CancellationToken ct)
    {
        var held = await DatabaseOwnerAsync(ct);
        var mine = owner?.Stamp ?? held;

        if (file.Owner is { } theirs && mine is not null && theirs.Id != mine.Id)
            throw new InvalidOperationException(
                $"This journal file is {theirs}'s, and this desk is {mine}'s. Nothing was merged.");

        if (owner is null)
            return file.Signature is null
                ? "unsigned file, and no owner file here; merged as it is."
                : $"signed by {file.Owner}; not checked, there is no owner file here.";

        if (file.Signature is null)
            return allowUnsigned
                ? "unsigned file, taken because --allow-unsigned was given."
                : throw new InvalidOperationException(
                    "This journal file is not signed, and this desk has an owner file. A file from before signing is taken once with "
                    + "--allow-unsigned true (restore-journal.ps1 -AllowUnsigned); publish again from the other machine to sign it.");

        if (file.Owner is null || !owner.Verifies(JournalOwner.Canonical(text), file.Signature))
            throw new InvalidOperationException(
                $"This journal file's signature is not {owner.Stamp}'s: it was changed after it was signed, or signed with another key. Nothing was merged.");

        return $"signed by {owner.Stamp}; signature verified.";
    }

    private static JournalFileEntry ToFile(JournalEntry e) => new()
    {
        SyncId = e.SyncId,
        UpdatedAtUtc = e.UpdatedAtUtc,
        Game = e.Game is { } g ? new GameReference(
            g.Sport!.Key, new Dictionary<string, string>(g.ExternalIds), g.StartsAt.ToUniversalTime(),
            Team(g.HomeTeam!), Team(g.AwayTeam!), g.DoubleHeaderGame) : null,
        Player = e.Player is { } p ? new PlayerReference(
            p.Sport!.Key, p.FullName, new Dictionary<string, string>(p.ExternalIds), p.Team?.Name) : null,
        ParlayId = e.ParlayGroupId,
        Market = e.Market,
        Outcome = e.Outcome,
        FreeTextMarket = e.FreeTextMarket,
        Book = e.Book,
        LineTaken = e.LineTaken,
        PriceTaken = e.PriceTaken,
        ManualPrice = e.ManualPrice,
        Stake = e.Stake,
        PlacedAt = e.PlacedAt,
        Result = e.Result,
        Payout = e.Payout,
        SettledAt = e.SettledAt,
        ClosingCapturedAt = e.ClosingCapturedAt,
        ClosingPrice = e.ClosingPrice,
        ClosingPoints = e.ClosingPoints,
        ClosingBook = e.ClosingBook,
        ClosingFairProbability = e.ClosingFairProbability,
        ClosingFairBasis = e.ClosingFairBasis,
        Note = e.Note,
        KeptMoments = [.. e.KeptMoments]
    };

    private static TeamReference Team(Team t) => new(t.Name, t.Abbrev, new Dictionary<string, string>(t.ExternalIds));

    // ---- Import --------------------------------------------------------------------------------

    /// <summary>Merges the file at <paramref name="path"/> into this journal, or with <paramref name="dryRun"/> only says what it would do.</summary>
    public Task<JournalImportPlan> ImportAsync(string path, bool dryRun, CancellationToken ct = default)
        => ImportAsync(path, dryRun, null, false, ct);

    /// <summary>
    /// The same, checked against <paramref name="owner"/> (ADR 0035), or the owner file beside
    /// <paramref name="path"/> when none is given: the file must be that owner's and carry their
    /// signature, unless <paramref name="allowUnsigned"/> takes one written before signing.
    /// </summary>
    public async Task<JournalImportPlan> ImportAsync(string path, bool dryRun, JournalOwner? owner, bool allowUnsigned, CancellationToken ct = default)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
            throw new FileNotFoundException($"No journal file at {full}. Export one on the other machine (--job {ExportJob}) and copy it here.", full);

        var text = await File.ReadAllTextAsync(full, ct);
        var file = JournalFile.Parse(text);

        owner ??= JournalOwner.Beside(full);
        var admitted = await AdmitAsync(text, file, owner, allowUnsigned, ct);

        var plan = await MergeAsync(file, Path.GetFileName(full), dryRun, owner, ct);
        plan.Owner.Insert(0, admitted);
        return plan;
    }

    /// <summary>Merges a file already read. All in one transaction, retried whole if the connection drops.</summary>
    public Task<JournalImportPlan> MergeAsync(JournalFile file, string? fileName, bool dryRun, CancellationToken ct = default)
        => MergeAsync(file, fileName, dryRun, null, ct);

    private async Task<JournalImportPlan> MergeAsync(JournalFile file, string? fileName, bool dryRun, JournalOwner? owner, CancellationToken ct)
    {
        if (dryRun)
        {
            db.ChangeTracker.Clear();
            var plan = await PlanAsync(file, ct);
            if (owner is not null && await DatabaseOwnerAsync(ct) is null)
                plan.Owner.Add($"this database would be stamped as {owner.Stamp}'s.");
            db.ChangeTracker.Clear();
            return plan;
        }

        var strategy = db.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // The plan writes whole rows from what it read, the kept plays' list among them. A play
            // kept on either desk while it is worked out would be written over, so the entries are
            // held first, in id order; a writer of one waits for the import and reads what it left.
            await db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "JournalEntries" ORDER BY "Id" FOR UPDATE""", ct);

            var plan = await PlanAsync(file, ct);

            // The stamp goes in with the merge, so a file that cannot be merged claims nothing.
            if (owner is not null && await StageClaimAsync(owner, "merged", ct))
                plan.Owner.Add($"this database is now stamped as {owner.Stamp}'s.");

            db.DataTransfers.Add(Transfer(DataTransferKind.JournalImported, new
            {
                file = fileName,
                owner = file.Owner?.Id,
                signed = file.Signature is not null,
                exportedAtUtc = file.ExportedAtUtc,
                from = file.Machine,
                entries = Tally(plan.Entries),
                parlays = Tally(plan.Parlays),
                settings = Tally(plan.Settings),
                conflicts = plan.Conflicts.Count
            }));

            db.ImportingJournal = true;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            finally
            {
                db.ImportingJournal = false;
            }

            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
            return plan;
        });
    }

    /// <summary>
    /// Reads this journal, decides every row of the file, and stages the writes on the context
    /// without saving them. The caller saves (an import) or clears them (a dry run).
    /// </summary>
    private async Task<JournalImportPlan> PlanAsync(JournalFile file, CancellationToken ct)
    {
        var plan = new JournalImportPlan();

        var entries = await db.JournalEntries.ToDictionaryAsync(e => e.SyncId, ct);
        var parlays = await db.Parlays.ToDictionaryAsync(p => p.Id, ct);
        var tombstones = await db.JournalTombstones.ToDictionaryAsync(t => t.SyncId, ct);
        var settings = await db.AppSettings.ToDictionaryAsync(s => s.Key, ct);
        var resolver = new ReferenceResolver(db);

        // Deletions first, so a parlay the file deleted is gone before its legs are decided, and
        // so their tombstones carry the file's moment of deletion rather than the import's.
        var deletedHere = new HashSet<Guid>();

        foreach (var t in file.Tombstones)
        {
            if (tombstones.ContainsKey(t.SyncId))
                continue;

            if (t.Kind == JournalTombstone.ParlayKind)
            {
                var local = parlays.GetValueOrDefault(t.SyncId);
                var action = JournalMerge.Tombstone<ParlayContent>(local is null ? null : new Versioned<ParlayContent>(local.UpdatedAtUtc, ParlayContent.Of(local)), t.DeletedAtUtc);
                plan.Parlays.Count(action);

                if (action == MergeAction.Delete)
                {
                    // Its legs go with it, as a parlay deleted on the desk takes them.
                    foreach (var leg in entries.Values.Where(e => e.ParlayGroupId == local!.Id).ToList())
                    {
                        db.JournalEntries.Remove(leg);
                        entries.Remove(leg.SyncId);
                        deletedHere.Add(leg.SyncId);
                        plan.Entries.Deleted++;
                    }

                    db.Parlays.Remove(local!);
                    parlays.Remove(local!.Id);
                }

                // A deletion this database had not heard of is kept either way, so it travels on.
                if (action == MergeAction.Delete || local is null)
                    AddTombstone(t);
            }
            else
            {
                var local = entries.GetValueOrDefault(t.SyncId);
                var action = deletedHere.Contains(t.SyncId)
                    ? MergeAction.Unchanged
                    : JournalMerge.Tombstone<EntryContent>(local is null ? null : new Versioned<EntryContent>(local.UpdatedAtUtc, EntryContent.Of(local)), t.DeletedAtUtc);

                if (!deletedHere.Contains(t.SyncId))
                    plan.Entries.Count(action);

                if (action == MergeAction.Delete)
                {
                    db.JournalEntries.Remove(local!);
                    entries.Remove(local!.SyncId);
                }

                if (action == MergeAction.Delete || local is null)
                    AddTombstone(t);
            }
        }

        void AddTombstone(JournalFileTombstone t)
        {
            var row = new JournalTombstone { SyncId = t.SyncId, Kind = t.Kind, DeletedAtUtc = t.DeletedAtUtc };
            db.JournalTombstones.Add(row);
            tombstones[t.SyncId] = row;
        }

        // Parlays, so a leg's parlay is here before the leg is.
        foreach (var p in file.Parlays)
        {
            var local = parlays.GetValueOrDefault(p.Id);
            var incoming = new Versioned<ParlayContent>(p.UpdatedAtUtc, ParlayContent.Of(p));
            var action = JournalMerge.Row(
                local is null ? null : new Versioned<ParlayContent>(local.UpdatedAtUtc, ParlayContent.Of(local)),
                tombstones.GetValueOrDefault(p.Id)?.DeletedAtUtc, incoming);
            plan.Parlays.Count(action);

            switch (action)
            {
                case MergeAction.Insert:
                    var parlay = new Parlay { Id = p.Id, UpdatedAtUtc = p.UpdatedAtUtc };
                    incoming.Content.ApplyTo(parlay);
                    db.Parlays.Add(parlay);
                    parlays[p.Id] = parlay;
                    Resurrect(p.Id);
                    break;

                case MergeAction.Update:
                    incoming.Content.ApplyTo(local!);
                    local!.UpdatedAtUtc = p.UpdatedAtUtc;
                    break;

                case MergeAction.Conflict:
                    plan.Conflicts.Add($"{p.Describe()} ({p.Id}) was changed on both machines at {p.UpdatedAtUtc:O}; kept as it is here.");
                    break;
            }
        }

        foreach (var e in file.Entries)
        {
            var local = entries.GetValueOrDefault(e.SyncId);

            var game = await resolver.GameAsync(e.Game, ct);
            var player = await resolver.PlayerAsync(e.Player, ct);
            var gameUnresolved = e.Game is not null && game is null;
            var playerUnresolved = e.Player is not null && player is null;

            var content = JournalMerge.KeepKnownLinks(
                EntryContent.Of(e, game, player), local is null ? null : EntryContent.Of(local), gameUnresolved, playerUnresolved);
            var incoming = new Versioned<EntryContent>(e.UpdatedAtUtc, content);

            var action = JournalMerge.Entry(
                local is null ? null : new Versioned<EntryContent>(local.UpdatedAtUtc, EntryContent.Of(local)),
                tombstones.GetValueOrDefault(e.SyncId)?.DeletedAtUtc, incoming);

            // A leg whose parlay is not here has nowhere to go: alone it would read as a straight
            // bet at no stake.
            if (action is MergeAction.Insert or MergeAction.Update && e.ParlayId is { } parlayId && !parlays.ContainsKey(parlayId))
            {
                plan.Entries.Unresolved++;
                plan.Unresolved.Add($"{e.Describe()}: a leg of parlay {parlayId}, which this database does not hold; skipped.");
                continue;
            }

            plan.Entries.Count(action);

            // Said whenever the entry, as it stands after this import, lacks a game or player the
            // file named: brought in without it, or already here without it. Not for an entry that
            // stays deleted here.
            var lacks = (gameUnresolved && content.GameId is null) || (playerUnresolved && content.PlayerId is null);
            if (lacks && (local is not null || action is MergeAction.Insert))
            {
                plan.Entries.Unresolved++;
                var what = string.Join(" and ", new[]
                {
                    gameUnresolved ? $"game {e.Game}" : null,
                    playerUnresolved ? $"player {e.Player}" : null
                }.OfType<string>());
                plan.Unresolved.Add($"{e.Describe()}: {what} is not in this database; "
                                    + $"{(action is MergeAction.Insert or MergeAction.Update ? "kept without it" : "left as it is")}. "
                                    + "Pull that day's games, then import again to link it.");
            }

            switch (action)
            {
                case MergeAction.Insert:
                    var entry = new JournalEntry { SyncId = e.SyncId, UpdatedAtUtc = e.UpdatedAtUtc };
                    content.ApplyTo(entry);
                    entry.ClosingSnapshotId = await ClosingRowAsync(entry, ct);
                    db.JournalEntries.Add(entry);
                    entries[e.SyncId] = entry;
                    Resurrect(e.SyncId);
                    break;

                case MergeAction.Update:
                    var closeMoved = local!.ClosingCapturedAt != content.ClosingCapturedAt
                                     || local.ClosingBook != content.ClosingBook
                                     || local.ClosingPrice != content.ClosingPrice
                                     || local.GameId != content.GameId;
                    content.ApplyTo(local);
                    if (closeMoved)
                        local.ClosingSnapshotId = await ClosingRowAsync(local, ct);
                    local.UpdatedAtUtc = e.UpdatedAtUtc > local.UpdatedAtUtc ? e.UpdatedAtUtc : local.UpdatedAtUtc;
                    break;

                case MergeAction.Conflict:
                    plan.Conflicts.Add($"{e.Describe()} ({e.SyncId}) was changed on both machines at {e.UpdatedAtUtc:O}; kept as it is here.");
                    break;
            }
        }

        foreach (var s in file.Settings)
        {
            if (!JournalFile.Travels(s.Key))
                continue;

            var local = settings.GetValueOrDefault(s.Key);
            var action = JournalMerge.Row(
                local is null ? null : new Versioned<string>(local.UpdatedAtUtc, local.Value),
                null, new Versioned<string>(s.UpdatedAtUtc, s.Value));
            plan.Settings.Count(action);

            switch (action)
            {
                case MergeAction.Insert:
                    db.AppSettings.Add(new AppSetting { Key = s.Key, Value = s.Value, UpdatedAtUtc = s.UpdatedAtUtc });
                    break;
                case MergeAction.Update:
                    local!.Value = s.Value;
                    local.UpdatedAtUtc = s.UpdatedAtUtc;
                    break;
                case MergeAction.Conflict:
                    plan.Conflicts.Add($"setting {s.Key} is \"{local!.Value}\" here and \"{s.Value}\" in the file, both from {s.UpdatedAtUtc:O}; kept as it is here.");
                    break;
            }
        }

        return plan;

        // A row the file brings back after this database deleted it: the deletion is undone, so
        // the next export does not carry both.
        void Resurrect(Guid id)
        {
            if (tombstones.Remove(id, out var stone))
                db.JournalTombstones.Remove(stone);
        }
    }

    /// <summary>
    /// The close an imported entry was priced against, as this database numbers it. The file
    /// carries the close's values, which are what CLV reads; the row id is only this database's
    /// mark that the search is done (SettlementService), so it is looked up here, and left null
    /// where this database has no such close.
    /// </summary>
    private async Task<long?> ClosingRowAsync(JournalEntry entry, CancellationToken ct)
    {
        if (entry.GameId is not { } gameId || entry.ClosingCapturedAt is not { } at || entry.ClosingBook is not { } book)
            return null;

        var id = await db.ClosingLines.AsNoTracking()
            .Where(c => c.GameId == gameId && c.Book == book && c.Market == entry.Market
                        && c.Outcome == entry.Outcome && c.CapturedAt == at)
            .Select(c => (long?)c.Id)
            .FirstOrDefaultAsync(ct);

        return id;
    }

    private static object Tally(MergeTally t)
        => new { @new = t.New, updated = t.Updated, deleted = t.Deleted, unchanged = t.Unchanged, conflicts = t.Conflicts, unresolved = t.Unresolved };

    private DataTransfer Transfer(DataTransferKind kind, object detail, DateTime? at = null) => new()
    {
        Kind = kind,
        AtUtc = at ?? JournalAuditInterceptor.At(_clock.GetUtcNow()),
        Machine = Environment.MachineName,
        Detail = JsonSerializer.Serialize(detail, JournalFile.Json)
    };
}
