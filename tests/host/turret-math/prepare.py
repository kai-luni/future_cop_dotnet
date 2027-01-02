"""Extract retail CONFT 18/21/26 turret inputs, AtkDef key=3, and Model 20 frame-0 vertex."""
from pathlib import Path
import struct
import sys

disc, out_dir = map(Path, sys.argv[1:])
mission = (disc / "PA/CONFT.MIS").read_bytes()


def find_conft_turret(rid):
    for pos in range(0, len(mission) - 24, 4):
        if mission[pos:pos + 4] != b"TCAt":
            continue
        ln, = struct.unpack_from("<I", mission, pos + 4)
        d = mission[pos + 8:pos + ln]
        if len(d) >= 0x48 and d[4] == 8:
            rec_id, = struct.unpack_from("<H", d, 0)
            if rec_id == rid:
                return d
    raise ValueError(f"Missing CONFT type-8 record {rid}")


def find_atk_def(wanted_key):
    for pos in range(0, len(mission) - 12, 4):
        if mission[pos:pos + 4] != b"TCAt":
            continue
        ln, = struct.unpack_from("<I", mission, pos + 4)
        if ln >= 0x34 and mission[pos + 12] == 0x62:
            e = pos + 8 + 0x14
            key, typ, w02, w06, w08s, w0as, w0c = struct.unpack_from("<BBH2xHhhH", mission, e)
            if key == wanted_key:
                return {
                    "key": key,
                    "type": typ,
                    "w02": w02,
                    "w06": w06,
                    "w08": (w08s << 12) // 218,
                    "w0a": (w0as << 12) // 218,
                    "w0c": w0c,
                }
    raise ValueError(f"Missing AtkDef key {wanted_key}")


def find_model_frame0(wanted_id):
    pos = 0
    while True:
        pos = mission.find(b"jboC", pos)
        if pos < 0:
            break
        mid, = struct.unpack_from("<I", mission, pos + 4)
        if mid == wanted_id and mission[pos + 56:pos + 60] == b"IGD4":
            p2 = pos + 56
            for _ in range(10):
                tag = mission[p2:p2 + 4]
                ln, = struct.unpack_from("<I", mission, p2 + 4)
                if tag == b"BBD3":
                    fx, fy, fz = struct.unpack_from("<hhh", mission, p2 + 16)
                    return (fx, fy, fz)
                if ln < 8:
                    break
                p2 += ln
        pos += 4
    raise ValueError(f"Missing Model {wanted_id} frame 0")


def format_conft(rid, d):
    x, y, z = struct.unpack_from("<iii", d, 8)
    key, flags04, search04, class05, val06, a08, a0a, rng0c, rate0e = struct.unpack_from("<hHBBHHHHh", d, 0x24)
    m35, k36 = d[0x35], d[0x36]
    hdg, lift, spd, rng2, tact = struct.unpack_from("<HhHHH", d, 0x38)
    prop_flags = 0
    if tact & 1:
        prop_flags |= 0x10
    if tact & 2:
        prop_flags |= 8
    if (tact & 4) or (tact & 1):
        prop_flags |= 1
    if tact & 0x10:
        prop_flags |= 0x20
    if tact & 0x20:
        prop_flags |= 0x40
    speed = (spd * 16 // 218) >> 4
    retry_reload = (rate0e << 12) // 218
    return (
        f"  {{{rid}, {x}, {y}, {z}, {hdg}, {speed}, {rng2}, {prop_flags}, "
        f"{m35}, {k36}, {flags04}, {search04}, {class05}, {val06}, {rng0c}, {retry_reload}}},"
    )


atk3 = find_atk_def(3)
fx, fy, fz = find_model_frame0(20)

lines = [
    '#include "game/types.h"',
    'struct ConftTurretDef {',
    '    s32 id, x, y, z;',
    '    s16 heading, speed, range;',
    '    u8 propFlags, mode, type;',
    '    u16 slotFlags;',
    '    u8 searchMode, targetClass;',
    '    s16 targetVal, slotRange, retryReload;',
    '};',
    'struct ConftTurretDef g_conft_defs[3] = {',
    format_conft(18, find_conft_turret(18)),
    format_conft(21, find_conft_turret(21)),
    format_conft(26, find_conft_turret(26)),
    '};',
    f's16 g_model20_frame0[3] = {{{fx}, {fy}, {fz}}};',
    f's32 g_atk3_w02 = {atk3["w02"]};',
    f'u16 g_atk3_w06 = {atk3["w06"]};',
    f's16 g_atk3_w08 = {atk3["w08"]};',
    f's16 g_atk3_w0a = {atk3["w0a"]};',
    f'u8 g_atk3_type = {atk3["type"]};',
]
(out_dir / "inputs.c").write_text(chr(10).join(lines) + chr(10))
