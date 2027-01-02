#!/usr/bin/env bash
# Compile the original dome-patch mesh and shaded draw units; compare the emitted vectors.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
decomp="${DECOMP:-$HOME/git/future-cop-lapd-ps1}"
disc="${FC_RETAIL_DISC:-$here/../../../build/disc/files}"
out="$(mktemp -d "${TMPDIR:-/tmp}/dome-mesh.XXXXXX")"
trap 'rm -rf -- "$out"' EXIT
mkdir "$out/game"
cp "$here/../hud/types.h" "$out/game/types.h"
python3 "$here/prepare.py" "$decomp" "$disc" "$out"
"${CC:-gcc}" -std=gnu99 -O0 -fwrapv -I"$out" \
    "$here"/dome.c "$here"/shaded.c \
    "$out"/inputs.c \
    "$out"/{gBuildDomePatchMesh,gGenDomePatchVertices,gBuildDomeFaceIndices,gSinCos}.c \
    "$out"/{gDrawAttachedModelList,gDrawShadedModel,gScaleVertexStream}.c \
    "$out"/{gVectorLength3D,gApproximateLength2}.c \
    -o "$out/dome"
"$out/dome" > "$out/actual"
if [[ "${1:-}" == --emit ]]; then
    cat "$out/actual"
else
    diff -u "$here/../../golden/dome-patch-mesh.vectors" "$out/actual"
    printf 'dome-mesh: %s vectors PASS\n' "$(wc -l < "$out/actual")"
fi
