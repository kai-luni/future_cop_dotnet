using System.Buffers.Binary;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// Allocation/detail gate abstraction for <see cref="PeriodicParticleEmitter.Allocate"/> and
/// <see cref="PeriodicParticleEmitter.Setup"/>, matching the C calls <c>func_80017EBC</c> (alloc),
/// <c>func_800181D4</c> (free), and <c>func_80017B88</c> (low-detail gate) so unit tests can
/// observe exact allocation sizes, tags, single-free on setup failure, and detail-mode halving.
/// </summary>
public interface IPeriodicEmitterMemory
{
    /// <summary>Allocates <paramref name="size"/> bytes in heap tag <paramref name="tag"/>, or returns null on OOM.</summary>
    object? Alloc(int size, int tag);

    /// <summary>Frees a block previously returned by <see cref="Alloc"/>.</summary>
    void Free(object block);

    /// <summary>Returns 1 when low-detail mode halves particle counts >= 11 (<c>func_80017B88</c>).</summary>
    int IsLowDetail();
}

/// <summary>Default managed allocator for production <see cref="PeriodicParticleEmitter"/> instances.</summary>
public sealed class DefaultPeriodicEmitterMemory : IPeriodicEmitterMemory
{
    public static DefaultPeriodicEmitterMemory Instance { get; } = new();

    public object? Alloc(int size, int tag)
    {
        if (size <= 0) return null;
        if (size == PeriodicParticleEmitter.ObjectByteSize) return new PeriodicParticleEmitter();
        int count = size / PeriodicParticleEmitter.NodeByteSize;
        if (count <= 0) return null;
        var nodes = new PeriodicParticleNode[count];
        for (int i = 0; i < count; i++) nodes[i] = new PeriodicParticleNode();
        return nodes;
    }

    public void Free(object block)
    {
        // Managed objects are collected by GC after teardown unlinks them.
    }

    public int IsLowDetail() => 0;
}

/// <summary>
/// Global emitter runtime state corresponding to <c>D_8009FAB0</c> (<c>gRemainingCounter</c>,
/// capped at <see cref="MaxGlobalParticles"/> = 0x2BC = 700), <c>D_8009FA50</c> (<c>gSceneFrameCounter</c>),
/// and the packet/primitive pool free counts checked by <c>gGuardEffectPoolMessage</c> (<c>func_8003C7B8</c>).
/// </summary>
public sealed class PeriodicParticlePoolState
{
    /// <summary>Global live-particle cap of <c>gSpawnEmitterParticles.c:205</c> (<c>D_8009FAB0 &lt; 0x2BC</c>).</summary>
    public const int MaxGlobalParticles = 0x2BC;

    /// <summary>Safety margin subtracted in <c>gGuardEffectPoolMessage.c:44-45</c>.</summary>
    public const int GuardMargin = 50;

    /// <summary><c>D_8009FAB0</c>: total live particles across all active emitters.</summary>
    public int RemainingCounter { get; set; }

    /// <summary><c>D_8009FA50</c>: scene frame counter used to stagger color/ground checks.</summary>
    public uint FrameCounter { get; set; }

    /// <summary>Available 0x34-byte primitive slots (before subtracting <see cref="GuardMargin"/>).</summary>
    public int PrimPoolFreeSlots { get; set; } = int.MaxValue / 2;

    /// <summary>Available 0x1C-byte packet slots (before subtracting <see cref="GuardMargin"/>).</summary>
    public int PacketPoolFreeSlots { get; set; } = int.MaxValue / 2;
}

/// <summary>
/// Mutable <c>Def43430</c> view of a kind-<c>0x5E</c> spawn definition record (<c>+0x00..+0x5F</c>).
/// Mirrors <c>gSetupParticleEmitter.c:51-81</c>, including the in-place mutations to <see cref="Unk34"/>
/// and <see cref="Unk36"/> during clamping.
/// </summary>
public sealed class PeriodicEmitterDefinition
{
    public const int RequiredByteSize = 0x60;

    /// <summary>+0x04 (<c>u8</c>): the record kind byte <c>rot_b</c> switches on (<c>gBuildNodePlacement.c:124-153</c>).</summary>
    public byte Kind { get; set; }
    public byte ChildType { get; set; }
    public byte SoundId { get; set; }
    /// <summary>+0x18 (<c>s16</c>): the <c>rot_a</c> angle <c>a</c> of <c>gBuildNodePlacement.c:90-122</c>.</summary>
    public short Unk18 { get; set; }
    /// <summary>+0x1A (<c>s16</c>): the <c>rot_a</c> angle <c>b</c> of <c>gBuildNodePlacement.c:90-122</c>.</summary>
    public short Unk1A { get; set; }
    /// <summary>+0x1C (<c>s16</c>): the <c>rot_a</c> scale of <c>gBuildNodePlacement.c:90-122</c>.</summary>
    public short Unk1C { get; set; }
    public sbyte Unk1E { get; set; }
    public int Unk20 { get; set; }
    public int Unk24 { get; set; }
    public sbyte Unk28 { get; set; }
    public ushort Unk2A { get; set; }
    public ushort Unk2C { get; set; }
    public ushort EventId { get; set; }
    public ushort Flags32 { get; set; }

    public short Unk34 { get; set; }
    public short Unk36 { get; set; }
    public ushort Unk38 { get; set; }
    public ushort Unk3A { get; set; }
    public short Unk3C { get; set; }
    public short Unk3E { get; set; }
    public short Unk40 { get; set; }
    public short Unk42 { get; set; }
    public ushort Unk44 { get; set; }
    public ushort Unk46 { get; set; }
    public ushort Unk48 { get; set; }
    public ushort Unk4A { get; set; }
    public ushort Unk4C { get; set; }
    public ushort Unk4E { get; set; }
    public byte Unk50 { get; set; }
    public byte Unk51 { get; set; }
    public byte Unk52 { get; set; }
    public byte Unk53 { get; set; }
    public byte Unk54 { get; set; }
    public byte Unk55 { get; set; }
    public byte Unk56 { get; set; }
    public byte Unk57 { get; set; }
    public short Unk58 { get; set; }
    public byte Unk5A { get; set; }
    public byte Unk5B { get; set; }
    public short Unk5C { get; set; }
    public byte Unk5E { get; set; }
    public byte Unk5F { get; set; }

    /// <summary>Parses a <c>0x60</c>-byte kind-<c>0x5E</c> payload, or returns null when truncated.</summary>
    public static PeriodicEmitterDefinition? FromPayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < RequiredByteSize) return null;
        return new PeriodicEmitterDefinition
        {
            Kind = payload[0x04],
            ChildType = payload[0x15],
            SoundId = payload[0x16],
            Unk18 = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x18, 2)),
            Unk1A = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x1A, 2)),
            Unk1C = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x1C, 2)),
            Unk1E = unchecked((sbyte)payload[0x1E]),
            Unk20 = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(0x20, 4)),
            Unk24 = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(0x24, 4)),
            Unk28 = unchecked((sbyte)payload[0x28]),
            Unk2A = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x2A, 2)),
            Unk2C = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x2C, 2)),
            EventId = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x2E, 2)),
            Flags32 = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x32, 2)),
            Unk34 = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x34, 2)),
            Unk36 = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x36, 2)),
            Unk38 = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x38, 2)),
            Unk3A = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x3A, 2)),
            Unk3C = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x3C, 2)),
            Unk3E = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x3E, 2)),
            Unk40 = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x40, 2)),
            Unk42 = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x42, 2)),
            Unk44 = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x44, 2)),
            Unk46 = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x46, 2)),
            Unk48 = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x48, 2)),
            Unk4A = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x4A, 2)),
            Unk4C = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x4C, 2)),
            Unk4E = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0x4E, 2)),
            Unk50 = payload[0x50],
            Unk51 = payload[0x51],
            Unk52 = payload[0x52],
            Unk53 = payload[0x53],
            Unk54 = payload[0x54],
            Unk55 = payload[0x55],
            Unk56 = payload[0x56],
            Unk57 = payload[0x57],
            Unk58 = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x58, 2)),
            Unk5A = payload[0x5A],
            Unk5B = payload[0x5B],
            Unk5C = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(0x5C, 2)),
            Unk5E = payload[0x5E],
            Unk5F = payload[0x5F],
        };
    }
}

/// <summary>
/// One <c>0x1C</c>-byte node in a <see cref="PeriodicParticleEmitter"/> pool
/// (<c>Node43430</c> / <c>Node</c> in <c>gSetupParticleEmitter.c:4-7</c> and <c>gSpawnEmitterParticles.c:4-19</c>).
/// </summary>
public sealed class PeriodicParticleNode
{
    public PeriodicParticleNode? Next { get; set; }
    public short X4 { get; set; }
    public short Y6 { get; set; }
    public short Z8 { get; set; }
    public ushort WA { get; set; }
    public short XC { get; set; }
    public short YE { get; set; }
    public short Z10 { get; set; }
    public short W12 { get; set; }
    public byte B14 { get; set; }
    public byte R { get; set; }
    public byte G { get; set; }
    public byte B { get; set; }
    public ushort W18 { get; set; }

    /// <summary>Remaining lifetime in retail ticks (<c>W18 &amp; 0x1FFF</c>).</summary>
    public int RemainingTicks => W18 & 0x1FFF;

    /// <summary>Point-tile size in pixels (<c>W18 &gt;&gt; 13</c>, in <c>1..7</c>).</summary>
    public int SizeTier => W18 >> 13;

    internal void CopyFrom(PeriodicParticleNode src)
    {
        X4 = src.X4;
        Y6 = src.Y6;
        Z8 = src.Z8;
        WA = src.WA;
        XC = src.XC;
        YE = src.YE;
        Z10 = src.Z10;
        W12 = src.W12;
        B14 = src.B14;
        R = src.R;
        G = src.G;
        B = src.B;
        W18 = src.W18;
    }
}

/// <summary>
/// The anchor node <c>gCreateModelNode</c> (<c>func_8003D680</c>) builds for one table spawn, as
/// <c>gBuildNodePlacement</c> reads it as its parent <c>p</c>: the nine-word 16.16 basis at
/// <c>+0x04</c> (<c>p-&gt;w[1..9]</c>) and the position at <c>+0x28..+0x30</c>
/// (<c>p-&gt;w[10..12]</c>) (<c>gCreateModelNode.c:185-236</c>). <see cref="Basis"/> is the identity
/// matrix <c>D_8009AA38</c> when the spawn's message block carries no basis flag
/// (<c>unk49 &amp; 8</c>). Set on the emitter only when the anchor carries no holder at
/// <c>+0x34</c>, so the no-holder path of <c>gBuildNodePlacement</c> applies.
/// </summary>
public readonly record struct PeriodicPlacementAnchor(int[] Basis, int X, int Y, int Z);

/// <summary>
/// Port of the kind-<c>0x5E</c> periodic particle emitter:
/// <list type="bullet">
/// <item><c>gAllocPeriodicParticleEmitter</c> (<c>func_800447F0</c>): <c>0xAC</c>-byte tag-1 alloc, <c>func_80043430</c> setup, single free on setup failure, <c>update = D_80044610</c>, <c>period = basePeriod</c> doubled when <c>flags8D &amp; 0x30</c>, <c>phase = 0</c>.</item>
/// <item><c>gSetupParticleEmitter</c> (<c>func_80043430</c>): motion init (<c>func_8003C14C</c>), count clamping/detail halving, <c>0x1C</c> node pool and optional secondary template pool, color deltas (<c>func_80043250</c>), emission vector (<c>func_800188D0</c>).</item>
/// <item><c>gHandlePeriodicEffect</c> (<c>func_80044610</c>): pool guard (<c>func_8003C7B8</c>), burst emission (<c>func_80042AF4</c>), teardown (<c>func_800427E8</c>), event messages (<c>func_8003C980</c>).</item>
/// <item>Per-frame lifecycle and particle chain ticks (<c>func_8003F2AC</c> / <c>func_8003CAE4</c> / <c>func_800441DC</c> / <c>func_800437E8</c> / <c>func_80043CA8</c>).</item>
/// </list>
/// </summary>
public sealed class PeriodicParticleEmitter
{
    public const byte KindByte = 0x5E;
    public const int ObjectByteSize = 0xAC;
    public const int NodeByteSize = 0x1C;
    public const int PoolTag = 1;
    public const short MaxParticleCount = 0x2BC;
    public const string UpdateHandlerName = "D_80044610";

    // Header / lifecycle fields (+0x00..+0x30)
    public short Unk04 { get; set; }
    public byte Unk06 { get; set; }
    public sbyte Unk07 { get; set; }
    /// <summary>+0x08 (<c>u16 period</c>): <see cref="BasePeriod"/>, doubled when <c>(Flags8D &amp; 0x30) != 0</c>.</summary>
    public ushort Period { get; set; }
    /// <summary>+0x0A (<c>s16 phase</c>): cleared to 0 by <c>func_800447F0</c>.</summary>
    public short Phase { get; set; }
    public short Unk0C { get; set; }
    public sbyte Unk0E { get; set; }
    public byte Flags0F { get; set; }
    public byte Flags10 { get; set; }
    public byte SoundId11 { get; set; }
    public ushort Unk12 { get; set; }
    /// <summary>+0x14 (<c>s16</c>): periodic interval countdown in ticks (<c>(unk2A * 75) &gt;&gt; 10</c>).</summary>
    public short IntervalTicks { get; set; }
    public short Unk16 { get; set; }
    public ushort Unk18 { get; set; }
    public ushort Flags1A { get; set; }
    public string? UpdateHandler { get; set; }
    public int PosX { get; set; }
    public int PosY { get; set; }
    public int PosZ { get; set; }

    // 12-word matrix at +0x34..+0x60
    public int[] Matrix { get; } = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000, 0, 0, 0 };

    /// <summary>
    /// The transform block <c>gGetObjectTransform</c> (<c>func_8003D9C4</c>) returns while the
    /// object has an owner node at <c>+0x1C</c>: the owner's block at <c>+0x04</c>, i.e. the
    /// nine-word 3x3 basis in 16.16 followed by the s32 position at words 9..11
    /// (<c>gGetObjectTransform.c:54-63</c>; the anchor node's <c>+0x34</c> shadow block of
    /// <c>gCreateModelNode.c:175-181</c> and <c>:215-216</c>). The point-tile pass draws with this
    /// block when <see cref="Flags1A"/> bit <c>0x100</c> is set and with the object's own block
    /// <see cref="Matrix"/> otherwise (<c>gDrawObjectPointTiles.c:57-106</c>).
    /// </summary>
    public int[] OwnerBlock { get; } = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000, 0, 0, 0 };

    // Emitter fields (+0x64..+0xA8)
    public PeriodicParticleNode? FreeHead { get; internal set; }
    public PeriodicParticleNode? ActiveHead { get; internal set; }
    public PeriodicParticleNode[]? PrimaryPool { get; internal set; }
    public PeriodicParticleNode[]? SecondaryBuffer { get; internal set; }
    public short Unk70 { get; set; }
    public short Unk72 { get; set; }
    public short Unk74 { get; set; }
    public short Unk76 { get; set; }
    public short Unk78 { get; set; }
    public short Unk7A { get; set; }
    public ushort Unk7C { get; set; }
    public ushort Unk7E { get; set; }
    public ushort Unk80 { get; set; }
    public ushort Unk82 { get; set; }
    public short Unk84 { get; set; }
    public short Unk86 { get; set; }
    /// <summary>+0x88 (<c>s16</c>): clamped burst particle count (<c>src-&gt;unk34</c>).</summary>
    public short BurstCount { get; set; }
    /// <summary>+0x8A (<c>u16 basePeriod</c>): clamped pool capacity (<c>src-&gt;unk36</c>).</summary>
    public ushort BasePeriod { get; set; }
    public byte Flags8C { get; set; }
    public byte Flags8D { get; set; }
    public sbyte Unk8E { get; set; }
    public byte Rgb0R { get; set; }
    public byte Rgb0G { get; set; }
    public byte Rgb0B { get; set; }
    public byte Rgb1R { get; set; }
    public byte Rgb1G { get; set; }
    public byte Rgb1B { get; set; }
    public short Unk96 { get; set; }
    public short Unk98 { get; set; }
    public short Unk9A { get; set; }
    public ushort Unk9C { get; set; }
    public ushort Unk9E { get; set; }
    public short UnkA0 { get; set; }
    public byte UnkA2 { get; set; }
    public byte UnkA3 { get; set; }
    /// <summary>+0xA4 (<c>u16</c>): active particle count on this emitter.</summary>
    public ushort ActiveCount { get; set; }
    public short UnkA6 { get; set; }

    // Port metadata / scene linkage
    public PeriodicEmitterDefinition? Definition { get; private set; }
    public int Row { get; set; }
    public byte Column { get; set; }
    public Func<uint> Random { get; set; } = () => 0u;
    public bool HasOwner { get; set; }
    /// <summary>
    /// The spawn's anchor node when it carries no holder at <c>+0x34</c>: the placement words of
    /// <see cref="Matrix"/> are then the resolved <c>gBuildNodePlacement</c> block
    /// (<c>gSpawnObjectFromTable.c:368-381</c>) and <see cref="OnMessage"/> re-runs the placement on
    /// message 1 (<c>gHandlePeriodicEffect.c:84</c>) and writes the object position
    /// <c>+0x28..+0x30</c> from the anchor on message 0 (<c>gHandlePeriodicEffect.c:72-79</c>), keeping
    /// the two retail position words distinct. Null on the holder path, whose position resolves
    /// through <c>gResolveModelEffectPoint</c> (<c>gResolveModelEffectPoint.c:65-95</c>) and is not
    /// ported - there <see cref="Matrix"/> keeps the port's standing owner-synced approximation.
    /// </summary>
    public PeriodicPlacementAnchor? PlacementAnchor { get; set; }
    public bool OwnerRetired { get; private set; }
    public int TotalParticlesSpawned { get; private set; }
    public int BurstCountTriggered { get; private set; }
    public bool IsRetired => (Flags0F & 1) != 0;
    public bool IsFreed { get; private set; }

    /// <summary>Emitter world origin used for rendering and terrain checks.</summary>
    public (int X, int Y, int Z) WorldPosition
    {
        get => (PosX, PosY, PosZ);
        set
        {
            PosX = value.X;
            PosY = value.Y;
            PosZ = value.Z;
        }
    }

    /// <summary>Snapshot list of currently active particle nodes in active-list order.</summary>
    public IEnumerable<PeriodicParticleNode> ActiveParticles
    {
        get
        {
            for (var n = ActiveHead; n is not null; n = n.Next)
                yield return n;
        }
    }

    private IPeriodicEmitterMemory _memory = DefaultPeriodicEmitterMemory.Instance;

    /// <summary>
    /// Port of <c>func_800447F0</c> (<c>gAllocPeriodicParticleEmitter</c>):
    /// allocates <c>0xAC</c> bytes in tag 1, runs <see cref="Setup"/> (<c>func_80043430</c>), frees the
    /// block once and returns null on setup failure, or installs <see cref="UpdateHandlerName"/>,
    /// <see cref="Period"/> (doubled when <c>Flags8D &amp; 0x30</c>), and clears <see cref="Phase"/> to 0.
    /// </summary>
    public static PeriodicParticleEmitter? Allocate(
        PeriodicEmitterDefinition definition,
        IPeriodicEmitterMemory? memory = null,
        PeriodicParticlePoolState? poolState = null,
        Func<PeriodicParticleEmitter, PeriodicEmitterDefinition, bool>? setupOverride = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        memory ??= DefaultPeriodicEmitterMemory.Instance;
        if (memory.Alloc(ObjectByteSize, PoolTag) is not PeriodicParticleEmitter emitter)
            return null;

        emitter._memory = memory;
        bool ok = setupOverride is not null
            ? setupOverride(emitter, definition)
            : Setup(emitter, definition, memory);
        if (!ok)
        {
            memory.Free(emitter);
            return null;
        }

        emitter.UpdateHandler = UpdateHandlerName;
        emitter.Period = emitter.BasePeriod;
        if ((emitter.Flags8D & 0x30) != 0)
            emitter.Period = unchecked((ushort)(emitter.Period << 1));
        emitter.Phase = 0;
        _ = poolState;
        return emitter;
    }

    /// <summary>
    /// Port of <c>func_80043430</c> (<c>gSetupParticleEmitter</c>):
    /// runs <c>func_8003C14C</c>, clamps <c>unk36</c>/<c>unk34</c> (mutating <paramref name="src"/>),
    /// computes the emission vector (<c>func_800188D0</c>), allocates and links the <c>0x1C</c>-byte
    /// primary pool, computes color deltas (<c>func_80043250</c>), and allocates the optional
    /// secondary buffer when <c>BurstCount &lt; BasePeriod</c>.
    /// </summary>
    public static bool Setup(
        PeriodicParticleEmitter p,
        PeriodicEmitterDefinition src,
        IPeriodicEmitterMemory? memory = null)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(src);
        memory ??= DefaultPeriodicEmitterMemory.Instance;
        p._memory = memory;
        p.Definition = src;

        // func_8003C14C (gInitSpawnMotionState.c:91-130)
        p.InitSpawnMotionState(src);

        // Count clamping & low-detail halving (gSetupParticleEmitter.c:123-142)
        const short limit = MaxParticleCount;
        if (src.Unk36 == -1)
            src.Unk36 = src.Unk34;
        if (src.Unk36 > limit)
            src.Unk36 = limit;
        if (src.Unk36 <= 0)
            return false;
        if (src.Unk36 < src.Unk34)
            src.Unk34 = src.Unk36;
        if (memory.IsLowDetail() == 1 && src.Unk34 >= 0xB)
        {
            src.Unk34 = (short)(src.Unk34 >> 1);
            src.Unk36 = (short)(src.Unk36 >> 1);
        }

        // Field population (gSetupParticleEmitter.c:144-184)
        p.BasePeriod = unchecked((ushort)src.Unk36);
        p.BurstCount = src.Unk34;
        p.PrimaryPool = null;
        p.FreeHead = null;
        p.ActiveHead = null;
        p.Unk7C = src.Unk44;
        p.Unk72 = src.Unk3C;
        p.Rgb0R = src.Unk51;
        p.Rgb0G = src.Unk52;
        p.Rgb0B = src.Unk53;
        p.Rgb1R = src.Unk54;
        p.Rgb1G = src.Unk55;
        p.Rgb1B = src.Unk56;
        p.Unk80 = src.Unk38;
        p.Unk82 = src.Unk3A;
        p.Unk7E = src.Unk46;
        p.Unk9C = src.Unk48;
        p.Unk9E = src.Unk4A;
        p.Unk84 = unchecked((short)src.Unk4C);
        p.Unk86 = unchecked((short)src.Unk4E);
        p.UnkA2 = (byte)(src.Unk5E & 0xF);
        p.UnkA3 = (byte)(src.Unk5F & 0xF);

        p.UnkA6 = src.Unk58 < 0 ? unchecked((short)(-src.Unk58)) : src.Unk58;

        int v8e = unchecked((sbyte)src.Unk50) >> 1;
        if (v8e >= 8) v8e = 7;
        else if (v8e < -7) v8e = -7;
        else if (v8e == 0) v8e = 1;
        p.Unk8E = (sbyte)v8e;

        p.Flags8C = src.Unk5A;
        p.Flags8D = src.Unk5B;
        p.UnkA0 = src.Unk5C;

        // gBuildRotationMatrix(src->unk3E, -src->unk40, 0, matrix) (gSetupParticleEmitter.c:185-188)
        int[] rot = new int[9];
        MechWalker.RotationMatrix(src.Unk3E, -src.Unk40, 0, rot);
        p.Unk76 = unchecked((short)(((rot[6] >> 4) * src.Unk42) >> 12));
        p.Unk78 = unchecked((short)(((rot[7] >> 4) * src.Unk42) >> 12));
        p.Unk7A = unchecked((short)(((rot[8] >> 4) * src.Unk42) >> 12));

        // Primary 0x1C-stride pool allocation (gSetupParticleEmitter.c:190-200)
        int primaryCount = p.BasePeriod;
        if (memory.Alloc(primaryCount * NodeByteSize, PoolTag) is not PeriodicParticleNode[] primary || primary.Length < primaryCount)
        {
            p.PrimaryPool = null;
            return false;
        }
        for (int i = 0; i < primaryCount - 1; i++)
            primary[i].Next = primary[i + 1];
        primary[primaryCount - 1].Next = null;

        p.PrimaryPool = primary;
        p.FreeHead = primary[0];
        p.ActiveHead = null;
        p.ActiveCount = 0;
        p.Unk74 = 0;
        p.Unk70 = 0;
        p.Unk72 = unchecked((short)((-p.Unk72 << 12) / 100));

        // func_80043250 (gComputeEmitterColorRates.c:45-85)
        p.ComputeColorRates();

        // Secondary template pool when unk88 < unk8A (gSetupParticleEmitter.c:208-212)
        if (p.BurstCount < (short)p.BasePeriod && p.BurstCount > 0)
        {
            p.SecondaryBuffer = memory.Alloc(p.BurstCount * NodeByteSize, PoolTag) as PeriodicParticleNode[];
        }
        else
        {
            p.SecondaryBuffer = null;
        }
        return true;
    }

    private void InitSpawnMotionState(PeriodicEmitterDefinition src)
    {
        Unk06 = src.ChildType;
        SoundId11 = src.SoundId;

        Matrix[0] = 0x10000; Matrix[1] = 0; Matrix[2] = 0;
        Matrix[3] = 0; Matrix[4] = 0x10000; Matrix[5] = 0;
        Matrix[6] = 0; Matrix[7] = 0; Matrix[8] = 0x10000;
        Matrix[9] = 0; Matrix[10] = 0; Matrix[11] = 0;
        PosX = 0; PosY = 0; PosZ = 0;

        Unk16 = unchecked((short)((src.Unk20 * 75) >> 14));
        Unk04 = unchecked((short)((src.Unk24 * 75) >> 14));
        Unk07 = src.Unk28;
        Flags1A = src.Flags32;
        Unk18 = src.Unk2C;
        Unk0E = src.Unk1E;
        Flags0F = 0;
        Flags10 = 0;

        if (Unk06 != 0 && Unk04 < 0)
            Unk04 = 0;

        IntervalTicks = unchecked((short)(((uint)src.Unk2A * 75u) >> 10));
    }

    /// <summary>Port of <c>func_80043250</c> (<c>gComputeEmitterColorRates.c:45-85</c>).</summary>
    public void ComputeColorRates()
    {
        if ((Flags8C & 0x01) != 0)
        {
            if (UnkA6 < 0x10)
            {
                Unk96 = 0;
                Unk98 = 0;
                Unk9A = 0;
            }
            else
            {
                short v = unchecked((short)(((Rgb0R + Rgb0G + Rgb0B) << 12) / UnkA6));
                Unk96 = v;
                Unk98 = v;
                Unk9A = v;
            }
        }
        else
        {
            if (UnkA6 < 0x10)
            {
                Unk96 = 0;
                Unk98 = 0;
                Unk9A = 0;
            }
            else
            {
                Unk96 = unchecked((short)(((Rgb1R - Rgb0R) << 12) / UnkA6));
                Unk98 = unchecked((short)(((Rgb1G - Rgb0G) << 12) / UnkA6));
                Unk9A = unchecked((short)(((Rgb1B - Rgb0B) << 12) / UnkA6));
            }
        }

        if (Unk96 < 0)
        {
            (Rgb1R, Rgb0R) = (Rgb0R, Rgb1R);
        }
        if (Unk98 < 0)
        {
            (Rgb1G, Rgb0G) = (Rgb0G, Rgb1G);
        }
        if (Unk9A < 0)
        {
            (Rgb1B, Rgb0B) = (Rgb0B, Rgb1B);
        }
    }

    /// <summary>
    /// Updates the emitter's world origin when following an owner (e.g. a live projectile). The
    /// owner's position at <c>+0x28..+0x30</c> is the position of its transform block as well, so
    /// the block translation of <see cref="Matrix"/> and <see cref="OwnerBlock"/> follow it.
    /// </summary>
    public void UpdateOwnerPosition(int x, int y, int z)
    {
        PosX = x;
        PosY = y;
        PosZ = z;
        Matrix[9] = x;
        Matrix[10] = y;
        Matrix[11] = z;
        OwnerBlock[9] = x;
        OwnerBlock[10] = y;
        OwnerBlock[11] = z;
    }

    /// <summary>
    /// Writes the owner's transform block (<paramref name="basis"/> is its 3x3 in 16.16, followed
    /// by the owner position) so the point-tile pass can cull and rotate by it
    /// (<c>gDrawObjectPointTiles.c:57-106</c>). The C reads the block through the owner chain on
    /// every draw, so the wiring keeps it current. For a weapon-fire spawn that block is the arm
    /// instance of a muzzle spawn or the shot's flight basis: the anchor node of
    /// <c>gCreateModelNode</c> points its <c>+0x34</c> shadow block at the owner's <c>+0x28</c>
    /// (<c>gCreateModelNode.c:175-181</c>), and <c>gGetObjectTransform</c> then returns that block
    /// plus four (<c>gGetObjectTransform.c:54-60</c>).
    /// </summary>
    public void UpdateOwnerBlock(int[] basis, int x, int y, int z)
    {
        ArgumentNullException.ThrowIfNull(basis);
        if (basis.Length < 9) throw new ArgumentException("A transform block basis has nine words.", nameof(basis));
        Array.Copy(basis, OwnerBlock, 9);
        OwnerBlock[9] = x;
        OwnerBlock[10] = y;
        OwnerBlock[11] = z;
    }

    /// <summary>
    /// Port of <c>func_8003CA80</c> (<c>gRetireSpawnSlot</c>) + <c>gStepSpawnNodeTimers.c:131-141</c>
    /// when the owning object retires: sends message 7, stops periodic bursts (<c>Unk07 = -1</c>,
    /// <c>IntervalTicks = 0</c>), and immediately sets <c>Flags0F |= 1</c> when <c>Flags1A &amp; 0x1000</c>
    /// is set (otherwise lets live particles drain and retire naturally).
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
    /// Re-runs the no-holder placement of <c>gBuildNodePlacement</c> (<c>func_8003DB70</c>) into
    /// <see cref="Matrix"/> (<c>obj-&gt;unk34</c>), as the spawn does at
    /// <c>gSpawnObjectFromTable.c:368-381</c> and message 1 at <c>gHandlePeriodicEffect.c:84</c>.
    /// The message-1 call passes <c>x = 0</c>, so the <c>flags &amp; 8</c> template copy never applies
    /// here. The width (<c>obj-&gt;unk12</c>) and slot (<c>obj-&gt;unk0E</c>) words the C writes
    /// alongside are not wired: no port consumer reads them.
    /// </summary>
    private void ResolveNodePlacement(PeriodicPlacementAnchor anchor)
    {
        if (Definition is not { } def) return;
        int[] block = SpawnTableFactory.BuildNodePlacementBlock(def, anchor.Basis,
            (anchor.X, anchor.Y, anchor.Z), Random);
        Array.Copy(block, Matrix, 12);
    }

    /// <summary>
    /// Port of <c>func_80044610</c> (<c>gHandlePeriodicEffect</c>):
    /// runs <c>func_8003C7B8</c> (<c>gGuardEffectPoolMessage</c>) first, then handles messages
    /// 0 (initial burst), 1 (periodic burst), 7 (retire-slot no-op), 10 (free), and default
    /// (<c>func_8003C980</c>).
    /// </summary>
    public int OnMessage(int message, PeriodicParticlePoolState? poolState = null)
    {
        poolState ??= new PeriodicParticlePoolState();
        if (GuardEffectPoolMessage(message, poolState) != 0)
            return 0;

        switch (message)
        {
            case 0:
                // gHandlePeriodicEffect.c:72-79: message 0 copies the parent node position into
                // obj->pos (+0x28..+0x30) before the initial burst; with no holder the parent is the
                // anchor node itself (the child arm needs the holder, which is not ported).
                if (PlacementAnchor is { } anchor0)
                {
                    PosX = anchor0.X;
                    PosY = anchor0.Y;
                    PosZ = anchor0.Z;
                }
                SpawnParticles(SecondaryBuffer, flag: 1, poolState);
                Unk0C = 0;
                Unk16 = 0;
                BurstCountTriggered++;
                return 1;
            case 1:
                // gHandlePeriodicEffect.c:84: message 1 re-runs gBuildNodePlacement into obj->unk34
                // (mat34) before the periodic burst. Only the no-holder path is ported.
                if (PlacementAnchor is { } anchor1)
                    ResolveNodePlacement(anchor1);
                SpawnParticles(SecondaryBuffer, flag: 0, poolState);
                BurstCountTriggered++;
                return 1;
            case 7:
                return 0;
            case 10:
                FreeEmitter(poolState);
                return 0;
            default:
                return HandleObjectEventMessages(message);
        }
    }

    /// <summary>Port of <c>func_8003C7B8</c> (<c>gGuardEffectPoolMessage.c:36-64</c>).</summary>
    private int GuardEffectPoolMessage(int message, PeriodicParticlePoolState poolState)
    {
        switch (message)
        {
            case 0:
                // gGuardEffectPoolMessage.c:44-45 compares the u32 `free - 50` result with the
                // sign-extended s16 request counts as unsigned (`lh` + `sltu` at 0x8003C820 and
                // 0x8003C88C), so a wrapped negative headroom compares huge and admits.
                if ((uint)(poolState.PrimPoolFreeSlots - PeriodicParticlePoolState.GuardMargin) < (uint)(int)Phase)
                    return 1;
                if ((uint)(poolState.PacketPoolFreeSlots - PeriodicParticlePoolState.GuardMargin) < (uint)(int)(short)Period)
                    return 1;
                if (Definition is { } def)
                {
                    Unk16 = unchecked((short)((def.Unk20 * 75) >> 14));
                    Unk04 = unchecked((short)((def.Unk24 * 75) >> 14));
                    Unk0C = Unk16;
                    Flags0F = 0;
                    IntervalTicks = unchecked((short)(((uint)def.Unk2A * 75u) >> 10));
                }
                return 0;
            case 1:
                Flags0F &= 0x0B;
                return 0;
            case 10:
                return 0;
            default:
                return 0;
        }
    }

    /// <summary>Port of <c>func_8003C980</c> (<c>gHandleObjectEventMessages.c:69-117</c>).</summary>
    private int HandleObjectEventMessages(int message)
    {
        switch (message)
        {
            case 7:
                if ((Flags10 & 4) != 0)
                    Flags0F |= 1;
                return 1;
            case 8:
                Flags0F |= 1;
                return 0;
            default:
                return 0;
        }
    }

    /// <summary>Port of <c>func_800427E8</c> (<c>gFreeEmitterObject.c:33-41</c>).</summary>
    public void FreeEmitter(PeriodicParticlePoolState? poolState = null)
    {
        if (IsFreed) return;
        IsFreed = true;
        if (poolState is not null)
            poolState.RemainingCounter = Math.Max(0, poolState.RemainingCounter - ActiveCount);
        ActiveHead = null;
        FreeHead = null;
        ActiveCount = 0;
        if (SecondaryBuffer is not null)
        {
            _memory.Free(SecondaryBuffer);
            SecondaryBuffer = null;
        }
        if (PrimaryPool is not null)
        {
            _memory.Free(PrimaryPool);
            PrimaryPool = null;
        }
        _memory.Free(this);
    }

    private PeriodicParticleNode? PopFreeNode()
    {
        var node = FreeHead;
        if (node is not null)
        {
            FreeHead = node.Next;
            node.Next = null;
        }
        return node;
    }

    private void PushActiveNode(PeriodicParticleNode node)
    {
        node.Next = ActiveHead;
        ActiveHead = node;
        ActiveCount++;
    }

    private void RecycleActiveNode(PeriodicParticleNode? prev, PeriodicParticleNode node)
    {
        if (prev is not null)
            prev.Next = node.Next;
        else
            ActiveHead = node.Next;
        node.Next = FreeHead;
        FreeHead = node;
        if (ActiveCount > 0) ActiveCount--;
    }

    /// <summary>
    /// Port of <c>func_80042AF4</c> (<c>gSpawnEmitterParticles.c:105-256</c>, verified against
    /// <c>asm/us/main.s:59519-60022</c>).
    /// </summary>
    internal void SpawnParticles(PeriodicParticleNode[]? src, byte flag, PeriodicParticlePoolState poolState)
    {
        bool fl = flag != 0 && src is not null;
        int baseLife = (((Definition?.Unk20 ?? 0) * 300) >> 16) & 0x1FFF;
        int v58 = Unk86;
        int v54 = Unk84;
        if (Unk80 == unchecked((ushort)-1))
            Unk80 = Unk82;
        short sc = unchecked((short)(Unk82 - Unk80));

        int[] buf = new int[9];
        for (int i = 0; i < BurstCount; i++)
        {
            PeriodicParticleNode n;
            if (src is not null && i < src.Length)
            {
                n = src[i];
                if (!fl)
                {
                    var popped = PopFreeNode();
                    if (popped is null) return;
                    popped.CopyFrom(n);
                    n = popped;
                    goto AfterSetup;
                }
            }
            else
            {
                var popped = PopFreeNode();
                if (popped is null) return;
                n = popped;
            }

            // Random angle/pitch/speed (gSpawnEmitterParticles.c:156-168)
            uint r1 = Random() & 0xFFFFu;
            int s3 = (int)((r1 * 4096u) >> 16);
            uint r2 = Random() & 0xFFFFu;
            int s0 = v54 + (int)((r2 * (uint)(v58 - v54)) >> 16);
            int s4;
            if (sc != 0)
                s4 = Unk80 + (int)((uint)((int)(Random() & 0xFFFu) * sc) >> 12);
            else
                s4 = Unk82;

            MechWalker.RotationMatrix(s3, s0, 0, buf);
            int b3 = buf[3], b4 = buf[4], b5 = buf[5];
            if (UnkA0 == 0)
            {
                n.X4 = 0;
                n.Y6 = 0;
                n.Z8 = 0;
            }
            else if (UnkA0 < 0)
            {
                int t = (((-UnkA0) * (int)(Random() & 0xFFFu)) << 4) >> 16;
                n.X4 = unchecked((short)(((b3 >> 4) * t) >> 12));
                n.Y6 = unchecked((short)(((b4 >> 4) * t) >> 12));
                n.Z8 = unchecked((short)(((b5 >> 4) * t) >> 12));
            }
            else
            {
                n.X4 = unchecked((short)(((b3 >> 4) * UnkA0) >> 12));
                n.Y6 = unchecked((short)(((b4 >> 4) * UnkA0) >> 12));
                n.Z8 = unchecked((short)(((b5 >> 4) * UnkA0) >> 12));
            }

            n.XC = unchecked((short)(((b3 >> 4) * (short)s4) >> 12));
            n.YE = unchecked((short)(((b4 >> 4) * (short)s4) >> 12));
            n.Z10 = unchecked((short)(((b5 >> 4) * (short)s4) >> 12));

            short s7e = unchecked((short)Unk7E);
            if (s7e < 0)
                n.WA = unchecked((ushort)(((uint)(-s7e) * (Random() & 0xFFFu)) >> 12));
            else
                n.WA = Unk7E;

            short wa = unchecked((short)n.WA);
            if (wa != 0)
            {
                short inv = unchecked((short)(0x1000000u / (uint)wa));
                n.W12 = unchecked((short)((inv * unchecked((short)Unk7C)) >> 12));
            }
            else
            {
                n.W12 = 0;
            }

        AfterSetup:
            if (src is not null && fl)
            {
                var n2 = PopFreeNode();
                if (n2 is null) return;
                n2.CopyFrom(n);
                n = n2;
            }

            if (poolState.RemainingCounter >= PeriodicParticlePoolState.MaxGlobalParticles)
                return;
            poolState.RemainingCounter++;

            n.R = Unk96 < 0 ? Rgb1R : Rgb0R;
            n.G = Unk98 < 0 ? Rgb1G : Rgb0G;
            n.B = Unk9A < 0 ? Rgb1B : Rgb0B;

            int sh0 = 0x20 - UnkA2;
            int sh1 = 0x20 - UnkA3;
            if (sh0 < 0x20)
            {
                n.XC = unchecked((short)(n.XC + (unchecked((int)Random()) >> sh0)));
                n.YE = unchecked((short)(n.YE + (unchecked((int)Random()) >> sh0)));
                n.Z10 = unchecked((short)(n.Z10 + (unchecked((int)Random()) >> sh0)));
            }
            if (sh1 < 0x20)
            {
                n.X4 = unchecked((short)(n.X4 + (unchecked((int)Random()) >> sh1)));
                n.Y6 = unchecked((short)(n.Y6 + (unchecked((int)Random()) >> sh1)));
                n.Z8 = unchecked((short)(n.Z8 + (unchecked((int)Random()) >> sh1)));
            }

            RotateShortTriple(Matrix, n);
            // gSpawnEmitterParticles.c:234-246: both branches rotate the node triples by the object's
            // own block (self->mat34 - the resolver hands arg5 back unchanged whenever flags1A & 0x100
            // is clear, gResolveNodeTransform.c:100). The flagged branch (:234-239) adds the block
            // position itself; the unflagged branch (:240-246) adds the block position minus the
            // object position +0x28..+0x30. The flagged arm is evaluated only when the block holds
            // placement words (PlacementAnchor set); an owner-synced block keeps
            // Matrix[9..11] == PosX/Y/Z, where the delta form is the port's standing approximation.
            if ((Flags1A & 0x100) != 0 && PlacementAnchor is not null)
            {
                n.X4 = unchecked((short)(n.X4 + (Matrix[9] >> 4)));
                n.Y6 = unchecked((short)(n.Y6 + (Matrix[10] >> 4)));
                n.Z8 = unchecked((short)(n.Z8 + (Matrix[11] >> 4)));
            }
            else
            {
                n.X4 = unchecked((short)(n.X4 + ((Matrix[9] - PosX) >> 4)));
                n.Y6 = unchecked((short)(n.Y6 + ((Matrix[10] - PosY) >> 4)));
                n.Z8 = unchecked((short)(n.Z8 + ((Matrix[11] - PosZ) >> 4)));
            }

            n.B14 = 0;
            int tier = Unk8E < 0
                ? (int)((Random() % (uint)(-Unk8E)) + 1)
                : Unk8E;
            n.W18 = unchecked((ushort)((baseLife & 0x1FFF) | ((tier & 7) << 13)));
            PushActiveNode(n);
            TotalParticlesSpawned++;
        }
    }

    /// <summary>Port of <c>func_8001B148</c> (<c>gRotateS16PointArray.c:50-92</c>) for velocity and offset.</summary>
    private static void RotateShortTriple(int[] m, PeriodicParticleNode n)
    {
        int m0 = m[0] >> 4, m1 = m[1] >> 4, m2 = m[2] >> 4;
        int m3 = m[3] >> 4, m4 = m[4] >> 4, m5 = m[5] >> 4;
        int m6 = m[6] >> 4, m7 = m[7] >> 4, m8 = m[8] >> 4;

        int vx = n.XC, vy = n.YE, vz = n.Z10;
        n.XC = unchecked((short)((vx * m0 + vy * m3 + vz * m6) >> 12));
        n.YE = unchecked((short)((vx * m1 + vy * m4 + vz * m7) >> 12));
        n.Z10 = unchecked((short)((vx * m2 + vy * m5 + vz * m8) >> 12));

        int px = n.X4, py = n.Y6, pz = n.Z8;
        n.X4 = unchecked((short)((px * m0 + py * m3 + pz * m6) >> 12));
        n.Y6 = unchecked((short)((px * m1 + py * m4 + pz * m7) >> 12));
        n.Z8 = unchecked((short)((px * m2 + py * m5 + pz * m8) >> 12));
    }

    /// <summary>
    /// Advances one frame of the retail lifecycle (<c>gUpdateSpawnNodeLifecycle</c> <c>func_8003F2AC</c> +
    /// <c>gStepSpawnNodeTimers</c> <c>func_8003CAE4</c>) and particle chain (<c>gTickChainEffectList</c>
    /// <c>func_800441DC</c> -&gt; <c>func_800437E8</c> / <c>func_80043CA8</c>).
    /// Returns false when retired and freed via message 10 (<c>gFreeEmitterObject</c>).
    /// </summary>
    public bool AdvanceFrame(
        int dt,
        PeriodicParticlePoolState poolState,
        Func<int, int, int, int>? groundHeight = null)
    {
        ArgumentNullException.ThrowIfNull(poolState);
        if (dt < 0) return !IsRetired;

        if (UpdateSpawnNodeLifecycle(dt, poolState) != 0)
        {
            OnMessage(10, poolState);
            return false;
        }

        if ((Flags0F & 8) == 0)
            TickChain(dt, poolState, groundHeight);

        return true;
    }

    /// <summary>Port of <c>func_8003F2AC</c> (<c>gUpdateSpawnNodeLifecycle</c>) + <c>func_8003CAE4</c> (<c>gStepSpawnNodeTimers</c>).</summary>
    internal int UpdateSpawnNodeLifecycle(int dt, PeriodicParticlePoolState poolState)
    {
        if ((Flags0F & 1) == 0)
        {
            if ((Flags0F & 8) != 0 && (Unk07 == -1 || Unk04 <= 0))
                Flags0F |= 1;

            StepSpawnNodeTimers(dt, poolState);
        }

        if ((Flags0F & 1) != 0 && (Unk07 >= 0 || Unk04 > 0))
            Flags0F = (byte)((Flags0F & ~1) | 8);

        return Flags0F & 1;
    }

    private void StepSpawnNodeTimers(int dt, PeriodicParticlePoolState poolState)
    {
        if ((Flags1A & 0x800) == 0 && (Flags0F & 2) == 0 && Unk04 >= 0)
        {
            Unk04 = unchecked((short)(Unk04 - dt));
            if (Unk04 <= 0)
                Flags0F |= 2;
        }

        if ((Flags0F & 4) != 0)
        {
            OnMessage(1, poolState);
            Flags0F &= unchecked((byte)~4);
        }

        if (IntervalTicks > 0)
        {
            IntervalTicks = unchecked((short)(IntervalTicks - dt));
            if (IntervalTicks <= 0)
            {
                IntervalTicks = Definition is not null
                    ? unchecked((short)(((uint)Definition.Unk2A * 75u) >> 10))
                    : (short)0;

                if (Unk07 > 0)
                {
                    Unk07--;
                    if (Unk07 == 0)
                    {
                        Unk07 = -1;
                        if ((Flags1A & 0x800) != 0)
                        {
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
    }

    /// <summary>
    /// Port of <c>func_800441DC</c> (<c>gTickChainEffectList</c>): selects <c>func_80043CA8</c>
    /// when <c>Flags8D &amp; 1</c>, else <c>func_800437E8</c>.
    /// </summary>
    internal void TickChain(
        int dt,
        PeriodicParticlePoolState poolState,
        Func<int, int, int, int>? groundHeight = null)
    {
        var cur = ActiveHead;
        if (cur is null && Unk07 == -1)
        {
            Flags0F |= 1;
            return;
        }

        int scale = (dt << 12) / 300;
        int s4 = ((Unk96 * dt) << 2) / 300;
        int v98 = 0, v9A = 0;
        if ((Flags8C & 1) == 0)
        {
            v98 = ((Unk98 * dt) << 2) / 300;
            v9A = ((Unk9A * dt) << 2) / 300;
        }

        bool damped = (Flags8D & 1) != 0;
        uint frame = poolState.FrameCounter;
        int unk72 = Unk72;
        PeriodicParticleNode? prev = null;
        int i = 0;

        while (cur is not null)
        {
            var next = cur.Next;
            int rot = cur.W12;
            int dx = (Unk76 - cur.XC) * rot;
            int dy = (Unk78 - cur.YE) * rot;
            int dz = (Unk7A - cur.Z10) * rot;

            if (damped)
            {
                short pos0 = unchecked((short)((cur.X4 * unk72) >> 12));
                short pos1 = unchecked((short)((cur.Y6 * unk72) >> 12));
                short pos2 = unchecked((short)((cur.Z8 * unk72) >> 12));
                int vx = (unchecked((dx << 4) >> 16) + pos0) * scale >> 12;
                int vy = (unchecked((dy << 4) >> 16) + pos1) * scale >> 12;
                int vz = (unchecked((dz << 4) >> 16) + pos2) * scale >> 12;
                cur.XC = unchecked((short)(cur.XC + vx));
                cur.YE = unchecked((short)(cur.YE + vy));
                cur.Z10 = unchecked((short)(cur.Z10 + vz));
                cur.X4 = unchecked((short)(cur.X4 + ((cur.XC * scale) >> 12)));
                cur.Y6 = unchecked((short)(cur.Y6 + ((cur.YE * scale) >> 12)));
                cur.Z8 = unchecked((short)(cur.Z8 + ((cur.Z10 * scale) >> 12)));
            }
            else
            {
                int p = unchecked((dx << 4) >> 16) * scale;
                int q = (unchecked((dy << 4) >> 16) + unk72) * scale;
                int r = unchecked((dz << 4) >> 16) * scale;
                cur.XC = unchecked((short)(cur.XC + (p >> 12)));
                cur.X4 = unchecked((short)(cur.X4 + ((cur.XC * scale) >> 12)));
                cur.YE = unchecked((short)(cur.YE + (q >> 12)));
                cur.Y6 = unchecked((short)(cur.Y6 + ((cur.YE * scale) >> 12)));
                cur.Z10 = unchecked((short)(cur.Z10 + (r >> 12)));
                cur.Z8 = unchecked((short)(cur.Z8 + ((cur.Z10 * scale) >> 12)));
            }

            if (((frame ^ (uint)i) & 3) == 0)
            {
                if ((Flags8C & 1) != 0)
                {
                    DrainParticleColor(cur, (cur.B14 & 1) != 0 ? 0 : s4);
                }
                else if ((Flags8C & 2) != 0)
                {
                    StepParticleColor(cur,
                        (cur.B14 & 8) != 0 ? -s4 : s4,
                        (cur.B14 & 0x10) != 0 ? -v98 : v98,
                        (cur.B14 & 0x20) != 0 ? -v9A : v9A);
                }
                else
                {
                    StepParticleColor(cur,
                        (cur.B14 & 1) != 0 ? 0 : s4,
                        (cur.B14 & 2) != 0 ? 0 : v98,
                        (cur.B14 & 4) != 0 ? 0 : v9A);
                }
            }

            bool retired = false;
            if (groundHeight is not null && ((frame ^ (uint)i) & 7) == 0 && (Flags1A & 2) == 0 && cur.YE < 0)
            {
                int wx = unchecked((cur.X4 << 4) + PosX);
                int wy = unchecked((cur.Y6 << 4) + PosY);
                int wz = unchecked((cur.Z8 << 4) + PosZ);
                if (wy < groundHeight(wx, wy, wz))
                    retired = true;
            }

            if (!retired)
            {
                short rem = unchecked((short)(cur.W18 & 0x1FFF));
                if (rem != 0)
                {
                    rem = unchecked((short)(rem - dt));
                    if (rem <= 0)
                        retired = true;
                    else
                        cur.W18 = unchecked((ushort)((cur.W18 & 0xE000) | (rem & 0x1FFF)));
                }
            }

            if (retired)
            {
                RecycleActiveNode(prev, cur);
                if (poolState.RemainingCounter > 0)
                    poolState.RemainingCounter--;
            }
            else
            {
                prev = cur;
            }

            cur = next;
            i++;
        }
    }

    /// <summary>Port of <c>func_80042864</c> (<c>gDrainParticleColor.c:37-65</c>).</summary>
    internal static void DrainParticleColor(PeriodicParticleNode node, int amount)
    {
        if (node.R == 0) return;
        if (node.B != 0)
        {
            if (node.B >= amount)
            {
                node.B = (byte)(node.B - amount);
                return;
            }
            amount -= node.B;
            node.B = 0;
        }
        if (node.G != 0)
        {
            if (node.G >= amount)
            {
                node.G = (byte)(node.G - amount);
                return;
            }
            amount -= node.G;
            node.G = 0;
        }
        if (node.R != 0)
            node.R = node.R < amount ? (byte)0 : (byte)(node.R - amount);
    }

    /// <summary>Port of <c>func_800428FC</c> (<c>gStepParticleColor.c:28-75</c>).</summary>
    internal void StepParticleColor(PeriodicParticleNode node, int dx, int dy, int dz)
    {
        if (dx > 0)
        {
            int v = node.R + dx;
            if (v >= Rgb1R)
            {
                node.R = Rgb1R;
                if ((Flags8C & 2) != 0) node.B14 ^= 8;
                else node.B14 |= 1;
            }
            else node.R = (byte)v;
        }
        else if (dx < 0)
        {
            int v = node.R + dx;
            if (v <= Rgb0R)
            {
                node.R = Rgb0R;
                if ((Flags8C & 2) != 0) node.B14 ^= 8;
                else node.B14 |= 1;
            }
            else node.R = (byte)v;
        }

        if (dy > 0)
        {
            int v = node.G + dy;
            if (v >= Rgb1G)
            {
                node.G = Rgb1G;
                if ((Flags8C & 2) != 0) node.B14 ^= 16;
                else node.B14 |= 2;
            }
            else node.G = (byte)v;
        }
        else if (dy < 0)
        {
            int v = node.G + dy;
            if (v <= Rgb0G)
            {
                node.G = Rgb0G;
                if ((Flags8C & 2) != 0) node.B14 ^= 16;
                else node.B14 |= 2;
            }
            else node.G = (byte)v;
        }

        if (dz > 0)
        {
            int v = node.B + dz;
            if (v >= Rgb1B)
            {
                node.B = Rgb1B;
                if ((Flags8C & 2) != 0) node.B14 ^= 32;
                else node.B14 |= 4;
            }
            else node.B = (byte)v;
        }
        else if (dz < 0)
        {
            int v = node.B + dz;
            if (v <= Rgb0B)
            {
                node.B = Rgb0B;
                if ((Flags8C & 2) != 0) node.B14 ^= 32;
                else node.B14 |= 4;
            }
            else node.B = (byte)v;
        }
    }
}
