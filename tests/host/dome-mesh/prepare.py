"""Supply retail inputs and adapt only the MIPS/host ABI differences."""
from pathlib import Path
import re
import struct
import sys

reference, disc, output = map(Path, sys.argv[1:])
game = reference / "src/game"


def record(mission, wanted_row, column, kind):
    row = 0
    for pos in range(0, len(mission) - 24, 4):
        if mission[pos:pos + 4] != b"TCAt":
            continue
        length, = struct.unpack_from("<I", mission, pos + 4)
        if length < 0x18 or pos + length > len(mission):
            continue
        data = mission[pos + 8:pos + length]
        if data[4] == 0x56:
            row, = struct.unpack_from("<I", data, 0x14)
        if (row, data[0x14], data[4]) == (wanted_row, column, kind):
            return data
    raise ValueError(f"Missing retail record {wanted_row}:{column:#x}")


exe = (disc / "SLUS_007.39").read_bytes()
mission = (disc / "PA/CONFT.MIS").read_bytes()


def table(address, count, fmt):
    return struct.unpack_from("<" + fmt * count, exe, 2048 + address - 0x80010000)


def array(ctype, name, values, alias=None):
    symbol = f' __asm__("{alias}")' if alias else ""
    return f"{ctype} {name}[]{symbol} = {{" + ",".join(map(str, values)) + "};\n"


(output / "inputs.c").write_text(
    '#include "game/types.h"\n'
    + array("u8", "meshRecord", record(mission, 0, 0x50, 0x5C))
    + array("u16", "sine", table(0x8009A234, 1025, "H"), "D_8009A234")
)

# MIPS register aliases carry no host meaning; drop them like the muzzle-draw harness.
REGISTER_ALIAS = re.compile(r' (?:__asm__|asm)\("\$\d+"\)')
# addiu with a negative immediate is plain subtraction on the host.
ADDIU_NEG = re.compile(r'__asm__\("addiu %0,%1,-(\d+)" : "=r"\((\w+)\) : "r"\((\w+)\)\);')
# addiu from $zero is a plain constant (gDrawShadedModel.c:201).
ADDIU_ZERO = re.compile(r'__asm__\("addiu %0,\$0,(\d+)" : "=r"\((\w+)\)\);')
# Pointer fields the decomp typed s32: the retail structs hold 4-byte pointers that the
# shaded draw path dereferences, so they widen like the muzzle-draw harness's node pointers.
POINTER_FIELDS = {
    "gBuildDomePatchMesh": [
        ("extern s32 gTableBuffer", "extern void *gTableBuffer"),
        ("extern s32 gLevelVertexBlock", "extern void *gLevelVertexBlock"),
        ("    s32 unk10;\n    s32 unk14;", "    void *unk10;\n    void *unk14;"),
    ],
    "gDrawAttachedModelList": [
        ("extern void gDrawShadedModel(s32, struct Object *", "extern void gDrawShadedModel(void *, struct Object *"),
        ("    s32 data9c;", "    void *data9c;"),
    ],
    # MIPS pointer arithmetic in s32 (vertex base + index * 8); host pointers are wider.
    "gDrawShadedModel": [("(s32)vp", "(long)vp")],
    "gScaleVertexStream": [
        ('__asm__ volatile ("addu %0,%1,%2" : "=r"(dst) : "r"(addr), "r"(dst));',
         'dst = (struct Out6CAAC *)((u8 *)dst + addr);'),
    ],
}


def translate(source, name):
    source = REGISTER_ALIAS.sub('', source)
    source = ADDIU_NEG.sub(lambda m: f"{m.group(2)} = {m.group(3)} - {m.group(1)};", source)
    source = ADDIU_ZERO.sub(lambda m: f"{m.group(2)} = {m.group(1)};", source)
    for old, new in POINTER_FIELDS.get(name, []):
        if old not in source:
            raise ValueError(f"Pointer-width anchor missing in {name}: {old!r}")
        source = source.replace(old, new)
    for argument in re.findall(r'(?:__asm__|asm)\("([^"]*)"\)', source):
        # Only plain symbol aliases (func_..., D_...) may survive; anything else is
        # untranslated MIPS and aborts the run.
        if not re.fullmatch(r'[A-Za-z_$][A-Za-z0-9_$.]*', argument):
            raise ValueError(f"Untranslated inline MIPS in {name}: {argument!r}")
    return "#pragma pack(4)\n" + source


for name in ("gBuildDomePatchMesh", "gGenDomePatchVertices", "gBuildDomeFaceIndices"):
    source = (game / "gpu-2d-hud" / f"{name}.c").read_text()
    (output / f"{name}.c").write_text(translate(source, name))

# The shaded draw path: the model-list walker, the shaded model draw and its vertex scaler.
for name in ("gDrawAttachedModelList", "gDrawShadedModel", "gScaleVertexStream"):
    source = (game / "renderer-scene" / f"{name}.c").read_text()
    (output / f"{name}.c").write_text(translate(source, name))

for name in ("gVectorLength3D", "gApproximateLength2"):
    source = (game / "utilities" / f"{name}.c").read_text()
    (output / f"{name}.c").write_text(translate(source, name))

source = (game / "utilities" / "gSinCos.c").read_text()
(output / "gSinCos.c").write_text(translate(source, "gSinCos"))
