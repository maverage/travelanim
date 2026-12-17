#!/bin/bash
set -euo pipefail
if [[ ! -s /player/TravelAnim.x86_64 ]]; then
    echo "Build the Linux player first with docker compose run --rm unity." >&2
    exit 1
fi
test -f "$1" || { echo "Missing project: $1" >&2; exit 1; }
# A Windows bind mount can lose executable bits. Keep the host build read-only.
cp -R /player /tmp/travelanim
cd /tmp/travelanim
chmod +x TravelAnim.x86_64
exec xvfb-run -a -s '-screen 0 1920x1080x24' ./TravelAnim.x86_64 \
    -batchmode -force-glcore -logFile - --render "$1" --output /output
