#!/usr/bin/env bash
# Check the original HUD call sequence and the expanded radar/reticle packet vectors.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
decomp="${DECOMP:-$HOME/git/future-cop-lapd-ps1}"
out="$(mktemp -d "${TMPDIR:-/tmp}/hud-draw.XXXXXX")"
mkdir -p "$out/legacy/src/game" "$out/game"
ln -s "$decomp/src/game/gpu-2d-hud/gDrawInGameHud.c" "$out/legacy/src/game/80047F30.c"
ln -s "$decomp/src/game/gpu-2d-hud/gEmitTranslucentTileRect.c" "$out/legacy/src/game/8001C214.c"
DECOMP="$out/legacy" bash "$here/../hud/hud_test.sh"
python3 "$here/oblique_oracle.py" "$decomp/build/disc/files/SLUS_007.39" >&2
python3 "$here/prepare.py" "$decomp" "$out"
cp "$here/../hud/types.h" "$out/game/types.h"
"${CC:-gcc}" -std=gnu99 -O0 -fwrapv -I"$out" "$here/radar.c" "$out"/*.c -o "$out/radar"
"$out/radar" > "$out/radar.vectors"
if [[ "${1:-}" == --emit ]]; then
    cat "$out/radar.vectors"
else
    sed -n '/^# RADAR /p' "$here/../../golden/hud-draw.vectors" | cut -c 3- > "$out/expected"
    diff -u "$out/expected" "$out/radar.vectors"
    printf 'hud: %s expanded radar/reticle records PASS\n' "$(wc -l < "$out/radar.vectors")"
fi
