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

docker compose pull
docker compose up -d --remove-orphans
docker image prune -f >/dev/null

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
        exit 0
    fi
    sleep 2
done

echo "deploy: https://$host/ready did not answer within 90 seconds. Recent logs:" >&2
docker compose logs --tail 20 caddy >&2
docker compose logs --tail 40 web >&2
exit 1
