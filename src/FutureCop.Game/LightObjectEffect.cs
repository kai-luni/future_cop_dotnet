using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// The dynamic-light request of gSpawnLightForEffect (func_80040734), built from a ported
/// kind-0x5D light object: the fields gSpawnDynamicLightEffect (func_8005A6A4) and
/// gSpawnDynamicLightNode (func_80049C38) read from the request block.
/// </summary>
/// <param name="PoolId">object-&gt;unk64, the descriptor id func_8005A654 resolves (src +0x34).</param>
/// <param name="Width">request.width: 0x50 when object-&gt;unk12 &lt; 0x28, else unk12 &lt;&lt; 1.</param>
/// <param name="Depth">request.depth: the same value as <paramref name="Width"/>.</param>
/// <param name="Kind">request.kind = object-&gt;unk66 | 0x40 (src +0x56 | 0x40).</param>
/// <param name="Height">request.height = position.y &gt;&gt; 4.</param>
/// <param name="Angle">request.angle = object-&gt;unk7A (src +0x4E), read as s16 by the node spawner.</param>
/// <param name="Unk1E">request.unk1E = object-&gt;unk7C (src +0x50).</param>
/// <param name="Surface">request.unk22, the surface mode: always -1 here.</param>
/// <param name="Scale">request.scale = object-&gt;unk78: -1 when src +0x4C is 0, else 0x12C / src +0x4C.</param>
/// <param name="Red">request.red = object-&gt;unk87 (src +0x41).</param>
/// <param name="Green">request.green = object-&gt;unk88 (src +0x42).</param>
/// <param name="Blue">request.blue = object-&gt;unk89 (src +0x43).</param>
/// <param name="Position">request.position, the resolved node transform translation.</param>
public readonly record struct LightRequest(int PoolId, int Width, int Depth, int Kind, int Height,
    int Angle, int Unk1E, int Surface, int Scale, byte Red, byte Green, byte Blue,
    (int X, int Y, int Z) Position);

/// <summary>
/// Port of gCreateLightObject (func_80040E60), the constructor of spawn kind 0x5D
/// (gSpawnObjectFromTable.c:315-316): allocates the 0x98-byte light object, copies the source
/// record's fields and installs the gHandleLightObjectMsg lifecycle handler (D_80040874) at +0x24.
/// </summary>
/// <remarks>
/// The stores this port does not make, with the C lines: dest-&gt;unk68[0] beyond the
/// position-integration gate byte (gCreateLightObject.c:131-132) and the message-0
/// func_800196C4 randomization of negative +0x7A/+0x7C words (gHandleLightObjectMsg.c:66-68) -
/// the raw words are kept so the mission PRNG stream is untouched (todo 323).
/// </remarks>
public sealed class LightObjectEffect
{
    /// <summary>gSpawnObjectFromTable.c:315-316: spawn kind byte 0x5D (gCreateLightObject, bucket 0).</summary>
    public const byte SpawnKind = 0x5D;

    /// <summary>dest-&gt;unk64 = src-&gt;unk34: the light descriptor pool id.</summary>
    public int PoolId { get; }
    /// <summary>dest-&gt;unk12 = src-&gt;unk36, overwritten with the placement halfword at
    /// gSpawnObjectFromTable.c:380 before message 0 builds the request; integrated by
    /// gUpdateObjectLights.c:77.</summary>
    public int Size { get; private set; }
    /// <summary>dest-&gt;unk66 = src-&gt;unk56: the kind word the request ORs with 0x40.</summary>
    public int KindWord { get; }
    /// <summary>dest-&gt;unk78 = src-&gt;unk4C == 0 ? -1 : 0x12C / src-&gt;unk4C: the request scale.</summary>
    public int Scale { get; }
    /// <summary>dest-&gt;unk7A = src-&gt;unk4E: the request angle word.</summary>
    public int Angle { get; }
    /// <summary>dest-&gt;unk7C = src-&gt;unk50: the request unk1E word.</summary>
    public int Unk1E { get; }
    /// <summary>dest-&gt;unk87 = src-&gt;unk41: the light red byte.</summary>
    public byte Red { get; }
    /// <summary>dest-&gt;unk88 = src-&gt;unk42: the light green byte.</summary>
    public byte Green { get; }
    /// <summary>dest-&gt;unk89 = src-&gt;unk43: the light blue byte.</summary>
    public byte Blue { get; }
    /// <summary>dest-&gt;unk76 = src-&gt;unk4A.</summary>
    public int Unk76 { get; }
    /// <summary>dest-&gt;unk7E = src-&gt;unk52.</summary>
    public int Unk7E { get; }
    /// <summary>dest-&gt;unk80 = src-&gt;unk54.</summary>
    public int Unk80 { get; }
    /// <summary>dest-&gt;unk82 = src-&gt;unk3E.</summary>
    public int Unk82 { get; }
    /// <summary>dest-&gt;unk94 = src-&gt;unk48.</summary>
    public int Unk94 { get; }
    /// <summary>+0x0F lifecycle flags; gInitSpawnMotionState.c:117 clears the byte at spawn. Bit 3
    /// is the gUpdateObjectLights.c:65 skip gate; no ported producer raises it (the retail suspend
    /// arm of gUpdateSpawnNodeLifecycle.c:79-88 needs the child-timer lifecycle this port does not
    /// model for kind-0x5D objects).</summary>
    public byte Flags0F { get; set; }
    /// <summary>+0x1A = src +0x32 (gInitSpawnMotionState.c:118). Bit 0x100 keeps the position local to
    /// the parent, see <see cref="ResolvePosition"/>.</summary>
    public ushort Flags1A { get; }
    /// <summary>+0x1C (gSpawnObjectFromTable.c:353): the anchor node of the request. Null when the port's
    /// caller resolved the position once and for all.</summary>
    public SpawnAnchorNode? Parent { get; set; }
    /// <summary>dest-&gt;unk68[0] = the src+0x3C word != 0 (gCreateLightObject.c:131-132): the
    /// gUpdateObjectLights.c:69 position-integration gate.</summary>
    public byte Flags68 { get; }
    /// <summary>dest-&gt;unk70 = the gCreateLightObject.c:75 motion vector X.</summary>
    public short Vx { get; }
    /// <summary>dest-&gt;unk72 = the gCreateLightObject.c:76 motion vector Y, accelerated by
    /// gUpdateObjectLights.c:68.</summary>
    public short Vy { get; private set; }
    /// <summary>dest-&gt;unk74 = the gCreateLightObject.c:77 motion vector Z.</summary>
    public short Vz { get; }
    /// <summary>+0x58: the object position X, copied from the placement matrix translation at
    /// gSpawnObjectFromTable.c:368-381 and integrated by gUpdateObjectLights.c:73.</summary>
    public int PosX { get; private set; }
    /// <summary>+0x5C: the object position Y (gUpdateObjectLights.c:74).</summary>
    public int PosY { get; private set; }
    /// <summary>+0x60: the object position Z (gUpdateObjectLights.c:75).</summary>
    public int PosZ { get; private set; }
    /// <summary>dest-&gt;unk7A = src-&gt;unk4E: the live angle word gUpdateObjectLights.c:81-83 steps
    /// and :116/:119 hands to gUpdateDynamicLightNode. The message-0 func_800196C4 randomization of
    /// negative words stays excluded, so this starts at the raw source word.</summary>
    public short AngleWord { get; private set; }
    /// <summary>dest-&gt;unk7C = src-&gt;unk50: the live second angle word (gUpdateObjectLights.c:82).</summary>
    public short Unk1EWord { get; private set; }
    /// <summary>gInitObjectLightColorSteps.c:40-64: signed 12-bit colour rates.</summary>
    public (short R, short G, short B) ColourSteps { get; }
    private readonly (byte R, byte G, byte B) _colourTarget;

    /// <summary>gCreateLightObject.c:113-147: the field copies from the source record.</summary>
    public LightObjectEffect(SpawnTableRecord source)
    {
        ArgumentNullException.ThrowIfNull(source);
        byte[] p = source.Payload;
        PoolId = p[0x34];
        Size = U16(p, 0x36);
        KindWord = U16(p, 0x56);
        Flags1A = (ushort)U16(p, 0x32);
        int divisor = S16(p, 0x4C);
        Scale = divisor == 0 ? -1 : 0x12C / divisor;
        Angle = U16(p, 0x4E);
        Unk1E = U16(p, 0x50);
        Red = p[0x41];
        Green = p[0x42];
        Blue = p[0x43];
        Unk76 = U16(p, 0x4A);
        Unk7E = U16(p, 0x52);
        Unk80 = U16(p, 0x54);
        Unk82 = U16(p, 0x3E);
        Unk94 = U16(p, 0x48);
        AngleWord = unchecked((short)Angle);
        Unk1EWord = unchecked((short)Unk1E);
        // gCreateLightObject.c:75-77: the rotation-scaled motion vector through gBuildRotationMatrix
        // (func_800188D0); this constructor path draws no PRNG value for the angles.
        int[] work = new int[9];
        MechWalker.RotationMatrix(S16(p, 0x38), -S16(p, 0x3A), 0, work);
        int speed = S16(p, 0x3C);
        Vx = unchecked((short)(((work[6] >> 4) * speed) >> 12));
        Vy = unchecked((short)(((work[7] >> 4) * speed) >> 12));
        Vz = unchecked((short)(((work[8] >> 4) * speed) >> 12));
        // gCreateLightObject.c:131-132: the src+0x3C word flag (the speed halfword at +0x3C and the
        // rate82 halfword at +0x3E together).
        Flags68 = (byte)((U16(p, 0x3C) | (U16(p, 0x3E) << 16)) != 0 ? 1 : 0);
        _colourTarget = (p[0x45], p[0x46], p[0x47]);
        int count = unchecked((short)Unk94);
        if (count >= 16)
        {
            if ((KindWord & 0x100) != 0)
            {
                short rate = unchecked((short)(((Red + Green + Blue) << 12) / count));
                ColourSteps = (rate, rate, rate);
            }
            else
                ColourSteps = (unchecked((short)(((_colourTarget.R - Red) << 12) / count)),
                    unchecked((short)(((_colourTarget.G - Green) << 12) / count)),
                    unchecked((short)(((_colourTarget.B - Blue) << 12) / count)));
        }
    }

    /// <summary>
    /// gSpawnObjectFromTable.c:380: overwrite the size word with the placement halfword
    /// (work.half) the spawn resolved, before message 0 builds the light request.
    /// </summary>
    public void SetPlacementSize(short size) => Size = unchecked((ushort)size);

    /// <summary>
    /// gSpawnObjectFromTable.c:368-381: the object position starts at the placement matrix
    /// translation the spawn resolved (the port's request position).
    /// </summary>
    public void SetSpawnPosition(int x, int y, int z)
    {
        PosX = x;
        PosY = y;
        PosZ = z;
    }

    /// <summary>
    /// gUpdateObjectLights.c:64-83: one node's motion integration for a frame delta - the :68
    /// vertical acceleration, the :69-76 position integration, the :77 signed size step and the
    /// :78-83 angle steps (flags66 is the kind word, dest-&gt;unk66 = src-&gt;unk56). Returns false
    /// when the :65 flags0f bit-3 gate skips the node.
    /// </summary>
    public bool IntegrateMotion(int dt)
    {
        if ((Flags0F & 8) != 0) return false;                       // :65
        int step = dt << 4;                                         // :62
        int rate82 = unchecked((short)Unk82);
        if (rate82 != 0)                                            // :68
            Vy = unchecked((short)(Vy + ((rate82 * step) >> 12)));
        if ((Flags68 & 1) != 0)                                     // :69-76
        {
            PosX = unchecked(PosX + ((Vx * step) >> 8));
            PosY = unchecked(PosY + ((Vy * step) >> 8));
            PosZ = unchecked(PosZ + ((Vz * step) >> 8));
        }
        int rate76 = unchecked((short)Unk76);
        if (rate76 != 0)                                            // :77
            Size = unchecked((ushort)(short)(unchecked((short)Size) + ((rate76 * step) >> 12)));
        int rate7e = unchecked((short)Unk7E);
        int rate80 = unchecked((short)Unk80);
        if ((KindWord & 4) == 0)                                    // :78-82
        {
            AngleWord = unchecked((short)(AngleWord + ((dt * rate7e) >> 8)));
            Unk1EWord = unchecked((short)(Unk1EWord + ((dt * rate80) >> 8)));
        }
        else if (rate7e != 0)                                       // :83
            AngleWord = unchecked((short)(AngleWord + ((dt * rate7e) >> 8)));
        return true;
    }

    /// <summary>
    /// gUpdateObjectLights.c:99-115: the position handed to gUpdateDynamicLightNode. Under flags1a bit
    /// 0x100 the parent's translation is added - the holder instance's when the anchor has one, else
    /// the anchor's own. The C first rotates the position by the parent (:103-104, :110-111) but then
    /// overwrites that result with the unrotated sum (:105-107, :112-114), as gResolveNodeTransform
    /// does for the spawn request.
    /// </summary>
    public (int X, int Y, int Z) ResolvePosition()
    {
        if ((Flags1A & 0x100) == 0 || Parent is not { } parent) return (PosX, PosY, PosZ);
        var (x, y, z) = parent.Holder is { } holder ? (holder.X, holder.Y, holder.Z) : (parent.X, parent.Y, parent.Z);
        return (unchecked(PosX + x), unchecked(PosY + y), unchecked(PosZ + z));
    }

    /// <summary>gUpdateObjectLights.c:97-98: the extent scale from the live size word (s16 read).</summary>
    public int LightScale
    {
        get
        {
            int size = unchecked((short)Size);
            return size >= 40 ? size << 5 : 0x500;
        }
    }

    /// <summary>
    /// gUpdateObjectLights.c:84-95 and gStepObjectLightColor.c:28-56 or
    /// gDrainObjectLightColor.c:37-64, applied to the allocated inner node colour bytes.
    /// </summary>
    public (byte R, byte G, byte B) StepColour(byte red, byte green, byte blue, int dt)
    {
        if (unchecked((short)Unk94) <= 0 || (KindWord & 0x30) == 0)
            return (red, green, blue);
        int x = unchecked(ColourSteps.R * dt) >> 8;
        if ((KindWord & 0x100) != 0)
        {
            if (red == 0) return (red, green, blue);
            int amount = x;
            if (blue != 0)
            {
                if (blue >= amount) return (red, green, unchecked((byte)(blue - amount)));
                amount -= blue;
                blue = 0;
            }
            if (green != 0)
            {
                if (green >= amount) return (red, unchecked((byte)(green - amount)), blue);
                amount -= green;
                green = 0;
            }
            red = red < amount ? (byte)0 : unchecked((byte)(red - amount));
            return (red, green, blue);
        }
        return (StepChannel(red, _colourTarget.R, x),
            StepChannel(green, _colourTarget.G, unchecked(ColourSteps.G * dt) >> 8),
            StepChannel(blue, _colourTarget.B, unchecked(ColourSteps.B * dt) >> 8));
    }

    private static byte StepChannel(byte value, byte target, int delta)
    {
        int next = unchecked(value + delta);
        if (delta > 0 && next >= target || delta < 0 && next <= target) return target;
        return delta == 0 ? value : unchecked((byte)next);
    }

    /// <summary>
    /// gSpawnLightForEffect (func_80040734), the message-0 arm of gHandleLightObjectMsg
    /// (gHandleLightObjectMsg.c:62-75): width/depth = 0x50 when size &lt; 0x28 else size &lt;&lt; 1,
    /// kind = KindWord | 0x40, height = position.y &gt;&gt; 4, angle = Angle, unk1E = Unk1E,
    /// surface = -1, scale = Scale, unk20 = 0, rgb = Red/Green/Blue, pool id = PoolId.
    /// </summary>
    public LightRequest BuildLightRequest((int X, int Y, int Z) position)
    {
        // gSpawnLightForEffect.c:138-141 reads the size word as s16.
        int size = unchecked((short)Size);
        int extent = size < 0x28 ? 0x50 : size << 1;
        return new LightRequest(PoolId, extent, extent, KindWord | 0x40, position.Y >> 4,
            Angle, Unk1E, -1, Scale, Red, Green, Blue, position);
    }

    private static int U16(byte[] p, int offset) =>
        p.Length >= offset + 2 ? BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(offset)) : 0;

    private static int S16(byte[] p, int offset) =>
        p.Length >= offset + 2 ? BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(offset)) : 0;
}

/// <summary>
/// Port of the kind-<c>0x59</c> glow actor:
/// <list type="bullet">
/// <item><c>gCreateKind59Actor</c> (<c>func_8007043C</c>, <c>gCreateKind59Actor.c:141-207</c>):
/// <c>gInitSpawnMotionState</c> (<c>func_8003C14C</c>), field copies, three negative-range
/// <c>func_80019668</c> jitter draws (<c>:173-183,193-197</c>), <c>gBuildRotationMatrix</c>
/// velocity triple (<c>:185-189</c>), and packet-pool reservation (<c>unk08 = unk8E + 1</c>,
/// <c>unk0A = 0</c>).</item>
/// <item><c>gHandleActor59Msg</c> (<c>func_8006FF44</c>, <c>gHandleActor59Msg.c:55-81</c>):
/// <c>gGuardEffectPoolMessage</c> (<c>func_8003C7B8</c>), message 0 optional velocity rotation
/// (<c>gResolveNodeTransform</c> + <c>gRotateS16PointArray</c> when <c>Flags1A &amp; 4</c>) and
/// <c>gInitGlowColorChannelSlopes</c> (<c>func_8006F898</c>), messages 1/6/10, and
/// <c>gHandleObjectEventMessages</c> (<c>func_8003C980</c>).</item>
/// <item><c>gUpdateSpawnNodeLifecycle</c> (<c>func_8003F2AC</c>) / <c>gStepSpawnNodeTimers</c>
/// (<c>func_8003CAE4</c>) and <c>gIntegrateActor59List</c> (<c>func_80070048</c>) /
/// <c>gStepBoundedByteChannels</c> (<c>func_8006FB7C</c>).</item>
/// </list>
/// </summary>
public sealed class Kind59GlowActor
{
    /// <summary>gSpawnObjectFromTable.c:319-320 / gPrependSpawnNodeByKind.c:43: spawn kind byte 0x59 (bucket 1).</summary>
    public const byte SpawnKind = 0x59;
    /// <summary>gCreateKind59Actor.c:146: gAllocMemory(0x9C, 1).</summary>
    public const int ObjectByteSize = 0x9C;
    /// <summary>gCreateKind59Actor.c:151: dest-&gt;unk24 = D_8006FF44.</summary>
    public const string UpdateHandlerName = "D_8006FF44";

    // Header / motion state fields initialized by gInitSpawnMotionState (func_8003C14C, gInitSpawnMotionState.c:91-130)
    /// <summary>+0x04 (<c>s16</c>): delayed child-spawn countdown.</summary>
    public short Unk04 { get; set; }
    /// <summary>+0x06 (<c>u8</c>): pending child column (<c>src-&gt;unk15</c>).</summary>
    public byte Unk06 { get; set; }
    /// <summary>+0x07 (<c>s8</c>): periodic repeat count (<c>src-&gt;unk28</c>).</summary>
    public sbyte Unk07 { get; set; }
    /// <summary>+0x08 (<c>s16</c>): 0x1C packet-pool reservation (<c>unk8E + 1</c>, <c>gCreateKind59Actor.c:204</c>).</summary>
    public short Unk08 { get; set; }
    /// <summary>+0x0A (<c>s16</c>): 0x34 prim-pool reservation (0, <c>gCreateKind59Actor.c:202</c>).</summary>
    public short Unk0A { get; set; }
    /// <summary>+0x0C (<c>s16</c>): lifetime countdown set to <see cref="Unk16"/> by message-0 pool guard.</summary>
    public short Unk0C { get; set; }
    /// <summary>+0x0E (<c>s8</c>): model attachment slot (<c>src-&gt;unk1E</c>).</summary>
    public sbyte Unk0E { get; set; }
    /// <summary>+0x0F (<c>u8</c>): lifecycle flags (bit 0 retired, bit 1 child done, bit 2 periodic due, bit 3 suspended).</summary>
    public byte Flags0F { get; set; }
    /// <summary>+0x10 (<c>u8</c>): spawn type flags (<c>gApplySpawnTypeFlags</c> + row-1 bit 1).</summary>
    public byte Flags10 { get; set; }
    /// <summary>+0x11 (<c>u8</c>): creation sound id (<c>src-&gt;unk16</c>).</summary>
    public byte SoundId11 { get; set; }
    /// <summary>+0x12 (<c>s16</c>): radius/scale word (copied from <c>src-&gt;unk34</c>, overwritten by <c>gSpawnObjectFromTable.c:380</c> with <c>work.half</c>, integrated by <c>gIntegrateActor59List.c:65</c>).</summary>
    public int Unk12 { get; set; }
    /// <summary>+0x14 (<c>s16</c>): periodic interval countdown (<c>(src-&gt;unk2A * 75) &gt;&gt; 10</c>).</summary>
    public short IntervalTicks { get; set; }
    /// <summary>+0x16 (<c>s16</c>): base lifetime ticks (<c>(src-&gt;unk20 * 75) &gt;&gt; 14</c>).</summary>
    public short Unk16 { get; set; }
    /// <summary>+0x18 (<c>u16</c>): child spawn cap (<c>src-&gt;unk2C</c>).</summary>
    public ushort Unk18 { get; set; }
    /// <summary>+0x1A (<c>u16</c>): placement/behaviour flags (<c>src-&gt;unk32</c>; bit 2 rotates velocity in msg 0, bit 0x100 parent-relative, bit 0x1000 immediate retire on owner death).</summary>
    public ushort Flags1A { get; set; }

    /// <summary>+0x34..+0x60: 12-word placement matrix (3x3 16.16 basis [0..8] + translation [9..11] at +0x58/+0x5C/+0x60).</summary>
    public int[] Matrix { get; } = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000, 0, 0, 0 };

    /// <summary>Parent transform block (<c>parent-&gt;unk34</c> or <c>parent-&gt;matrix</c>) used when <c>HasOwner &amp;&amp; (Flags1A &amp; 0x100) != 0</c>.</summary>
    public int[] OwnerBlock { get; } = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000, 0, 0, 0 };

    /// <summary>dest-&gt;unk66/68/6A = src-&gt;unk38/3A/3C (spin/growth rate + colour durations).</summary>
    public (int Unk66, int Unk68, int Unk6A) Durations { get; }
    /// <summary>dest-&gt;unk6C..77 = the twelve bytes at src +0x3E..+0x49 (the glow colour ranges).</summary>
    public byte[] ColourRanges { get; }
    /// <summary>dest-&gt;unk8C = src-&gt;unk56 (bit 0 ping-pong colour reversal, bit 1 Gouraud disc with angle, bit 2 ray burst).</summary>
    public int Unk8C { get; }
    /// <summary>dest-&gt;unk8E = src-&gt;unk36; dest-&gt;unk08 = unk8E + 1, dest-&gt;unk0A = 0.</summary>
    public int Unk8E { get; }
    /// <summary>dest-&gt;unk8F = src-&gt;unk52 (low byte of packed angle/shift).</summary>
    public int Unk8F { get; }
    /// <summary>dest-&gt;unk90 = src-&gt;unk54 (or <c>func_80019668() % -s16(src+0x54)</c> when negative).</summary>
    public int Unk90 { get; }
    /// <summary>dest-&gt;unk94 (<c>s16</c>): velocity X (<c>gCreateKind59Actor.c:187</c>, rotated in msg 0, integrated in <c>gIntegrateActor59List.c:62</c>).</summary>
    public short Vx { get; set; }
    /// <summary>dest-&gt;unk96 (<c>s16</c>): velocity Y (<c>gCreateKind59Actor.c:188</c>).</summary>
    public short Vy { get; set; }
    /// <summary>dest-&gt;unk98 (<c>s16</c>): velocity Z (<c>gCreateKind59Actor.c:189</c>).</summary>
    public short Vz { get; set; }
    /// <summary>dest-&gt;unk9A = src-&gt;unk50 (<c>s16</c> vertical acceleration in <c>gIntegrateActor59List.c:61</c>).</summary>
    public int Unk9A { get; }

    /// <summary>Six live channel bytes at +0x79..0x7B and +0x7D..0x7F.</summary>
    public byte[] ColourValues { get; } = new byte[6];
    /// <summary>Six signed channel slopes at +0x80..0x8B.</summary>
    public short[] ColourSlopes { get; } = new short[6];

    // Source descriptor fields re-read by gGuardEffectPoolMessage / gStepSpawnNodeTimers.
    private readonly int _sourceUnk20;
    private readonly int _sourceUnk24;
    private readonly ushort _sourceUnk2A;

    public int Row { get; set; }
    public byte Column { get; set; }
    public bool HasOwner { get; set; }
    public bool OwnerRetired { get; private set; }
    public bool IsRetired => (Flags0F & 1) != 0;
    public bool IsFreed { get; private set; }

    /// <summary>
    /// Optional spawn table factory used by <see cref="UpdateLifecycle"/> to re-enter
    /// <c>gSpawnObjectFromTable</c> when a delayed or periodic child spawn fires
    /// (<c>gUpdateSpawnNodeLifecycle.c:63-75</c>).
    /// </summary>
    public SpawnTableFactory? SpawnFactory { get; set; }

    /// <summary>
    /// Optional view ground anchors <c>(x, z)</c> evaluated by <c>gSpawnObjectFromTable</c>'s
    /// player-distance gate during <see cref="UpdateLifecycle"/> child re-spawns.
    /// </summary>
    public IReadOnlyList<(int X, int Z)>? ViewGroundAnchors { get; set; }

    /// <summary>Live view anchors for the lifecycle distance gate.</summary>
    public Func<IReadOnlyList<(int X, int Z)>>? ViewGroundAnchorProvider { get; set; }

    internal (int X, int Y, int Z) SpawnAnchorPosition { get; set; }
    internal int[]? SpawnAnchorBasis { get; set; }
    internal short? SpawnAnchorScale { get; set; }
    internal PeriodicPlacementAnchor? SpawnPlacementAnchor { get; set; }
    /// <summary><c>object-&gt;unk1C</c> (<c>gSpawnObjectFromTable.c:353</c>) when the request carried the owner's instance.</summary>
    internal SpawnAnchorNode? SpawnAnchorNode { get; set; }
    internal SpawnTableRecord? SpawnRecord { get; set; }

    /// <summary>
    /// Optional callback invoked when <see cref="UpdateLifecycle"/> spawns a child or clone
    /// through <see cref="SpawnFactory"/> (<c>gUpdateSpawnNodeLifecycle.c:63-75</c>), receiving
    /// the spawned objects (root first, then any recursive child chain) and the <c>gStepSpawnNodeTimers</c>
    /// result flag (<c>1</c> for periodic self-respawn, <c>0</c> for delayed child spawn).
    /// </summary>
    public Action<IReadOnlyList<SpawnedTableObject>, int>? OnLifecycleSpawned { get; set; }

    /// <summary>Packed <c>lw 0x78</c> word passed as <c>color0</c> to <c>gEmitGouraudDisc</c> / <c>gEmitRayBurst</c> (R/G/B in bytes 1..3).</summary>
    public uint Color0Word => ((uint)ColourValues[0] << 8) | ((uint)ColourValues[1] << 16) | ((uint)ColourValues[2] << 24);

    /// <summary>Packed <c>lw 0x7C</c> word passed as <c>color1</c> to <c>gEmitGouraudDisc</c> / <c>gEmitRayBurst</c> (R/G/B in bytes 1..3).</summary>
    public uint Color1Word => ((uint)ColourValues[3] << 8) | ((uint)ColourValues[4] << 16) | ((uint)ColourValues[5] << 24);

    /// <summary>gCreateKind59Actor.c:146-205 with a zero fallback PRNG (for deterministic inspection without jitter).</summary>
    public Kind59GlowActor(SpawnTableRecord source) : this(source, null) { }

    /// <summary>
    /// gCreateKind59Actor.c:141-207: runs <c>gInitSpawnMotionState</c>, copies all fields, executes
    /// the three negative-range <c>func_80019668</c> jitter draws (<c>:173-183,193-197</c>), builds
    /// the velocity triple via <c>gBuildRotationMatrix</c> (<c>:185-189</c>), and sets pool counts
    /// (<c>unk08 = unk8E + 1</c>, <c>unk0A = 0</c>).
    /// </summary>
    public Kind59GlowActor(SpawnTableRecord source, Func<uint>? random)
    {
        ArgumentNullException.ThrowIfNull(source);
        byte[] p = source.Payload;
        Row = source.Row;
        Column = source.Column;

        // gInitSpawnMotionState (func_8003C14C, gInitSpawnMotionState.c:91-130)
        Unk06 = p.Length > 0x15 ? p[0x15] : (byte)0;
        SoundId11 = p.Length > 0x16 ? p[0x16] : (byte)0;
        _sourceUnk20 = I32(p, 0x20);
        _sourceUnk24 = I32(p, 0x24);
        _sourceUnk2A = (ushort)U16(p, 0x2A);
        Unk16 = unchecked((short)((_sourceUnk20 * 75) >> 14));
        Unk04 = unchecked((short)((_sourceUnk24 * 75) >> 14));
        Unk07 = p.Length > 0x28 ? unchecked((sbyte)p[0x28]) : (sbyte)0;
        Flags0F = 0;
        Flags1A = (ushort)U16(p, 0x32);
        Flags10 = 0;
        Unk18 = (ushort)U16(p, 0x2C);
        Unk0E = p.Length > 0x1E ? unchecked((sbyte)p[0x1E]) : (sbyte)0;
        if (Unk06 != 0 && Unk04 < 0)
            Unk04 = 0;
        IntervalTicks = unchecked((short)(((uint)_sourceUnk2A * 75u) >> 10));

        // gCreateKind59Actor (func_8007043C, gCreateKind59Actor.c:151-205)
        Unk12 = U16(p, 0x34);
        Durations = (U16(p, 0x38), U16(p, 0x3A), U16(p, 0x3C));
        ColourRanges = p.Length >= 0x4A ? p[0x3E..0x4A] : new byte[12];
        Unk8C = U16(p, 0x56);
        Unk8E = p.Length > 0x36 ? p[0x36] : 0;

        Func<uint> rng = random ?? (() => 0u);
        short s4A = S16(p, 0x4A);
        int x = s4A < 0 ? (int)(rng() % (uint)(-(int)s4A)) : s4A;          // :173-177
        short s4C = S16(p, 0x4C);
        int y = s4C < 0 ? (int)(rng() % (uint)(-(int)s4C)) : s4C;          // :179-183

        int[] work = new int[9];
        MechWalker.RotationMatrix(x, -y, 0, work);                         // :185 gBuildRotationMatrix(x, -y, 0, &work)
        short s4E = S16(p, 0x4E);
        Vx = unchecked((short)(((work[6] >> 4) * s4E) >> 12));             // :187
        Vy = unchecked((short)(((work[7] >> 4) * s4E) >> 12));             // :188
        Vz = unchecked((short)(((work[8] >> 4) * s4E) >> 12));             // :189

        Unk8F = p.Length > 0x52 ? p[0x52] : 0;                             // :191
        short sval = S16(p, 0x54);
        ushort value = unchecked((ushort)sval);
        if (sval < 0)
            value = unchecked((ushort)(rng() % (uint)(-(int)sval)));       // :193-197
        Unk90 = value;

        Unk9A = U16(p, 0x50);                                              // :200,203
        Unk0A = 0;                                                         // :202
        Unk08 = (short)(Unk8E + 1);                                        // :204
    }

    /// <summary>Updates the live parent transform block (<c>OwnerBlock[0..8]</c> basis + <c>[9..11]</c> position).</summary>
    public void UpdateOwnerBlock(int[] basis, int x, int y, int z)
    {
        ArgumentNullException.ThrowIfNull(basis);
        if (basis.Length < 9) throw new ArgumentException("A transform block basis has nine words.", nameof(basis));
        Array.Copy(basis, OwnerBlock, 9);
        OwnerBlock[9] = x;
        OwnerBlock[10] = y;
        OwnerBlock[11] = z;
    }

    /// <summary>Updates only the live parent position in <see cref="OwnerBlock"/>.</summary>
    public void UpdateOwnerPosition(int x, int y, int z)
    {
        OwnerBlock[9] = x;
        OwnerBlock[10] = y;
        OwnerBlock[11] = z;
    }

    /// <summary>
    /// Resolves the node's world translation (<c>gResolveNodeTransform</c>, <c>gResolveNodeTransform.c:51-101</c>):
    /// when <c>HasOwner &amp;&amp; (Flags1A &amp; 0x100) != 0</c>, adds the owner translation to
    /// <c>Matrix[9..11]</c> (matching the retail asm of <c>func_8003D9F8</c> at <c>0x8003DA58..0x8003DA84</c>);
    /// otherwise returns <c>Matrix[9..11]</c> unchanged.
    /// </summary>
    public (int X, int Y, int Z) ResolveWorldPosition() =>
        HasOwner && (Flags1A & 0x100) != 0
            ? (unchecked(Matrix[9] + OwnerBlock[9]), unchecked(Matrix[10] + OwnerBlock[10]),
                unchecked(Matrix[11] + OwnerBlock[11]))
            : (Matrix[9], Matrix[10], Matrix[11]);

    /// <summary>
    /// Resolves the 3x3 rotation matrix for <c>gResolveNodeTransform(..., arg3 = 1)</c>
    /// (<c>gResolveNodeTransform.c:72-76,94-98</c>): when <c>HasOwner &amp;&amp; (Flags1A &amp; 0x100) != 0</c>,
    /// transforms the three rows of <see cref="Matrix"/> by <see cref="OwnerBlock"/> through
    /// <c>gGteLoadRotation</c> + <c>gGteTransformWords(..., 3)</c>; otherwise returns <see cref="Matrix"/>.
    /// </summary>
    private int[] ResolveRotationMatrix()
    {
        if (!HasOwner || (Flags1A & 0x100) == 0)
            return Matrix;
        var loaded = Gte.Load(new Gte.Mat(OwnerBlock[..9], 0, 0, 0));
        var result = new int[9];
        for (int row = 0; row < 3; row++)
        {
            short vx = unchecked((short)(Matrix[row * 3] >> 4));
            short vy = unchecked((short)(Matrix[row * 3 + 1] >> 4));
            short vz = unchecked((short)(Matrix[row * 3 + 2] >> 4));
            var (rx, ry, rz, _) = Gte.Mvmva(loaded, vx, vy, vz);
            result[row * 3] = rx << 4;
            result[row * 3 + 1] = ry << 4;
            result[row * 3 + 2] = rz << 4;
        }
        return result;
    }

    /// <summary>
    /// Port of <c>gRotateS16PointArray</c> (<c>func_8001B148</c>, <c>gRotateS16PointArray.c:59-91</c>)
    /// on the single s16 velocity triple <c>(Vx, Vy, Vz)</c> at <c>+0x94..+0x98</c>.
    /// </summary>
    private void RotateVelocity(int[] m)
    {
        int m0 = m[0] >> 4, m1 = m[1] >> 4, m2 = m[2] >> 4;
        int m3 = m[3] >> 4, m4 = m[4] >> 4, m5 = m[5] >> 4;
        int m6 = m[6] >> 4, m7 = m[7] >> 4, m8 = m[8] >> 4;
        int x = Vx, y = Vy, z = Vz;
        Vx = unchecked((short)((x * m0 + y * m3 + z * m6) >> 12));
        Vy = unchecked((short)((x * m1 + y * m4 + z * m7) >> 12));
        Vz = unchecked((short)((x * m2 + y * m5 + z * m8) >> 12));
    }

    /// <summary>
    /// Message 0's colour initialization (gHandleActor59Msg.c:70-72 and
    /// gInitGlowColorChannelSlopes.c:28-48). The durations are signed halfwords; save the
    /// starts before swapping the bounds of a negative slope.
    /// </summary>
    public void InitializeColourChannels()
    {
        for (int i = 0; i < 6; i++)
        {
            int start = i < 3 ? i : i + 3;
            int end = start + 3;
            int duration = unchecked((short)(i < 3 ? Durations.Unk68 : Durations.Unk6A));
            short slope = duration < 16 ? (short)0
                : unchecked((short)(((ColourRanges[end] - ColourRanges[start]) << 12) / duration));
            ColourSlopes[i] = slope;
            ColourValues[i] = ColourRanges[start];
            if (slope < 0)
                (ColourRanges[start], ColourRanges[end]) = (ColourRanges[end], ColourRanges[start]);
        }
    }

    /// <summary>
    /// Port of <c>gHandleActor59Msg</c> (<c>func_8006FF44</c>, <c>gHandleActor59Msg.c:55-81</c>):
    /// runs <c>gGuardEffectPoolMessage</c> first, then dispatches messages 0, 1, 6, 10, and
    /// <c>gHandleObjectEventMessages</c>.
    /// </summary>
    public int OnMessage(int message, PeriodicParticlePoolState? poolState = null)
    {
        poolState ??= new PeriodicParticlePoolState();
        if (GuardEffectPoolMessage(message, poolState) != 0)
            return 0;
        switch (message)
        {
            case 1:
                return 0;
            case 0:
                if ((Flags1A & 4) != 0)
                    RotateVelocity(ResolveRotationMatrix());               // :65-69
                InitializeColourChannels();                                // :71
                return 1;
            case 6:
                return 1;
            case 10:
                IsFreed = true;
                return 0;
            default:
                return HandleObjectEventMessages(message);                 // :78
        }
    }

    /// <summary>Port of <c>gGuardEffectPoolMessage</c> (<c>func_8003C7B8</c>, <c>gGuardEffectPoolMessage.c:36-64</c>).</summary>
    private int GuardEffectPoolMessage(int message, PeriodicParticlePoolState poolState)
    {
        switch (message)
        {
            case 0:
                if ((uint)(poolState.PrimPoolFreeSlots - PeriodicParticlePoolState.GuardMargin) < (uint)(int)Unk0A)
                    return 1;
                if ((uint)(poolState.PacketPoolFreeSlots - PeriodicParticlePoolState.GuardMargin) < (uint)(int)Unk08)
                    return 1;
                Unk16 = unchecked((short)((_sourceUnk20 * 75) >> 14));
                Unk04 = unchecked((short)((_sourceUnk24 * 75) >> 14));
                Unk0C = Unk16;
                Flags0F = 0;
                IntervalTicks = unchecked((short)(((uint)_sourceUnk2A * 75u) >> 10));
                return 0;
            case 1:
                Flags0F &= 0x0B;
                return 0;
            default:
                return 0;
        }
    }

    /// <summary>Port of <c>gHandleObjectEventMessages</c> (<c>func_8003C980</c>, <c>gHandleObjectEventMessages.c:69-117</c>).</summary>
    private int HandleObjectEventMessages(int message) => message switch
    {
        7 => HandleMessage7(),
        8 => HandleMessage8(),
        _ => 0,
    };

    private int HandleMessage7()
    {
        if ((Flags10 & 4) != 0) Flags0F |= 1;
        return 1;
    }

    private int HandleMessage8()
    {
        Flags0F |= 1;
        return 0;
    }

    /// <summary>
    /// Port of <c>gRetireSpawnSlot</c> (<c>func_8003CA80</c>) + <c>gStepSpawnNodeTimers.c:131-141</c>
    /// when the owning object retires.
    /// </summary>
    public void RetireOwner(PeriodicParticlePoolState? poolState = null)
    {
        OwnerRetired = true;
        OnMessage(7, poolState);
        Unk07 = -1;
        IntervalTicks = 0;
        Unk06 = 0;
        Unk04 = -1;
        Flags0F |= 2;
        if ((Flags1A & 0x1000) != 0)
            Flags0F |= 1;
    }

    /// <summary>
    /// Port of <c>gUpdateSpawnNodeLifecycle</c> (<c>func_8003F2AC</c>, <c>gUpdateSpawnNodeLifecycle.c:55-91</c>)
    /// + <c>gStepSpawnNodeTimers</c> (<c>func_8003CAE4</c>, <c>gStepSpawnNodeTimers.c:60-144</c>).
    /// Returns true when the node should be unlinked and sent message 10.
    /// </summary>
    public bool UpdateLifecycle(int dt, PeriodicParticlePoolState? poolState = null)
    {
        poolState ??= SpawnFactory?.ParticlePoolState;
        byte spawnFlag = 0;
        int stepResult = 0;
        if ((Flags0F & 1) == 0)
        {
            if ((Flags0F & 8) != 0 && (Unk07 == -1 || Unk04 <= 0))
                Flags0F |= 1;

            // gStepSpawnNodeTimers.c:66-130
            if ((Flags1A & 0x800) == 0 && (Flags0F & 2) == 0 && Unk04 >= 0)
            {
                Unk04 = unchecked((short)(Unk04 - dt));
                if (Unk04 <= 0)
                {
                    if (Unk06 != 0)
                    {
                        bool skip = false;
                        if (Unk18 > 0)
                        {
                            Unk18--;
                            if (Unk18 <= 0) skip = true;
                        }
                        if (!skip)
                        {
                            spawnFlag = Unk06;
                            Unk06 = 0;
                        }
                    }
                    Flags0F |= 2;
                }
            }

            if ((Flags0F & 4) != 0 && spawnFlag == 0)
            {
                if (OnMessage(1, poolState) != 1)
                {
                    spawnFlag = Column;
                    stepResult = 1;
                }
                Flags0F &= unchecked((byte)~4);
            }

            if (IntervalTicks > 0)
            {
                IntervalTicks = unchecked((short)(IntervalTicks - dt));
                if (IntervalTicks <= 0)
                {
                    IntervalTicks = unchecked((short)(((uint)_sourceUnk2A * 75u) >> 10));
                    if (Unk07 > 0)
                    {
                        Unk07--;
                        if (Unk07 == 0)
                        {
                            Unk07 = -1;
                            if ((Flags1A & 0x800) != 0)
                            {
                                spawnFlag = Unk06;
                                Unk06 = 0;
                                Unk04 = -1;
                                Flags0F |= 2;
                            }
                        }
                    }
                    if (Unk07 >= 0)
                        Flags0F |= 4;
                }
            }

            if (Unk0C > 0)
            {
                Unk0C = unchecked((short)(Unk0C - dt));
                if (Unk0C <= 0)
                    OnMessage(8, poolState);
            }

            // gUpdateSpawnNodeLifecycle.c:63-75: re-enter gSpawnObjectFromTable when
            // gStepSpawnNodeTimers sets flag != 0 (delayed child Unk06 or periodic Column).
            if (spawnFlag != 0 && SpawnFactory is { } factory)
                RespawnFromTable(factory, spawnFlag, stepResult);
        }

        if ((Flags0F & 1) != 0 && (Unk07 >= 0 || Unk04 > 0))
            Flags0F = (byte)((Flags0F & ~1) | 8);

        return (Flags0F & 1) != 0;
    }

    /// <summary>
    /// Port of <c>gUpdateSpawnNodeLifecycle.c:63-75</c>: re-enters <c>gSpawnObjectFromTable</c>
    /// directly with the current node as link when <c>gStepSpawnNodeTimers</c>
    /// sets <paramref name="spawnFlag"/> (<see cref="Unk06"/> on delayed/final child spawn with
    /// <paramref name="stepResult"/> = 0, or <see cref="Column"/> on periodic repeat with
    /// <paramref name="stepResult"/> = 1), forwards <see cref="Unk18"/> to the spawned root node,
    /// and clamps periodic clones (<c>stepResult != 0</c>) to single-shot lifetime.
    /// </summary>
    private void RespawnFromTable(SpawnTableFactory factory, byte spawnFlag, int stepResult)
    {
        var created = new List<SpawnedTableObject>();
        var anchors = ViewGroundAnchorProvider?.Invoke() ?? ViewGroundAnchors ?? Array.Empty<(int X, int Z)>();
        if (!factory.SpawnLifecycleChild(this, spawnFlag, anchors, created))
            return;

        for (int i = 0; i < created.Count; i++)
        {
            if (created[i].GlowActor is { } glow)
            {
                glow.SpawnFactory ??= factory;
                glow.ViewGroundAnchors ??= ViewGroundAnchors;
                glow.OnLifecycleSpawned ??= OnLifecycleSpawned;
            }
        }

        // gUpdateSpawnNodeLifecycle.c:65-75: apply post-spawn child adjustments to the root
        // object returned by gSpawnObjectFromTable (created[0]).
        var root = created[0];
        if (root.GlowActor is { } childGlow)
        {
            childGlow.Unk18 = Unk18;                                       // :67
            if ((stepResult & 0xFF) != 0)                                  // :68-74
            {
                childGlow.Unk07 = -1;
                childGlow.Unk04 = -1;
                childGlow.IntervalTicks = 0;
                childGlow.Flags0F |= 2;
                childGlow.Flags1A &= 0xF7FF;
            }
        }
        if (root.PeriodicEmitter is { } childEmitter)
        {
            childEmitter.Unk18 = Unk18;                                    // :67
            if ((stepResult & 0xFF) != 0)                                  // :68-74
            {
                childEmitter.Unk07 = -1;
                childEmitter.Unk04 = -1;
                childEmitter.IntervalTicks = 0;
                childEmitter.Flags0F |= 2;
                childEmitter.Flags1A &= 0xF7FF;
            }
        }
        // :68. The :69-75 clamp only applies to a node's clone of itself, never to a kind-0x5A child.
        if (root.MeshFracture is { } fracture) fracture.Unk18 = Unk18;

        OnLifecycleSpawned?.Invoke(created, stepResult);
    }

    /// <summary>
    /// Port of <c>gIntegrateActor59List</c> (<c>func_80070048</c>, <c>gIntegrateActor59List.c:55-73</c>)
    /// for one node: skips nodes with <c>Flags0F &amp; 8</c>; otherwise integrates acceleration,
    /// position (<c>Matrix[9..11]</c>), scale/angle (<c>Unk12</c>), and bounded colour channels.
    /// </summary>
    public void Integrate(int dt)
    {
        if ((Flags0F & 8) != 0) return;                                    // :59
        int scale = dt << 4;                                               // :57
        short accel = unchecked((short)Unk9A);
        if (accel != 0)
            Vy = unchecked((short)(Vy + ((accel * scale) >> 12)));         // :60-61
        Matrix[9] = unchecked(Matrix[9] + ((Vx * scale) >> 8));            // :62
        Matrix[10] = unchecked(Matrix[10] + ((Vy * scale) >> 8));          // :63
        Matrix[11] = unchecked(Matrix[11] + ((Vz * scale) >> 8));          // :64
        short rotation = unchecked((short)Durations.Unk66);
        Unk12 = unchecked((short)(unchecked((short)Unk12) + ((rotation * scale) >> 12))); // :65
        StepBoundedByteChannels(dt);                                       // :66
    }

    /// <summary>
    /// Port of <c>gStepBoundedByteChannels</c> (<c>func_8006FB7C</c>, <c>gStepBoundedByteChannels.c:16-28,49-61</c>):
    /// advances the six live colour bytes by <c>(slope * dt) / 300</c>, clamping to <see cref="ColourRanges"/>
    /// and reversing the slope when <c>Unk8C &amp; 1</c> is set.
    /// </summary>
    public void StepBoundedByteChannels(int dt)
    {
        bool pingPong = (Unk8C & 1) != 0;
        for (int i = 0; i < 6; i++)
        {
            int lo = i < 3 ? i : i + 3;
            int hi = lo + 3;
            int raw = ColourSlopes[i] * dt;
            int delta = raw / 300;
            if (delta > 0)
            {
                if (ColourValues[i] + delta >= ColourRanges[hi])
                {
                    ColourValues[i] = ColourRanges[hi];
                    if (pingPong) ColourSlopes[i] = unchecked((short)-ColourSlopes[i]);
                }
                else
                {
                    ColourValues[i] = unchecked((byte)(ColourValues[i] + delta));
                }
            }
            else if (delta < 0)
            {
                if (ColourValues[i] + delta <= ColourRanges[lo])
                {
                    ColourValues[i] = ColourRanges[lo];
                    if (pingPong) ColourSlopes[i] = unchecked((short)-ColourSlopes[i]);
                }
                else
                {
                    ColourValues[i] = unchecked((byte)(ColourValues[i] + delta));
                }
            }
        }
    }

    /// <summary>
    /// Advances one full frame of lifecycle + integration (for standalone tests outside <c>LevelScene</c>).
    /// Returns false after retiring and freeing the actor.
    /// </summary>
    public bool AdvanceFrame(int dt, PeriodicParticlePoolState? poolState = null)
    {
        if (IsFreed) return false;
        if (UpdateLifecycle(dt, poolState))
        {
            OnMessage(10, poolState);
            return false;
        }
        Integrate(dt);
        return true;
    }

    private static int U16(byte[] p, int offset) =>
        p.Length >= offset + 2 ? BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(offset)) : 0;

    private static short S16(byte[] p, int offset) =>
        p.Length >= offset + 2 ? BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(offset)) : (short)0;

    private static int I32(byte[] p, int offset) =>
        p.Length >= offset + 4 ? BinaryPrimitives.ReadInt32LittleEndian(p.AsSpan(offset)) : 0;
}
