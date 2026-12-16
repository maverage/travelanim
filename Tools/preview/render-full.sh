#!/usr/bin/env bash
# Full 4K + 1080x1920 renders of the sample projects, one after another, with a
# watchdog: a render that dies is restarted (up to 5 times) and resumes from
# its finished 10-second chunks. One worker by default to keep memory low.
# Logs go to Recordings/render-<name>.log.
#
#   Tools/preview/render-full.sh                     # Oebisfelde, then Australia
#   JOBS=2 Tools/preview/render-full.sh Australia
set -euo pipefail
cd "$(dirname "$0")/../.."

samples=Assets/StreamingAssets/TravelAnim/Samples
jobs=${JOBS:-1}
[[ $# -gt 0 ]] || set -- Oebisfelde Australia
mkdir -p Recordings

for n in "$@"; do
  log=Recordings/render-$n.log
  container=travelanim-render-$n
  : > "$log"
  ok=0
  for attempt in 1 2 3 4 5; do
    resume=()
    [[ $attempt -gt 1 ]] && resume=(--resume)
    echo "== $(date '+%F %T') $n attempt $attempt" >> "$log"
    docker rm -f "$container" >/dev/null 2>&1 || true
    status=0
    RENDER_NAME=$container bash Tools/preview/run.sh "$samples/$n.travel.json" --preset full --out Recordings \
      --jobs "$jobs" "${resume[@]}" >> "$log" 2>&1 || status=$?
    # The Docker client can lose the connection while the container renders on:
    # wait for the container itself rather than starting a second render.
    if docker inspect "$container" >/dev/null 2>&1; then
      echo "== $(date '+%F %T') docker client exited ($status) but the container is alive: waiting" >> "$log"
      docker logs -f --since 0s "$container" >> "$log" 2>&1 &
      follower=$!
      status=$(docker wait "$container" || echo 1)
      kill "$follower" 2>/dev/null || true
    fi
    if [[ $status -eq 0 ]]; then
      ok=1
      echo "== $(date '+%F %T') $n done" >> "$log"
      break
    fi
    echo "== $(date '+%F %T') $n attempt $attempt failed with exit $status" >> "$log"
    sleep 10
  done
  [[ $ok -eq 1 ]] || { echo "== $(date '+%F %T') $n gave up" >> "$log"; exit 1; }
done
