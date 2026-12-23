"""Supply the retail sine table and the CONFT Cpyr atlas, and adapt only MIPS/host ABI differences."""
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


def tag(name):
    return struct.unpack("<I", name[::-1].encode())[0]


# The CONFT Cpyr record: a streamed SHOC/SHDR record whose payload follows in SHOC/SDAT packets
# (FILL skips to the next 0x6000 read block), the layout gParseStreamedModuleChunks reassembles.
mis = (disc / "PA" / "CONFT.MIS").read_bytes()
record = next(p for p in range(24, len(mis) - 12, 4)
              if struct.unpack_from("<I", mis, p)[0] == tag("Cpyr")
              and struct.unpack_from("<I", mis, p - 24)[0] == tag("SHOC")
              and struct.unpack_from("<I", mis, p - 8)[0] == tag("SHDR"))
size = struct.unpack_from("<i", mis, record + 8)[0]
packet = record - 24 + struct.unpack_from("<i", mis, record - 20)[0]
payload = bytearray()
while len(payload) < size:
    if struct.unpack_from("<I", mis, packet)[0] == tag("FILL"):
        packet = (packet // 0x6000 + 1) * 0x6000
        continue
    length = struct.unpack_from("<I", mis, packet + 4)[0]
    assert struct.unpack_from("<I", mis, packet)[0] == tag("SHOC")
    assert struct.unpack_from("<I", mis, packet + 16)[0] == tag("SDAT")
    payload += mis[packet + 20:packet + 20 + min(length - 20, size - len(payload))]
    packet += length
(output / "cpyr.bin").write_bytes(bytes(payload))

for name, sub in (
    ("gDrawMapCellNode", "renderer-scene"),
    ("gDrawCellWindowObjects", "renderer-scene"),
    ("gReapExpiredLightNodes", "renderer-scene"),
    ("gUpdateDynamicLightNode", "renderer-scene"),
    ("gTestFrustumMargin", "gpu-2d-hud"),
    ("gTestFrustumFixedNear", "gpu-2d-hud"),
    ("gBuildSpriteDescTable", "gpu-2d-hud"),
    ("gLoadTextureChunksToVram", "memory-resources"),
    ("gIsTriangleFrontFacing", "utilities"),
    ("gCountTrailingZeros", "utilities"),
    ("gBuildRotationMatrix", "utilities"),
    ("gSinCos", "utilities"),
    ("gBuildSubcellMask", "other"),
    ("gTransformS16PointArray", "gte"),
):
    source = (game / sub / (name + ".c")).read_text()
    # Host gcc has no MIPS register names; the constrained empty asm statements are no-ops.
    source = re.sub(r' (?:__asm__|asm)[(]["][$]\d+["][)]', '', source)
    (output / (name + ".c")).write_text(source)
