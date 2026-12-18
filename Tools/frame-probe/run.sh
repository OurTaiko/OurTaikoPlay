#!/bin/zsh
# Runs a frame-probe Player (OurTaiko.Editor.FrameProbeBuild) with a config and waits for it, with a time limit.
#   run.sh <OurTaikoPlay.app> <config.json> <output folder> <limit seconds> [stage bundles folder]
# The config's "output" is replaced by <output folder>. The stage bundles folder (a game's fetched
# Resources/Stage) is copied into the Player's own data the first time, so every published backdrop is there offline.
set -e
APP=${1:A}; CONFIG=${2:A}; OUT=${3:A}; LIMIT=$4; STAGE=$5
mkdir -p "$OUT"
if [[ -n "$STAGE" && ! -d "$APP/Resources/Stage" ]]; then mkdir -p "$APP/Resources"; cp -cR "$STAGE" "$APP/Resources/Stage"; fi
python3 - "$CONFIG" "$OUT" <<'PY'
import json, sys
config = json.load(open(sys.argv[1]))
config["output"] = sys.argv[2]
json.dump(config, open(sys.argv[2] + "/config.json", "w"), indent=1)
PY
"$APP/Contents/MacOS/"* -frameProbe "$OUT/config.json" -screen-fullscreen 0 -screen-width 1920 -screen-height 1080 -logFile "$OUT/player.log" &
PID=$!
START=$(date +%s)
while kill -0 $PID 2>/dev/null; do
  if (( $(date +%s) - START > LIMIT )); then echo "TIMEOUT after $LIMIT s: killing $PID"; kill -9 $PID; exit 99; fi
  sleep 2
done
set +e
wait $PID
echo "player exit $? after $(( $(date +%s) - START )) s"
