<#
    Dot-sourced by the data and journal scripts: runs Postgres's own tools in a
    throwaway container beside the database, the same way on Windows, macOS and Linux.

    Why a sidecar rather than `docker exec` on the database container:

    * The archive is binary. Streamed over stdout it passes through the shell, and Windows
      PowerShell 5.1 re-encodes native output as text, which is why these scripts used to hand
      the redirection to cmd.exe, which exists only on Windows. Here the archive is written
      to, or read from, a directory bind-mounted into the sidecar, and never crosses a pipe.
    * The database container's /tmp is a tmpfs mount that `docker cp` cannot reach.
    * The commands go to the sidecar's shell over stdin, as text. Passed as arguments, Windows
      PowerShell 5.1 strips the double quotes that pg_dump needs around a PascalCase table
      name, and an unquoted name is folded to lower case, matches nothing, and is silently not
      excluded. Over stdin they arrive exactly as written in every PowerShell.

    The sidecar joins the database container's network namespace, so the server is at
    127.0.0.1:5432 whether or not compose/dev.yml publishes it.
#>

# docker and psql write progress and notices to stderr, which Windows PowerShell 5.1 turns
# into a terminating error while $ErrorActionPreference is Stop. They report failure by exit
# code, so native calls run with Continue and the callers check $LASTEXITCODE or the output.
function Invoke-Native([scriptblock]$Block) { $ErrorActionPreference = "Continue"; & $Block }

function Invoke-PgSidecar {
    param(
        [Parameter(Mandatory)] [string]$Container,
        [Parameter(Mandatory)] [string]$Password,
        [Parameter(Mandatory)] [string]$Directory,
        [Parameter(Mandatory)] [string]$Script,
        [switch]$ReadOnly
    )

    $mount = "$((Resolve-Path $Directory).Path):/snapshots$(if ($ReadOnly) { ':ro' })"
    $dockerArgs = @('run', '-i', '--rm', '--network', "container:$Container",
        '-e', "PGPASSWORD=$Password", '-e', 'PGHOST=127.0.0.1', '-v', $mount)

    # On Linux a root-owned dump would land in the working tree; write it as the caller.
    if ($IsLinux) { $dockerArgs += @('--user', "$(id -u):$(id -g)") }

    # The image's major version matches the server's (docker-compose.yml), so pg_dump's archive
    # format is one pg_restore on either machine reads.
    # tr strips the carriage returns Windows PowerShell adds to each line it pipes.
    $dockerArgs += @('postgres:17-alpine', 'sh', '-c', "tr -d '\r' | sh -e")

    # Windows PowerShell 5.1 writes a native command's stdin with the console's input encoding.
    # Where that is UTF-8 with a byte-order mark (a console on code page 65001), the mark lands in
    # front of the first command and sh reports "pg_restore: not found", after restore-data.ps1
    # has already reset the schema. Plain UTF-8, for this call only.
    $plain = New-Object System.Text.UTF8Encoding $false
    $savedOutput = $OutputEncoding
    $savedInput = try { [Console]::InputEncoding } catch { $null }
    $OutputEncoding = $plain
    if ($savedInput) { try { [Console]::InputEncoding = $plain } catch { } }
    try {
        $ErrorActionPreference = 'Continue'
        $Script | & docker @dockerArgs | Out-Host
        return $LASTEXITCODE
    }
    finally {
        $OutputEncoding = $savedOutput
        if ($savedInput) { try { [Console]::InputEncoding = $savedInput } catch { } }
    }
}

function Get-PgPassword([string]$Root) {
    $envFile = Join-Path $Root '.env'
    # A worktree has no .env of its own; PGPASSWORD set by the caller stands in for it.
    if (-not (Test-Path $envFile) -and $env:PGPASSWORD) { return $env:PGPASSWORD }
    if (-not (Test-Path $envFile)) { throw ".env is missing. Run ./scripts/setup.ps1 first: it generates the database password the container needs." }
    $text = Get-Content $envFile -Raw
    if ($text -notmatch '(?m)^POSTGRES_PASSWORD=(.+)$') { throw ".env has no POSTGRES_PASSWORD. Run ./scripts/setup.ps1 first." }
    $Matches[1].Trim()
}

# One value from .env, or $null: for a setting a script can do without.
function Get-EnvValue([string]$Root, [string]$Name) {
    $envFile = Join-Path $Root '.env'
    if (-not (Test-Path $envFile)) { return $null }
    $match = [regex]::Match([string](Get-Content $envFile -Raw), "(?m)^$Name=(.+)$")
    if ($match.Success) { return $match.Groups[1].Value.Trim() }
    return $null
}

<#
    The compose files this machine runs Postgres with, in order: docker-compose.yml and
    compose/dev.yml always, and compose/tailnet-db.yml when .env names a TAILNET_IP (ADR 0023).

    A script that recreates the container with a shorter list than the one it was started with
    drops whatever the missing overlay published: run on the desktop, a restore that named only
    the first two took the tailnet port away from the laptop until someone noticed. So every
    script that names the list asks for it here, and the list follows .env, which is where the
    machine already says it is the one the tailnet reaches.

    XLINES_COMPOSE_FILES, semicolon-separated, replaces the list outright, for a machine whose
    overlays are not the ones .env implies.
#>
function Get-ComposeFiles([string]$Root) {
    if ($env:XLINES_COMPOSE_FILES) {
        return @($env:XLINES_COMPOSE_FILES -split ';' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    }

    $files = @('docker-compose.yml', 'compose/dev.yml')
    $envFile = Join-Path $Root '.env'
    if (Test-Path $envFile) {
        $text = [string](Get-Content $envFile -Raw)
        # An uncommented assignment, as compose reads it: an unquoted value ends at " #", and the
        # last assignment wins.
        $found = [regex]::Matches($text, '(?m)^[ \t]*(?:export[ \t]+)?TAILNET_IP[ \t]*=[ \t]*(?:"([^"]*)"|''([^'']*)''|([^#\r\n]*))')
        if ($found.Count -gt 0) {
            $last = $found[$found.Count - 1]
            $value = ($last.Groups[1].Value + $last.Groups[2].Value + $last.Groups[3].Value).Trim()
            if ($value) { $files += 'compose/tailnet-db.yml' }
        }
    }
    return $files
}

# The list as docker compose's arguments: -f a -f b ...
function Get-ComposeArgs([string]$Root) {
    $composeArgs = @()
    foreach ($file in @(Get-ComposeFiles $Root)) { $composeArgs += @('-f', $file) }
    return $composeArgs
}

# The command a person should run, for an error message: "docker compose -f a -f b up -d postgres".
function Format-ComposeCommand([string]$Root, [string]$Tail = 'up -d postgres') {
    "docker compose $((Get-ComposeArgs $Root) -join ' ') $Tail"
}

<#
    Records a snapshot published or restored in "DataTransfers" (ADR 0025), so a machine can say
    when it last sent or took the data. Best-effort by design: a database from before migration
    JournalSync has no such table, and the insert is skipped without a word; any other failure is
    reported in one line and never fails the script that called it. The SQL goes over stdin, for
    the reason Invoke-PgSidecar gives.
#>
function Add-DataTransfer {
    param(
        [Parameter(Mandatory)] [string]$Container,
        [Parameter(Mandatory)] [string]$Password,
        [Parameter(Mandatory)] [string]$User,
        [Parameter(Mandatory)] [string]$Database,
        [Parameter(Mandatory)] [ValidateSet('SnapshotPublished', 'SnapshotRestored')] [string]$Kind,
        [Parameter(Mandatory)] [string]$File,
        [string]$Manifest
    )

    function Quote([string]$Text) { "'" + $Text.Replace("'", "''") + "'" }

    $manifestSql = if ($Manifest -and $Manifest.Trim()) { "$(Quote $Manifest.Trim())::jsonb" } else { 'NULL' }
    $sql = @'
DO $$ BEGIN
  IF to_regclass('public."DataTransfers"') IS NOT NULL THEN
    INSERT INTO "DataTransfers" ("Kind", "AtUtc", "Machine", "Detail")
    VALUES (__KIND__, now(), __MACHINE__, jsonb_strip_nulls(jsonb_build_object('file', __FILE__::text, 'manifest', __MANIFEST__)));
  END IF;
END $$;
'@
    $sql = $sql.Replace('__KIND__', (Quote $Kind)).Replace('__MACHINE__', (Quote ([Environment]::MachineName))).Replace('__FILE__', (Quote $File)).Replace('__MANIFEST__', $manifestSql)

    $ErrorActionPreference = 'Continue'
    $out = $sql | & docker exec -i -e "PGPASSWORD=$Password" $Container psql -U $User -d $Database -X -q -v ON_ERROR_STOP=1 2>&1
    if ($LASTEXITCODE -ne 0) { Write-Host "Transfer not logged (the data itself is fine): $(($out | Out-String).Trim())" }
}

<#
    Runs one of the Worker's journal jobs (journal:export, journal:import; ADR 0025) and returns
    its exit code. Used by publish-journal.ps1 and restore-journal.ps1. The Worker reads the
    database from its own configuration, with the password from .env passed as PGPASSWORD, which
    Npgsql reads; -ConnectionString points it somewhere else. Its logging is turned down to
    warnings, so what prints is the job's own report.
#>
function Invoke-JournalJob {
    param(
        [Parameter(Mandatory)] [string]$Root,
        [Parameter(Mandatory)] [string[]]$Arguments,
        [string]$ConnectionString
    )

    $project = Join-Path (Join-Path $Root 'src') 'XLines.Worker'
    $dotnetArgs = @('run', '--project', $project, '--') + $Arguments + @('--Logging:LogLevel:Default=Warning')
    if ($ConnectionString) { $dotnetArgs += "--ConnectionStrings:LineOps=$ConnectionString" }

    $saved = $env:PGPASSWORD
    try {
        if (-not $ConnectionString) { $env:PGPASSWORD = Get-PgPassword $Root }
        $ErrorActionPreference = 'Continue'
        & dotnet @dotnetArgs | Out-Host
        return $LASTEXITCODE
    }
    finally { $env:PGPASSWORD = $saved }
}

<#
    The owner of this desk's personal data (ADR 0035): data/personal/owner.json, holding an id, a
    name and a signing key. publish-journal.ps1 and publish-data.ps1 stamp and sign what they write
    with it; restore-journal.ps1 and restore-data.ps1 check what they read against it.

    It lives in data/personal and nowhere else: ignored by this public repository, and, for the
    owner, tracked in the private clone, so the key reaches their other machine with the journal.
    -Create makes one where there is none, and refuses if the public repository would pick it up.
    Returns $null when there is none and -Create was not asked.
#>
function Get-Owner {
    param(
        [Parameter(Mandatory)] [string]$Root,
        [switch]$Create,
        [string]$Name
    )

    $private = Join-Path (Join-Path $Root 'data') 'personal'
    $file = Join-Path $private 'owner.json'

    if (-not (Test-Path -LiteralPath $file)) {
        if (-not $Create) { return $null }

        $ErrorActionPreference = 'Continue'
        Push-Location $Root
        try { & git check-ignore -q -- data/personal/owner.json; $ignored = $LASTEXITCODE -eq 0 }
        finally { Pop-Location }
        if (-not $ignored) { throw "data/personal/ is not ignored by git. Add it to .gitignore before an owner file, which holds a signing key, is written there." }

        New-Item -ItemType Directory -Force $private | Out-Null
        if (-not $Name) {
            # The private clone's own git identity where there is one; this machine's user otherwise.
            if (Test-Path (Join-Path $private '.git')) { $Name = "$(& git -C $private config user.name 2>$null)".Trim() }
            if (-not $Name) { $Name = [Environment]::UserName }
        }

        $key = New-Object byte[] 32
        $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
        try { $rng.GetBytes($key) } finally { $rng.Dispose() }

        $new = [ordered]@{
            id           = [guid]::NewGuid().ToString()
            name         = $Name
            createdAtUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
            key          = [Convert]::ToBase64String($key)
        }
        # No byte-order mark: the Worker and git both read it as plain UTF-8.
        [System.IO.File]::WriteAllText($file, (($new | ConvertTo-Json) + "`n"), (New-Object System.Text.UTF8Encoding $false))
        Write-Host "Owner file created: $file ($Name, $($new.id)). It holds your signing key: it belongs in data/personal and your private repository, nowhere else."
    }
    elseif ($Name) {
        Write-Host "data/personal/owner.json already names its owner; -Owner is only read when the file is first made."
    }

    # Read as text and parsed by hand where it matters: ConvertFrom-Json in PowerShell 7 turns a
    # date-shaped string into a DateTime, which the id and the key never are.
    $owner = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
    $parsed = [guid]::Empty
    if (-not [guid]::TryParse("$($owner.id)", [ref]$parsed) -or $parsed -eq [guid]::Empty) { throw "$file has no usable `"id`"." }
    try { $bytes = [Convert]::FromBase64String("$($owner.key)") } catch { throw "$file has a `"key`" that is not base64." }
    if ($bytes.Length -lt 32) { throw "$file has a `"key`" shorter than 32 bytes." }

    [pscustomobject]@{ Id = $parsed.ToString(); Name = "$($owner.name)"; Key = "$($owner.key)"; File = $file }
}

# The owner's signature over a text, as the journal and the snapshot manifest carry it.
function Get-OwnerSignature {
    param([Parameter(Mandatory)] $Owner, [Parameter(Mandatory)] [string]$Text)

    $hmac = New-Object System.Security.Cryptography.HMACSHA256 (, [Convert]::FromBase64String($Owner.Key))
    try { 'HMAC-SHA256:' + [Convert]::ToBase64String($hmac.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($Text))) }
    finally { $hmac.Dispose() }
}

# What a snapshot's signature covers: whose it is and the archive's own hash, so a dump swapped
# under a signed manifest, or a manifest re-stamped with another owner, both fail the check.
function Get-SnapshotSigningText([string]$OwnerId, [string]$Sha256) { "xlines-snapshot`n$OwnerId`n$Sha256" }

function Get-Sha256([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
