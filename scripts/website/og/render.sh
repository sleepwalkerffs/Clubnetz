#!/usr/bin/env bash
# Renders website/og/{en,de}.jpg (1200x630, the preview of shared links) from the templates next to this script.
# Needs Microsoft Edge or Chrome and ffmpeg. Run from the repository root: bash scripts/website/og/render.sh
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../../.." && pwd)"
browser="${BROWSER_EXE:-/c/Program Files (x86)/Microsoft/Edge/Application/msedge.exe}"
tmp="$(mktemp -d)"
for lang in en de; do
    "$browser" --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 --window-size=1200,630 \
        --allow-file-access-from-files --user-data-dir="$tmp/profile" --screenshot="$tmp/$lang.png" "file:///$(cygpath -m "$here/$lang.html" 2>/dev/null || echo "$here/$lang.html")" >/dev/null 2>&1
    ffmpeg -loglevel error -y -i "$tmp/$lang.png" -q:v 3 "$root/website/og/$lang.jpg"
done
rm -rf "$tmp"
echo "website/og/en.jpg and website/og/de.jpg written"
