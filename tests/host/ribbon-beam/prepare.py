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


# The 20-word lagged-Fibonacci ring, its LCG seed and cursors, the actor table the
# damage path names, and the func_80095900 mantissa table D_8009DF20 of SLUS_007.39.
(output / "inputs.c").write_text(
    '#include "game/types.h"\n'
    '#include <stdio.h>\n'
    '#include <stdlib.h>\n'
    + array("s32", "gStateTable", [0] * 0x14, "D_800A0480")
    + array("s32", "gStateEntryTable", [0] * 0x14, "D_800A04D0")
    + array("s16", "gSqrtTable", table(0x8009DF20, 0xC0, "h"), "D_8009DF20")
    + array("u8", "s1Record", record(mission, 1, 0x32, 0x58))
    + 's32 gRandSeed __asm__("D_8009F214");\n'
    + 's32 gPrimaryPrngCursor __asm__("D_8009F5A8");\n'
    + 's32 gFreeRangeCursor __asm__("D_8009F5AC");\n'
    + 'u32 gPlayerCount __asm__("D_8009FA0C") = 1;\n'
    + 'void *gPlayerEntities[1] __asm__("D_8009FA58");\n'
    # The paths the 0x0B position nodes never reach (base != 0, proximity, scatter);
    # calling any of them aborts the run instead of silently skipping a vector.
    + '\n'.join(
        f'void {name}(void) {{ fprintf(stderr, "{name} stub\\n"); abort(); }}'
        for name in ("func_8001006C", "func_80010820", "func_8001846C",
                     "func_80019F54", "func_8003D0F0", "func_80067684"))
    + '\n'
)

# MIPS register aliases carry no host meaning; drop them like the muzzle-draw harness.
REGISTER_ALIAS = re.compile(r' (?:__asm__|asm)\("\$\d+"\)')
# The byte-offset frame picks truncate the pointer to 32 bits on the PS1; widen on the host.
PTR32 = re.compile(r'\(s32\)&L')
# lui/addiu of D_8009FA58 inside the damage-event blocks (dead for field24 <= 0 and
# idx == -1 position nodes, but must compile): bind the host symbol instead.
LUI_FA58 = re.compile(
    r'__asm__\("lui\\t%0,%%hi\(D_8009FA58\)\\n\\taddiu\\t%0,%0,%%lo\(D_8009FA58\)"'
    r' : "=r"\(base\)\);')
# mult/mflo/mfhi 16.16 fixed multiply: bits 16..47 of the 64-bit product.
FMUL = re.compile(
    r'#define FMULN?\(d, a, b\) __asm__\("(?:nop\\n\\t)*mult[^"]*"'
    r' : "=r"\(d\) : "r"\(a\), "r"\(b\) : "\$8", "\$9"\)')


def translate(source, name):
    source = REGISTER_ALIAS.sub('', source)
    source = PTR32.sub('(unsigned long)&L', source)
    source = LUI_FA58.sub('base = (u32)(unsigned long)gPlayerEntities;', source)
    source = FMUL.sub(
        lambda m: '#define ' + ('FMULN' if m.group(0).startswith('#define FMULN') else 'FMUL')
        + '(d, a, b) ((d) = (s32)(((s64)(a) * (s64)(b)) >> 16))',
        source)
    for argument in re.findall(r'(?:__asm__|asm)\("([^"]*)"\)', source):
        # Only plain symbol aliases (func_..., D_...) and the portable empty
        # compiler barriers may survive; anything else is untranslated MIPS.
        if argument and not re.fullmatch(r'[A-Za-z_$][A-Za-z0-9_$.]*', argument):
            raise ValueError(f"Untranslated inline MIPS in {name}: {argument!r}")
    return "#pragma pack(4)\n" + source


# gSqrt12.c is a transcribed file-scope asm block; replace it with the equivalent
# host function reading the same D_8009DF20 table (GTE LZCS/LZCR + lh + sllv/srlv).
SQRT_ASM = re.compile(r'__asm__\(\s*"\.text.*?\n\);', re.S)
SQRT_HOST = '''
extern s16 gSqrtTable[] __asm__("D_8009DF20");

s32 func_80095900(s32 v)
{
    u32 x = v < 0 ? ~(u32)v : (u32)v;
    s32 lzc = x == 0 ? 0x20 : __builtin_clz(x);
    s32 even, exponent, shift, m, index;
    s16 entry;
    if (lzc == 0x20) return 0;
    even = lzc & ~1;
    exponent = (0x13 - even) >> 1;
    shift = even - 0x18;
    m = shift >= 0 ? (s32)((u32)v << shift) : (v >> (0x18 - even));
    index = m - 0x40;
    entry = gSqrtTable[index];
    return exponent >= 0 ? (s32)((u32)entry << exponent)
                         : (s32)((u32)entry >> -exponent);
}
'''
source = (game / "utilities" / "gSqrt12.c").read_text()
if not SQRT_ASM.search(source):
    raise ValueError("gSqrt12 asm block not found")
source = SQRT_ASM.sub(lambda m: SQRT_HOST, source, count=1)
(output / "gSqrt12.c").write_text('#include "game/types.h"\n' + translate(source, "gSqrt12"))

for name in ("gNormalizeGetLength", "gAdvancePrimaryPrng", "gSeedPrng", "gNextLcgRand"):
    source = (game / "utilities" / f"{name}.c").read_text()
    (output / f"{name}.c").write_text(translate(source, name))

source = (game / "renderer-scene" / "gBuildRibbonBeamStrip.c").read_text()
(output / "gBuildRibbonBeamStrip.c").write_text(translate(source, "gBuildRibbonBeamStrip"))

source = (game / "boot-frontend" / "gComputeEffectEndPoint.c").read_text()
(output / "gComputeEffectEndPoint.c").write_text(translate(source, "gComputeEffectEndPoint"))
