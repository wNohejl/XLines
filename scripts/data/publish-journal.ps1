<#
.SYNOPSIS
    Export the rows that are yours (journal entries, parlays, deletions, operator settings) to
    data/personal/journal.json, and with -Commit publish them to the private journal repository
    for your other machine to pull.

.DESCRIPTION
    publish-data.ps1 leaves these tables out of its snapshot. This is the other half: the
    Worker's journal:export job (ADR 0025) writes them to journal.json inside the clone of the
    private repository lineops-journal at data/personal (CLAUDE.md, "The journal"), which this
    public repository's .gitignore excludes.

    The file names each bet's game the way ESPN, MLB and The Odds API do, not by this
    database's row id, so the other machine does not need the same snapshot: it finds the game
    in whatever it holds, and merges rather than replaces. Like any run of the Worker, the job
    migrates this database to the checkout's schema first.

    The job runs on the host (dotnet run) or, where Smart App Control blocks freshly built DLLs,
    in the worker image (CLAUDE.md, "A machine with Smart App Control on"). The image has no git,
    and the job refuses to write into a git work tree it cannot ask about, so the container
    writes to a temporary folder outside every repository and the file is moved into place here.

.PARAMETER Commit
    Also commit journal.json inside the private clone at data/personal (author: your git
    identity, no trailer) and push it. Refused before anything is exported if data/personal is
    not a clone of its own, or if its origin has commits this clone lacks: the other machine
    published since, and its journal must be pulled and merged (restore-journal.ps1) before this
    one is exported over it. An export that differs from the last commit only in its export time
    and machine commits nothing, and the committed file is put back.

.PARAMETER Owner
    The name to put in data/personal/owner.json when this run creates it (ADR 0035); your private
    clone's git user.name otherwise. The file holds your id and signing key. Every export is
    stamped with the id and name and signed with the key, this database is stamped as yours, and
    restore-journal.ps1 refuses a file that is someone else's or was changed since. -Commit
    publishes owner.json beside the journal, to the private repository only.

.PARAMETER Docker
    Run the job in the worker image even where the host could run it. Chosen without asking
    when Smart App Control is on.

.PARAMETER Build
    With the worker image: rebuild it from this checkout first (docker compose build worker).
    Use it after a code change; an older image exports with the code it was built from.

.PARAMETER OutFile
    Where to write, on the host only. data/personal/journal.json by default. Refused if it is
    inside a repository and git does not ignore it. Not combined with -Commit or the image.

.PARAMETER ConnectionString
    The database to read, when it is not the Worker's configured one. Host only.

.EXAMPLE
    .\scripts\data\publish-journal.ps1 -Commit

.EXAMPLE
    .\scripts\data\publish-journal.ps1 -Commit -Docker -Build
#>
param(
    [string]$Container = "xlines-postgres",
    [switch]$Commit,
    [switch]$Docker,
    [switch]$Build,
    [string]$Owner,
    [string]$OutFile,
    [string]$ConnectionString
)

$ErrorActionPreference = "Stop"
function Invoke-Native([scriptblock]$Block) { $ErrorActionPreference = "Continue"; & $Block }
. (Join-Path (Split-Path $PSScriptRoot -Parent) '_pg.ps1')
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$private = Join-Path (Join-Path $root 'data') 'personal'
$target = Join-Path $private 'journal.json'

# Smart App Control (Windows 11) blocks the Worker's freshly built DLLs by reputation. 1 is on.
# Absent everywhere else, which reads as off.
function Test-SmartAppControl {
    try { (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy' -ErrorAction Stop).VerifiedAndReputablePolicyState -eq 1 }
    catch { $false }
}

$inImage = $Docker -or (Test-SmartAppControl)
if ($inImage -and -not $Docker) { Write-Host "Smart App Control is on: running the export in the worker image." }
if ($Build -and -not $inImage) { throw "-Build rebuilds the worker image; the export runs on the host here. Add -Docker to use the image." }
if ($OutFile -and ($Commit -or $inImage)) { throw "-OutFile is for an export that stays off every repository, written on the host; -Commit and the worker image write data/personal/journal.json only." }
if ($ConnectionString -and $inImage) { throw "-ConnectionString is for the host; the worker image reads the database compose gives it." }

# -Commit commits inside the private clone, so it must be one, and a clone of its own: a plain
# folder inside this checkout would hand the commit to the public repository. And it must not be
# behind its origin: the other machine's journal goes into this database first (restore-journal),
# or this export would overwrite what it published. Both asked before the export, so a refusal
# costs nothing.
if ($Commit) {
    $top = if (Test-Path $private) { Invoke-Native { git -C $private rev-parse --show-toplevel 2>$null } } else { $null }
    if (-not $top -or (Resolve-Path $top).Path -ne (Resolve-Path $private).Path) {
        throw "data/personal is not a git clone of its own, so -Commit has nowhere private to publish. Clone the private journal repository there (CLAUDE.md, `"The journal`"): git clone https://github.com/wNohejl/lineops-journal.git data/personal"
    }
    Invoke-Native { git -C $private fetch --quiet }
    if ($LASTEXITCODE -ne 0) { throw "git fetch failed in data/personal (exit $LASTEXITCODE); nothing was exported." }
    $behind = Invoke-Native { git -C $private rev-list --count 'HEAD..@{upstream}' 2>$null }
    if ($LASTEXITCODE -ne 0) { throw "data/personal is not on a branch that tracks one on origin (a detached HEAD, or a branch never pushed), so there is nowhere to push; nothing was exported." }
    if ([int]$behind -gt 0) {
        throw "The other machine published $behind commit(s) to the journal repository since this clone last pulled. Take them in first, then publish: git -C data/personal pull; .\scripts\data\restore-journal.ps1. Nothing was exported."
    }
}

if (-not $OutFile) {
    New-Item -ItemType Directory -Force $private | Out-Null
    $OutFile = $target

    # Refuse to write where this public repository would pick the file up: the one place a bet
    # log could leave the machine by accident. The job asks git again, for any path it is given.
    Push-Location $root
    try { Invoke-Native { git check-ignore -q -- data/personal/journal.json }; $ignored = $LASTEXITCODE -eq 0 }
    finally { Pop-Location }
    if (-not $ignored) { throw "data/personal/ is not ignored by git. Add it to .gitignore before writing a journal there." }
}

# Whose journal this is (ADR 0035): made on the first run, in data/personal whatever -OutFile says.
$signer = Get-Owner -Root $root -Create -Name $Owner

if (-not $ConnectionString) {
    # Running, not only present: a stopped container is still inspectable.
    $running = Invoke-Native { docker inspect -f '{{.State.Running}}' $Container 2>$null }
    if ($LASTEXITCODE -ne 0 -or "$running".Trim() -ne 'true') { throw "Container '$Container' is not running. Start it: $(Format-ComposeCommand $root)" }
}

if ($inImage) {
    $composeArgs = Get-ComposeArgs $root
    Push-Location $root
    try {
        if ($Build) {
            Invoke-Native { docker compose @composeArgs build worker | Out-Host }
            if ($LASTEXITCODE -ne 0) { throw "docker compose build worker failed (exit $LASTEXITCODE); nothing was exported." }
        }

        # Outside every repository, so the job writes without asking git; moved into place once
        # it has been read back, so a failed export never replaces the last good one.
        $staging = Join-Path ([System.IO.Path]::GetTempPath()) "xlines-journal-$([guid]::NewGuid().ToString('N'))"
        New-Item -ItemType Directory -Force $staging | Out-Null
        try {
            # -T: no TTY, so it runs the same from a scheduled task or a non-interactive shell.
            $runArgs = @('run', '--rm', '--no-deps', '-T', '-v', "$((Resolve-Path -LiteralPath $staging).Path):/out")
            # On Linux the file would land owned by the image's user; write it as the caller.
            if ($IsLinux) { $runArgs += @('--user', "$(id -u):$(id -g)") }
            # The owner file rides in the staging folder, which is deleted below: the image sees
            # nothing of data/personal.
            Copy-Item -LiteralPath $signer.File -Destination (Join-Path $staging 'owner.json')
            $runArgs += @('worker', '--job', 'journal:export', '--out', '/out/journal.json', '--owner', '/out/owner.json', '--Logging:LogLevel:Default=Warning')
            Invoke-Native { docker compose @composeArgs @runArgs | Out-Host }
            $exit = $LASTEXITCODE
            $written = Join-Path $staging 'journal.json'
            if ($exit -ne 0 -or -not (Test-Path -LiteralPath $written)) { throw "journal:export failed in the worker image (exit $exit); nothing was replaced." }
            try { $null = Get-Content -LiteralPath $written -Raw | ConvertFrom-Json }
            catch { throw "journal:export wrote a file that is not JSON; nothing was replaced. ($($_.Exception.Message))" }
            # Copied beside the target first and renamed there: the temp folder may be on another
            # drive, where a move is a copy, and a copy cut short must never be journal.json.
            $partial = "$target.partial"
            Copy-Item -LiteralPath $written -Destination $partial -Force
            Move-Item -LiteralPath $partial -Destination $target -Force
        }
        finally { Remove-Item -Recurse -Force $staging -ErrorAction SilentlyContinue }
    }
    finally { Pop-Location }
}
else {
    $exit = Invoke-JournalJob -Root $root -Arguments @('--job', 'journal:export', '--out', $OutFile, '--owner', $signer.File) -ConnectionString $ConnectionString
    if ($exit -ne 0) { throw "journal:export failed (exit $exit); nothing was replaced." }
}

# @($null).Count is 1, so an absent list is counted as none explicitly.
function Get-Count($List) { if ($null -eq $List) { 0 } else { @($List).Count } }
$journal = Get-Content -LiteralPath $OutFile -Raw | ConvertFrom-Json
$entries = Get-Count $journal.entries
# A worker image built before signing ignores --owner and writes the file bare.
if (-not $journal.signature -or "$($journal.owner.id)" -ne $signer.Id) {
    throw "The export at $OutFile is not signed by $($signer.Name): the worker that wrote it is older than signing (ADR 0035). Rebuild it (-Docker -Build) and publish again."
}
Write-Host "Exported $entries entries, $(Get-Count $journal.parlays) parlays, $(Get-Count $journal.tombstones) deletions to $OutFile."

if (-not $Commit) {
    Write-Host "Not committed. Publish it with -Commit, or commit and push data/personal yourself; then on the other machine: git -C data/personal pull; .\scripts\data\restore-journal.ps1"
    return
}

# Every export stamps its own time and machine, and its signature covers both, so the file always
# differs from the last commit. git compares it without those three lines (diff -I, git 2.30+): when nothing else moved, the
# committed file is put back and nothing is committed, so the private repository's history holds
# journal changes only. A file HEAD has never held counts as changed.
Invoke-Native { git -C $private cat-file -e HEAD:journal.json 2>$null }
$tracked = $LASTEXITCODE -eq 0
$unchanged = $false
if ($tracked) {
    # No double quotes in the pattern: Windows PowerShell 5.1 strips them from a native argument,
    # and the pattern then matches nothing. Each . stands for the quote around the key.
    Invoke-Native { git -C $private diff --quiet -I '^[[:space:]]*.(exportedAtUtc|machine|signature).[[:space:]]*:' HEAD -- journal.json }
    if ($LASTEXITCODE -gt 1) { throw "git diff failed in data/personal (exit $LASTEXITCODE); git 2.30 or later is needed. Nothing was committed." }
    $unchanged = $LASTEXITCODE -eq 0
}

# Committed and pushed inside the private clone only, every git call pinned to it with -C, and by
# name: journal.json, nothing else that clone holds. Never in this public repository.
# owner.json goes with it the first time, so the other machine can check the signature.
$ownerNew = [bool](Invoke-Native { git -C $private status --porcelain -- owner.json })
if ($unchanged) {
    Invoke-Native { git -C $private checkout --quiet HEAD -- journal.json }
    Write-Host "No journal changes since the last published export; nothing to commit."
    if ($ownerNew) {
        Invoke-Native { git -C $private add -- owner.json }
        Invoke-Native { git -C $private commit --quiet -m "owner: the file exports are signed with" -- owner.json }
        if ($LASTEXITCODE -ne 0) { throw "git commit failed in data/personal (exit $LASTEXITCODE)" }
    }
}
else {
    $paths = @('journal.json') + @(if ($ownerNew) { 'owner.json' })
    Invoke-Native { git -C $private add -- @paths }
    if ($LASTEXITCODE -ne 0) { throw "git add failed in data/personal (exit $LASTEXITCODE)" }
    $message = "journal: export $(Get-Date -Format 'yyyy-MM-dd'), $entries entries"
    Invoke-Native { git -C $private commit --quiet -m $message -- @paths }
    if ($LASTEXITCODE -ne 0) { throw "git commit failed in data/personal (exit $LASTEXITCODE)" }
    Write-Host "Committed in data/personal: $message"
}

# Pushed even when nothing new was committed, so an earlier commit left unpushed goes too.
Invoke-Native { git -C $private push --quiet }
if ($LASTEXITCODE -ne 0) { throw "git push failed in data/personal (exit $LASTEXITCODE); the commit is there, push it with: git -C data/personal push" }
Write-Host "Pushed. On the other machine: git -C data/personal pull; .\scripts\data\restore-journal.ps1 -DryRun; .\scripts\data\restore-journal.ps1"
