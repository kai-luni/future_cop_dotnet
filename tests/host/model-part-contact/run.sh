#!/usr/bin/env bash
# Compile the unchanged pair test, narrow phase and both box leaves for MIPS.
# qemu-user has no COP2; the harness models just the two GTE operations.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
decomp="${DECOMP:-$HOME/git/future-cop-lapd-ps1}"
toolchain="$decomp/.toolchain"
qemu="${QEMU:-$HOME/.local/share/qemu-user/extracted/usr/bin/qemu-mipsel}"
qemu_i386="${QEMU_I386:-$(dirname "$qemu")/qemu-i386}"
out="$(mktemp -d "${TMPDIR:-/tmp}/model-part-contact.XXXXXXXX")"
trap 'rm -rf "$out"' EXIT

export PATH="$toolchain/mipsel-binutils/root/usr/bin:$PATH"
export LD_LIBRARY_PATH="$toolchain/mipsel-binutils/root/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
compiler="$toolchain/gcc-2.7.2-cdk"
maspsx=("$toolchain"/maspsx-*/maspsx.py)
awk '!/^#/ && NF {printf "{%s, 0x%sU, 0x%sU},\n", $1, $2, $3}' \
    "$here/../../golden/model-part-contact.vectors" > "$out/vectors.inc"
objects=()
for source in \
    "$here/harness.c" \
    "$decomp"/src/game/gameplay-ai/{gTestEntityPairCollision,gTestPartPairHit,gFindFirstOverlappingModelBox,gBoxOverlapBitmask}.c \
    "$decomp"/src/game/gte/gBuildViewMatrix.c \
    "$decomp"/src/game/utilities/{gTransposeMatrix3x3,gMulMatrixVector,gTransformPointQ16}.c; do
    unit="$(basename "$source" .c)"
    if [ -x "$qemu_i386" ]; then
        # Run the legacy 32-bit executables on hosts without native i386 execution.
        "$qemu_i386" "$compiler/cpp" -I"$decomp/include" -I"$out" "$source" "$out/unit.i"
        "$qemu_i386" "$compiler/cc1" -quiet -O2 -msoft-float -G0 "$out/unit.i" -o "$out/raw.s"
    else
        "$compiler/gcc" -B"$compiler/" -I"$decomp/include" -I"$out" \
            -O2 -msoft-float -G0 -S "$source" -o "$out/raw.s"
    fi
    python3 "${maspsx[0]}" < "$out/raw.s" | python3 "$decomp/tests/host/fix_align.py" > "$out/unit.s"
    mipsel-linux-gnu-as -o "$out/$unit.o" "$out/unit.s"
    objects+=("$out/$unit.o")
done
mipsel-linux-gnu-as -o "$out/crt0.o" "$decomp/tests/host/crt0.s"
mipsel-linux-gnu-ld -static -e __start --wrap=func_80061CAC \
    -o "$out/probe" "$out/crt0.o" "${objects[@]}"
"$qemu" "$out/probe"
