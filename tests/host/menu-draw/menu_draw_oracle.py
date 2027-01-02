#!/usr/bin/env python3
"""GPU packet goldens of the player-setup, options and controller-setup screens.

Runs the front end of SLUS_007.39 like tests/host/profile-save/profile_save_oracle.py, but with the
three Cfnt banks of FE.MIS registered and the text, quad, atlas-sprite and status-line code
(0x800788F0, 0x80049100, 0x80082EF0, 0x80082AB0, 0x80078B98) executing unmodified. After the last frame
of a pad script it reads the packets those functions left in the two pools:

  glyphs  SPRT 0x64 packets of the 0x1C-byte pool from D_8009FA90, all with ordering link 0
  quads   POLY_F4 0x28 and POLY_FT4 0x2C packets of the 0x34-byte pool from D_8009F9F0, with their link

Still intercepted: VRAM uploads, the backdrop compositor (0x800826A0), allocation, sound, pad polling
and the pad type func_8001EF34, whose value is a scenario parameter. The pad actuator block stays at
its gInitPadActuators state, so func_8001EAEC reports no rumble motor.

The glyph list is printed as a count and a SHA-256, because its texel rectangles come from the disc.

Usage: menu_draw_oracle.py SLUS_007.39 FE.MIS [--glyphs SCENARIO] > tests/golden/menu-draw.vectors
"""
import hashlib
import os
import struct
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'profile-save'))
import profile_save_oracle as base  # noqa: E402
from profile_save_oracle import ACCEPT, ACTIVE, BACK, DOWN, LEFT, RIGHT, UP  # noqa: E402

PACKETS, PRIMS = 0x801A0000, 0x801C0000
PACKET_CURSOR, PACKET_LIMIT, PRIM_NEXT, PRIM_END = 0x8009FA90, 0x8009F9C0, 0x8009F9F0, 0x8009FA28
PACKET_SIZE, PRIM_SIZE = 0x1C, 0x34


def font_banks(data):
    """The streamed Cfnt records in file order."""
    index, banks = 1, []
    tag = b'Cfnt'[::-1]
    for p in range(24, len(data) - 12, 4):
        if data[p:p + 4] == tag and data[p - 24:p - 20] == b'COHS' and data[p - 8:p - 4] == b'RDHS':
            number = struct.unpack_from('<i', data, p + 4)[0]
            patched = bytearray(data[p - 24:])
            struct.pack_into('<i', patched, 28, 1)             # payload() only looks for record 1
            banks.append(base.payload(bytes(patched), 'Cfnt'))
            index = number
    if not banks:
        raise RuntimeError('no font bank after record %d' % index)
    return banks


class DrawingFrontEnd(base.FrontEnd):
    def __init__(self, exe, archive, pad_type, card=None):
        super().__init__(exe, archive, base.Card(card))
        cpu = self.cpu
        for pc in (0x800788F0, 0x80049100, 0x80082EF0, 0x80082AB0, 0x80078B98, 0x800492A0, 0x800493C0,
                   0x80048E28, 0x80048E88):
            del cpu.hooks[pc]
        cpu.hooks[0x80092F38] = lambda c: None                 # gLoadImage
        cpu.hooks[0x80092C8C] = lambda c: None                 # gDrawSync
        cpu.hooks[0x8001EF34] = lambda c: pad_type             # gGetPadType
        cpu.call(0x80048EC4)
        for bank in font_banks(archive):
            node = self.take(0x24)
            cpu.ww(node, self.put(bank))
            cpu.call(0x80048E9C, (node,))                      # gLoadCfntResource
        node = self.take(0x24)
        cpu.ww(node, self.put(base.payload(archive, 'Ctin')))
        cpu.call(0x800825AC, (node,))                          # gValidateAtlasSpriteId

    def bios_a0(self, c):
        fn, a, b = c.r[9], c.r[4], c.r[5]
        if fn == 0x1E:                                         # strchr
            text = self.text(a)
            at = text.find(bytes((b & 0xFF,)))
            return a + at if at >= 0 else 0
        if fn == 0x3F or fn == 0x40:
            raise RuntimeError('unexpected BIOS print')
        return super().bios_a0(c)

    def frame(self, pad=(0, 0)):
        for word, value in ((PACKET_CURSOR, PACKETS), (PACKET_LIMIT, PACKETS + 0x1C000),
                            (PRIM_NEXT, PRIMS), (PRIM_END, PRIMS + 0x1C000)):
            self.cpu.ww(word, value)
        super().frame(pad)

    def glyphs(self):
        cpu, out = self.cpu, []
        bases = [cpu.rh(0x800A1970 + 2 * i) for i in range(cpu.rw(0x8009F364))]
        for p in range(PACKETS, cpu.rw(PACKET_CURSOR), PACKET_SIZE):
            if cpu.rb(p + 7) != 0x64:
                continue                                       # the DrawTPage packet of a string
            v = cpu.rb(p + 0xD)
            bank = max(i for i, first in enumerate(bases) if first <= v)
            signed = lambda h: h - 0x10000 if h & 0x8000 else h
            out.append((signed(cpu.rh(p + 8)), signed(cpu.rh(p + 10)), cpu.rh(p + 0x10), cpu.rh(p + 0x12),
                        cpu.rb(p + 0xC), v - bases[bank], bank, cpu.rb(p + 4), cpu.rb(p + 5), cpu.rb(p + 6)))
        return out

    def quads(self):
        cpu, out = self.cpu, []
        for p in range(PRIMS, cpu.rw(PRIM_NEXT), PRIM_SIZE):
            link, code = cpu.rw(p) & 0xFFFFFF, cpu.rb(p + 7)
            colour = [cpu.rb(p + 4 + i) for i in range(3)]
            x, y = cpu.rh(p + 8), cpu.rh(p + 10)
            if code == 0x28:
                right, bottom = cpu.rh(p + 0x14), cpu.rh(p + 0x16)
                out.append(['F4', link, x, y, right - x, bottom - y] + colour)
            elif code == 0x2C:
                right, bottom = cpu.rh(p + 0x20), cpu.rh(p + 0x22)
                out.append(['FT4', link, x, y, right - x, bottom - y] + colour +
                           [cpu.rb(p + 0xC), cpu.rb(p + 0xD), cpu.rh(p + 0xE), cpu.rh(p + 0x16)])
            else:
                raise RuntimeError('primitive code %02X' % code)
        return out


SQUARE = 0x80000000
DIGITAL, ANALOG = 4, 7
SETUP_1P, SETUP_2P = base.TO_SETUP, base.TO_SETUP_2P
# Like the solo entry, entry 4 first shows the briefing panel D_800A3688 (gSelectPrecinctAssault2P).
PRECINCT_2P = (4, ACCEPT, 4, DOWN, DOWN, DOWN, ACCEPT, 4, ACCEPT, 4)
# Hub item 1, then up from options item 0 to item 5.
CONTROLLER = (DOWN, ACCEPT, 4, UP, ACCEPT, 4)
HUB_1P, HUB_2P = (ACCEPT, 4), (ACCEPT, (0, ACCEPT), 4)
NAME_2P = ((0, DOWN), (0, ACCEPT), (0, UP), (0, RIGHT), (0, DOWN))

# name: (route to the setup screen, pad script from there, pad type)
SCENARIOS = {
    'setup-1p': (SETUP_1P, (1,), DIGITAL),
    'setup-1p-name-row': (SETUP_1P, (DOWN, 7), DIGITAL),
    'setup-1p-name-session': (SETUP_1P, (DOWN, ACCEPT, DOWN, DOWN, RIGHT, RIGHT, UP, 9), DIGITAL),
    'setup-1p-name-session-prompt': (SETUP_1P, (DOWN, ACCEPT, LEFT, 110), DIGITAL),
    'setup-1p-name-cleared': (SETUP_1P, (DOWN, ACCEPT, RIGHT, RIGHT, SQUARE, UP, 5), DIGITAL),
    'setup-1p-skill-row': (SETUP_1P, (DOWN, DOWN, RIGHT, 220), DIGITAL),
    'setup-2p-names': (SETUP_2P, (DOWN, ACCEPT, RIGHT) + NAME_2P + (5,), DIGITAL),
    'setup-2p-crime-war': (SETUP_2P, (1,), DIGITAL),
    'setup-2p-precinct': (PRECINCT_2P, (ACCEPT, (0, DOWN), (0, DOWN), (0, LEFT), 12), DIGITAL),
    'save-label-session': (SETUP_1P, base.READY + base.TO_SAVE + (DOWN, DOWN, ACCEPT, RIGHT, RIGHT, 6), DIGITAL),
    'controller-1p': (SETUP_1P, HUB_1P + CONTROLLER, DIGITAL),
    'controller-1p-analog': (SETUP_1P, HUB_1P + CONTROLLER, ANALOG),
    'controller-1p-preset': (SETUP_1P, HUB_1P + CONTROLLER + (RIGHT, RIGHT, 110), ANALOG),
    'controller-1p-second-view': (SETUP_1P, HUB_1P + CONTROLLER + (LEFT, DOWN, 3), DIGITAL),
    'controller-2p-second-pad': (SETUP_2P, HUB_2P + CONTROLLER[:-2] + ((0, ACCEPT), 4, (0, RIGHT), 2), DIGITAL),
}


def main():
    exe = open(sys.argv[1], 'rb').read()
    archive = open(sys.argv[2], 'rb').read()
    only = sys.argv[4] if len(sys.argv) > 4 and sys.argv[3] == '--glyphs' else None
    digest = lambda b: hashlib.sha256(b).hexdigest()
    if only is None:
        print('# Generated by tests/host/menu-draw/menu_draw_oracle.py from SLUS_007.39 sha256 ' + digest(exe))
        print('# archive ' + digest(archive))
        print('# quad: code,link,x,y,w,h,r,g,b and for FT4 also u,v,clut,tpage; glyph digest over lines of')
        print('# x,y,w,h,u,v,bank,r,g,b in emission order, v relative to the bank')
    for name, (route, script, pad_type) in SCENARIOS.items():
        if only not in (None, name):
            continue
        # The save screen needs a formatted card in slot 1.
        fe = DrawingFrontEnd(exe, archive, pad_type, base.formatted() if name.startswith('save-') else None)
        fe.run(route + script)
        cpu = fe.cpu
        lines = [','.join(map(str, glyph)) for glyph in fe.glyphs()]
        if only:
            print('\n'.join(lines))
            continue
        print('scenario ' + name)
        print('route ' + {SETUP_1P: '1p', SETUP_2P: '2p', PRECINCT_2P: 'precinct2p'}[route])
        print('script ' + ' '.join('S' if step == SQUARE else base.token(step) for step in script))
        print('padtype %d' % pad_type)
        print('menu %08X' % cpu.rw(ACTIVE))
        print('clock %d' % cpu.rw(0x8009FA60))
        print('names ' + bytes(cpu.rb(0x800A6FE0 + i) for i in range(18)).hex())
        print('cells ' + bytes(cpu.rb(0x800A3928 + i) for i in range(16)).hex())
        print('presets ' + ' '.join(str(cpu.rb(0x8009F900 + i)) for i in range(4)))
        print('quads ' + (' '.join(','.join(map(str, quad)) for quad in fe.quads()) or '-'))
        print('glyphs %d %s' % (len(lines), digest('\n'.join(lines).encode())))


if __name__ == '__main__':
    main()
