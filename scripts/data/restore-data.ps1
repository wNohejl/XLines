<#
.SYNOPSIS
    Restore the owner's database snapshot into the local Docker Postgres, so this machine
    holds exactly the data the snapshot was taken from.

.DESCRIPTION
    Starts the dev Postgres if it is not running, waits for it to be healthy, then restores
    data/personal/snapshots/lineops.dump over the database. That folder is the clone of the
    owner's private repository lineops-journal (CLAUDE.md, "The journal"): ESPN's and MLB's data
    may not be redistributed, so this public repository carries no snapshot. Anyone else fills
    their own database instead, with the espn:range job or the Board's Date range key.

    The restore replaces the schema: existing tables are dropped and recreated from the archive,
    including the EF migration history, so the app starts against a database that matches the
    code the snapshot was taken with.

    Refuses to overwrite a database that already holds games unless -Force is given, because
    a restore is not a merge: whatever this machine ingested since the snapshot is replaced.

    The journal goes with the schema, and only data/personal/journal.json brings it back. So
    -Force is still refused while the database holds a bet, a parlay or a deletion that file does
    not have, or has an older copy of. Merge and publish them first (the refusal says how), or
    give them up with -DiscardJournal.

.PARAMETER InFile
    A dump somewhere other than data/personal/snapshots/lineops.dump. Its manifest, if any, is
    read from beside it (<file>.json).

.PARAMETER AllowUnsigned
    Take a snapshot whose manifest carries no signature, on a machine that has an owner file
    (ADR 0035): one published before signing, or a -DisplayableOnly one, which names no owner.
    Publish again from the other machine to sign it.

.PARAMETER DiscardJournal
    Restore although the journal here holds changes data/personal/journal.json does not. They are
    lost: nothing else has them.

.EXAMPLE
    git -C data/personal pull
    .\scripts\data\restore-data.ps1            # first time on a laptop
    .\scripts\data\restore-data.ps1 -Force     # replace local data with the latest snapshot

.EXAMPLE
    .\scripts\data\restore-data.ps1 -InFile D:\lineops.dump
#>
param(
    [string]$Container = "xlines-postgres",
    [string]$Database = "lineops",
    [string]$User = "lineops",
    [string]$InFile,
    [switch]$Force,
    [switch]$AllowUnsigned,
    [switch]$DiscardJournal
)

$ErrorActionPreference = "Stop"
. (Join-Path (Split-Path $PSScriptRoot -Parent) '_pg.ps1')
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$dump = if ($InFile) { $InFile } else { Join-Path (Join-Path (Join-Path (Join-Path $root 'data') 'personal') 'snapshots') 'lineops.dump' }

# No snapshot is the normal case for anyone but the owner: it travels only through the owner's
# private repository. A new desk fills itself from ESPN instead.
if (-not (Test-Path $dump -PathType Leaf)) {
    throw @"
No snapshot at $dump.
The snapshot is the owner's and lives in a private repository; this public one carries none. A new desk fills itself instead:
  the Board's Date range key on the desk, or
  dotnet run --project src/XLines.Worker -- --job espn:range --sport nfl --from <date> --to <date>
  (Docker: docker compose run --rm worker --job espn:range --sport nfl --from <date> --to <date>)
The owner: clone the private journal repository at data/personal and pull it, or name a dump with -InFile.
"@
}
$dump = (Resolve-Path $dump).Path

# Whose snapshot it is, and whether it is the one that was published (ADR 0035). Asked before
# Postgres is touched: a restore drops the schema, so a wrong or damaged dump is refused first.
$manifestFile = "$dump.json"
$manifestText = if (Test-Path -LiteralPath $manifestFile) { Get-Content -LiteralPath $manifestFile -Raw } else { $null }
$manifestData = if ($manifestText) { $manifestText | ConvertFrom-Json } else { $null }
$me = Get-Owner -Root $root
$theirs = if ($manifestData -and $manifestData.owner) { $manifestData.owner } else { $null }
$theirSignature = if ($manifestData -and $manifestData.signature) { "$($manifestData.signature)" } else { $null }
$sha = $null

if ($manifestData -and $manifestData.sha256) {
    $sha = Get-Sha256 $dump
    if ($sha -ne "$($manifestData.sha256)") { throw "The dump is not the one its manifest describes (SHA-256 $sha, manifest $($manifestData.sha256)): it was changed or cut short after it was published. Nothing was restored." }
}

if ($me -and $theirs -and "$($theirs.id)" -ne $me.Id) {
    throw "This snapshot is $($theirs.name)'s ($($theirs.id)), and this desk is $($me.Name)'s ($($me.Id)). Nothing was restored."
}

if ($theirSignature) {
    if (-not $sha -or -not $theirs) { throw "The manifest is signed but names no owner or hash to check the signature against. Nothing was restored." }
    if ($me) {
        if ((Get-OwnerSignature -Owner $me -Text (Get-SnapshotSigningText $me.Id $sha)) -cne $theirSignature) {
            throw "The snapshot's signature is not $($me.Name)'s: the manifest was changed after it was signed, or signed with another key. Nothing was restored."
        }
        Write-Host "Snapshot signed by $($me.Name) ($($me.Id)); signature verified."
    }
    else { Write-Host "Snapshot signed by $($theirs.name) ($($theirs.id)); not checked, there is no data/personal/owner.json here." }
}
elseif ($me) {
    # Whatever the manifest says of itself: an unsigned one could claim any tier, so a displayable
    # snapshot, which is never signed, is taken here only when asked for by name.
    if (-not $AllowUnsigned) {
        throw "This snapshot is not signed, and this desk has an owner file. One published before signing, or a -DisplayableOnly one, is taken with -AllowUnsigned; run publish-data.ps1 on the machine that has the data to sign it. Nothing was restored."
    }
    Write-Host "Unsigned snapshot, taken because -AllowUnsigned was given."
}
# The container enforces SCRAM for local connections too (docker-compose.yml's
# POSTGRES_INITDB_ARGS), so psql and pg_restore need the password. It comes from .env, the
# same place compose reads it, and reaches the tools through PGPASSWORD.
$pgPassword = Get-PgPassword $root
$pgEnv = "PGPASSWORD=$pgPassword"

# The SQL's answer, or a stop: a question about the journal that could not be answered is not a "no".
function Read-Database([string]$Sql) {
    $rows = Invoke-Native { $Sql | docker exec -i -e $pgEnv $Container psql -U $User -d $Database -X -q -A -t -v ON_ERROR_STOP=1 }
    if ($LASTEXITCODE -ne 0) { throw "Could not read the journal in this database (psql exit $LASTEXITCODE), so whether it is published is not known. Nothing was restored." }
    @($rows | Where-Object { $_ })
}

# PowerShell 7 reads a date-shaped JSON string as a DateTime; 5.1 leaves it a string.
function ConvertTo-UtcTicks($Value) {
    if ($Value -is [DateTime]) { return $Value.ToUniversalTime().Ticks }
    [DateTimeOffset]::Parse("$Value", [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal).UtcTicks
}

<#
    Refuses the restore while the journal here holds what data/personal/journal.json does not.
    Compared row by row with the file, by the id and time the merge itself goes by (ADR 0025), and
    not with the transfer log's last export: a restore empties that log, and an export can have
    gone to another file.
#>
function Assert-JournalPublished([switch]$Again) {
    $tables = @(Read-Database @'
select t from unnest(array['JournalEntries', 'Parlays', 'JournalTombstones', 'SavedGames']) t where to_regclass('public."' || t || '"') is not null;
'@)
    if ($tables -contains 'SavedGames') {
        $saved = [int]"$(Read-Database 'select count(*) from "SavedGames";')"
        if ($saved -gt 0 -and -not $Again) { Write-Warning "$saved game(s) saved for replay are in this database only. No file carries them, and the restore loses them." }
    }
    if ($tables -notcontains 'JournalEntries') { return }

    if ($tables -notcontains 'JournalTombstones') {
        # Before migration JournalSync a bet has no id to compare by.
        if ([int]"$(Read-Database 'select count(*) from "JournalEntries";')" -eq 0) { return }
        $lost = 'a journal from before migration JournalSync, which cannot be compared with the published file'
    }
    else {
        $published = @{}
        $file = Join-Path (Join-Path (Join-Path $root 'data') 'personal') 'journal.json'
        if (Test-Path -LiteralPath $file) {
            # As UTF-8 whatever the shell: 5.1 reads a file without a mark in the machine's code page.
            try { $journal = [IO.File]::ReadAllText($file) | ConvertFrom-Json }
            catch { throw "data/personal/journal.json could not be read as JSON, so it cannot bring this journal back: $($_.Exception.Message) Nothing was restored." }
            if ($me -and $journal.owner -and "$($journal.owner.id)" -ne $me.Id) { throw "data/personal/journal.json is $($journal.owner.name)'s, not $($me.Name)'s, so it cannot bring this journal back. Nothing was restored." }
            foreach ($row in @($journal.entries)) { if ($row) { $published["bet|$($row.syncId)"] = ConvertTo-UtcTicks $row.updatedAtUtc } }
            foreach ($row in @($journal.parlays)) { if ($row) { $published["parlay|$($row.id)"] = ConvertTo-UtcTicks $row.updatedAtUtc } }
            foreach ($row in @($journal.tombstones)) { if ($row) { $published["deletion|$($row.syncId)"] = ConvertTo-UtcTicks $row.deletedAtUtc } }
        }

        $held = Read-Database @'
select 'bet|' || "SyncId" || '|' || to_char("UpdatedAtUtc" at time zone 'utc', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"') from "JournalEntries"
union all select 'parlay|' || "Id" || '|' || to_char("UpdatedAtUtc" at time zone 'utc', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"') from "Parlays"
union all select 'deletion|' || "SyncId" || '|' || to_char("DeletedAtUtc" at time zone 'utc', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"') from "JournalTombstones";
'@
        $counts = [ordered]@{ bet = 0; parlay = 0; deletion = 0 }
        foreach ($line in $held) {
            $kind, $id, $at = "$line".Trim().Split('|')
            $known = $published["$kind|$id"]
            if ($null -eq $known -or (ConvertTo-UtcTicks $at) -gt $known) { $counts[$kind]++ }
        }
        $lost = @($counts.Keys | Where-Object { $counts[$_] -gt 0 } | ForEach-Object { "$($counts[$_]) $_$(if ($counts[$_] -ne 1) { 's' })" }) -join ', '
        if (-not $lost) { return }
    }

    if ($DiscardJournal) {
        if (-not $Again) { Write-Warning "-DiscardJournal: the restore loses $lost." }
        return
    }
    throw @"
This database holds changes to the journal that data/personal/journal.json does not: $lost. The restore would lose them for good, so nothing was restored.
Merge what is published into this database, then publish the two together, and run this again:
  .\scripts\data\restore-journal.ps1      (skip it if there is no journal.json yet)
  .\scripts\data\publish-journal.ps1 -Commit
To give them up instead: -DiscardJournal.
"@
}

$stopped = @()
Push-Location $root
try {
    # The same compose files this machine runs Postgres with (_pg.ps1), so recreating the
    # container keeps the tailnet port on the desktop.
    $composeArgs = Get-ComposeArgs $root
    Invoke-Native { docker compose @composeArgs up -d postgres 2>&1 | Out-Null }
    if ($LASTEXITCODE -ne 0) { throw "docker compose failed to start postgres (exit $LASTEXITCODE): $(Format-ComposeCommand $root)" }

    $deadline = (Get-Date).AddSeconds(90)
    do {
        $status = Invoke-Native { docker inspect --format '{{.State.Health.Status}}' $Container 2>$null }
        if ($status -eq "healthy") { break }
        Start-Sleep 3
    } while ((Get-Date) -lt $deadline)
    if ($status -ne "healthy") { throw "Postgres did not become healthy in time (status: $status)" }

    # SQL goes over stdin: passed as an argument, PowerShell strips the double quotes that
    # the PascalCase identifiers need, and a fresh database has no "Games" to count yet.
    $existing = Invoke-Native { 'select count(*) from "Games"' | docker exec -i -e $pgEnv $Container psql -U $User -d $Database -X -q -A -t 2>$null }
    if ($existing -and [int]$existing.Trim() -gt 0 -and -not $Force) {
        throw "This database already holds $($existing.Trim()) games. Re-run with -Force to replace them with the snapshot. The journal goes too: run scripts/data/publish-journal.ps1 first, and scripts/data/restore-journal.ps1 after, to keep it."
    }

    # Asked while the desk still runs, so a refusal interrupts nothing.
    Assert-JournalPublished

    # A desk or worker container left running would write into the half-restored schema, or
    # fail on tables that are the superuser's until the role script below has run. They are
    # stopped for the restore and started again on the way out, as deploy/restore.sh does.
    foreach ($service in 'web', 'worker') {
        $running = Invoke-Native { docker compose @composeArgs ps -q --status running $service 2>$null }
        if ($running) { $stopped += $service }
    }
    if ($stopped.Count -gt 0) {
        Write-Host "Stopping $($stopped -join ' and ') for the restore."
        Invoke-Native { docker compose @composeArgs stop @stopped 2>&1 | Out-Null }
        if ($LASTEXITCODE -ne 0) { throw "could not stop $($stopped -join ', ') before the restore (exit $LASTEXITCODE)" }
        # And again now nothing can write: a bet logged between the two would go unseen.
        Assert-JournalPublished -Again
    }

    # The schema is dropped and recreated rather than restored with --clean: the odds tables
    # are partitioned, and --clean trips over their inherited constraints. Whatever this
    # machine held is gone here, which is what the -Force guard above stands in front of.
    Invoke-Native { 'set client_min_messages = warning; drop schema public cascade; create schema public;' | docker exec -i -e $pgEnv $Container psql -U $User -d $Database -X -q -v ON_ERROR_STOP=1 }
    if ($LASTEXITCODE -ne 0) { throw "could not reset the public schema (exit $LASTEXITCODE)" }

    # Read by a sidecar from the dump's own folder, mounted read-only (scripts/_pg.ps1 says why), so the
    # archive never crosses a shell pipe on any platform.
    $exit = Invoke-PgSidecar -Container $Container -Password $pgPassword -Directory (Split-Path $dump) -ReadOnly -Script @"
pg_restore -U $User -d $Database --no-owner --no-privileges /snapshots/$(Split-Path $dump -Leaf)
"@
    if ($exit -ne 0) { throw "pg_restore failed (exit $exit)" }

    # The restore made every table the superuser's; the containers connect as xlines_app
    # (deploy/db-role.sh), so they are handed back. A .env from before that role has no password for
    # it, and the next `docker compose up` does this once setup.ps1 has added one.
    $appPassword = Get-EnvValue $root 'APP_DB_PASSWORD'
    if ($appPassword) {
        $roleScript = [IO.File]::ReadAllText((Join-Path (Join-Path $root 'deploy') 'db-role.sh'))
        Invoke-Native { $roleScript | docker exec -i -e $pgEnv -e "PGUSER=$User" -e "PGDATABASE=$Database" -e "APP_DB_PASSWORD=$appPassword" $Container sh -c "tr -d '\r' | sh" }
        if ($LASTEXITCODE -ne 0) { throw "The data is restored, but the desk's database role was not given its tables (exit $LASTEXITCODE). Run: $(Format-ComposeCommand $root 'up db-role')" }
    }

    # Logged after the restore, never before: the restore dropped the schema and every row this
    # machine had in "DataTransfers" with it, and a row written first would be gone too. A
    # snapshot from before migration JournalSync has no such table; the log is then skipped
    # quietly, and the desk's next start migrates it in.
    Add-DataTransfer -Container $Container -Password $pgPassword -User $User -Database $Database `
        -Kind SnapshotRestored -File (Split-Path $dump -Leaf) -Manifest $manifestText

    $games = Invoke-Native { 'select s."Key" || '': '' || count(*) from "Games" g join "Sports" s on s."Id"=g."SportId" group by s."Key" order by s."Key"' | docker exec -i -e $pgEnv $Container psql -U $User -d $Database -X -q -A -t }
    Write-Host "Restored. Games by sport:"; Write-Host $games
    Write-Host "Now: dotnet run --project src/XLines.Web --launch-profile http"
}
finally {
    if ($stopped.Count -gt 0) {
        Invoke-Native { docker compose @composeArgs start @stopped 2>&1 | Out-Null }
        if ($LASTEXITCODE -ne 0) { Write-Warning "Could not start $($stopped -join ', ') again. Run: $(Format-ComposeCommand $root ('start ' + ($stopped -join ' ')))" }
    }
    Pop-Location
}
