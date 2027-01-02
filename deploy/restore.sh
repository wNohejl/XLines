#!/usr/bin/env bash
# Restore a custom-format dump into the server's database: a nightly backup from ./backups,
# or the development snapshot (data/personal/snapshots/lineops.dump, the owner's private clone)
# for a first load.
#
#   ./restore.sh backups/xlines-2026-10-01T0400Z.dump
#   ./restore.sh lineops.dump --force      # replace a database that already holds games
#
# The same steps as scripts/data/restore-data.ps1: the schema is dropped and recreated rather than
# restored with --clean, because the partitioned odds tables trip --clean's constraint order.
# The desk and the worker are stopped first, so nothing writes into a half-restored schema,
# and started again after.
#
# Run this against a scratch copy once a quarter and record it as an incident with an RCA —
# a backup nobody has restored is a hope (going-public plan §3.3).
set -euo pipefail
# A dump is the whole database, the journal included: readable by its owner alone.
umask 077
cd "$(dirname "$0")"

dump="${1:?usage: ./restore.sh <file.dump> [--force]}"
force="${2:-}"
[[ -f "$dump" ]] || { echo "restore: no such file: $dump" >&2; exit 1; }

# SCRAM is required for local connections too (POSTGRES_INITDB_ARGS), so the tools inside the
# container need the password; it comes from .env, where compose reads it. Exported and passed by
# name, so it is never in a command line another user's `ps` can read.
PGPASSWORD=$(grep -E '^POSTGRES_PASSWORD=' .env | cut -d= -f2- | tr -d '"'"'"' \r')
export PGPASSWORD
pg() { docker compose exec -T -e PGPASSWORD postgres "$@"; }
psql() { pg psql -U lineops -d lineops -X -q -A -t -v ON_ERROR_STOP=1 "$@"; }

docker compose up -d postgres
# Over TCP: while a new volume is being initialised Postgres answers on its socket alone, then restarts.
until docker compose exec -T postgres pg_isready -h 127.0.0.1 -U lineops -d lineops >/dev/null 2>&1; do sleep 1; done

# No Games table is an empty database. Any other failure stops here: read as "no games" it would
# skip both the --force check and the safety dump below.
unreadable() { echo "restore: could not read the current database; nothing was changed." >&2; exit 1; }
exists=$(echo "select to_regclass('public.\"Games\"') is not null" | psql) || unreadable
games=0
if [[ "$exists" == "t" ]]; then
    games=$(echo 'select count(*) from "Games"' | psql) || unreadable
fi
if [[ "${games:-0}" -gt 0 && "$force" != "--force" ]]; then
    echo "restore: this database holds $games games. Re-run with --force to replace them." >&2
    exit 1
fi

# Read the dump's contents before anything stops: a cut-short or foreign file is refused here, while
# the database it would have replaced is still there.
pg pg_restore -l < "$dump" >/dev/null || { echo "restore: $dump is not a dump pg_restore can read; nothing was changed." >&2; exit 1; }

docker compose stop web worker
saved=""
finish() {
    status=$?
    # After a restore that failed part way the schema is half there: started on it, the desk would
    # migrate and seed what is left. Until the drop, and after a good restore, they start again.
    if [[ $status -eq 0 || -z "$dropped" ]]; then
        docker compose up -d web worker
    else
        echo "restore: FAILED part way; web and worker are left stopped." >&2
        [[ -z "$saved" ]] || echo "restore: what was here before is in $saved: ./restore.sh $saved --force" >&2
    fi
}
dropped=""
trap finish EXIT

# What this replaces, taken now that nothing writes. Named apart from the nightly dumps, so their
# retention never deletes it.
if [[ "${games:-0}" -gt 0 ]]; then
    mkdir -p backups
    saved="backups/before-restore-$(date -u +%Y-%m-%dT%H%M%SZ).dump"
    pg pg_dump -U lineops -d lineops -Fc -Z 6 > "$saved" || { rm -f "$saved"; saved=""; echo "restore: could not back up the current database; nothing was changed." >&2; exit 1; }
    echo "restore: the current database is saved in $saved"
fi

dropped=yes
echo 'set client_min_messages = warning; drop schema public cascade; create schema public;' | psql
pg pg_restore -U lineops -d lineops --no-owner --no-privileges < "$dump"

# The restore made every table the superuser's; give them back to the desk's own role.
docker compose run --rm db-role

echo "select s.\"Key\" || ': ' || count(*) from \"Games\" g join \"Sports\" s on s.\"Id\" = g.\"SportId\" group by s.\"Key\" order by 1" | psql
echo "restore: done; starting web and worker."
