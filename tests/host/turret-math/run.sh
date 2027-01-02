#!/bin/bash
# Run unchanged PS1 C turret units (8002CC30, 800600E8, 80060238, 800188D0, 8001846C,
# 80095C30, 80010750, 80010234) with gcc 2.7.2 and qemu-mipsel against tests/golden/turret-math.vectors.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
DOTNET="$(cd "$HERE/../../.." && pwd)"
DECOMP="${DECOMP:-$HOME/git/future-cop-lapd-ps1}"
DISC="${FC_RETAIL_DISC:-$DOTNET/build/disc/files}"
SLUS="${SLUS:-$DISC/SLUS_007.39}"
T="$DECOMP/.toolchain"
QEMU="${QEMU:-$HOME/.local/share/qemu-user/extracted/usr/bin/qemu-mipsel}"
OUT="$(mktemp -d "${TMPDIR:-/tmp}/turret-math.XXXXXXXX")"
trap 'rm -rf "$OUT"' EXIT

if [ ! -f "$SLUS" ]; then
    echo "turret-math: missing retail executable: $SLUS" >&2
    exit 2
fi

export PATH="$T/mipsel-binutils/root/usr/bin:$PATH"
export LD_LIBRARY_PATH="$T/mipsel-binutils/root/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
GCC="$T/gcc-2.7.2-cdk/gcc"
MASPSX=("$T"/maspsx-*/maspsx.py)
compile() {
    "$GCC" -B"$T/gcc-2.7.2-cdk/" -I"$DECOMP/include" -O2 -msoft-float -G0 -S "$1" -o "$OUT/tmp.s" 2>/dev/null
    python3 "${MASPSX[0]}" "$OUT/tmp.s" | python3 "$DECOMP/tests/host/fix_align.py" > "$OUT/tmp.mas.s"
    mipsel-linux-gnu-as -o "$2" "$OUT/tmp.mas.s"
}

python3 "$HERE/prepare.py" "$DISC" "$OUT"

UNITS=(
    gameplay-ai/gUpdatePropTick
    gameplay-ai/gAcquireAttackTarget
    gameplay-ai/gStepAttackScheduler
    utilities/gBuildRotationMatrix
    utilities/gSinCos
    utilities/gAtan2
    gte/gGteLoadMatrix
    gte/gGteTransformVerticesWide
)
OBJS=()
for u in "${UNITS[@]}"; do
    compile "$DECOMP/src/game/$u.c" "$OUT/$(basename "$u").o"
    OBJS+=("$OUT/$(basename "$u").o")
done

left=$(mipsel-linux-gnu-objdump -d "${OBJS[@]}" | grep -c 'lui.*0x800' || true)
[ "$left" = 0 ] || { echo "turret-math: unexpected KSEG0 literal ($left)" >&2; exit 2; }

compile "$OUT/inputs.c" "$OUT/inputs.o"
compile "$HERE/harness.c" "$OUT/harness.o"
mipsel-linux-gnu-as -o "$OUT/crt0.o" "$DECOMP/tests/host/crt0.s"

cat > "$OUT/ram.s" <<EOF
.section .retailram,"aw",@progbits
.globl D_RAM
D_RAM:
.incbin "$SLUS", 0x800, 0x8F800
.space 0x10800
EOF
mipsel-linux-gnu-as -o "$OUT/ram.o" "$OUT/ram.s"

DEFS=""
for s in $(mipsel-linux-gnu-nm -u "${OBJS[@]}" "$OUT/harness.o" | awk '{print $2}' \
           | grep -E '^D_8[0-9A-F]{7}$' | sort -u); do
    DEFS="$DEFS --defsym=$s=$(printf '0x%X' $((0x${s#D_} - 0x70000000)))"
done

mipsel-linux-gnu-ld -static -e __start --section-start=.retailram=0x10010000 $DEFS \
    -o "$OUT/turret_math" "$OUT/crt0.o" "$OUT/harness.o" "$OUT/inputs.o" "${OBJS[@]}" "$OUT/ram.o"

"$QEMU" "$OUT/turret_math" > "$OUT/actual"
test -s "$OUT/actual"
if [ "${1:-}" = --emit ]; then
    cat "$OUT/actual"
else
    diff -u "$DOTNET/tests/golden/turret-math.vectors" "$OUT/actual"
    printf 'turret-math: %s vectors PASS (unchanged C, qemu-mipsel)
' "$(grep -vc '^#' "$OUT/actual")"
fi
