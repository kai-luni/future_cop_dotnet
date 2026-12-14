using FutureCop.Assets;

namespace FutureCop.Game.Mech;

/// <summary>
/// Animation track of func_800448D8 / func_80044B34 (entity + 0xC8: clips, clip, elapsed, frame,
/// target, step, index, count, flags). <see cref="ClipIndex"/> replaces the clip pointer
/// (-1 = null); <see cref="Clips"/> is the AnmD table of the walker model (null = no table).
/// </summary>
public sealed class AnimTrack
{
    public IReadOnlyList<AnimationClip>? Clips { get; set; }
    public int ClipIndex { get; set; }
    public int Elapsed { get; set; }
    public short Frame { get; set; }
    public short Target { get; set; }
    public sbyte Step { get; set; }
    public byte Index { get; set; }
    public byte Count { get; set; }
    public byte Flags { get; set; }

    /// <summary>The clip record the track points at.</summary>
    public AnimationClip Clip => Clips![ClipIndex];
}

/// <summary>
/// The walker's entity block (func_800549F0 "self") and the fields of its state block (self+0xAC)
/// that the locomotion tick reads or writes. Offsets are the retail ones; names are descriptive
/// only where the decomp documents the role, otherwise neutral.
/// </summary>
public sealed class MechBody
{
    // ---- entity block -------------------------------------------------------------------
    /// <summary>+0x0C: four queued script commands {op, arg} read by func_800449F8.</summary>
    public byte[] Commands { get; } = new byte[8];
    /// <summary>+0x1E: s16 scale of the fall damage (func_80052F54).</summary>
    public short Health { get; set; }
    /// <summary>+0x2C: 3x3 basis (16.16) rebuilt by func_80051C50 for the footprint test.</summary>
    public int[] Basis { get; } = new int[9];
    /// <summary>+0x50: world position (y up).</summary>
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
    /// <summary>+0x78: velocity copied from the state block at the end of the tick.</summary>
    public int VelocityX { get; set; }
    public int VelocityY { get; set; }
    public int VelocityZ { get; set; }
    /// <summary>+0x84: |velocity| &gt;&gt; 11 (turn damping input).</summary>
    public int Speed { get; set; }
    /// <summary>+0xA0: facing axis (sin, 0, cos of <see cref="Angle"/>).</summary>
    public int AxisX { get; set; }
    public int AxisY { get; set; }
    public int AxisZ { get; set; }
    /// <summary>+0xB0: 12-bit heading.</summary>
    public ushort Angle { get; set; }
    /// <summary>+0xB8: last wall side bits of func_80052708 (consumed by func_80052E28).</summary>
    public byte Wall { get; set; }
    /// <summary>+0xB9: bit0 airborne, bit1 landed latch, bit3 high-ledge, bit4 action, bit6 steep, bit7 crouch shadow.</summary>
    public byte Bits { get; set; }
    /// <summary>+0xBA: cached clip index.</summary>
    public byte Clip { get; set; }
    /// <summary>+0xBB: locomotion state (0 idle, 1..8 ground moves, 9..0x12 crouch/jump/fall/land).</summary>
    public byte State { get; set; }
    /// <summary>+0xC2: jump timer.</summary>
    public byte Timer { get; set; }
    /// <summary>+0xC3: idle counter.</summary>
    public byte Idle { get; set; }
    /// <summary>+0xC4: the dynamic ground object the unit stands on (func_80053514, <see cref="MechPlatform.Ride"/>).</summary>
    public IGroundSurface? Platform { get; set; }
    /// <summary>+0xC8: the body animation track.</summary>
    public AnimTrack Track { get; } = new() { ClipIndex = -1 };
    /// <summary>+0xD4 as func_800175F8 last applied it to the body instance (+0x28); 3DBB index of func_800518A8.</summary>
    public int InstanceFrame { get; set; }
    /// <summary>+0xF0: s16 roll angle of the basis (also the form-change lift bookkeeping).</summary>
    public short Lift { get; set; }
    /// <summary>+0xF2: s16 body lift of the form change, (progress &lt;&lt; 12) &gt;&gt; 16 (func_80055988:235-237).</summary>
    public short LiftHeight { get; set; }
    /// <summary>
    /// The track at (+0xDC companion instance) + 0xA0 that func_80055988 plays clips 2/1/0 on.
    /// Null clip table = the track is not driven (func_800448D8 returns early).
    /// </summary>
    public AnimTrack CompanionTrack { get; } = new() { ClipIndex = -1 };
    /// <summary>3DBB records of the body model (func_800518A8 reads the one of <see cref="InstanceFrame"/>).</summary>
    public IReadOnlyList<short[]>? FrameBounds { get; set; }

    // ---- state block (+0xAC) -------------------------------------------------------------
    /// <summary>
    /// +0x00..+0x2F: the stat block gGetPlayerResultsStat reads as <c>struct Player</c>
    /// (gGetPlayerResultsStat.c:2) and func_800588D4 writes at :249-253 - the u16 value words of
    /// +0x00..+0x1F, the first-outpost stamp at +0x24 and the two form times at +0x28/+0x2C. Zeroed
    /// when the state block is allocated, like a fresh <c>gAllocMemory</c> block. No function of the
    /// reference writes +0x20 (results id 15), so that word stays the zero of the allocation.
    /// </summary>
    public PlayerStatWords Stats { get; } = new();
    /// <summary>+0xAD: current form (0 walker, 1 hover).</summary>
    public sbyte Form { get; set; }
    /// <summary>+0xC0: form-change direction; non-zero blocks the stick read.</summary>
    public sbyte Lock { get; set; }
    /// <summary>+0xC1: player slot / controller port.</summary>
    public sbyte Port { get; set; }
    /// <summary>+0xBC: form-change progress 0 (walker) .. 0x10000 (hover), func_80055988.</summary>
    public int Progress { get; set; }
    /// <summary>+0xC2: s16 hover bank angle (func_80053A74:243-279), cleared when a transformation starts.</summary>
    public short Bank { get; set; }
    /// <summary>+0xDC: s16 hover idle ramp, grows by dt up to 0x800 while no drive mode is held.</summary>
    public short Throttle { get; set; }
    /// <summary>+0xE0..+0xE8: pending position shift func_80055988 adds to the position and clears.</summary>
    public int ShiftX { get; set; }
    public int ShiftY { get; set; }
    public int ShiftZ { get; set; }
    /// <summary>+0xDE: set by surface attribute 1 (sinking/held); pins the height.</summary>
    public byte Grab { get; set; }
    /// <summary>+0xDF: bit0 selects the stronger jump impulses.</summary>
    public byte Boost { get; set; }
    /// <summary>+0xEC: four footprint corners (x, y, z s16, model units) from func_800518A8.</summary>
    public short[] Footprint { get; } = new short[12];
    /// <summary>+0x10C: footprint corners in world space after the last wall test.</summary>
    public int[] FootprintWorld { get; } = new int[12];
    /// <summary>+0x146: set by surface attribute 1.</summary>
    public byte Hazard { get; set; }
    /// <summary>+0x147: slowdown level 0..3 from surface attributes 3/4/5.</summary>
    public byte Slow { get; set; }
    /// <summary>
    /// +0xEC + 0x50 / + 0x54 / + 0x58 (s16) / + 0x5C / + 0x60: the platform cache of func_80053514 -
    /// surface x/z and yaw (message 0xF) and the unit's own x/z at the last ride update.
    /// </summary>
    public int PlatformX { get; set; }
    public int PlatformZ { get; set; }
    public short PlatformYaw { get; set; }
    public int PlatformSelfX { get; set; }
    public int PlatformSelfZ { get; set; }
    /// <summary>+0x150: pending knockback impulse.</summary>
    public int ImpulseX { get; set; }
    public int ImpulseY { get; set; }
    public int ImpulseZ { get; set; }
    /// <summary>+0x15C: integrated velocity (position += value &gt;&gt; 8 per step).</summary>
    public int MotionX { get; set; }
    public int MotionY { get; set; }
    public int MotionZ { get; set; }
    /// <summary>+0x168: low-pass filtered ground normal.</summary>
    public int NormalX { get; set; }
    public int NormalY { get; set; }
    public int NormalZ { get; set; }
    /// <summary>+0x2FD: requested form.</summary>
    public byte Request { get; set; }
    /// <summary>+0x310: non-zero blocks the stick read.</summary>
    public sbyte Frozen { get; set; }
    /// <summary>+0x31A: s16 timer; while &gt; 0 func_80055988 masks the controls to 0xC0000.</summary>
    public short ControlBlock { get; set; }

    /// <summary>Player info +0x31A hit reaction timer.</summary>
    public short HitControlBlock { get; set; }
    /// <summary>+0x320: set to 3 when func_80055988 retires the focus entity D_8009F9A0.</summary>
    public int Status320 { get; set; }
    /// <summary>+0x326: s16 timer cleared by surface attribute 1.</summary>
    public short HitTimer { get; set; }
    /// <summary>state + 0x2DC record + 0xA / + 0x10: the two s16 written by func_80051AC8.</summary>
    public short BoundsHigh { get; set; }
    public short BoundsLow { get; set; }

    // ---- player contact (func_8005220C / func_80052098) ---------------------------------
    /// <summary>
    /// entity +0x5C..+0x64: the world centre of the displayed 3DBB record, refreshed by
    /// func_800588D4:286 (gGteLoadMatrix of +0x2C and a single-vertex transform) after the
    /// locomotion tick. It is the coarse position of the player's contact record.
    /// </summary>
    public int ContactX { get; set; }
    public int ContactY { get; set; }
    public int ContactZ { get; set; }

    /// <summary>state +0x29C: contact radius written by func_800518A8 (gSqrt12 of the squared extents).</summary>
    public int ContactRadius { get; set; }
    /// <summary>state +0x2A0: s16 contact height centre written by func_800518A8.</summary>
    public short ContactHeight { get; set; }
    /// <summary>state +0x2A2: s16 contact width written by func_800518A8.</summary>
    public short ContactWidth { get; set; }

    /// <summary>
    /// state +0x260..+0x298, i.e. info + 0x25C: the coord record func_8005220C copies out of the
    /// model instance and the rival branch of func_8005220C tests against. Null until the first
    /// two-player substep writes it (func_8005220C returns before the copy with one player).
    /// </summary>
    public CollisionCoord? ContactCoord { get; set; }

    /// <summary>
    /// state +0x2EC..+0x2FA: part record 0 of the proxy model func_800516A0 builds at state + 0x2A8
    /// ({count 1, stride 0x10}). func_80051AF8 never writes it, so a fresh gAllocMemory block leaves
    /// it zero and the part test of the rival pair finds nothing; tests/golden/mech-contact.vectors
    /// carries both the zero record and a non-zero one.
    /// </summary>
    public short[] ContactPart { get; } = new short[8];

    /// <summary>Cached one-part proxy model over <see cref="ContactPart"/> (<see cref="MechContact"/>).</summary>
    internal Model? ContactProxy { get; set; }
}
