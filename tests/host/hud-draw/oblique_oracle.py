"""Independent scalar calculation for the type-9 heading fixtures, before C replay."""
from pathlib import Path
import struct
import sys

exe = Path(sys.argv[1]).read_bytes()
if len(exe) != 589824:
    raise SystemExit("unexpected retail executable size")
quarter = struct.unpack_from("<1025H", exe, 0x8AA34)


def sincos(angle):
    angle &= 0xFFF
    index = angle & 0x3FF
    s, c = quarter[index] * 2, quarter[0x400 - index] * 2
    return ((s, c), (c, -s), (-s, -c), (-c, s))[angle >> 10]


def approximate_angle(x, y):
    ax, ay = abs(x), abs(y)
    if not (ax or ay):
        return 0
    if ax < ay:
        slope = (ax << 5) // ay
        return (-64 - slope if x < 0 else -64 + slope) if y < 0 else (64 + slope if x < 0 else 64 - slope)
    slope = (ay << 5) // ax
    return (slope - 128 if y < 0 else 128 - slope) if x < 0 else (-slope if y < 0 else slope)


# Forward is gSinCos(heading); contact delta = (65536, 0), radar side = 12.
# Separate 16.16 products round down before the 1.5 scale and packet halving.
cases = ((0x000, 0, 50, 43), (0x100, 13, 49, 39), (0x500, 77, 34, 31),
         (0x900, -115, 27, 46), (0xD00, -51, 42, 54))
for heading, expected_angle, expected_x, expected_y in cases:
    forward_x, forward_z = sincos(heading)
    angle = approximate_angle(forward_z, forward_x)
    sine, cosine = sincos(-0x400 - angle * 16)
    yy = (cosine * 65536) >> 16
    xx = -((sine * 65536) >> 16)
    yy = (yy + (yy >> 1)) >> 12
    xx = (xx + (xx >> 1)) >> 12
    x, y = (xx + 53 + 24) >> 1, (yy + 86) >> 1
    if (angle, x, y) != (expected_angle, expected_x, expected_y):
        raise SystemExit(f"heading {heading:03x}: {(angle, x, y)} != {(expected_angle, expected_x, expected_y)}")
    print(f"heading {heading:03x}: forward=({forward_x},{forward_z}) angle={angle} xy=({x},{y})")
