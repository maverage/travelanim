#!/usr/bin/env bash
# Render TravelAnim projects with the software preview renderer in Docker.
# No Unity needed. Videos go to Recordings/. Imagery tiles and the base atlas are
# cached in the Docker volume travelanim-cache (not in the possibly synced
# source folder); remove it with `docker volume rm travelanim-cache`.
#
#   Tools/preview/run.sh Assets/StreamingAssets/TravelAnim/Samples/Australia.travel.json
#   Tools/preview/run.sh PROJECT.travel.json --stills 16,76 --out Recordings/stills
#   Tools/preview/run.sh --help
set -euo pipefail
cd "$(dirname "$0")/../.."

export MSYS_NO_PATHCONV=1
repo=$(pwd -W 2>/dev/null || pwd)
image=travelanim-preview:dev

docker build -q -t "$image" Tools/preview >/dev/null
mkdir -p Recordings
exec docker run --rm -v "$repo:/repo" -v travelanim-cache:/repo/Cache "$image" "$@"
