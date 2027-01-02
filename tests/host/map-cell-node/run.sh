#!/usr/bin/env bash
# Compile the original map-cell draw units (gDrawMapCellNode, gDrawCellWindowObjects) and the Cpyr
# atlas loader (gLoadTextureChunksToVram, gBuildSpriteDescTable) and compare their output.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
decomp="${DECOMP:-$HOME/git/future-cop-lapd-ps1}"
disc="${FC_RETAIL_DISC:-$here/../../../build/disc/files}"
out="$(mktemp -d "${TMPDIR:-/tmp}/map-cell-node.XXXXXX")"
trap 'rm -rf -- "$out"' EXIT
mkdir "$out/game"
cp "$here/../hud/types.h" "$out/game/types.h"
python3 "$here/prepare.py" "$decomp" "$disc" "$out"
cc="${CC:-gcc}"
flags=(-std=gnu99 -O0 -fwrapv -fno-strict-aliasing -no-pie -I"$out")
"$cc" "${flags[@]}" "$here/draw.c" \
    "$out"/{inputs,gDrawMapCellNode,gTestFrustumMargin,gTestFrustumFixedNear,gIsTriangleFrontFacing}.c \
    "$out"/{gSinCos,gUpdateDynamicLightNode,gBuildSubcellMask,gBuildRotationMatrix,gTransformS16PointArray}.c \
    "$out"/{gLoadTextureChunksToVram,gBuildSpriteDescTable,gCountTrailingZeros}.c \
    -o "$out/draw"
"$cc" "${flags[@]}" "$here/window.c" \
    "$out"/{inputs,gDrawCellWindowObjects,gReapExpiredLightNodes,gUpdateDynamicLightNode}.c \
    "$out"/{gSinCos,gBuildSubcellMask,gBuildRotationMatrix,gTransformS16PointArray}.c \
    -o "$out/window"
"$out/draw" "$out/cpyr.bin" > "$out/actual"
"$out/window" >> "$out/actual"
if [[ "${1:-}" == --emit ]]; then
    cat "$out/actual"
else
    diff -u "$here/../../golden/map-cell-node.vectors" "$out/actual"
    printf 'map-cell-node: %s vectors PASS\n' "$(wc -l < "$out/actual")"
fi
