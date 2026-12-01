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
    + array("u8", "ringRecord", record(mission, 0, 0xDC, 0x5C))
    + array("u8", "mgRecord", record(mission, 1, 0x4F, 0x57))
    + array("s32", "textures", table(0x8009B234, 25, "i"), "D_8009B234")
    + array("u16", "sine", table(0x8009A234, 1025, "H"), "D_8009A234")
    + array("u32", "mirror", table(0x8009B214, 8, "I"), "D_8009B214")
)

for name in ("gDrawFlatRing", "gDrawAttachedModelList", "gTickEffectNodes",
             "gDrawRibbonList", "gInitEmitterParticle", "gRunPolygonPass",
             "gStepParticleColorChannels"):
    source = (game / "renderer-scene" / f"{name}.c").read_text()
    source = re.sub(r' (?:__asm__|asm)\("\$\d+"\)', '', source)
    if name == "gDrawFlatRing":
        # Match the node walker's native-width next pointer and retain 4-byte alignment.
        source = source.replace("pad0[0xE]", "pad0[0xE + sizeof(void *) - 4]")
        source = re.sub(
            r'__asm__ __volatile__\("lui %0,0xFF00" : "\+r"\((\w+)\)\);',
            r'\1 = 0xFF000000u;', source)
        source = source.replace(
            '__asm__ __volatile__("lui %0,0x3E00" : "+r"(color0), "+r"(color1) : "r"(t2));',
            'color0 = 0x3E000000u;')
    if name == "gDrawRibbonList":
        # The byte-offset renderer consumes a low-address, 32-bit pointer image.
        source = source.replace('(*(u8 **)((u8 *)(p)+(o)))',
                                '((u8 *)(unsigned long)*(u32 *)((u8 *)(p)+(o)))')
        source = source.replace('PTR(gHeaderPrimitiveRecord,0) = node;',
                                'W(gHeaderPrimitiveRecord,0) = (u32)(unsigned long)node;')
        source = re.sub(r'__asm__\("lw %0,%1"[^;]*;', 'page = frame.texpage1;', source)
        source = re.sub(r'__asm__\("lui %0,0xe100"[^;]*;', 'cmdhi = 0xE1000000u;', source)
    if name == "gInitEmitterParticle":
        source = source.replace('unk00[0x0E]', 'unk00[0x0E + sizeof(void *) - 4]')
        for offset in ("0x73", "0x76", "0x79"):
            source = source.replace(f')[{offset}]', f')[{offset} + 5 * (sizeof(void *) - 4)]')
    if name == "gRunPolygonPass":
        source = source.replace('pad22[6]', 'pad22[6 + sizeof(void *) - 4]')
        for i, axis in enumerate("xyz", 1):
            source = source.replace(f'((s32 *)self->pool.active)[{i}]', f'self->pool.active->pos.{axis}')
        source = source.replace('gStepParticleColorChannels(p,',
            'gStepParticleColorChannels((void *)((u8 *)p + sizeof(void *) - 4),')
    if re.search(r'__asm__\s+(?:__volatile__\s*)?\("(?!")', source):
        raise ValueError(f"Untranslated inline MIPS in {name}")
    (output / f"{name}.c").write_text("#pragma pack(4)\n" + source)
