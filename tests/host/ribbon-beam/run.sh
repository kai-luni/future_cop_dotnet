#!/usr/bin/env bash
# Compile the original ribbon-beam strip tessellator and compare the emitted rings.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
decomp="${DECOMP:-$HOME/git/future-cop-lapd-ps1}"
disc="${FC_RETAIL_DISC:-$here/../../../build/disc/files}"
out="$(mktemp -d "${TMPDIR:-/tmp}/ribbon-beam.XXXXXX")"
trap 'rm -rf -- "$out"' EXIT
mkdir "$out/game"
cp "$here/../hud/types.h" "$out/game/types.h"
python3 "$here/prepare.py" "$decomp" "$disc" "$out"
"${CC:-gcc}" -std=gnu99 -O0 -fwrapv -fno-strict-aliasing -no-pie -I"$out" \
    "$here/strip.c" \
    "$out"/{inputs,gBuildRibbonBeamStrip,gComputeEffectEndPoint,gNormalizeGetLength,gSqrt12,gAdvancePrimaryPrng,gSeedPrng,gNextLcgRand}.c \
    -o "$out/strip"
"$out/strip" > "$out/actual"
if [[ "${1:-}" == --emit ]]; then
    cat "$out/actual"
else
    diff -u "$here/../../golden/ribbon-beam.vectors" "$out/actual"
    printf 'ribbon-beam: %s vectors PASS\n' "$(wc -l < "$out/actual")"
fi
