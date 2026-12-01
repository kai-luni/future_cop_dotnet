#!/usr/bin/env bash
# Compile the original renderer and compare the normalized emitted GPU packets.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
decomp="${DECOMP:-$HOME/git/future-cop-lapd-ps1}"
disc="${FC_RETAIL_DISC:-$here/../../../build/disc/files}"
out="$(mktemp -d "${TMPDIR:-/tmp}/muzzle-draw.XXXXXX")"
trap 'rm -rf -- "$out"' EXIT
mkdir "$out/game"
cp "$here/../hud/types.h" "$out/game/types.h"
python3 "$here/prepare.py" "$decomp" "$disc" "$out"
"${CC:-gcc}" -std=gnu99 -O0 -fwrapv -I"$out" \
    "$here/ring.c" "$out"/*.c \
    "$decomp/src/game/utilities/gSinCos.c" \
    "$decomp/src/game/renderer-scene/gInitDomeEffectFadeRate.c" -o "$out/ring"
"$out/ring" > "$out/actual"
if [[ "${1:-}" == --emit ]]; then
    cat "$out/actual"
else
    diff -u "$here/../../golden/muzzle-draw.vectors" "$out/actual"
    printf 'muzzle-draw: %s packet vectors PASS\n' "$(wc -l < "$out/actual")"
fi
