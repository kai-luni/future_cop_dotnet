"""Minimal R3000A interpreter for running functions of the retail SLUS_007.39 image.

No GTE, no interrupts and no delay-slot load hazards: enough for the front-end menu, the profile
context and the memory-card manager. Callees that touch hardware are intercepted by PC in `hooks`.
"""
import struct

M = 0xFFFFFFFF


class Break(Exception):
    pass


def s32(v):
    v &= M
    return v - (1 << 32) if v & 0x80000000 else v


class Cpu:
    def __init__(self, exe):
        hdr = exe[:0x800]
        self.taddr = struct.unpack_from('<I', hdr, 0x18)[0]
        self.mem = bytearray(0x200000)
        self.mem[self.taddr - 0x80000000:self.taddr - 0x80000000 + len(exe) - 0x800] = exe[0x800:]
        self.r = [0] * 32
        self.hi = self.lo = 0
        self.hooks = {}
        self.steps = 0

    def a(self, addr):
        addr &= 0x1FFFFFFF
        if addr >= 0x1F800000:  # scratchpad mapped into spare RAM tail
            addr = 0x1F0000 + (addr - 0x1F800000)
        return addr

    def rw(self, addr): return struct.unpack_from('<I', self.mem, self.a(addr))[0]
    def ww(self, addr, v): struct.pack_into('<I', self.mem, self.a(addr), v & M)
    def rh(self, addr): return struct.unpack_from('<H', self.mem, self.a(addr))[0]
    def wh(self, addr, v): struct.pack_into('<H', self.mem, self.a(addr), v & 0xFFFF)
    def rb(self, addr): return self.mem[self.a(addr)]
    def wb(self, addr, v): self.mem[self.a(addr)] = v & 0xFF

    def call(self, pc, args=(), sp=0x801FFF00):
        """Calls pc with register arguments and returns $v0; nests by saving the caller's state."""
        saved = (list(self.r), self.hi, self.lo)
        self.r = [0] * 32
        self.r[28] = 0x8009F214
        self.r[29] = sp
        self.r[31] = 0xDEAD0000
        for i, v in enumerate(args):
            self.r[4 + i] = v & M
        self.run(pc)
        result = self.r[2]
        self.r, self.hi, self.lo = saved
        return result

    def run(self, pc):
        npc = pc + 4
        while pc != 0xDEAD0000:
            hook = self.hooks.get(pc)
            if hook is not None:
                value = hook(self)
                if value is not None:
                    self.r[2] = value & M
                pc = self.r[31]
                npc = pc + 4
                continue
            self.steps += 1
            if self.steps > 400_000_000:
                raise RuntimeError('runaway @%08X' % pc)
            ins = self.rw(pc)
            cur = pc
            pc, npc = npc, npc + 4
            target = self.exec(ins, cur)
            if target is not None:
                npc = target
            self.r[0] = 0

    def exec(self, ins, pc):
        r = self.r
        op = ins >> 26
        rs = (ins >> 21) & 31
        rt = (ins >> 16) & 31
        rd = (ins >> 11) & 31
        sh = (ins >> 6) & 31
        imm = ins & 0xFFFF
        simm = imm - 0x10000 if imm & 0x8000 else imm
        if op == 0:
            fn = ins & 63
            if fn == 0x00: r[rd] = (r[rt] << sh) & M
            elif fn == 0x02: r[rd] = r[rt] >> sh
            elif fn == 0x03: r[rd] = (s32(r[rt]) >> sh) & M
            elif fn == 0x04: r[rd] = (r[rt] << (r[rs] & 31)) & M
            elif fn == 0x06: r[rd] = r[rt] >> (r[rs] & 31)
            elif fn == 0x07: r[rd] = (s32(r[rt]) >> (r[rs] & 31)) & M
            elif fn == 0x08: return r[rs]
            elif fn == 0x09:
                t = r[rs]; r[rd] = pc + 8; return t
            elif fn == 0x0D: raise Break('BREAK %d @%08X' % ((ins >> 6) & 0xFFFFF, pc))
            elif fn == 0x10: r[rd] = self.hi
            elif fn == 0x11: self.hi = r[rs]
            elif fn == 0x12: r[rd] = self.lo
            elif fn == 0x13: self.lo = r[rs]
            elif fn == 0x18:
                p = s32(r[rs]) * s32(r[rt]); self.lo = p & M; self.hi = (p >> 32) & M
            elif fn == 0x19:
                p = r[rs] * r[rt]; self.lo = p & M; self.hi = (p >> 32) & M
            elif fn == 0x1A:
                a, b = s32(r[rs]), s32(r[rt])
                if b == 0:
                    self.hi = a & M; self.lo = 0xFFFFFFFF if a >= 0 else 1
                else:
                    q = abs(a) // abs(b)
                    if (a < 0) != (b < 0): q = -q
                    self.lo = q & M; self.hi = (a - q * b) & M
            elif fn == 0x1B:
                a, b = r[rs], r[rt]
                if b == 0: self.hi = a; self.lo = 0xFFFFFFFF
                else: self.lo = a // b; self.hi = a % b
            elif fn == 0x20 or fn == 0x21: r[rd] = (r[rs] + r[rt]) & M
            elif fn == 0x22 or fn == 0x23: r[rd] = (r[rs] - r[rt]) & M
            elif fn == 0x24: r[rd] = r[rs] & r[rt]
            elif fn == 0x25: r[rd] = r[rs] | r[rt]
            elif fn == 0x26: r[rd] = r[rs] ^ r[rt]
            elif fn == 0x27: r[rd] = ~(r[rs] | r[rt]) & M
            elif fn == 0x2A: r[rd] = int(s32(r[rs]) < s32(r[rt]))
            elif fn == 0x2B: r[rd] = int(r[rs] < r[rt])
            else: raise RuntimeError('special %02X @%08X' % (fn, pc))
            return None
        if op == 1:
            v = s32(r[rs]); tgt = (pc + 4 + (simm << 2)) & M
            if rt in (0x10, 0x11): r[31] = pc + 8
            if rt & 1: return tgt if v >= 0 else None
            return tgt if v < 0 else None
        if op == 2: return ((pc + 4) & 0xF0000000) | ((ins & 0x3FFFFFF) << 2)
        if op == 3:
            r[31] = pc + 8; return ((pc + 4) & 0xF0000000) | ((ins & 0x3FFFFFF) << 2)
        tgt = (pc + 4 + (simm << 2)) & M
        if op == 4: return tgt if r[rs] == r[rt] else None
        if op == 5: return tgt if r[rs] != r[rt] else None
        if op == 6: return tgt if s32(r[rs]) <= 0 else None
        if op == 7: return tgt if s32(r[rs]) > 0 else None
        if op in (8, 9): r[rt] = (r[rs] + simm) & M
        elif op == 0x0A: r[rt] = int(s32(r[rs]) < simm)
        elif op == 0x0B: r[rt] = int(r[rs] < (simm & M))
        elif op == 0x0C: r[rt] = r[rs] & imm
        elif op == 0x0D: r[rt] = r[rs] | imm
        elif op == 0x0E: r[rt] = r[rs] ^ imm
        elif op == 0x0F: r[rt] = (imm << 16) & M
        else:
            addr = (r[rs] + simm) & M
            if op == 0x20: v = self.rb(addr); r[rt] = v - 0x100 & M if v & 0x80 else v
            elif op == 0x21: v = self.rh(addr); r[rt] = (v - 0x10000) & M if v & 0x8000 else v
            elif op == 0x23: r[rt] = self.rw(addr)
            elif op == 0x22:
                n = addr & 3; w = self.rw(addr & ~3)
                r[rt] = ((w << (24 - 8 * n)) | (r[rt] & (0x00FFFFFF >> (8 * n)))) & M
            elif op == 0x26:
                n = addr & 3; w = self.rw(addr & ~3)
                r[rt] = (w >> (8 * n)) | (r[rt] & ~(M >> (8 * n)) & M)
            elif op == 0x2A:
                n = addr & 3; w = self.rw(addr & ~3)
                self.ww(addr & ~3, (r[rt] >> (24 - 8 * n)) | (w & ~(M >> (24 - 8 * n)) & M))
            elif op == 0x2E:
                n = addr & 3; w = self.rw(addr & ~3)
                self.ww(addr & ~3, ((r[rt] << (8 * n)) & M) | (w & ((1 << (8 * n)) - 1)))
            elif op == 0x24: r[rt] = self.rb(addr)
            elif op == 0x25: r[rt] = self.rh(addr)
            elif op == 0x28: self.wb(addr, r[rt])
            elif op == 0x29: self.wh(addr, r[rt])
            elif op == 0x2B: self.ww(addr, r[rt])
            else: raise RuntimeError('op %02X @%08X' % (op, pc))
        return None
