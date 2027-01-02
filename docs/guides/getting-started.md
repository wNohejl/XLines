# Getting started on a new machine

The checklist for putting XLines on a machine: anyone's (§1), and the owner's second machine, with
the same data and journal as the first (§2, §3). The [README's Quick start](../../README.md#quick-start)
explains each step at length; this page is the order to do them in.

## 1. Any machine: clone, set up, start, add a key

**You need:** Git, Docker Desktop (running), the .NET 10 SDK (10.0.401 or later, which
`global.json` asks for), PowerShell (`pwsh` on macOS or
Linux), and a free key from [The Odds API](https://the-odds-api.com/#get-access) (not
odds-api.io, a different provider).

```powershell
git clone -b LineX_Development https://github.com/wNohejl/XLines.git XLines
```

```powershell
cd XLines
```

```powershell
.\scripts\setup.ps1
```

`setup.ps1` writes `.env` (random database passwords; gitignored), makes the HTTPS development
certificate, and asks whether to turn ESPN on. The answer defaults to No; ESPN is an optional
extra for box scores and player stats, licensed for personal use only. `-EnableEspn` answers Yes
without asking.

```powershell
docker compose -f docker-compose.yml -f compose/dev.yml up -d --build
```

Open <https://localhost:9443>, go to **Ops**, paste the key into **The Odds API
key** and press **Check and save**. It costs no credit. Fixtures for the next eight days arrive
within a minute; prices and scores are pulled from **Pull data**, and each pull states its price
first.

**Check it worked:**

```powershell
docker compose ps
```

```powershell
curl.exe -k https://localhost:9443/ready
```

`xlines-postgres` and `xlines-web` should both be healthy, and `/ready` should answer `Healthy`.

**If something stops you:**

| If | Then |
|---|---|
| A script "cannot be loaded because running scripts is disabled" | Bypass the policy for that run only: `powershell -ExecutionPolicy Bypass -File .\scripts\setup.ps1` |
| `dotnet run` fails with `0x800711C7 … Application Control policy has blocked this file` | Smart App Control is on. Keep to the Docker desk above; turning Smart App Control off is the machine owner's decision and cannot be undone without reinstalling Windows |
| The browser warns about the certificate | `dotnet dev-certs https --trust`, if you want it trusted; it changes the machine's trust store |
| The board is empty | No key yet, or the key was refused: **Ops** says which |

## 2. The owner's second machine: the same data and journal

The database and the journal travel through the owner's **private** repository
`wNohejl/lineops-journal`, cloned at `data/personal` and never committed to this one (ESPN's and
MLB's data may not be redistributed). It holds the two, and the owner file they are signed with:

| File | What it is | Made by | Read by |
|---|---|---|---|
| `snapshots/lineops.dump` and `.json` | The database: games, stats, closing lines, odds (custom-format `pg_dump`, a few MB) and a manifest of what it holds | `publish-data.ps1` | `restore-data.ps1` |
| `journal.json` | Your journal entries, parlays, deletions and operator settings, matched to games by provider id | `publish-journal.ps1` | `restore-journal.ps1` |
| `owner.json` | Whose data this is: your id, name and signing key ([ADR 0035](../adr/0035-one-database-one-owner-and-a-signature-on-what-leaves-it.md)) | the first publish (`-Owner <name>` names it) | all four scripts |

Both publish scripts stamp what they write with the owner and sign it with the key; both restore
scripts refuse a file that is someone else's or was changed after it was signed, before anything
is touched. A snapshot or journal published before signing is taken once with `-AllowUnsigned`.
The key never enters the database, the journal file or this repository.

The snapshot and the journal are kept apart because a data restore replaces the whole database, and the journal is
merged into it afterwards.

### On the machine that has the newest data: publish

```powershell
.\scripts\data\publish-data.ps1 -Commit
```

This dumps the database into `data/personal/snapshots/`, leaving out the journal, parlays and
settings, then commits and pushes it in the private clone only. It refuses if `data/personal` is
not a clone of its own.

```powershell
.\scripts\data\publish-journal.ps1 -Commit
```

This exports the journal into `data/personal/journal.json`, then commits and pushes it in the
private clone only. It refuses, before exporting, if the clone is behind its origin: pull and run
`restore-journal.ps1` first, so the other machine's bets are merged in rather than overwritten.
Where Smart App Control is on it runs the export in the worker image by itself.

### On the other machine: restore

The first time, do §1 with `.\scripts\setup.ps1 -EnableEspn`, then clone the private repository
into the checkout before the first restore:

```powershell
git clone https://github.com/wNohejl/lineops-journal.git data/personal
```

Every time after that, pull instead:

```powershell
git -C data/personal pull
```

Then restore the data first and the journal second, always in this order. A data restore drops
the whole schema, journal included, so a journal merged before it is erased:

```powershell
.\scripts\data\restore-data.ps1 -Force
```

```powershell
.\scripts\data\restore-journal.ps1 -DryRun
```

```powershell
.\scripts\data\restore-journal.ps1
```

`-Force` is needed only when the database already holds games; a first restore does without it.
Even with `-Force` the restore is refused while this database holds a bet, parlay or deletion that
`data/personal/journal.json` lacks or has an older copy of, and the refusal says how to publish
them first. `-DiscardJournal` gives them up. A running desk or worker container is stopped for the
restore and started again after.
The dry run reports what the merge would add, change and delete; read it, then run the merge.
The merge is idempotent: a second run reports everything unchanged.

**Not carried over, by design:** the odds key saved in Ops (enter it again on each machine; the
same key may be used on both, and credit pacing reads the provider's own count), sign-in
cookies, the desk's saved layouts and themes, which live in each browser, the games saved for
replay, and play-by-play, which the other machine refills from ESPN.

**When to publish again:** whenever the other machine should see the change. That means after a
backfill, after a season closes, or after a stretch of journal entries. Keep journal entries to
one machine at a time where you can. If both machines changed the journal, save this machine's
journal before the data restore erases it, then merge both into the restored database. The restore
needs `-DiscardJournal` here, because the published journal lacks this machine's changes; the file
the first command writes is what makes that safe, so check that it was written:

```powershell
New-Item -ItemType Directory -Force .\lineops-journal | Out-Null; .\scripts\data\publish-journal.ps1 -OutFile .\lineops-journal\journal-here.json
```

```powershell
.\scripts\data\restore-data.ps1 -Force -DiscardJournal; .\scripts\data\restore-journal.ps1
```

```powershell
.\scripts\data\restore-journal.ps1 -InFile .\lineops-journal\journal-here.json
```

Then publish from this machine, so the other one gets the merged journal. `./lineops-journal/`
is gitignored here.

## 3. A checkout made before the rename (LineOps, before 1.0)

On a machine that already ran the desk as LineOps:

1. **Clone again** from `https://github.com/wNohejl/XLines.git` into `XLines`, as in §1, and move
   the private clone across: `data/personal` is a repository of its own and can be moved as a
   folder. Do not push from the old checkout: its `origin` is the old repository.
2. **Copy the machine's settings across:** `.env`, and `src/*/appsettings.Local.json` from
   `src/LineOps.Web` and `src/LineOps.Worker` to `src/XLines.Web` and `src/XLines.Worker`. They
   are gitignored, so a clone does not bring them. If `.env` sets `LINEOPS_TAILNET_HOST`, rename
   it `XLINES_TAILNET_HOST`. Then run `.\scripts\setup.ps1` once: it keeps that `.env` and adds
   the `APP_DB_PASSWORD` line the containers now need.
3. **Recreate the containers once** under their new names. The compose project and its volumes
   keep the name `lineops`, so the data is the same database:

   ```powershell
   docker compose -f docker-compose.yml -f compose/dev.yml up -d --build
   ```

   Until this runs, the data scripts cannot find `xlines-postgres`, because the running
   container is still `lineops-postgres`.
4. **Visual Studio:** open `XLines.slnx`, not the old solution.

Nothing else moves: the database, the saved key in `%LOCALAPPDATA%\LineOps`, the user-secrets
and the browser's layouts all keep their old names on purpose
([ADR 0031](../adr/0031-xlines-the-name-its-own-repository-and-where-1-0-runs.md), amended).
