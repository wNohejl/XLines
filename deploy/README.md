# Hosting the desk

One VM, five containers and a one-shot db-role, Caddy in front. What this is for and why it is shaped this way:
[ADR 0019](../docs/adr/0019-one-vm-caddy-in-front-the-worker-schedules.md) and the
[going-public plan](../docs/work/specs/2026-09-27-going-public-plan.md) §3.

**Status, 2026-11-22.** Verified locally, never deployed. XLines 1.0 is a desk each person runs
for themselves; this stack is for an optional hosted demo
([ADR 0031](../docs/adr/0031-xlines-the-name-its-own-repository-and-where-1-0-runs.md), Phase D).
Two desks can be hosted, and they are different things:

| | A demo others may open | The owner's own desk, somewhere else |
|---|---|---|
| `ESPN_ENABLED` | `false`, and never turned on for this database | `true` |
| `SHARING_MODE` | `Shared` (the default) | Either: the operator sees everything in both |
| Who signs in | Reviewers with the guest code; the operator | The operator only |
| What it shows | Fixtures, prices, closes and CLV from The Odds API (ADR 0026) | Everything |
| First load | Nothing to restore: fixtures arrive on the key | The private snapshot, step 7 |

The owner's snapshot holds ESPN-derived rows and is never restored into the first kind.
Azure App Service instead of a VM is weighed in ADR 0031 §5; nothing here is written for it.

| File | What it is |
|---|---|
| `compose.yml` | Caddy, web (the desk), worker (the only scheduler), Postgres, and a nightly backup |
| `Caddyfile` | TLS by Let's Encrypt, the WebSocket-aware proxy, HSTS |
| `.env.example` | Every secret and setting; copy to `.env` |
| `deploy.sh` | Pull the images, restart, wait until `https://<host>/ready` answers, then check that the worker stays up |
| `restore.sh` | Load a dump: a nightly backup, or the development snapshot for a first load. Saves what it replaces first |
| `backup.sh` | What the backup container runs |
| `db-role.sh` | Makes the limited role the desk and worker connect as; runs at every start |

## A new server, from nothing

A 2 GB VM is the floor (web 512 MB, worker 384 MB, Postgres 512 MB, Caddy and backups
~200 MB). Ubuntu 24.04 LTS assumed.

1. **DNS.** Point an A (and AAAA) record for the desk's name at the server. Caddy asks
   Let's Encrypt for a certificate on first start, and that fails until DNS resolves.

2. **The machine.**

   ```bash
   # SSH keys only, then:
   sudo apt update && sudo apt -y upgrade && sudo apt -y install unattended-upgrades ufw
   curl -fsSL https://get.docker.com | sudo sh
   sudo usermod -aG docker "$USER"            # log out and back in

   sudo ufw default deny incoming
   sudo ufw allow OpenSSH
   sudo ufw allow 80,443/tcp && sudo ufw allow 443/udp
   sudo ufw enable
   ```

   Docker writes its own iptables rules, and a published port bypasses `ufw`. That is why
   `compose.yml` publishes only Caddy's 80 and 443. Keep it that way.

3. **The files.** Only `deploy/` is needed on the server, not the repository.

   ```bash
   sudo mkdir -p /opt/xlines && sudo chown "$USER" /opt/xlines && cd /opt/xlines
   for f in compose.yml Caddyfile .env.example deploy.sh restore.sh backup.sh db-role.sh; do
     curl -fsSLO "https://raw.githubusercontent.com/wNohejl/XLines/main/deploy/$f"
   done
   chmod +x deploy.sh restore.sh
   cp .env.example .env && chmod 600 .env
   ```

   If the repository is private (plan §8, decision 2), copy the directory with `scp -r deploy/`
   from a clone instead.

4. **The secrets.** Fill in `.env`:
   - `POSTGRES_PASSWORD` and `APP_DB_PASSWORD`: generate each with
     `openssl rand -base64 30 | tr -d '+/='`. The first is the superuser's; the desk only ever
     holds the second.
   - `ACCESS_OPERATOR_CODE_HASH`, and `ACCESS_GUEST_CODE_HASH` for reviewers. Generate both
     on your own machine with `./scripts/remote/new-access-code.ps1` (and `-Role Guest`). The codes
     are printed once; put them in a password manager. The server gets only the hashes.
   - `THE_ODDS_API_KEY`, with `THE_ODDS_API_ENABLED=true`, if the desk should price games.
     Put it here, not in Ops: a key typed into Ops serves that desk's own pulls, and the worker, which
     does the scheduled ones, never sees it.
   - `ESPN_ENABLED` is `false`, and the desk's fixtures and scores then come from The Odds API on
     the key above; with neither, it has no games. Before setting it `true`,
     read the notice above it in `.env.example` first, because ESPN's terms allow personal,
     non-commercial use only, so a desk showing its data stays gated and `SHARING_MODE` stays
     `Shared`, which keeps that data to the operator.

5. **The registry.** A new GHCR package is private. Either make `xlines-web` and
   `xlines-worker` public (GitHub → Packages → Package settings), or log the server in
   with a token that can only read packages:

   ```bash
   echo "<fine-grained PAT, read:packages>" | docker login ghcr.io -u <github-user> --password-stdin
   ```

6. **Start it.**

   ```bash
   ./deploy.sh
   ```

7. **Load the data.** A fresh database has no history. The owner copies the development
   snapshot up from the private journal clone and restores it; the web and worker stop while it
   loads.

   ```bash
   scp data/personal/snapshots/lineops.dump server:/opt/xlines/     # from the private clone
   ./restore.sh lineops.dump
   ```

   Anyone else has no snapshot. With `ESPN_ENABLED=true`, fill the database with the worker's
   range job, one league at a time:

   ```bash
   docker compose run --rm worker --job espn:range --sport nfl --from 2025-09-04 --to 2025-09-30
   ```

8. **Watch it from outside.** Add a free uptime monitor (Better Stack, UptimeRobot) on
   `https://<host>/health` (the process) and `https://<host>/ready` (the database). A host
   cannot report its own absence.

## Day to day

| To | Run |
|---|---|
| Ship what is on `main` | `./deploy.sh` |
| Roll back | Set `IMAGE_TAG=sha-<commit>` in `.env` and run `./deploy.sh` (the tags are on the package page); see [Rolling back](#rolling-back) |
| Read the logs | `docker compose logs -f web worker` |
| Open a database shell | `docker compose exec postgres psql -U lineops` |
| See the backups | `ls -lh backups/` and `docker compose logs backup` |
| Change a code | Make a new hash, put it in `.env`, `docker compose up -d web`. Everyone who came in on the old code is signed out |
| Let anyone read | `ACCESS_ALLOW_ANONYMOUS=true`, but only once stats come from a licensed source (plan §4) |

## Rolling back

Pin the build you want in `.env` (`IMAGE_TAG=sha-<commit>`) and run `./deploy.sh`. An `IMAGE_TAG` given
on the command line lasts for that command only, and the next `docker compose up` returns to `.env`'s.

An older image runs against the newer schema as long as the migrations since it only added. One did
not: `20261231190713_DropKpiDailies` drops a table that images from before it write on every alert
pass. Rolled back past it, the desk opens and the worker pulls, but every pass fails, so no alert is
raised or cleared. Going back past it therefore needs a backup from before it.

**Before** you take the release that holds it:

```bash
docker inspect -f '{{index .Config.Labels "org.opencontainers.image.revision"}}' "$(docker compose ps -q web)"
docker compose restart backup
docker compose logs -f --since 1m backup    # wait for "backup: wrote ...", then Ctrl+C
```

Note the first seven characters of the commit and the backup's name.

**To go back**, set `IMAGE_TAG=sha-<those seven characters>` in `.env`, then:

```bash
docker compose pull && ./restore.sh backups/<that backup> --force    # what came in since is lost
./deploy.sh
```

## Backups

The `backup` container writes `backups/xlines-<time>.dump` at start and every 24 hours after,
keeping 14 days. Those files sit on the same disk as the database, so they protect against a
bad migration or a deleted row, not a lost server. Copy them off the box too. A weekly cron
with `rclone` to Cloudflare R2 or Backblaze B2 costs nothing at this size:

```bash
# crontab -e
30 4 * * 0  rclone sync /opt/xlines/backups r2:xlines-backups --max-age 8d
```

`restore.sh` reads the dump before it stops anything, and saves the database it is about to replace
as `backups/before-restore-<time>.dump`, which the 14-day sweep never deletes: remove it once the
restore is proven. If a restore fails part way, web and worker are left stopped and it prints the
command that puts the saved database back.

**Restore one every quarter** into a scratch database (`./restore.sh backups/<file> --force`
on a spare VM, or a local Docker) and log it on the desk as an incident with its root cause
and corrective action. It is the same drill Ops runs for alerting, applied to the data.

## What is deliberately not here

- **An automatic deploy from GitHub.** Images build on every green `main` and wait. The
  server pulls when you run `deploy.sh`, so no key that can reach production lives in CI.
- **The Aspire dashboard.** It is anonymous. For telemetry, run `compose/telemetry.yml`
  locally, or send OTLP to a hosted backend (Grafana Cloud's free tier) by setting
  `Observability__Enabled=true` and `Observability__OtlpEndpoint` on web and worker.
- **A second web replica.** Blazor Server keeps each visitor's circuit in one process's
  memory. Two replicas need sticky sessions and shared Data Protection keys. One replica
  serves far more readers than a showcase will see.
