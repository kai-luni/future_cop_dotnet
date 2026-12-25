#!/usr/bin/env bash
# Compile the original map-light grid units and compare the placed nodes, chains and masks.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
decomp="${DECOMP:-$HOME/git/future-cop-lapd-ps1}"
disc="${FC_RETAIL_DISC:-$here/../../../build/disc/files}"
out="$(mktemp -d "${TMPDIR:-/tmp}/map-light-grid.XXXXXX")"
trap 'rm -rf -- "$out"' EXIT
mkdir "$out/game"
cp "$here/../hud/types.h" "$out/game/types.h"
python3 "$here/prepare.py" "$decomp" "$disc" "$out"
"${CC:-gcc}" -std=gnu99 -O0 -fwrapv -fno-strict-aliasing -no-pie -I"$out" \
    "$here/grid.c" \
    "$out"/{inputs,gUpdateDynamicLightNode,gBuildSubcellMask,gBuildRotationMatrix,gTransformS16PointArray,gSinCos}.c \
    -o "$out/grid"
"$out/grid" > "$out/actual"
if [[ "${1:-}" == --emit ]]; then
    cat "$out/actual"
else
    diff -u "$here/../../golden/map-light-grid.vectors" "$out/actual"
    printf 'map-light-grid: %s vectors PASS\n' "$(wc -l < "$out/actual")"
fi
