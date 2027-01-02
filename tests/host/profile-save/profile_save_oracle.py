#!/usr/bin/env python3
"""Goldens for the front-end Save flow, produced by the retail machine code of SLUS_007.39.

Runs func_800780DC (front-end module start) and then func_80078DD0 (gUpdateAndDrawFrontEndMenu) once
per frame with a scripted pad word, so title, main menu, player setup, hub, the profile panel
D_800A36B8, func_80080B70, func_80020FDC and the whole memory-card manager (0x8001F180-0x80020FDC)
execute unmodified. Intercepted: memory allocation, sound, movie, drawing and pad polling, the BIOS
string calls, and the BIOS card calls, which are answered by the `Card` model below.

The card model is the only modelled hardware. Event order per completed operation: the SwCARD event
(class F4000001) of _card_info/_card_load first, then the HwCARD event (class F0000011) of the same
operation. func_8001F394 depends on it: it skips the first HwCARD event after a transfer starts
(+0x994 == 1). An unformatted card answers _card_load with SwCARD 2000h and HwCARD 4 because the
sector read itself succeeds (+0x8F8 == 5 of func_80020B64 only survives that way).
One operation completes per frame; real transfer times are not modelled.

Usage: profile_save_oracle.py SLUS_007.39 [FE.MIS] > tests/golden/profile-save[-disc].vectors
Without FE.MIS the text table and the card icon are absent, which is what the port sees with an
unreadable archive. Retail then copies the default names again on every panel activation, because
func_8007799C only latches D_8009F3E4 when both text ids resolve; the disc always resolves them, so
that mode sets the latch after the first pass. Only hashes and session-derived bytes are printed.
"""
import hashlib
import struct
import sys

sys.path.insert(0, __file__.rsplit('/', 1)[0] if '/' in __file__ else '.')
from mips_cpu import Cpu, M, s32  # noqa: E402

UP, RIGHT, DOWN, LEFT = 0x100000, 0x200000, 0x400000, 0x800000
ACCEPT, BACK = 0x40000000, 0x10000000
CTX, MANAGER, ACTIVE, SESSION = 0x8009F92C, 0x8009AB08, 0x8009F468, 0x8009FA94
MENUS = {0x800A36B8: 'save', 0x800A3718: 'prompt', 0x800A38C8: 'hub'}
SECTOR, SECTORS = 0x80, 0x400


class Card:
    """BIOS view of the card in slot 1: `image` None means no card is inserted."""

    def __init__(self, image):
        self.image = image
        self.new = image is not None
        self.skip_new = False
        self.pending = None
        self.writes = []
        self.failing_writes = 0

    def start(self, *op):
        if self.pending is not None:
            return 0
        self.pending = op
        return 1

    def complete(self, cpu):
        """Finishes the pending operation; returns its (SwCARD, HwCARD) event specs."""
        if self.pending is None:
            return None, None
        op, self.pending = self.pending, None
        kind = op[0]
        high = kind in ('info', 'load')
        if self.image is None:
            return (0x100 if high else None), 0x100
        skip, self.skip_new = self.skip_new, False
        if self.new and not skip:
            return (0x2000 if high else None), 0x2000
        if kind == 'load':
            return (4 if self.image[:2] == b'MC' else 0x2000), 4
        if kind == 'read':
            o = op[1] * SECTOR
            for i in range(SECTOR):
                cpu.wb(op[2] + i, self.image[o + i])
        elif kind == 'write':
            self.new = False
            if op[2] and self.failing_writes:
                self.failing_writes -= 1
                return None, 0x8000
            if op[2]:
                data = bytes(cpu.rb(op[2] + i) for i in range(SECTOR))
                self.image[op[1] * SECTOR:(op[1] + 1) * SECTOR] = data
                self.writes.append((op[1], data))
        return (4 if high else None), 4


class FrontEnd:
    def __init__(self, exe, archive, card):
        self.cpu = cpu = Cpu(exe)
        self.card = card
        self.pad = (0, 0)
        self.heap = 0x80100000
        self.events = {}
        self.vsync = 0
        self.messages = []
        self.frame_text = []
        self.sounds = []
        self.trace = []
        dummy = 0x801F8000
        nop = lambda c: None
        for pc in (0x80082AB0, 0x80082EF0, 0x80049100, 0x8001C214, 0x800493C0, 0x800826A0, 0x80078B98,
                   0x80082DDC, 0x8001B4A8, 0x800492A0, 0x80048E28, 0x800181D4, 0x800898C8, dummy,
                   0x8008C9C0, 0x8008C9E0, 0x8002A16C, 0x80024630, 0x800453B8, 0x8008BDB0, 0x80089E00):
            cpu.hooks[pc] = nop
        cpu.hooks[0x80048E88] = lambda c: 0x801F9000
        cpu.hooks[0x80017EBC] = self.alloc
        cpu.hooks[0x80046C84] = lambda c: self.sounds.append(c.r[4]) or 0
        cpu.hooks[0x800788F0] = self.draw_text
        cpu.hooks[0x8001EF8C] = lambda c: self.pad[c.r[4]]
        cpu.hooks[0x80091270] = lambda c: self.vblank()
        cpu.hooks[0x80091510] = self.set_vsync
        cpu.hooks[0xA0] = self.bios_a0
        cpu.hooks[0xB0] = self.bios_b0
        self.dummy = dummy

        # gGameMain.c: session block and boot values the menus read.
        session = self.take(0xF4)
        cpu.ww(SESSION, session)
        for off, v in ((0x28, 0), (0x2C, 0x10), (0x30, 0x20), (0x34, 0), (0x38, 0x10), (0x3C, 0x20),
                       (8, 1), (0x98, 1)):
            cpu.ww(session + off, v)
        cpu.call(0x8001E87C)                                   # gInitPadActuators
        cpu.call(0x80044F8C)                                   # gInitSoundState
        cpu.call(0x8007BFCC, (0, 0)); cpu.call(0x8007BFCC, (1, 0))
        cpu.call(0x800780C0, (0,))                             # gInitNameEntryAlphabet
        cpu.call(0x800780DC)                                   # front-end module start
        if archive is None:
            cpu.wb(0x8009F3E4, 1)
        else:
            text = payload(archive, 'Ctrs')
            node = self.take(0x24)
            cpu.ww(node, self.put(text))
            cpu.ww(0x8009F518, node)
            icon = payload(archive, 'Cmic')
            node = self.take(0x24)
            cpu.ww(node, self.put(icon)); cpu.ww(node + 0x18, 0x436D6963); cpu.ww(node + 0x20, len(icon))
            cpu.call(0x80082358, (node,))                      # gUploadSaveProfileIcon

    def take(self, size):
        address = self.heap
        self.heap += (size + 15) & ~15
        return address

    def put(self, data):
        address = self.take(len(data))
        for i, b in enumerate(data):
            self.cpu.wb(address + i, b)
        return address

    def alloc(self, c):
        return self.take(c.r[4])

    def text(self, address):
        out = bytearray()
        while self.cpu.rb(address):
            out.append(self.cpu.rb(address)); address += 1
        return bytes(out)

    def draw_text(self, c):
        sp = c.r[29]
        text, ident = c.r[4], c.rw(sp + 0x10)
        self.frame_text.append((c.r[5], c.r[6], c.r[7], ident, self.text(text) if text else None,
                                c.rw(sp + 0x14), c.rw(sp + 0x18), c.rw(sp + 0x1C)))

    def set_vsync(self, c):
        old, self.vsync = self.vsync, c.r[4]
        return old or self.dummy

    def bios_a0(self, c):
        fn, a, b, n = c.r[9], c.r[4], c.r[5], c.r[6]
        if fn == 0x19:
            t = self.text(b)
            for i, v in enumerate(t + b'\0'):
                c.wb(a + i, v)
            return a
        if fn == 0x1B: return len(self.text(a))
        if fn == 0x17:
            x, y = self.text(a), self.text(b)
            return (x > y) - (x < y)
        if fn == 0x2A:
            for i in range(n): c.wb(a + i, c.rb(b + i))
            return a
        if fn == 0x2B:
            for i in range(n): c.wb(a + i, b)
            return a
        if fn == 0x2E:
            for i in range(n):
                if c.rb(a + i) == b & 0xFF: return a + i
            return 0
        if fn == 0xAB: return self.card.start('info')
        if fn == 0xAC: return self.card.start('load')
        raise RuntimeError('A0:%02X ra=%08X' % (fn, c.r[31]))

    def bios_b0(self, c):
        fn = c.r[9]
        if fn == 0x08:
            self.events[(c.r[4], c.r[5])] = [c.r[7], False]
            return len(self.events)
        if fn == 0x0C:
            list(self.events.values())[c.r[4] - 1][1] = True
            return 1
        if fn == 0x0D:
            list(self.events.values())[c.r[4] - 1][1] = False
            return 1
        if fn == 0x09:
            return 1
        if fn == 0x4E: return self.card.start('write', c.r[5], c.r[6])
        if fn == 0x4F: return self.card.start('read', c.r[5], c.r[6])
        if fn == 0x50:
            self.card.skip_new = True
            return 1
        raise RuntimeError('B0:%02X ra=%08X' % (fn, c.r[31]))

    def deliver(self, cls, spec):
        entry = self.events.get((cls, spec))
        if spec is not None and entry and entry[1]:
            self.cpu.call(entry[0], sp=0x801FC000)

    def vblank(self):
        sw, hw = self.card.complete(self.cpu)
        self.deliver(0xF4000001, sw)
        self.deliver(0xF0000011, hw)
        if self.vsync:
            self.cpu.call(self.vsync, sp=0x801FC000)
        for word in (0x8009FA2C, 0x8009FA60):
            self.cpu.ww(word, self.cpu.rw(word) + 5)

    def frame(self, pad=(0, 0)):
        self.vblank()
        self.pad = pad
        self.frame_text = []
        self.cpu.call(0x80078DD0)
        c, ctx = self.cpu, self.cpu.rw(CTX)
        menu = MENUS.get(c.rw(ACTIVE), '%08X' % c.rw(ACTIVE))
        if menu in ('save', 'prompt'):
            for x, y, _, ident, *_ in self.frame_text:
                if x == 0x57 and y in (0x5A, 0xA3) and ident and (not self.messages or self.messages[-1] != ident):
                    self.messages.append(ident)
            # menu letter, selection, depth, D_8009F8BD, D_8009F8BE | +0x200..+0x207 | +0x922 |
            # +0x942 | +0x208
            state = '%s%X%d%d%d.%s.%X.%04X.%d' % (
                menu[0], c.rb(c.rw(ACTIVE)), c.rb(0x8009F8C0), c.rb(0x8009F8BD), c.rb(0x8009F8BE),
                ''.join('%X' % c.rb(ctx + 0x200 + i) for i in range(8)), c.rb(ctx + 0x922),
                c.rh(ctx + 0x942), s32(c.rw(ctx + 0x208)))
            if not self.trace or self.trace[-1] != state:
                self.trace.append(state)

    def run(self, script):
        for step in script:
            if isinstance(step, int) and step < 0x1000:
                for _ in range(step): self.frame()
            else:
                self.frame(step if isinstance(step, tuple) else (step, 0)); self.frame(); self.frame()

    def block(self):
        ctx = self.cpu.rw(CTX)
        data = bytearray(self.cpu.rb(ctx + i) for i in range(0x948))
        data[0x904:0x908] = b'\0' * 4                          # manager pointer
        return bytes(data)


def payload(data, name):
    """Reassembles the first streamed resource with this SHDR tag from a MIS archive."""
    tag = name.encode()[::-1]
    p = 24
    while p + 12 <= len(data):
        if data[p:p + 4] == tag and data[p - 24:p - 20] == b'COHS' and data[p - 8:p - 4] == b'RDHS' \
                and struct.unpack_from('<i', data, p + 4)[0] == 1:
            length, out = struct.unpack_from('<i', data, p + 8)[0], b''
            o = p - 24 + struct.unpack_from('<I', data, p - 20)[0]
            while len(out) < length:
                size = struct.unpack_from('<I', data, o + 4)[0]
                if data[o:o + 4] == b'COHS' and data[o + 16:o + 20] == b'TADS':
                    out += data[o + 20:o + size]
                o += size
            return out[:length]
        p += 4
    raise RuntimeError('resource %s not found' % name)


def formatted(files=()):
    """A card image as func_80020B64 formats it, with whole-card `files` occupying slots."""
    image = bytearray(SECTORS * SECTOR)

    def frame(n, body):
        body = bytearray(body.ljust(SECTOR, b'\0'))
        for b in body[:0x7F]:
            body[0x7F] ^= b
        image[n * SECTOR:(n + 1) * SECTOR] = body
    frame(0, b'MC')
    for slot in range(1, 16):
        frame(slot, b'\xA0' + b'\0' * 7 + b'\xFF\xFF')
    for slot, name in files:
        frame(slot, b'\x51\0\0\0' + struct.pack('<IH', 0x2000, 0xFFFF) + name)
    return image


# Pad scripts: ints below 0x1000 are idle frames, larger values one press and release of pad 1 and
# tuples one press of (pad 1, pad 2).
TO_SETUP = (4, ACCEPT, 4, DOWN, DOWN, ACCEPT, 4, ACCEPT, 4)
# Name row: open the session, step glyph 0 twice and glyph 1 back once, commit, back to Ready.
EDIT_NAME = (DOWN, ACCEPT, DOWN, DOWN, RIGHT, UP, ACCEPT, UP)
READY = (ACCEPT, 4)
TO_SAVE = (DOWN, DOWN, DOWN, ACCEPT, 90)
# Slot 3: open the label session, step glyph 2, commit and wait for the transfer.
SAVE_SLOT = (DOWN, DOWN, ACCEPT, RIGHT, RIGHT, DOWN, ACCEPT, 60)
# Occupied slot: accept opens the overwrite prompt on No; Yes opens the label session.
OVERWRITE = (ACCEPT, UP, ACCEPT, 4, UP, ACCEPT, 60)
# Crime War for two players: pad 1 edits its name, then pad 2 its own, both accept Ready.
TO_SETUP_2P = (4, ACCEPT, 4, DOWN, ACCEPT, 4)
TWO_PLAYERS = (*TO_SETUP_2P,
               DOWN, ACCEPT, DOWN, ACCEPT, UP,
               (0, DOWN), (0, ACCEPT), (0, UP), (0, RIGHT), (0, DOWN), (0, ACCEPT), (0, UP),
               ACCEPT, (0, ACCEPT), 4)
SOLO = TO_SETUP + EDIT_NAME + READY


def reload_card(done):
    return bytearray(done['format-and-save'].image)


def corrupt_card(done):
    image = reload_card(done)
    image[0x45 * SECTOR + 1] ^= 1                              # inside record 2
    return image


SCENARIOS = {
    # Unformatted card: answer the format prompt with Yes, then save into slot 3 of ten.
    'format-and-save': (lambda done: bytearray(SECTORS * SECTOR), 0,
                        SOLO + TO_SAVE + (UP, ACCEPT, 90) + SAVE_SLOT),
    # The file written above is found, read and verified; its occupied slot asks before overwriting.
    'reload-and-overwrite': (reload_card, 0, SOLO + TO_SAVE + (DOWN, DOWN) + OVERWRITE),
    # Leaving the overwrite prompt on No keeps the file and shows the progress password.
    'overwrite-declined': (reload_card, 0, SOLO + TO_SAVE + (DOWN, DOWN, ACCEPT, ACCEPT, 10)),
    # Two foreign files in blocks 1 and 3: the new file takes block 2.
    'foreign-files': (lambda done: formatted(((1, b'BASLUS-00001AAAA'), (3, b'BASLUS-00002BBBB'))), 0,
                      SOLO + TO_SAVE + SAVE_SLOT),
    'two-player-names': (lambda done: formatted(), 0, TWO_PLAYERS + TO_SAVE + SAVE_SLOT),
    # Back inside the label session leaves the card untouched.
    'back-aborts': (lambda done: formatted(), 0, SOLO + TO_SAVE + (ACCEPT, DOWN, BACK, 30)),
    # Two failed sector writes are retried (+0x9A0), four exhaust the budget.
    'write-retry': (lambda done: formatted(), 2, SOLO + TO_SAVE + SAVE_SLOT),
    'write-error': (lambda done: formatted(), 4, SOLO + TO_SAVE + SAVE_SLOT),
    'corrupt-file': (corrupt_card, 0, SOLO + TO_SAVE),
    'card-full': (lambda done: formatted(tuple((i, b'BASLUS-%05d' % i) for i in range(1, 16))), 0,
                  SOLO + TO_SAVE),
    'no-card': (lambda done: None, 0, SOLO + TO_SAVE),
}


# Cards that continue another scenario; the port replays that scenario instead of storing its image.
INITIAL = {'reload-and-overwrite': '@format-and-save', 'overwrite-declined': '@format-and-save',
           'corrupt-file': '@format-and-save 2281:01'}


def token(step):
    names = {UP: 'U', RIGHT: 'R', DOWN: 'D', LEFT: 'L', ACCEPT: 'A', BACK: 'B'}
    if isinstance(step, tuple): return '2' + names[step[1]]
    return names.get(step) or str(step)


def sparse(image):
    """`none`, or the nonzero byte runs of the image as offset:hex."""
    if image is None: return 'none'
    runs, i = [], 0
    while i < len(image):
        j = i
        while j < len(image) and image[j]: j += 1
        if j > i: runs.append('%X:%s' % (i, bytes(image[i:j]).hex()))
        i = j + 1
    return ' '.join(runs) or 'blank'


def main():
    exe = open(sys.argv[1], 'rb').read()
    archive = open(sys.argv[2], 'rb').read() if len(sys.argv) > 2 else None
    digest = lambda b: hashlib.sha256(b).hexdigest()
    print('# Generated by tests/host/profile-save/profile_save_oracle.py from SLUS_007.39 sha256 ' + digest(exe))
    print('# archive ' + (digest(archive) if archive else 'none'))
    done = {}
    for name, (image, failing, script) in SCENARIOS.items():
        initial = image(done)
        card = done[name] = Card(None if initial is None else bytearray(initial))
        fe = FrontEnd(exe, archive, card)
        card.failing_writes = failing
        fe.run(script)
        cpu, block = fe.cpu, fe.block()
        print('scenario ' + name)
        # Fixture for the port: the card before the run, injected write failures and the pad script
        # from the player setup on (letters are pad presses, 2 marks pad 2, numbers are idle frames).
        print('init ' + (INITIAL.get(name) or sparse(initial)))
        print('failing %d' % failing)
        print('players %d' % (2 if script[:len(TO_SETUP_2P)] == TO_SETUP_2P else 1))
        print('script ' + ' '.join(token(step) for step in script[len(TO_SETUP_2P if script[:len(TO_SETUP_2P)] == TO_SETUP_2P else TO_SETUP):]))
        print('menu %08X' % cpu.rw(ACTIVE))
        print('names ' + bytes(cpu.rb(0x800A6FE0 + i) for i in range(18)).hex())
        print('messages ' + ' '.join('%04X' % m for m in fe.messages))
        print('state ' + block[0x200:0x20C].hex() + ' ' + block[0x920:0x948].hex())
        # x:y:colour:text id:alignX:alignY:font:text of the last frame's func_800788F0 calls, without
        # the blank " " item text every slot row also draws
        draws = ' '.join('%X:%X:%X:%X:%X:%X:%X:%s' % (x, y, colour, ident, ax, ay, font, text.hex() if text else '')
                         for x, y, colour, ident, text, ax, ay, font in fe.frame_text if text != b' ')
        print('draws ' + (digest(draws.encode()) if archive else draws))
        print('trace ' + ' '.join(fe.trace))
        print('record ' + block[0x424 + block[0x924] * 0x70:][:0x70].hex())
        print('block ' + digest(block))
        print('writes ' + (' '.join('%X:%s' % (s, digest(d)[:16]) for s, d in fe.card.writes) or '-'))
        print('card ' + (digest(bytes(fe.card.image)) if fe.card.image is not None else 'none'))


if __name__ == '__main__':
    main()
