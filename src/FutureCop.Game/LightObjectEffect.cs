using System.Buffers.Binary;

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
/// The stores this port does not make, with the C lines: the rotation-scaled motion vector
/// dest-&gt;unk70/72/74 = ((work &gt;&gt; 4) * src-&gt;unk3C) &gt;&gt; 12 through gBuildRotationMatrix
/// (func_800188D0, gCreateLightObject.c:75-77) - no ported consumer reads it (the lifecycle
/// handler gHandleLightObjectMsg.c only resolves the parent transform and issues the light
/// request of <see cref="BuildLightRequest"/>), and dest-&gt;unk68[0] (the src+0x3C word flag,
/// gCreateLightObject.c:131-132), which no ported reader consumes either.
/// </remarks>
public sealed class LightObjectEffect
{
    /// <summary>gSpawnObjectFromTable.c:315-316: spawn kind byte 0x5D (gCreateLightObject, bucket 0).</summary>
    public const byte SpawnKind = 0x5D;

    /// <summary>dest-&gt;unk64 = src-&gt;unk34: the light descriptor pool id.</summary>
    public int PoolId { get; }
    /// <summary>dest-&gt;unk12 = src-&gt;unk36: the size word the request's width test reads.</summary>
    public int Size { get; }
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

    /// <summary>gCreateLightObject.c:49-77: the field copies from the source record.</summary>
    public LightObjectEffect(SpawnTableRecord source)
    {
        ArgumentNullException.ThrowIfNull(source);
        byte[] p = source.Payload;
        PoolId = p[0x34];
        Size = U16(p, 0x36);
        KindWord = U16(p, 0x56);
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
    }

    /// <summary>
    /// gSpawnLightForEffect (func_80040734), the message-0 arm of gHandleLightObjectMsg
    /// (gHandleLightObjectMsg.c:62-75): width/depth = 0x50 when size &lt; 0x28 else size &lt;&lt; 1,
    /// kind = KindWord | 0x40, height = position.y &gt;&gt; 4, angle = Angle, unk1E = Unk1E,
    /// surface = -1, scale = Scale, unk20 = 0, rgb = Red/Green/Blue, pool id = PoolId.
    /// </summary>
    public LightRequest BuildLightRequest((int X, int Y, int Z) position)
    {
        int extent = Size < 0x28 ? 0x50 : Size << 1;
        return new LightRequest(PoolId, extent, extent, KindWord | 0x40, position.Y >> 4,
            Angle, Unk1E, -1, Scale, Red, Green, Blue, position);
    }

    private static int U16(byte[] p, int offset) =>
        p.Length >= offset + 2 ? BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(offset)) : 0;

    private static int S16(byte[] p, int offset) =>
        p.Length >= offset + 2 ? BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(offset)) : 0;
}

/// <summary>
/// Port of gCreateKind59Actor (func_8007043C), the constructor of spawn kind 0x59
/// (gSpawnObjectFromTable.c:319-320): the 0x9C-byte glow actor with the gHandleActor59Msg
/// handler (D_8006FF44) at +0x24. The deterministic constructor fields and message-0 colour
/// slopes are ported. Still missing: the three func_80019668 jitter draws for negative
/// src +0x4A/+0x4C/+0x54 (gCreateKind59Actor.c:173-180,193-197), the gBuildRotationMatrix
/// velocity triple (:185-189), optional message-0 velocity transformation
/// (gHandleActor59Msg.c:65-69), the integrator and the draw pass. Root player weapon spawns
/// initialize their colour state; child and non-weapon kind-0x59 spawns are not yet wired.
/// </summary>
public sealed class Kind59GlowActor
{
    /// <summary>dest-&gt;unk12 = src-&gt;unk34.</summary>
    public int Unk12 { get; }
    /// <summary>dest-&gt;unk66/68/6A = src-&gt;unk38/3A/3C.</summary>
    public (int Unk66, int Unk68, int Unk6A) Durations { get; }
    /// <summary>dest-&gt;unk6C..77 = the twelve bytes at src +0x3E..+0x49 (the glow colour ranges).</summary>
    public byte[] ColourRanges { get; }
    /// <summary>dest-&gt;unk8C = src-&gt;unk56.</summary>
    public int Unk8C { get; }
    /// <summary>dest-&gt;unk8E = src-&gt;unk36; dest-&gt;unk08 = unk8E + 1, dest-&gt;unk0A = 0.</summary>
    public int Unk8E { get; }
    /// <summary>dest-&gt;unk8F = src-&gt;unk52.</summary>
    public int Unk8F { get; }
    /// <summary>dest-&gt;unk90 = src-&gt;unk54 (non-negative for every shipped fire-path record).</summary>
    public int Unk90 { get; }
    /// <summary>dest-&gt;unk9A = src-&gt;unk50.</summary>
    public int Unk9A { get; }

    /// <summary>Six live channel bytes at +0x79..0x7B and +0x7D..0x7F.</summary>
    public byte[] ColourValues { get; } = new byte[6];
    /// <summary>Six signed channel slopes at +0x80..0x8B.</summary>
    public short[] ColourSlopes { get; } = new short[6];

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

    /// <summary>gCreateKind59Actor.c:146-205: the deterministic field copies.</summary>
    public Kind59GlowActor(SpawnTableRecord source)
    {
        ArgumentNullException.ThrowIfNull(source);
        byte[] p = source.Payload;
        Unk12 = U16(p, 0x34);
        Durations = (U16(p, 0x38), U16(p, 0x3A), U16(p, 0x3C));
        ColourRanges = p.Length >= 0x4A ? p[0x3E..0x4A] : new byte[12];
        Unk8C = U16(p, 0x56);
        Unk8E = p.Length > 0x36 ? p[0x36] : 0;
        Unk8F = p.Length > 0x52 ? p[0x52] : 0;
        Unk90 = U16(p, 0x54);
        Unk9A = U16(p, 0x50);
    }

    private static int U16(byte[] p, int offset) =>
        p.Length >= offset + 2 ? BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(offset)) : 0;
}
