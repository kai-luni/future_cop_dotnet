"""Supply the retail sine table and adapt only the MIPS/host ABI differences."""
from pathlib import Path
import re
import struct
import sys

reference, disc, output = map(Path, sys.argv[1:])
game = reference / "src/game"

exe = (disc / "SLUS_007.39").read_bytes()


def table(address, count, fmt):
    return struct.unpack_from("<" + fmt * count, exe, 2048 + address - 0x80010000)


def array(ctype, name, values, alias=None):
    symbol = ' __asm__("' + alias + '")' if alias else ""
    return ctype + " " + name + "[]" + symbol + " = {" + ",".join(map(str, values)) + "};\n"


(output / "inputs.c").write_text(
    '#include "game/types.h"\n'
    + array("u16", "sine", table(0x8009A234, 1025, "H"), "D_8009A234")
)

for name, sub in (
    ("gUpdateDynamicLightNode", "renderer-scene"),
    ("gBuildSubcellMask", "other"),
    ("gBuildRotationMatrix", "utilities"),
    ("gTransformS16PointArray", "gte"),
    ("gSinCos", "utilities"),
):
    source = (game / sub / (name + ".c")).read_text()
    # Host gcc has no MIPS register names; the constrained empty asm statements are no-ops.
    source = re.sub(r' (?:__asm__|asm)[(]["][$]\d+["][)]', '', source)
    (output / (name + ".c")).write_text(source)
