#!/usr/bin/env bash
# Pull the published images and restart onto them. Run on the server, from this directory.
#
#   ./deploy.sh                      # whatever IMAGE_TAG in .env says (main by default)
#
# To pin one build, or roll back to it, set IMAGE_TAG=sha-1a2b3c4 in .env and run this. Given on the
# command line it lasts for this run only: the next `docker compose up` goes back to what .env says.
#
# Migrations run when web and worker start (DatabaseInitializer); EF's migration lock keeps
# the two from racing. A migration normally only adds, so the previous image still runs against
# the newer schema when rolling back. DropKpiDailies is the exception: an image from before it
# serves the desk but its alert rules fail on every pass (README, "Rolling back").
set -euo pipefail
cd "$(dirname "$0")"

if [[ ! -f .env ]]; then
    echo "deploy: no .env here. Copy .env.example to .env and fill it in." >&2
    exit 1
fi

if [[ "$(stat -c %a .env)" != "600" ]]; then
    echo "deploy: .env is readable by others; chmod 600 .env" >&2
    exit 1
fi

mkdir -p backups
# The dumps hold the whole database, the journal included. The backup container runs as this
# directory's owner (compose.yml), so the owner is all that needs to get in.
chmod 700 backups

docker compose pull
# Caddy and the worker wait for a healthy desk, so a build that never becomes healthy fails here,
# before the wait below: say why, and how to go back, rather than just ending.
if ! docker compose up -d --remove-orphans; then
    echo "deploy: the stack did not start. State and recent logs:" >&2
    docker compose ps -a >&2
    docker compose logs --tail 60 web db-role worker >&2
    echo "deploy: to go back, set IMAGE_TAG=sha-<previous commit> in .env and run ./deploy.sh again (README, \"Rolling back\")." >&2
    exit 1
fi

# Asked from outside, through Caddy, so the answer covers DNS, the certificate, the proxy and
# the database — everything a visitor's request crosses. /ready is anonymous in every mode.
host=$(grep -E '^XLINES_HOST=' .env | cut -d= -f2- | tr -d '"'"'"' \r')
echo "deploy: waiting for https://$host/ready ..."
for _ in $(seq 1 45); do
    if curl -fsS --max-time 5 "https://$host/ready" >/dev/null 2>&1; then
        # /ready is the desk's word alone. The worker pulls and raises the alerts, so one that keeps
        # crashing would stop both behind a healthy page.
        worker=$(docker compose ps -aq worker)
        restarts() { docker inspect -f '{{.RestartCount}}' "$worker"; }
        before=$(restarts)
        sleep 20
        if [[ "$(docker inspect -f '{{.State.Status}}' "$worker")" != "running" || "$(restarts)" != "$before" ]]; then
            echo "deploy: the desk is ready but the worker is not staying up, so nothing is pulled and no alert is raised:" >&2
            docker compose logs --tail 40 worker >&2
            exit 1
        fi
        echo "deploy: ready, and the worker is running."
        docker compose ps
        # Only now: until this build is proven, the one it replaced is worth keeping on the disk.
        docker image prune -f >/dev/null
        exit 0
    fi
    sleep 2
done

echo "deploy: https://$host/ready did not answer within 90 seconds. Recent logs:" >&2
docker compose logs --tail 20 caddy >&2
docker compose logs --tail 40 web >&2
exit 1
