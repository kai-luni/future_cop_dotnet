"""Adapt the original C to host GCC; replace MIPS instructions and absolute RAM references only."""
from pathlib import Path
import re
import struct
import sys

reference, output = map(Path, sys.argv[1:])
game = reference / "src/game"
disc = reference / "build/disc/files/SLUS_007.39"
with disc.open("rb") as exe:
    def table(address, count, fmt):
        exe.seek(2048 + address - 0x80010000)
        return struct.unpack("<" + fmt * count, exe.read(struct.calcsize(fmt) * count))

    sine = table(0x8009A234, 1025, "H")
    panel = table(0x8009AFC0, 10, "I")
(output / "retail_tables.c").write_text(
    "unsigned short gSineTable[] = {" + ",".join(map(str, sine)) + "};\n"
    "unsigned int gRadarPanelRectTable[] = {" + ",".join(map(str, panel)) + "};\n"
)

for name in ("gDrawRadarBackgroundAndMarkers", "gWorldToMinimapCell", "gDrawTargetMarkers",
             "gDrawRadarMarker", "gDrawTargetMarker", "gEmitTranslucentTileRect", "gApproximateAngle256", "gSinCos"):
    src, = game.glob(f"*/{name}.c")
    text = src.read_text()
    text = re.sub(r'^#define MUL.*$', r'#define MUL(out,a,b) ((out) = (s32)(((long long)(a) * (b)) >> 16))', text, flags=re.M)
    text = text.replace('    __asm__("addu %0,%1,$zero" : "=r"(arg0) : "r"(input), "r"(head));', '    arg0 = input;')
    text = re.sub(r'__asm__\("addu\\t%0,%1,\$zero"[^;]+;', 'height = width;', text)
    text = re.sub(r'__asm__\("lui\\t%0,0x800B"[^;]+;', '', text)
    text = text.replace('*(u16 *)(addressHi - 0x715A)', 'gEffectUvV[0]')
    text = text.replace('(u32 *)(addressHi - 0x5040)', 'gRadarPanelRectTable')
    text = text.replace('(u32 *)(addressHi + 0x6F60)', 'gMarkerColorTable')
    text = text.replace('(u32 *)(palIndex + (u32)colorTable)', 'colorTable + (palIndex >> 2)')
    text = re.sub(r'__asm__\("[^"\n]+"\s*\)', '', text)
    text = re.sub(r'__asm__\s*(?:volatile\s*)?\(""[^;]*?\);', ';', text)
    if '__asm__' in text:
        raise SystemExit(f"{name}: untranslated assembly")
    # gDrawTargetMarkers declares the 32-bit colour word as a pointer; fix its host width.
    if name == "gDrawTargetMarkers":
        text = text.replace('void *gMarkerColorTable', 'u32 gMarkerColorTable')
        text = text.replace('s32 *, void *, s32, s32', 's32 *, u32, s32, s32')
    if name == "gDrawRadarBackgroundAndMarkers":
        text = text.replace("0x310 - 0x304", "0x310 - 0x300 - sizeof(void *)")
        text = text.replace('func_80018580', 'gApproximateAngle256')
    if name == "gDrawTargetMarker":
        text = text.replace("} State;", "} __attribute__((packed)) State;")
    (output / src.name).write_text(text)
