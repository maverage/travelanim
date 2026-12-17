#!/usr/bin/env bash
# Full 4K + 1080x1920 renders of the sample projects, one after another, with a
# watchdog: a render that dies is restarted (up to 5 times) and picks up its
# finished 10-second chunks; chunks it shares with the other project (the
# common opening legs) are reused too. Two workers by default;
# NAME=JOBS sets the workers for one project. A render container of the same
# name that is already running is taken over (waited for), not replaced.
# Logs go to Recordings/render-<name>.log.
#
#   Tools/preview/render-full.sh                     # Oebisfelde, then Australia
#   Tools/preview/render-full.sh Oebisfelde=1 Australia=2
#   JOBS=2 Tools/preview/render-full.sh Australia
set -euo pipefail
cd "$(dirname "$0")/../.."

samples=Assets/StreamingAssets/TravelAnim/Samples
[[ $# -gt 0 ]] || set -- Oebisfelde Australia
mkdir -p Recordings

for spec in "$@"; do
  n=${spec%%=*}
  jobs=${JOBS:-2}
  [[ $spec == *=* ]] && jobs=${spec#*=}
  log=Recordings/render-$n.log
  container=travelanim-render-$n
  ok=0
  adopt=0
  if [[ $(docker inspect -f '{{.State.Running}}' "$container" 2>/dev/null) == true ]]; then
    adopt=1
    echo "== $(date '+%F %T') $n: taking over the running render" >> "$log"
  else
    : > "$log"
  fi
  for attempt in 1 2 3 4 5; do
    status=0
    if (( adopt )); then
      # Its own docker client still writes the log; just wait for the container.
      adopt=0
      status=$(docker wait "$container" || echo 1)
    else
      resume=()
      [[ $attempt -gt 1 ]] && resume=(--resume)
      echo "== $(date '+%F %T') $n attempt $attempt, $jobs worker(s)" >> "$log"
      docker rm -f "$container" >/dev/null 2>&1 || true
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
