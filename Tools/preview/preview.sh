#!/usr/bin/env bash
# Quick 480p preview videos of the samples, for iterating on features:
# Australia and Taipei in portrait (480x854), Oebisfelde in landscape (854x480).
# All read the same project files as the full render, so they stay in sync.
# Videos go to Recordings/preview/. Extra arguments are passed on, e.g.
#
#   Tools/preview/preview.sh                      # all samples
#   Tools/preview/preview.sh --stills 16,165      # stills only
#   Tools/preview/preview.sh --start 160 --end 200
#
# Full 4K/1080p renders: Tools/preview/run.sh PROJECT.travel.json (only when asked).
set -euo pipefail
cd "$(dirname "$0")/../.."

samples=Assets/StreamingAssets/TravelAnim/Samples
Tools/preview/run.sh "$samples/Australia.travel.json" --preset preview-portrait --out Recordings/preview "$@"
Tools/preview/run.sh "$samples/Oebisfelde.travel.json" --preset preview-landscape --out Recordings/preview "$@"
Tools/preview/run.sh "$samples/Taipei.travel.json" --preset preview-portrait --out Recordings/preview "$@"
