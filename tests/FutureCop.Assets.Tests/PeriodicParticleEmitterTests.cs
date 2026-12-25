using System.Buffers.Binary;
using System.Security.Cryptography;
using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;
using Xunit.Abstractions;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 180: the kind-<c>0x5E</c> periodic particle emitter. Three layers:
/// <list type="number">
/// <item>The C leaf cases of <c>func_800447F0</c> (<c>tests/host/leaf_hud_r3_harness.c:219</c>) and
/// <c>func_80043430</c> (<c>tests/host/leaf_runtime_harness.c:1753</c>) of the PS1 repo, run through
/// the ported <see cref="PeriodicParticleEmitter.Allocate"/> / <see cref="PeriodicParticleEmitter.Setup"/>
/// with a recording allocator in place of the heap (<c>func_80017EBC</c>/<c>func_800181D4</c>).</item>
/// <item>An authored kind-<c>0x5E</c> record through the production spawn
/// (<see cref="SpawnTableFactory.SpawnTypeAtOwner"/>) and the per-frame step the scene drives
/// (<see cref="PeriodicParticleEmitter.AdvanceFrame"/> with <see cref="RetailClock.TicksPerFrame"/>).</item>
/// <item>The shipped CONFT/OVMP emitters through the real replay. The whole-feature-disable control
/// (<c>LevelScene.PeriodicParticlesDisabled</c>, port-only) must reproduce the pre-todo-180 raster
/// digests, so any pixel difference is the point-tile pass and nothing else.</item>
/// </list>
/// </summary>
public sealed class PeriodicParticleEmitterTests
{
    private readonly ITestOutputHelper _output;

    public PeriodicParticleEmitterTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Stands in for <c>func_80017EBC</c>/<c>func_800181D4</c>/<c>func_80017B88</c>: records every
    /// allocation request and free, hands back prepared blocks, and answers the detail gate.
    /// </summary>
    private sealed class RecordingMemory : IPeriodicEmitterMemory
    {
        public List<(int Size, int Tag)> Allocs { get; } = new();
        public List<object> Frees { get; } = new();
        public Queue<object?> Results { get; } = new();
        public int LowDetail { get; set; }

        public object? Alloc(int size, int tag)
        {
            Allocs.Add((size, tag));
            if (Results.Count > 0) return Results.Dequeue();
            if (size == PeriodicParticleEmitter.ObjectByteSize) return new PeriodicParticleEmitter();
            var nodes = new PeriodicParticleNode[size / PeriodicParticleEmitter.NodeByteSize];
            for (int i = 0; i < nodes.Length; i++) nodes[i] = new PeriodicParticleNode();
            return nodes;
        }

        public void Free(object block) => Frees.Add(block);
        public int IsLowDetail() => LowDetail;
    }

    private const byte Column = 0x15;
    private const byte Sound = 0x2A;

    /// <summary>
    /// An authored <c>0x60</c>-byte kind-<c>0x5E</c> definition: kind at +0x04, column +0x14, child
    /// +0x15, sound +0x16 (gInitSpawnMotionState.c:91-94), burst interval +0x28/+0x2A, burst count
    /// +0x34, pool capacity +0x36, flags +0x5A/+0x5B.
    /// </summary>
    private static byte[] EmitterPayload(short unk28 = 3, ushort unk2A = 0x100, int unk20 = 0x8000,
        short unk34 = 5, short unk36 = 40, ushort flags32 = 0, byte flags8D = 0)
    {
        var payload = new byte[PeriodicEmitterDefinition.RequiredByteSize];
        payload[0x04] = PeriodicParticleEmitter.KindByte;
        payload[0x14] = Column;
        payload[0x15] = 0;
        payload[0x16] = Sound;
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x20), unk20);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x28), unk28);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2A), unk2A);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x34), unk34);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x36), unk36);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x32), flags32);
        payload[0x5B] = flags8D;
        return payload;
    }

    private static PeriodicEmitterDefinition Definition(byte[] payload) =>
        PeriodicEmitterDefinition.FromPayload(payload)!;

    // ---------------------------------------------------------------------------------------------
    // @leaf 800447F0 (leaf_hud_r3_harness.c:219-339): gAllocPeriodicParticleEmitter
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void AllocFailureMakesOneAcTag1RequestAndNeitherSetsUpNorFrees()
    {
        var memory = new RecordingMemory();
        memory.Results.Enqueue(null);
        int setups = 0;

        var emitter = PeriodicParticleEmitter.Allocate(Definition(EmitterPayload()), memory,
            setupOverride: (_, _) => { setups++; return true; });

        Assert.Null(emitter);
        Assert.Equal(new[] { (PeriodicParticleEmitter.ObjectByteSize, 1) }, memory.Allocs);
        Assert.Equal(0, setups);
        Assert.Empty(memory.Frees);
    }

    [Fact]
    public void SetupFailureFreesTheAllocatedBlockOnceAndSkipsThePeriodPhaseUpdateInit()
    {
        // A zero pool capacity fails func_80043430 after the motion init; the block handed back by
        // the allocator carries stale period/phase/update words that the failure must not touch.
        var memory = new RecordingMemory();
        var block = new PeriodicParticleEmitter { BasePeriod = 0x1111, Period = 0x1111, Phase = 0x7777, Flags8D = 0x30 };
        memory.Results.Enqueue(block);

        var emitter = PeriodicParticleEmitter.Allocate(Definition(EmitterPayload(unk36: 0)), memory);

        Assert.Null(emitter);
        Assert.Same(block, Assert.Single(memory.Frees));
        Assert.Equal(new[] { (PeriodicParticleEmitter.ObjectByteSize, 1) }, memory.Allocs);
        Assert.Equal((ushort)0x1111, block.Period);
        Assert.Equal((short)0x7777, block.Phase);
        Assert.Null(block.UpdateHandler);
    }

    [Fact]
    public void SuccessInstallsTheUpdateHandlerForwardsTheDefinitionAndClearsThePhase()
    {
        var memory = new RecordingMemory();
        var block = new PeriodicParticleEmitter { Phase = 0x7777 };
        memory.Results.Enqueue(block);
        var definition = Definition(EmitterPayload(unk36: 0x100));

        var emitter = PeriodicParticleEmitter.Allocate(definition, memory);

        Assert.Same(block, emitter);
        Assert.Same(definition, emitter!.Definition);
        Assert.Equal(PeriodicParticleEmitter.UpdateHandlerName, emitter.UpdateHandler);
        Assert.Equal(0, emitter.Phase);
        Assert.Equal((ushort)0x100, emitter.BasePeriod);
        Assert.Equal(emitter.BasePeriod, emitter.Period);
        Assert.Empty(memory.Frees);
        Assert.Equal(new[]
        {
            (PeriodicParticleEmitter.ObjectByteSize, 1),
            (0x100 * PeriodicParticleEmitter.NodeByteSize, 1),
            (5 * PeriodicParticleEmitter.NodeByteSize, 1), // secondary pool: burst 5 < capacity 0x100
        }, memory.Allocs);
    }

    /// <summary>period = basePeriod, doubled only while flags8D &amp; 0x30 (leaf :279-326).</summary>
    [Theory]
    [InlineData(0x00, 7, 7)]
    [InlineData(0x30, 0x100, 0x200)]
    [InlineData(0x10, 3, 6)]
    [InlineData(0x20, 3, 6)]
    [InlineData(0x08, 6, 6)]
    [InlineData(0x40, 5, 5)]
    public void PeriodIsBasePeriodDoubledOnlyForFlags8DMask0x30(byte flags8D, int basePeriod, int expectedPeriod)
    {
        var emitter = PeriodicParticleEmitter.Allocate(Definition(EmitterPayload(unk36: (short)basePeriod,
            unk34: (short)basePeriod, flags8D: flags8D)), new RecordingMemory());

        Assert.NotNull(emitter);
        Assert.Equal((ushort)basePeriod, emitter!.BasePeriod);
        Assert.Equal((ushort)expectedPeriod, emitter.Period);
    }

    /// <summary>
    /// The doubled value is stored as u16 (leaf :328-338). func_80043430 clamps the capacity to
    /// 0x2BC, so 0x8001 can only reach the period through the setup stub, as in the leaf.
    /// </summary>
    [Fact]
    public void DoubledPeriodIsStoredAsU16()
    {
        var emitter = PeriodicParticleEmitter.Allocate(Definition(EmitterPayload(flags8D: 0x20)),
            new RecordingMemory(), setupOverride: (p, _) => { p.BasePeriod = 0x8001; p.Flags8D = 0x20; return true; });

        Assert.NotNull(emitter);
        Assert.Equal((ushort)0x0002, emitter!.Period);
    }

    // ---------------------------------------------------------------------------------------------
    // @leaf 80043430 (leaf_runtime_harness.c:1753-1882): gSetupParticleEmitter
    // ---------------------------------------------------------------------------------------------

    /// <summary>The leaf's emitter_reset definition (leaf_runtime_harness.c:1717-1741).</summary>
    private static PeriodicEmitterDefinition LeafDefinition(short unk34 = 20, short unk36 = 10) => new()
    {
        Unk34 = unk34,
        Unk36 = unk36,
        Unk38 = 0x1111,
        Unk3A = 0x2222,
        Unk3C = 50,
        Unk3E = 0x40,
        Unk40 = 0x10,
        Unk42 = 0x100,
        Unk44 = 0x3333,
        Unk46 = 0x4444,
        Unk48 = 0x5555,
        Unk4A = 0x6666,
        Unk4C = 0x7777,
        Unk4E = 0x8888,
        Unk50 = 0x08,
        Unk51 = 0xA1,
        Unk52 = 0xA2,
        Unk53 = 0xA3,
        Unk54 = 0xA4,
        Unk55 = 0xA5,
        Unk56 = 0xA6,
        Unk58 = -10,
        Unk5A = 5,
        Unk5B = 6,
        Unk5C = unchecked((short)0x9999),
        Unk5E = 0x3F,
        Unk5F = 0x2C,
    };

    [Fact]
    public void SetupPullsTheBurstCountToTheCapacityAndPopulatesTheEmitterFields()
    {
        var memory = new RecordingMemory();
        var p = new PeriodicParticleEmitter();
        var src = LeafDefinition();

        Assert.True(PeriodicParticleEmitter.Setup(p, src, memory));

        Assert.Equal((short)10, src.Unk34);
        Assert.Equal((ushort)10, p.BasePeriod);
        Assert.Equal((short)10, p.BurstCount);
        Assert.Equal((ushort)0x3333, p.Unk7C);
        Assert.Equal((ushort)0x1111, p.Unk80);
        Assert.Equal((ushort)0x2222, p.Unk82);
        Assert.Equal((ushort)0x4444, p.Unk7E);
        Assert.Equal((ushort)0x5555, p.Unk9C);
        Assert.Equal((ushort)0x6666, p.Unk9E);
        Assert.Equal(unchecked((short)0x7777), p.Unk84);
        Assert.Equal(unchecked((short)0x8888), p.Unk86);
        Assert.Equal((byte)5, p.Flags8C);
        Assert.Equal((byte)6, p.Flags8D);
        Assert.Equal((byte)0xA1, p.Rgb0R);
        Assert.Equal((byte)0xA5, p.Rgb1G);
        Assert.Equal(unchecked((short)0x9999), p.UnkA0); // s16 for the consumer (gSpawnEmitterParticles.c:64,174)
        Assert.Equal((byte)0x0F, p.UnkA2);
        Assert.Equal((byte)0x0C, p.UnkA3);
        Assert.Equal((short)10, p.UnkA6);
        Assert.Equal((sbyte)4, p.Unk8E);
        Assert.Equal((short)-2048, p.Unk72); // (-50 << 12) / 100
        Assert.Null(p.SecondaryBuffer);

        // +0x76..+0x7A = ((matrix[6..8] >> 4) * unk42) >> 12 for gBuildRotationMatrix(unk3E, -unk40, 0)
        // (gSetupParticleEmitter.c:185-188). The leaf stubs the matrix; the port calls the real
        // rotation, so the formula is pinned against its output.
        int[] rot = new int[9];
        MechWalker.RotationMatrix(0x40, -0x10, 0, rot);
        Assert.Equal(unchecked((short)(((rot[6] >> 4) * 0x100) >> 12)), p.Unk76);
        Assert.Equal(unchecked((short)(((rot[7] >> 4) * 0x100) >> 12)), p.Unk78);
        Assert.Equal(unchecked((short)(((rot[8] >> 4) * 0x100) >> 12)), p.Unk7A);

        Assert.Equal(new[] { (10 * PeriodicParticleEmitter.NodeByteSize, 1) }, memory.Allocs);
        var pool = Assert.IsType<PeriodicParticleNode[]>(p.PrimaryPool);
        Assert.Equal(10, pool.Length);
        Assert.Same(pool[0], p.FreeHead);
        for (int i = 0; i < 9; i++) Assert.Same(pool[i + 1], pool[i].Next);
        Assert.Null(pool[9].Next);
        Assert.Null(p.ActiveHead);
        Assert.Equal(0, p.ActiveCount);
        Assert.Equal((short)0, p.Unk74);
        Assert.Equal((short)0, p.Unk70);
    }

    [Fact]
    public void SetupMapsACapacityOfMinusOneToTheBurstCount()
    {
        var p = new PeriodicParticleEmitter();
        var src = LeafDefinition(unk34: 33, unk36: -1);

        Assert.True(PeriodicParticleEmitter.Setup(p, src, new RecordingMemory()));

        Assert.Equal((short)33, src.Unk36);
        Assert.Equal((ushort)33, p.BasePeriod);
        Assert.Equal((short)33, p.BurstCount);
        Assert.Equal(33, p.PrimaryPool!.Length);
        Assert.Null(p.SecondaryBuffer);
    }

    [Fact]
    public void SetupCapsBothCountsAt0x2BC()
    {
        var p = new PeriodicParticleEmitter();
        var src = LeafDefinition(unk34: 800, unk36: 0x1000);

        Assert.True(PeriodicParticleEmitter.Setup(p, src, new RecordingMemory()));

        Assert.Equal((short)0x2BC, src.Unk36);
        Assert.Equal((short)0x2BC, src.Unk34);
        Assert.Equal((ushort)0x2BC, p.BasePeriod);
        Assert.Equal(0x2BC, p.PrimaryPool!.Length);
        Assert.Null(p.PrimaryPool[0x2BC - 1].Next);
        Assert.Null(p.SecondaryBuffer);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void SetupFailsANonPositiveCapacityAfterTheMotionInitOnly(short unk36)
    {
        var memory = new RecordingMemory();
        var p = new PeriodicParticleEmitter();
        var src = LeafDefinition(unk36: unk36);

        Assert.False(PeriodicParticleEmitter.Setup(p, src, memory));

        Assert.Empty(memory.Allocs);
        Assert.Null(p.PrimaryPool);
        Assert.Equal((byte)0, p.Unk06); // func_8003C14C ran before the clamp
    }

    [Fact]
    public void SetupHalvesBothCountsInLowDetailModeFromElevenUp()
    {
        var memory = new RecordingMemory { LowDetail = 1 };
        var p = new PeriodicParticleEmitter();
        var src = LeafDefinition(unk34: 20, unk36: 20);

        Assert.True(PeriodicParticleEmitter.Setup(p, src, memory));

        Assert.Equal((short)10, src.Unk34);
        Assert.Equal((short)10, src.Unk36);
        Assert.Equal(10, p.PrimaryPool!.Length);

        memory = new RecordingMemory { LowDetail = 1 };
        p = new PeriodicParticleEmitter();
        src = LeafDefinition(unk34: 10, unk36: 10);
        Assert.True(PeriodicParticleEmitter.Setup(p, src, memory));
        Assert.Equal((short)10, src.Unk34);
        Assert.Equal(10, p.PrimaryPool!.Length);
    }

    [Fact]
    public void SetupAFailedPoolAllocationStopsBeforeTheColourRates()
    {
        var memory = new RecordingMemory();
        memory.Results.Enqueue(null);
        var p = new PeriodicParticleEmitter();
        var src = LeafDefinition();
        src.Unk51 = 0; src.Unk54 = 100; src.Unk58 = 0x20; // would give unk96 = (100 << 12) / 0x20

        Assert.False(PeriodicParticleEmitter.Setup(p, src, memory));

        Assert.Null(p.PrimaryPool);
        Assert.Equal(new[] { (10 * PeriodicParticleEmitter.NodeByteSize, 1) }, memory.Allocs);
        Assert.Equal((short)0, p.Unk96);
    }

    [Fact]
    public void SetupAllocatesTheSecondaryPoolWhenTheBurstCountIsBelowTheCapacity()
    {
        var memory = new RecordingMemory();
        var p = new PeriodicParticleEmitter();
        var src = LeafDefinition(unk34: 5, unk36: 10);

        Assert.True(PeriodicParticleEmitter.Setup(p, src, memory));

        Assert.Equal(5, Assert.IsType<PeriodicParticleNode[]>(p.SecondaryBuffer).Length);
        Assert.Equal(new[] { (10 * PeriodicParticleEmitter.NodeByteSize, 1), (5 * PeriodicParticleEmitter.NodeByteSize, 1) },
            memory.Allocs);
    }

    // ---------------------------------------------------------------------------------------------
    // Production spawn and frame step with an authored kind 0x5E record
    // ---------------------------------------------------------------------------------------------

    private static (SpawnTableFactory Factory, List<SpawnedTableObject> Created) Spawn(byte[] payload,
        bool withOwner, out PeriodicParticleEmitter emitter)
    {
        var factory = new SpawnTableFactory(new[]
        {
            new SpawnTableRecord(PeriodicParticleEmitter.KindByte, Column, 0, 1, payload),
        });
        factory.Random = () => 0x12345678u;
        var created = new List<SpawnedTableObject>();
        var outcome = factory.SpawnTypeAtOwner(Column, 1, (0x1000, 0x2000, 0x3000), new[] { (0, 0) }, created,
            owner: withOwner ? (0x1000, 0x2000, 0x3000) : null);
        Assert.Equal(SpawnAtOwnerOutcome.Created, outcome);
        emitter = Assert.Single(created).PeriodicEmitter!;
        return (factory, created);
    }

    /// <summary>
    /// gSpawnObjectFromTable:325-326 allocates one emitter per created 0x5E object; the creation
    /// sound stays the single per-object report of :424-478.
    /// </summary>
    [Theory]
    [InlineData(0x00, false, 40)]
    [InlineData(0x30, true, 80)]
    public void AuthoredKind5ESpawnsOneEmitterWithTheOriginalPeriodAndOneCreationSound(byte flags8D, bool withOwner, int expectedPeriod)
    {
        var (factory, created) = Spawn(EmitterPayload(flags8D: flags8D), withOwner, out var emitter);

        var spawned = Assert.Single(created);
        Assert.Equal(Sound, spawned.SoundId);
        Assert.Same(emitter, spawned.PeriodicEmitter);
        Assert.Same(emitter, Assert.Single(factory.PendingPeriodicEmitters));
        Assert.Equal(PeriodicParticleEmitter.UpdateHandlerName, emitter.UpdateHandler);
        Assert.Equal((ushort)expectedPeriod, emitter.Period);
        Assert.Equal((ushort)40, emitter.BasePeriod);
        Assert.Equal(0, emitter.Phase);
        Assert.Equal((1, Column), (emitter.Row, emitter.Column));
        Assert.Equal((0x1000, 0x2000, 0x3000), emitter.WorldPosition);
        Assert.Equal(withOwner, emitter.HasOwner);

        // Message 0 ran the initial burst of unk34 particles from the free list.
        Assert.Equal(1, emitter.BurstCountTriggered);
        Assert.Equal(5, emitter.TotalParticlesSpawned);
        Assert.Equal(5, emitter.ActiveCount);
        Assert.Equal(5, factory.ParticlePoolState.RemainingCounter);
    }

    [Fact]
    public void AuthoredKind5EBurstsOncePerIntervalAndRetiresWhenTheBurstsAndParticlesAreSpent()
    {
        // unk28 = 3 periodic bursts every (0x100 * 75) >> 10 = 18 ticks; unk20 = 0x8000 gives a
        // (0x8000 * 300) >> 16 = 150-tick particle life. The scene steps TicksPerFrame per frame.
        var (factory, _) = Spawn(EmitterPayload(), withOwner: false, out var emitter);
        var pool = factory.ParticlePoolState;

        int lastBurstFrame = -1, retiredAt = -1;
        for (int frame = 1; frame <= 120 && retiredAt < 0; frame++)
        {
            bool alive = emitter.AdvanceFrame(RetailClock.TicksPerFrame, pool);
            if (emitter.BurstCountTriggered == 3 && lastBurstFrame < 0) lastBurstFrame = frame;
            if (!alive) retiredAt = frame;
        }

        // unk28 = 3: the counter reaches 0 on the third interval and is set to -1 before the
        // "unk07 >= 0" test raises the burst flag (gStepSpawnNodeTimers.c:73-90), so two periodic
        // bursts follow the initial one.
        Assert.Equal(3, emitter.BurstCountTriggered);
        Assert.Equal(-1, emitter.Unk07);
        Assert.Equal(15, emitter.TotalParticlesSpawned);
        Assert.InRange(lastBurstFrame, 8, 10); // two 18-tick intervals from the spawn
        Assert.InRange(retiredAt, lastBurstFrame + 28, lastBurstFrame + 34); // after the 150-tick life drained
        Assert.True(emitter.IsRetired);
        Assert.True(emitter.IsFreed);
        Assert.Equal(0, emitter.ActiveCount);
        Assert.Equal(0, pool.RemainingCounter);
        Assert.Null(emitter.PrimaryPool);
        Assert.Null(emitter.SecondaryBuffer);
    }

    /// <summary>
    /// The owner-retirement call the scene makes (LevelWeapons.SyncPeriodicEmitters): message 7,
    /// no further periodic bursts, immediate retirement with flags +0x32 bit 0x1000
    /// (gStepSpawnNodeTimers.c:131-141), otherwise the live particles drain first.
    /// </summary>
    [Theory]
    [InlineData(0x0000, false)]
    [InlineData(0x1000, true)]
    public void OwnerRetirementStopsThePeriodicBurstsAndRetiresTheEmitter(ushort flags32, bool immediate)
    {
        var (factory, _) = Spawn(EmitterPayload(flags32: flags32), withOwner: true, out var emitter);
        var pool = factory.ParticlePoolState;
        factory.DrainPendingPeriodicEmitters();

        emitter.RetireOwner(pool);

        Assert.True(emitter.OwnerRetired);
        Assert.Equal(-1, emitter.Unk07);
        Assert.Equal((short)0, emitter.IntervalTicks);
        Assert.Equal(immediate, emitter.IsRetired);
        Assert.Equal(5, emitter.ActiveCount);

        int retiredAt = -1;
        for (int frame = 1; frame <= 120 && retiredAt < 0; frame++)
            if (!emitter.AdvanceFrame(RetailClock.TicksPerFrame, pool)) retiredAt = frame;

        Assert.Equal(1, emitter.BurstCountTriggered);
        Assert.Equal(5, emitter.TotalParticlesSpawned);
        Assert.True(emitter.IsFreed);
        if (immediate) Assert.Equal(1, retiredAt);
        else Assert.InRange(retiredAt, 28, 34);
        Assert.Equal(0, pool.RemainingCounter);
    }

    [Fact]
    public void AKinD5ESpawnWhosePoolAllocationFailsIsRejectedLikeAnyFailedConstructor()
    {
        var factory = new SpawnTableFactory(new[]
        {
            new SpawnTableRecord(PeriodicParticleEmitter.KindByte, Column, 0, 1, EmitterPayload()),
        });
        var memory = new RecordingMemory();
        memory.Results.Enqueue(null);
        factory.EmitterMemory = memory;
        var created = new List<SpawnedTableObject>();

        var outcome = factory.SpawnTypeAtOwner(Column, 1, (0, 0, 0), new[] { (0, 0) }, created);

        Assert.Equal(SpawnAtOwnerOutcome.Rejected, outcome);
        Assert.Empty(created); // gSpawnObjectFromTable:325-326: no object, so no creation sound either
        Assert.Empty(factory.PendingPeriodicEmitters);
    }

    // ---------------------------------------------------------------------------------------------
    // The shipped emitters through the real replay (port-only scene tests)
    // ---------------------------------------------------------------------------------------------

    private const uint KeyEnter = 36, KeyRight = 114, KeyDown = 116;

    private static (MenuFlow Flow, LevelScene Level) OpenLevel(int zone, string mission)
    {
        string frontEnd = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");
        var flow = new MenuFlow(frontEnd, SceneKind.Level, TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        flow.HandleKey(KeyDown);
        flow.HandleKey(KeyDown);
        flow.HandleKey(KeyEnter);
        flow.HandleKey(KeyEnter);
        flow.HandleKey(KeyEnter);
        for (int i = 0; i < zone; i++) flow.HandleKey(KeyRight);
        flow.HandleKey(KeyEnter);
        flow.HandleKey(KeyEnter);
        var level = Assert.IsType<LevelScene>(flow.Level);
        Assert.Equal(mission, Path.GetFileName(level.MissionPath));
        return (flow, level);
    }

    private static void Replay(MenuFlow flow)
    {
        for (int f = 0; f < 120; f++)
        {
            PadButtons b = PadButtons.Up;
            int cycle = f % 120;
            if (cycle is >= 30 and < 60) b |= PadButtons.Right;
            else if (cycle is >= 90 and < 120) b |= PadButtons.Left;
            if ((f % 40) < 12) b |= PadButtons.Square;
            flow.Advance(1.0 / 60.0, b, AnalogPad.Digital);
        }
    }

    private static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    /// <summary>
    /// The CONFT replay's weapon fire spawns the shipped kind-<c>0x5E</c> muzzle emitters through
    /// the scene's factory; the scene registers, advances and draws them, and retires them once
    /// their single burst (cell +0x28 = -1, gStepSpawnNodeTimers.c:73-90) has drained.
    /// </summary>
    [ConftFact]
    public void ConftReplaySpawnsShippedKind5EEmittersQueuesPointTilesAndRetiresThem()
    {
        var (flow, level) = OpenLevel(0, "CONFT.MIS");

        Replay(flow);
        level.Render(flow.Camera);

        int emittersAt120 = level.PeriodicEmitters.Count;
        Assert.True(emittersAt120 > 0, "the replay's weapon fire creates 0x5E emitters");
        // Every live emitter is the shipped bank-1 column-0x15 record (the beam's impact column,
        // gBeamPartUpdate.c:424-429), constructed by the scene's own factory - no test object.
        var shippedRecord = Assert.Single(SpawnRecords("CONFT.MIS", 1), r => r.Column == 0x15);
        Assert.Equal(PeriodicParticleEmitter.KindByte, shippedRecord.Kind);
        var shipped = PeriodicEmitterDefinition.FromPayload(shippedRecord.Payload)!;
        Assert.All(level.PeriodicEmitters, e =>
        {
            Assert.NotNull(e.Definition);
            Assert.Equal(0x15, e.Column);
            Assert.Equal(1, e.Row);
            Assert.Equal(shipped.Unk20, e.Definition!.Unk20);
            Assert.Equal(shipped.Unk34, e.Definition.Unk34);
            Assert.Equal(shipped.Unk36, e.Definition.Unk36);
            Assert.Equal(e.BasePeriod, e.Period); // shipped cells carry no flags8D & 0x30
            Assert.False(e.IsRetired);
        });
        Assert.True(level.PeriodicParticleTiles > 0, "the point-tile pass queues the live particles");
        Assert.True(level.PeriodicParticleTiles <= level.PeriodicEmitters.Sum(e => e.ActiveCount));
        Assert.All(level.LastPointTiles, t => Assert.True(t.Sz3 >= 0x100,
            $"shipped CONFT tile fell below SZ3 0x100: SZ3=0x{t.Sz3:X}"));

        for (int f = 0; f < 6; f++) flow.Advance(1.0 / 60.0, PadButtons.Up, AnalogPad.Digital);
        Assert.True(level.PeriodicEmitters.Count < emittersAt120, "drained emitters retire and leave the scene");

        for (int f = 0; f < 60; f++) flow.Advance(1.0 / 60.0, PadButtons.Up, AnalogPad.Digital);
        Assert.Empty(level.PeriodicEmitters);
        Assert.Equal(0, level.PeriodicParticlePool.RemainingCounter);
        level.Render(flow.Camera);
        Assert.Equal(0, level.PeriodicParticleTiles);
    }

    /// <summary>
    /// The shipped CONFT laser's ground impact installs row 1 / column <c>0x15</c> through the real
    /// fire path (try fire -&gt; beam -&gt; ground clip -&gt; gSpawnBeamContactImpact -&gt;
    /// gSpawnTypeAtOwner). Its message block carries <c>unk49 = 5</c>, so the anchor
    /// <c>gCreateModelNode</c> builds is source-less with the identity basis and no holder
    /// (<c>gCreateModelNode.c:185-236</c>), and the no-holder arm of <c>gBuildNodePlacement</c>
    /// (<c>gBuildNodePlacement.c:300-341</c>) composes the record's <c>rot_b</c> rotation -
    /// <c>gBuildRotationMatrix(0x800, 0x400, 0)</c> from the halfwords at <c>+0x48</c>/<c>+0x4A</c> -
    /// with that basis before the initial burst (<c>gSpawnObjectFromTable.c:296,:368-381</c>). The
    /// emitter's <c>+0x34</c> matrix must carry that retail non-identity basis, with the placement
    /// position at words 9..11 and the message-0 object position (<c>+0x28..+0x30</c>) kept as the
    /// distinct word <c>gHandlePeriodicEffect.c:72-79</c> writes. The second row drives the same path
    /// with a record whose <c>rot_b</c> answers 0 (<c>+0x48</c> = 0, <c>+0x4A</c> = 0x400 - the pair
    /// 218 shipped records carry): the <c>flags &amp; 0x104</c> arm then copies the anchor basis
    /// (<c>gBuildNodePlacement.c:335-340</c>), so an unrotated record must stay identity.
    /// </summary>
    [ConftTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShippedLaserImpactUsesItsRetailPlacementBasisForTheInitialBurst(bool unrotatedRecord)
    {
        var (_, scene) = OpenLevel(0, "CONFT.MIS");
        var weapons = scene.Weapons!;
        if (unrotatedRecord)
        {
            var payload = EmitterPayload(flags32: 0x0406);
            BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x48), 0);
            BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x4A), 0x400);
            weapons.SpawnFactory = new SpawnTableFactory(new[]
            {
                new SpawnTableRecord(PeriodicParticleEmitter.KindByte, 0x15, 0, 1, payload),
            });
        }
        weapons.Equip(new byte[] { 0x00, 0x00, 0x00 });
        var body = scene.Walker!;
        body.AxisX = 0;
        body.AxisY = -0x10000;
        body.AxisZ = 0;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(body, scene.Parts, 0));
        weapons.AdvanceBeams();
        Assert.True(Assert.Single(weapons.Beams).ClippedToGround);
        var impact = Assert.Single(weapons.EffectSpawns, e => e.Column == 0x15);
        var emitter = Assert.IsType<PeriodicParticleEmitter>(impact.PeriodicEmitter);
        Assert.Equal((ushort)0x0406, emitter.Flags1A);
        Assert.True(emitter.ActiveCount > 0);
        Assert.NotNull(emitter.PlacementAnchor);
        // gBuildRotationMatrix(0x800, 0x400, 0), validated in the reference env harness; the
        // unrotated row copies the anchor's identity basis instead (rot_b answered 0).
        int[] expectedBasis = unrotatedRecord
            ? new[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 }
            : new[] { -65536, 0, 0, 0, 0, -65536, 0, -65536, 0 };
        Assert.Equal(expectedBasis, emitter.Matrix[..9]);
        // Both retail position words: the placement position at matrix words 9..11 (gBuildNodePlacement
        // out[9..11]) and the message-0 object position at +0x28..+0x30 (PosX/Y/Z). This record's
        // rot_a scale (+0x1C) is 0, so both hold the impact point - distinct words, distinct producers.
        var placement = (emitter.Matrix[9], emitter.Matrix[10], emitter.Matrix[11]);
        Assert.Equal(placement, (emitter.PosX, emitter.PosY, emitter.PosZ));
        Assert.Equal((impact.X, impact.Y, impact.Z), placement);
    }

    /// <summary>
    /// The packet choice of <c>func_80044260</c> (<c>gDrawObjectPointTiles.c:159-178</c>) for every
    /// shipped <c>flags8D</c> value (census of the 431 disc records: 0x00, 0x02, 0x08, 0x10, 0x16,
    /// 0x18, 0x19, 0x1A) plus 0x20/0x30: 0x10 wins over 0x20, the two draw-mode words carry ABR 1
    /// and 0 in bits 5-6, 0x08 alone is a 0x62 tile without a draw-mode word (Abr -1: the mode is
    /// the preceding packet's, decided only by the draw order), the rest an opaque 0x60 tile.
    /// </summary>
    [Theory]
    [InlineData(0x00, 0x60, 0u, false, 0)]
    [InlineData(0x02, 0x60, 0u, false, 0)]
    [InlineData(0x01, 0x60, 0u, false, 0)]
    [InlineData(0x08, 0x62, 0u, true, -1)]
    [InlineData(0x10, 0x62, 0xE10006A0u, true, 1)]
    [InlineData(0x16, 0x62, 0xE10006A0u, true, 1)]
    [InlineData(0x18, 0x62, 0xE10006A0u, true, 1)]
    [InlineData(0x19, 0x62, 0xE10006A0u, true, 1)]
    [InlineData(0x1A, 0x62, 0xE10006A0u, true, 1)]
    [InlineData(0x20, 0x62, 0xE1000680u, true, 0)]
    [InlineData(0x28, 0x62, 0xE1000680u, true, 0)]
    [InlineData(0x30, 0x62, 0xE10006A0u, true, 1)]
    public void PointTilePacketChoiceFollowsFlags8DLikeTheOriginal(byte flags8D, byte code, uint drawMode,
        bool semi, int abr)
    {
        var style = LevelScene.PointTileStyle(flags8D);
        Assert.Equal(code, style.Code);
        Assert.Equal(drawMode, style.DrawMode);
        Assert.Equal(semi, style.Semi);
        Assert.Equal(abr, style.Abr);
    }

    /// <summary>
    /// Disc census of installed emitter definitions and their declared child cells. The factory resolves
    /// the installed cell rather than a shadowed raw record. gSpawnObjectFromTable.c:486-500 and
    /// gUpdateSpawnNodeLifecycle.c:63-66 can spawn a linked child; gBuildNodePlacement.c:176-190 copies
    /// the linked object's +0x12 only when that child's flags32 has bit 8, and :221-226 may inherit
    /// its +0x0E. Source IDs and width bytes are not necessarily the runtime placement outputs:
    /// arguments, a holder and link can override them. This static census proves neither owner/scene
    /// reachability nor that every possible link to an emitter is covered.
    /// </summary>
    [ConftFact]
    public void ShippedPeriodicPlacementWordCensus()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        int records = 0, cells = 0, children = 0, inherited = 0, childInheritSlot = 0;
        var ids = new SortedDictionary<int, int>();
        var widths = new SortedDictionary<int, int>();
        var zeroIds = new List<string>();
        var links = new List<string>();
        int direct = 0, timed = 0, flag800 = 0;
        foreach (var path in Directory.GetFiles(disc, "*.MIS", SearchOption.AllDirectories).OrderBy(p => p))
        {
            var bytes = File.ReadAllBytes(path);
            var factory = SpawnTableFactory.FromMission(bytes);
            for (int row = 0; row < 2; row++)
                foreach (var record in EnemySpawnTable.ScanBankRecords(bytes, row))
                {
                    if (record.Kind != PeriodicParticleEmitter.KindByte) continue;
                    records++;
                    var live = factory.Resolve(row, record.Column);
                    if (live?.Payload.AsSpan().SequenceEqual(record.Payload) != true) continue;
                    cells++;
                    int id = unchecked((sbyte)record.Payload[0x1E]);
                    int width = record.Payload[0x50];
                    if (id == 0) zeroIds.Add($"{Path.GetFileName(path)} row {row} 0x{record.Column:X2}");
                    ids[id] = ids.GetValueOrDefault(id) + 1;
                    widths[width] = widths.GetValueOrDefault(width) + 1;
                    var child = record.ChildColumn == 0 ? null : factory.Resolve(row, record.ChildColumn);
                    if (child is null) continue;
                    children++;
                    if ((BinaryPrimitives.ReadUInt16LittleEndian(record.Payload.AsSpan(0x32)) & 0x800) != 0) flag800++;
                    else if (BinaryPrimitives.ReadUInt32LittleEndian(record.Payload.AsSpan(0x24)) == 0) direct++;
                    else timed++;
                    ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(child.Payload.AsSpan(0x32));
                    if (unchecked((sbyte)child.Payload[0x1E]) == -1) childInheritSlot++;
                    if ((flags & 8) == 0) continue;
                    inherited++;
                    links.Add($"{Path.GetFileName(path)} row {row} 0x{record.Column:X2}->0x{child.Column:X2}");
                }
        }
        _output.WriteLine($"records {records}, cells {cells}, resolved children {children}, flag-8 children {inherited}, id-FF children {childInheritSlot}");
        _output.WriteLine($"direct candidates {direct}, delayed candidates {timed}, 0x800-flagged {flag800}");
        _output.WriteLine($"ids {string.Join(", ", ids.Select(p => $"{p.Key}:{p.Value}"))}");
        _output.WriteLine($"width bytes {string.Join(", ", widths.Select(p => $"{p.Key}:{p.Value}"))}");
        _output.WriteLine($"flag-8 links {string.Join("; ", links)}");
        _output.WriteLine($"id-0 cells {string.Join("; ", zeroIds)}");
        Assert.Equal(431, records);
        Assert.Equal(417, cells);
        Assert.Equal(172, children);
        Assert.Equal(0, inherited);
        Assert.Equal(172, childInheritSlot);
        Assert.Equal((115, 56, 1), (direct, timed, flag800));
        Assert.Equal(new[] { (-1, 403), (0, 14) }, ids.Select(p => (p.Key, p.Value)).ToArray());
    }

    /// <summary>
    /// Todo 255 open question (a), second attempt: the owner/link chain of the 172 declared children and
    /// every retail reader of the emitter object's +0x0E/+0x12 header words. Writers: <c>gInitSpawnMotionState.c:121</c>
    /// (<c>dest->unk0E = src->unk1E</c>), <c>gSpawnObjectFromTable.c:366</c> (<c>object->unk0E = work.slot</c>) and
    /// :380 (<c>object->unk12 = work.half</c>), plus the message-1 re-run at <c>gHandlePeriodicEffect.c:84</c>
    /// (<c>&obj->unk12</c>/<c>&obj->unk0e</c> out-params of <c>func_8003DB70</c>). Readers, each proven dead or
    /// unreachable against asm/us/main.s: the three live loads of the emitter's +0x0E -
    /// <c>gSpawnEmitterParticles.c:130-131</c> (0x80042B4C <c>lb $a2,0xE($s2)</c>), <c>gTickDampedParticleChain.c:168</c>
    /// (0x80043CF4 <c>lb $a2,0xE($s1)</c>) and <c>gTickGravityParticleChain.c:165</c> (0x80043834) - all feed
    /// argument 2 of <c>func_8003D9F8</c>, whose body (0x8003D9F8-0x8003DB68) never reads the incoming $a2 (only
    /// <c>addiu $a2,$zero,...</c> writes ahead of its <c>func_8001006C</c> calls); the link reads at
    /// <c>gBuildNodePlacement.c:189</c> (0x8003DC4C <c>lhu $v0,0x12($a1)</c>, the flags32-bit-8 template copy of
    /// :176-190) and :226 (0x8003DD3C <c>lbu $v0,0xE($a1)</c>, the id -1 fallback of :221-229, which also needs
    /// arg3 != 0). All seven <c>func_8003E984</c> call sites pass either link = 0 (0x8003FE5C, 0x800403A8,
    /// 0x8004AF94, 0x8004B228, 0x8004BE6C) or arg3 = 0 (the child recursion 0x8003F254 and the lifecycle spawn
    /// 0x8003F33C), so :226 is structurally dead; the only columns those two sites can spawn with an emitter as
    /// link are the record's child column (payload +0x15, directly and through the <c>func_8003CAE4</c> timer's
    /// object+0x06 = source+0x15) and the record's own column (payload +0x14, the path-B self-respawn, which
    /// additionally needs a pool-guard refusal of message 1). This census pins that no installed cell and no
    /// resolved child column carries flags32 bit 8, so :189 never fires either, and counts the emitter-to-emitter
    /// chains of the owner/link graph. No production reader is missing, so nothing is ported.
    /// </summary>
    [ConftFact]
    public void ShippedEmitterLinkColumnsNeverReachThePlacementWordReads()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        int records = 0, cells = 0, declared = 0, resolved = 0, unresolved = 0, emitterChildren = 0;
        int ownFlag8 = 0, childFlag8 = 0, childIdMinus1 = 0, shortPayloads = 0;
        foreach (var path in Directory.GetFiles(disc, "*.MIS", SearchOption.AllDirectories).OrderBy(p => p))
        {
            var bytes = File.ReadAllBytes(path);
            var factory = SpawnTableFactory.FromMission(bytes);
            for (int row = 0; row < 2; row++)
                foreach (var record in EnemySpawnTable.ScanBankRecords(bytes, row))
                {
                    if (record.Kind != PeriodicParticleEmitter.KindByte) continue;
                    records++;
                    var live = factory.Resolve(row, record.Column);
                    if (live?.Payload.AsSpan().SequenceEqual(record.Payload) != true) continue;
                    cells++;
                    // The path-B self-respawn column is the record's own column (payload +0x14), so its
                    // source is this record and its flags32 bit 8 is read here.
                    if (record.Payload.Length < 0x34) { shortPayloads++; continue; }
                    if ((BinaryPrimitives.ReadUInt16LittleEndian(record.Payload.AsSpan(0x32)) & 8) != 0)
                        ownFlag8++;
                    if (record.ChildColumn == 0) continue;
                    declared++;
                    var child = factory.Resolve(row, record.ChildColumn);
                    if (child is null) { unresolved++; continue; }
                    resolved++;
                    if (child.Kind == PeriodicParticleEmitter.KindByte) emitterChildren++;
                    if ((BinaryPrimitives.ReadUInt16LittleEndian(child.Payload.AsSpan(0x32)) & 8) != 0)
                        childFlag8++;
                    if (unchecked((sbyte)child.Payload[0x1E]) == -1) childIdMinus1++;
                }
        }
        _output.WriteLine($"records {records}, cells {cells}, declared {declared}, resolved {resolved}, " +
            $"unresolved {unresolved}, emitter children {emitterChildren}, short payloads {shortPayloads}");
        _output.WriteLine($"own-column flags32&8 {ownFlag8}, child flags32&8 {childFlag8}, child id -1 {childIdMinus1}");
        Assert.Equal(431, records);
        Assert.Equal(417, cells);
        Assert.Equal(172, declared);
        Assert.Equal(172, resolved);
        Assert.Equal(0, unresolved);
        Assert.Equal(0, emitterChildren);
        Assert.Equal(0, shortPayloads);
        Assert.Equal(0, ownFlag8);
        Assert.Equal(0, childFlag8);
        Assert.Equal(172, childIdMinus1);
    }

    /// <summary>
    /// Every live shipped kind-0x5E cell of the disc (431 records in 14 archives, 417 cells) through the production
    /// factory of its own mission (<see cref="SpawnTableFactory.FromMission"/>, gSpawnTypeAtOwner ->
    /// gSpawnObjectFromTable:325-326 -> func_800447F0): one emitter per created 0x5E object, period
    /// = basePeriod doubled exactly when flags8D &amp; 0x30, an initial burst, and retirement after
    /// the owner goes away (message 7) once the live particles have drained.
    /// </summary>
    [ConftFact]
    public void EveryShippedKind5ERecordSpawnsStepsAndRetiresThroughTheFactory()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        int records = 0, doubled = 0, missions = 0, shadowed = 0, cells = 0;
        foreach (var path in Directory.GetFiles(disc, "*.MIS", SearchOption.AllDirectories).OrderBy(p => p))
        {
            var bytes = File.ReadAllBytes(path);
            bool any = false;
            for (int row = 0; row < 2; row++)
                foreach (var record in EnemySpawnTable.ScanBankRecords(bytes, row))
                {
                    if (record.Kind != PeriodicParticleEmitter.KindByte) continue;
                    any = true;
                    records++;
                    var factory = SpawnTableFactory.FromMission(bytes);
                    // A later record installed into the same cell replaces it (gInstallSpawnRecord);
                    // a shadowed record never reaches gSpawnObjectFromTable.
                    if (!ReferenceEquals(factory.Resolve(row, record.Column), record)
                        && factory.Resolve(row, record.Column)?.Payload.AsSpan().SequenceEqual(record.Payload) != true)
                    {
                        shadowed++;
                        continue;
                    }
                    cells++;
                    uint seed = 0x2468ACE1;
                    factory.Random = () => seed = unchecked(seed * 1103515245 + 12345);
                    var created = new List<SpawnedTableObject>();
                    var at = (0x80000, 0x3000, 0x80000);
                    var outcome = factory.SpawnTypeAtOwner(record.Column, row, at, new[] { (at.Item1, at.Item3) },
                        created, owner: at);
                    string id = $"{Path.GetFileName(path)} bank {row} column 0x{record.Column:X2}";
                    Assert.True(SpawnTableFactory.IsCreated(outcome), $"{id}: {outcome}");
                    var first = created[0];
                    Assert.Equal(record.Column, first.Type);
                    var emitter = first.PeriodicEmitter;
                    Assert.True(emitter is not null, id);
                    Assert.Equal(created.Count(c => c.Record.Kind == PeriodicParticleEmitter.KindByte),
                        created.Count(c => c.PeriodicEmitter is not null));
                    var def = PeriodicEmitterDefinition.FromPayload(record.Payload)!;
                    bool doubles = (def.Unk5B & 0x30) != 0;
                    if (doubles) doubled++;
                    Assert.Equal(doubles ? (ushort)(emitter!.BasePeriod << 1) : emitter!.BasePeriod, emitter.Period);
                    Assert.True(emitter.TotalParticlesSpawned > 0, $"{id}: no initial burst");

                    var pool = factory.ParticlePoolState;
                    bool alive = true;
                    for (int f = 0; f < 30 && alive; f++) alive = emitter.AdvanceFrame(RetailClock.TicksPerFrame, pool);
                    if (alive) emitter.RetireOwner(pool);
                    for (int f = 0; f < 3000 && alive; f++) alive = emitter.AdvanceFrame(RetailClock.TicksPerFrame, pool);
                    Assert.False(alive, $"{id}: never retired");
                    Assert.True(emitter.IsRetired, id);
                    Assert.Equal(0, emitter.ActiveCount);
                }
            if (any) missions++;
        }
        Assert.Equal(431, records);
        Assert.Equal(14, missions);
        // 14 records are shadowed by a later record of the same cell under the reassembly:
        // bank-0 column 0x41 in twelve missions plus M4A1 bank-0 columns 0x45 and 0x61 (the raw scan
        // had spliced these pairs apart; gInstallSpawnRecord.c:55-69 installs behind the
        // gQueueDeferredGroundSpawn.c:80-83 occupancy gate).
        Assert.Equal((417, 14), (cells, shadowed));
        Assert.Equal(89, doubled); // shipped cells with flags8D & 0x30 run at the doubled period
    }

    /// <summary>
    /// func_80044260 rejects a projected node only on its screen halves and on signed SZ3 &lt; 0x41
    /// (<c>mfc2 $19; slti 0x41</c>); it reads no FLAG word or clip byte. A node at SZ3 0x200 in the
    /// screen centre is therefore drawn, although the model batch's clip bit 0 (SZ3 &lt; 0x400)
    /// would drop it.
    /// </summary>
    [Theory]
    [InlineData(0, 0x200, true)]
    [InlineData(0, 0x41, true)]
    [InlineData(0, 0x40, false)]
    [InlineData(0, 0x3FF, true)]
    [InlineData(0x400, 0x200, false)] // x far right of 0x140
    [InlineData(-0x400, 0x200, false)] // negative x wraps to a large unsigned half
    public void PointTileNearClipIsSz3Below0x41Only(int trx, int trz, bool drawn)
    {
        var identity = new short[] { 0x1000, 0, 0, 0, 0x1000, 0, 0, 0, 0x1000 };
        var placed = new Gte.Loaded(identity, trx, 0, trz);
        var tile = LevelScene.ProjectPointTile(placed);
        Assert.Equal(drawn, tile is not null);
        if (tile is { } t)
        {
            Assert.Equal(trz, t.Z);
            Assert.Equal(160, t.X);
            Assert.Equal(120, t.Y);
            if (trz < 0x400)
                Assert.Equal(1, ModelRender.Project(placed, new[] { new Vertex(0, 0, 0) },
                    LevelScene.Focal, 160 << 16, 120 << 16, 1)[0].Clip & 1);
        }
    }

    /// <summary>
    /// Primitive-by-primitive attribution of the CONFT frame-120 delta. With the whole simulation on
    /// (emitters spawned from the shipped table by the replay's beam impacts, stepped and queued) and
    /// only the point-tile raster suppressed, the orbit control matches pre-todo-180. Every
    /// queued tile is an opaque 1x1 0x60 tile (the shipped CONFT record has flags8D 0 and node size
    /// tier 1) in its node's +0x15..+0x17 colour, and every changed pixel is the colour of the last
    /// tile drawn on it; the remaining tile pixels are covered by nearer primitives later in the
    /// painter's pass or already had the tile colour.
    /// </summary>
    [ConftTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConftFrame120DeltaIsExactlyTheQueuedPointTiles(bool orbit)
    {
        var (flow, level) = OpenLevel(0, "CONFT.MIS");
        // Todo 239: repeat the same tile attribution with only the old yaw source restored.
        level.UseOrbitYawForTests = orbit;
        Replay(flow);

        level.PointTileRasterSuppressed = true;
        level.Render(flow.Camera);
        Assert.Equal(orbit ? PreTodo180ConftFrame120
            : "A81B74AAB6188F19523BFA9822A59E630EF7D818DCBD56EB857B0BAF2BA520C0", Sha256Hex(level.Rgb));
        var before = (byte[])level.Rgb.Clone();

        level.PointTileRasterSuppressed = false;
        level.Render(flow.Camera);
        var after = (byte[])level.Rgb.Clone();
        var tiles = level.LastPointTiles.ToList();

        var shipped = PeriodicEmitterDefinition.FromPayload(
            Assert.Single(SpawnRecords("CONFT.MIS", 1), r => r.Column == 0x15).Payload)!;
        Assert.Equal(0, shipped.Unk5B); // flags8D 0: an opaque 0x60 tile
        Assert.Equal(0, shipped.Flags32 & 0x100); // the emitter-position path of func_80044260
        Assert.Equal(orbit ? 66 : 65, tiles.Count);
        Assert.Equal(tiles.Count, level.PeriodicParticleTiles);
        Assert.All(tiles, t =>
        {
            var emitter = level.PeriodicEmitters[t.Emitter];
            Assert.Equal(0x15, emitter.Column);
            Assert.Equal(1, emitter.Row);
            Assert.Equal(1, t.Size);
            Assert.False(t.Semi);
            Assert.Equal(0, t.Flags8D);
            Assert.True(t.Sz3 >= 0x100, $"shipped CONFT tile entered SZ3 < 0x100 window: SZ3=0x{t.Sz3:X}");
            Assert.Equal(LevelScene.PointTileOrderKey(t.Sz3), t.Key);
            Assert.Contains(emitter.ActiveParticles,
                n => (uint)((n.R << 16) | (n.G << 8) | n.B) == t.Colour && n.SizeTier == t.Size);
        });

        // Painter's order among the tiles: far key first, ties in queue order (LevelScene.DrawOrder).
        var lastTile = new Dictionary<(int X, int Y), uint>();
        foreach (var t in tiles.Select((t, i) => (t, i)).OrderByDescending(p => p.t.Key).ThenBy(p => p.i))
            for (int y = t.t.Y; y < t.t.Y + t.t.Size; y++)
                for (int x = t.t.X; x < t.t.X + t.t.Size; x++)
                    lastTile[(x, y)] = t.t.Colour;

        int changed = 0, covered = 0, alreadyTileColour = 0;
        for (int y = 0; y < LevelScene.Height; y++)
            for (int x = 0; x < LevelScene.Width; x++)
            {
                int o = (y * LevelScene.Width + x) * 3;
                uint was = (uint)((before[o] << 16) | (before[o + 1] << 8) | before[o + 2]);
                uint now = (uint)((after[o] << 16) | (after[o + 1] << 8) | after[o + 2]);
                bool hasTile = lastTile.TryGetValue((x, y), out uint colour);
                if (was != now)
                {
                    Assert.True(hasTile, $"pixel {x},{y} changed outside every queued tile");
                    Assert.Equal(colour, now);
                    changed++;
                }
                else if (hasTile)
                {
                    if (now == colour) alreadyTileColour++;
                    else covered++;
                }
            }
        // Todo 255b (retail owner-block placement basis): 54 orbit / 57 chase changed pixels
        // (52/54 pre-255b); the chase view queues 65 tiles instead of 66 orbit tiles (64 pre-255b).
        Assert.Equal(orbit ? 54 : 57, changed);
        Assert.Equal(lastTile.Count, changed + covered + alreadyTileColour);
        Assert.Equal(orbit ? PostTodo180ConftFrame120
            : "D35FD90A77184EF5CFCFAACDC313DA5DF3DB06072B388B4C5FFD2144B53EE041", Sha256Hex(after));
    }

    /// <summary>
    /// A 0x62 TILE carries neither a texture-page nor a draw-mode word, so a tile without the 0xE1
    /// word (<c>flags8D &amp; 0x08</c> alone, <c>gDrawObjectPointTiles.c:172-177</c>, 14 shipped records)
    /// blends with the semi-transparency mode the preceding packet of the ordering left in the GPU
    /// (<c>gSubmitRenderFrame.c:207-247</c>): a textured polygon's texture-page word or another
    /// tile's 0xE1 word. The CONFT replay's live emitters are switched alternately to
    /// <c>0x10</c> (own 0xE1 word, ABR 1) and <c>0x08</c> (bare) - the +0x8D byte
    /// <c>func_80044260</c> reads at draw time - and the frame is drawn twice. Through a recording
    /// sink, every semi-transparent flat triangle of a bare tile must carry the mode of the last
    /// texture-page or 0xE1 word before it in the stream, which is 1 after a 0x10 tile and 0 after
    /// the terrain, never a constant. Through the software raster, every pixel a tile changes must
    /// match the ordered blends over the same frame with the tile raster suppressed.
    /// </summary>
    [ConftTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void BareFlags8D08TileBlendsWithTheModeOfThePrecedingPacket(bool orbit)
    {
        var (flow, level) = OpenLevel(0, "CONFT.MIS");
        level.UseOrbitYawForTests = orbit;
        Replay(flow);
        Assert.NotEmpty(level.PeriodicEmitters);
        for (int i = 0; i < level.PeriodicEmitters.Count; i++)
            level.PeriodicEmitters[i].Flags8D = (i % 2 == 0) ? (byte)0x10 : (byte)0x08;

        var sink = new BlendRecordingSink();
        level.Sink = sink;
        level.Render(flow.Camera);
        level.Sink = null;
        var tiles = level.LastPointTiles.ToList();
        Assert.Equal(level.PeriodicParticleTiles, tiles.Count);
        Assert.NotEmpty(tiles);
        Assert.All(tiles, t => Assert.True(t.Semi));
        Assert.Contains(tiles, t => t.Flags8D == 0x10);
        Assert.Contains(tiles, t => t.Flags8D == 0x08);

        // GPU path: two consecutive semi-transparent flat triangles per tile. The painter's order
        // among the tiles is far key first, ties in queue order (LevelScene.DrawOrder), so the
        // i-th pair belongs to the i-th tile of that order.
        Assert.Equal(2 * tiles.Count, sink.SemiFlatCount);
        var drawOrder = tiles.Select((t, i) => (t, i)).OrderByDescending(p => p.t.Key).ThenBy(p => p.i).Select(p => p.t).ToList();
        var semiAbrs = new List<int>();
        int current = 0, texturedSeen = 0, nextTile = -1, inherited1 = 0, inherited0 = 0;
        foreach (var (textured, abr) in sink.Calls)
        {
            if (textured)
            {
                current = abr;
                texturedSeen++;
                continue;
            }
            if (abr < 0) continue; // opaque flat triangle (a beam quad): no mode word
            if (semiAbrs.Count % 2 == 0)
            {
                nextTile++;
                var tile = drawOrder[nextTile];
                if ((tile.Flags8D & 0x30) != 0)
                {
                    // The 0xE1 word is drawn right before its tile and sets the mode.
                    Assert.Equal((LevelScene.PointTileStyle(tile.Flags8D).DrawMode >> 5) & 3, (uint)abr);
                    current = abr;
                }
                else
                {
                    Assert.True(texturedSeen > 0, "a bare tile was drawn before any textured packet; the initial mode is not observable here");
                    Assert.Equal(current, abr);
                    if (abr == 1) inherited1++; else if (abr == 0) inherited0++;
                }
                Assert.Equal(abr, tile.Abr);
            }
            semiAbrs.Add(abr);
        }
        Assert.Equal(drawOrder.Count, nextTile + 1);
        _output.WriteLine($"tiles in draw order (flags8D, ABR): {string.Join(", ", drawOrder.Select(t => $"({t.Flags8D:X2},{t.Abr})"))}");
        // The bare tiles inherit both modes in this frame: a constant stand-in (the former ABR 0) is wrong.
        Assert.True(inherited1 > 0, "no bare tile followed a 0x10 tile's draw-mode word");
        Assert.True(inherited0 > 0, "no bare tile followed a textured packet of mode 0");

        // Software raster: the same frame with and without the tile raster.
        level.PointTileRasterSuppressed = true;
        level.Render(flow.Camera);
        var before = (byte[])level.Rgb.Clone();
        level.PointTileRasterSuppressed = false;
        level.Render(flow.Camera);
        var after = level.Rgb;
        Assert.Equal(drawOrder.Select(t => (t.X, t.Y, t.Abr)).OrderBy(a => a), level.LastPointTiles.Select(t => (t.X, t.Y, t.Abr)).OrderBy(a => a));

        // Todo 239: unlike the old projection, multiple translucent particles can now
        // contribute to one visible pixel. Blend each in submission order, starting at the
        // tile-free frame, and keep the original last-tile check for the orbit control.
        var blended = new Dictionary<(int X, int Y), uint>();
        foreach (var t in drawOrder)
            for (int y = t.Y; y < t.Y + t.Size; y++)
                for (int x = t.X; x < t.X + t.Size; x++)
                {
                    int o = (y * LevelScene.Width + x) * 3;
                    uint back = (uint)((before[o] << 16) | (before[o + 1] << 8) | before[o + 2]);
                    if (!orbit) back = blended.GetValueOrDefault((x, y), back);
                    blended[(x, y)] = BlendChannels(back, t.Colour, t.Abr);
                }
        int changed = 0, blendedAway = 0;
        for (int y = 0; y < LevelScene.Height; y++)
            for (int x = 0; x < LevelScene.Width; x++)
            {
                if (!blended.TryGetValue((x, y), out uint expected)) continue;
                int o = (y * LevelScene.Width + x) * 3;
                uint was = (uint)((before[o] << 16) | (before[o + 1] << 8) | before[o + 2]);
                uint now = (uint)((after[o] << 16) | (after[o + 1] << 8) | after[o + 2]);
                if (was != now)
                {
                    Assert.Equal(expected, now);
                    changed++;
                }
                else if (expected != was) blendedAway++; // covered by a nearer primitive
            }
        _output.WriteLine($"changed {changed}, covered {blendedAway}");
        Assert.True(changed > 0, "no tile pixel changed");
    }


    private static uint BlendChannels(uint back, uint front, int abr)
    {
        int Channel(int b, int f) => abr switch
        {
            0 => (b + f) >> 1,
            1 => Math.Min(255, b + f),
            2 => Math.Max(0, b - f),
            _ => Math.Min(255, b + (f >> 2)),
        };
        return (uint)((Channel((int)(back >> 16) & 0xFF, (int)(front >> 16) & 0xFF) << 16)
            | (Channel((int)(back >> 8) & 0xFF, (int)(front >> 8) & 0xFF) << 8)
            | Channel((int)back & 0xFF, (int)front & 0xFF));
    }

    /// <summary>
    /// The painter's pass as the GPU would receive it: every textured triangle by the ABR of its
    /// texture-page word, every flat triangle by the ABR it is drawn under (-1 when opaque).
    /// </summary>
    private sealed class BlendRecordingSink : IPrimitiveSink
    {
        public List<(bool Textured, int Abr)> Calls { get; } = new();
        public int SemiFlatCount { get; private set; }

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi) => Calls.Add((true, (tpage >> 5) & 3));

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue) => Calls.Add((false, -1));

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr)
        {
            Calls.Add((false, abr));
            SemiFlatCount++;
        }
    }

    /// <summary>
    /// <c>gDrawObjectPointTiles.c:228-230</c> masks <c>(SZ3 - 0x100) &amp; 0xFFFF</c> into the
    /// packet tag and <c>gSubmitRenderFrame.c:146-147, 198-201, 207-249, 362</c> compare that 24-bit
    /// field as an unsigned reverse-OT key. Tiles in the near window <c>[0x41, 0xFF]</c> therefore
    /// wrap to <c>[0xFF41, 0xFFFF]</c>, above <c>SZ3 = 0x200</c> (<c>0x0100</c>).
    /// </summary>
    [Theory]
    [InlineData(0x41, 0xFF41)]
    [InlineData(0x80, 0xFF80)]
    [InlineData(0xFF, 0xFFFF)]
    [InlineData(0x100, 0x0000)]
    [InlineData(0x200, 0x0100)]
    public void PointTileOrderKeyMasksSz3Minus0x100To16Bits(int sz3, int expectedKey)
    {
        Assert.Equal(expectedKey, LevelScene.PointTileOrderKey(sz3));
    }

    /// <summary>
    /// Pins the <c>SZ3 &lt; 0x100</c> ordering inversion in both submission directions: a tile at
    /// <c>SZ3 = 0x80</c> (masked key <c>0xFF80</c>, signed <c>-0x80</c>) versus a tile at
    /// <c>SZ3 = 0x200</c> (key <c>0x0100</c>) projecting to the same screen pixel. In retail's
    /// unsigned reverse ordering table (<c>gDrawObjectPointTiles.c:224-232</c>,
    /// <c>gSubmitRenderFrame.c:207-249, 362</c>), bucket <c>0xFF80</c> is drawn before bucket
    /// <c>0x0100</c>, so the <c>0x200</c> tile overwrites the <c>0x80</c> tile regardless of queue
    /// order. Removing the 16-bit mask inverts the comparison (<c>-0x80 &lt; 0x0100</c>) and fails.
    /// </summary>
    [ConftTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void PointTileAtSz30x80DrawsBefore0x200InBothSubmissionOrdersLikeRetail(bool submit0x80First)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.DrawMech = false;
        scene.ScenePropsDisabled = true;
        scene.TerrainSignsDisabled = true;
        var camera = new LevelCamera(Yaw: 0.0, Elevation: 0.0, Distance: 0x200);

        scene.Render(camera);
        int bgOffset = (40 * LevelScene.Width + 160) * 3;
        Assert.Equal((0, 0, 0), (scene.Rgb[bgOffset], scene.Rgb[bgOffset + 1], scene.Rgb[bgOffset + 2]));

        var tileNear = new PeriodicParticleNode
        {
            X4 = 0, Y6 = 40, Z8 = 0x80,
            R = 0xFF, G = 0x11, B = 0x22,
            W18 = 1 << 13,
        };
        var tileFar = new PeriodicParticleNode
        {
            X4 = 0, Y6 = 80, Z8 = 0x200,
            R = 0x11, G = 0x22, B = 0xFF,
            W18 = 1 << 13,
        };
        if (submit0x80First) tileNear.Next = tileFar;
        else tileFar.Next = tileNear;

        var emitter = new PeriodicParticleEmitter
        {
            PosX = scene.Eye.X,
            PosY = scene.Eye.Y,
            PosZ = scene.Eye.Z,
            Flags8D = 0,
            ActiveHead = submit0x80First ? tileNear : tileFar,
        };
        scene.RegisterPeriodicEmitter(emitter);

        var sink = new TileOrderRecordingSink();
        scene.Sink = sink;
        scene.Render(camera);
        scene.Sink = null;

        Assert.Equal(2, scene.LastPointTiles.Count);
        var recNear = Assert.Single(scene.LastPointTiles, t => t.Sz3 == 0x80);
        var recFar = Assert.Single(scene.LastPointTiles, t => t.Sz3 == 0x200);
        Assert.Equal((160, 40, 0xFF80), (recNear.X, recNear.Y, recNear.Key));
        Assert.Equal((160, 40, 0x0100), (recFar.X, recFar.Y, recFar.Key));

        // Each 1x1 opaque 0x60 tile emits two FlatTriangles spanning (160, 40)..(161, 41).
        var tileColours = sink.FlatCalls
            .Where(c => (c.X0 == 160 || c.X0 == 161) && c.Y0 == 40)
            .Select(c => (c.R, c.G, c.B))
            .ToArray();
        Assert.Equal(new (byte, byte, byte)[]
        {
            (0xFF, 0x11, 0x22), (0xFF, 0x11, 0x22),
            (0x11, 0x22, 0xFF), (0x11, 0x22, 0xFF),
        }, tileColours);

        scene.Render(camera);
        Assert.Equal((0x11, 0x22, 0xFF), (scene.Rgb[bgOffset], scene.Rgb[bgOffset + 1], scene.Rgb[bgOffset + 2]));
    }

    private sealed class TileOrderRecordingSink : IPrimitiveSink
    {
        public List<(int X0, int Y0, byte R, byte G, byte B)> FlatCalls { get; } = new();

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi) { }

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue) => FlatCalls.Add((x0, y0, red, green, blue));

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr) { }
    }

    // Re-pinned for the negative-heading start: the spawn reset now stores the func_800518A8 wall-test corners
    // (gResetCompoundEntityAnimation.c:142, gUpdateMorphBounds.c:129-130 into state + 0x10C) like
    // retail. The old zero history made the first gTestFootprintEdges call (gTestFootprintEdges.c:76)
    // trace each corner ray from the world origin, which hit a wall and pushed the CONFT walker
    // +0x24000 in X (468 units by frame 3); without that phantom push the walker stays on its spawn
    // point and the chase view moves with it. Zeroing only that history gives back every old digest.
    private const string PreTodo180ConftFrame120 =
        "9607AA6AEB2CD3241D81B9D50BB151E6265ABDD2E75B5AD802A9DF162B4F8721";
    // Re-pinned for todo 246 (one primary stream) and again for todo 260 (the invented per-beam
    // wobble-seed draw is gone): the particle draws follow the load, Sky Captain, map-zone and
    // Cfun-timer draws of the same stream; the tile-free digest above is unchanged, and restoring
    // the per-beam seed draw gives back the whole previous raster. Re-pinned again for todo 255b
    // (retail owner-block placement basis): the shipped kind-0x5D burst draws through its retail
    // anchor basis at the impact point; dropping the basis write restores the previous digest.
    private const string PostTodo180ConftFrame120 =
        "9F66E93758290ECEDB8C7558616F5FD4964D561A87AEBF915EA1CEBEE4679BD8";

    private static List<SpawnTableRecord> SpawnRecords(string mission, int row)
    {
        string path = Path.Combine(LevelTerrainTests.FindDisc()!, "PA", mission);
        return EnemySpawnTable.ScanBankRecords(File.ReadAllBytes(path), row);
    }

    /// <summary>
    /// The whole-feature-disable control: with no emitter registered, advanced or drawn, the
    /// replay reproduces the pre-todo-180 raster digests of <see cref="LevelSceneRasterGoldenTests"/>
    /// exactly, for both frame 0 and frame 120. Whatever the default path changes in those frames
    /// is therefore the point-tile pass alone. The OVMP frame-120 digest was re-pinned for todo 241
    /// together with the rest of that file: it now includes the spawned Csac units' obj+0x92/+0x93
    /// seed (<c>gInitEntityBase.c:116-117</c>), which no emitter switch touches. Record-driven camera: the
    /// chase projection no longer exposes any OVMP tile pixel (the record-driven view culls them
    /// all), so the OVMP chase tile-free hash now equals the live one; the CONFT chase frame still
    /// exposes 50 tile pixels.
    /// The OVMP orbit frame-0 digest was re-pinned for the captured-tower symptom with that file too: the type-0x24
    /// outpost pair now draws the platform on the child part's vertex 0 instead of both models
    /// unrotated at the record origin, and record 270 is the one outpost in that frame. No emitter
    /// switch touches it, so the control still isolates the point-tile pass.
    /// Todo 323 re-pinned the frame-120 digests once gUpdateObjectLights.c:84-95 colour stepping
    /// drained the replay's Square muzzle lights to (0,0,0) before frame 120.
    /// </summary>
    [ConftTheory]
    [InlineData(true, 0, "CONFT.MIS",
        "F4739454351EBE74C559CECC88884C15B689243261B0D94A915BC4B0B8CCE44A",
        "9607AA6AEB2CD3241D81B9D50BB151E6265ABDD2E75B5AD802A9DF162B4F8721")]
    [InlineData(false, 0, "CONFT.MIS",
        "70826077B1D0AE4C540E505E70C2A4049545A38FCD0248FC53B926CAEB73515F",
        "A81B74AAB6188F19523BFA9822A59E630EF7D818DCBD56EB857B0BAF2BA520C0")]
    [InlineData(true, 3, "OVMP.MIS",
        "DE8B52036A532A0243514ACCD3768E681E0BFC88D3161AD0617C9B5D1189D329",
        "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352")]
    [InlineData(false, 3, "OVMP.MIS",
        "82DE32DF66A0B04EF9EA89FF2D2749656074FE0E83D3C35BEEE3A294E3E3CB08",
        "CEBD7E119BC3941851F69AF24D49880A67CB41736934D9BFA57BBDA140A52DF8")]
    public void WholeFeatureDisableReproducesThePreTodo180RasterDigests(bool orbit, int zone, string mission,
        string expectedFrame0Hash, string expectedFrameNHash)
    {
        var (flow, level) = OpenLevel(zone, mission);
        level.UseOrbitYawForTests = orbit;
        level.PeriodicParticlesDisabled = true;

        level.Render(flow.Camera);
        Assert.Equal(expectedFrame0Hash, Sha256Hex(level.Rgb));

        Replay(flow);
        level.Render(flow.Camera);

        Assert.Equal(expectedFrameNHash, Sha256Hex(level.Rgb));
        Assert.Empty(level.PeriodicEmitters);
        Assert.Equal(0, level.PeriodicParticleTiles);
    }

    /// <summary>
    /// Todo 323 per-pin colour-stepping attribution (<c>gUpdateObjectLights.c:84-95</c> -&gt;
    /// <c>gStepObjectLightColor.c:29-56</c>) for the emitter-disabled replays above: freezing only
    /// object-light colour stepping (<see cref="LevelScene.ObjectLightColourSteppingDisabledForTests"/>)
    /// keeps the 8/22/22 column-0x14 packets at <c>0x3E20207F</c> (RGB 127,32,32) and reproduces
    /// each pre-colour-stepping frame-120 digest byte for byte, while production submits the same
    /// packet count drained to <c>0x3E000000</c> (RGB 0,0,0).
    /// </summary>
    [ConftTheory]
    [InlineData(false, 0, "CONFT.MIS", 16,
        "6637E357CB5D222AC7C4F2211BF316A37AB2518829A7C8BF1CC7CB684D402B17",
        "A81B74AAB6188F19523BFA9822A59E630EF7D818DCBD56EB857B0BAF2BA520C0")]
    [InlineData(true, 3, "OVMP.MIS", 22,
        "96302996AFF8E2D2A9177EE004527E415BF5C51C24C622FD87DFF8310E026E23",
        "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352")]
    [InlineData(false, 3, "OVMP.MIS", 22,
        "7D133F2C8FB2D3788F25BD1F4C37C3DB47E1DFDAB0132FA4FD8D5D6432CF5A16",
        "CEBD7E119BC3941851F69AF24D49880A67CB41736934D9BFA57BBDA140A52DF8")]
    public void ObjectLightColourSteppingAloneMovesTheWholeFeatureDisableFrame120Digests(
        bool orbit, int zone, string mission, int expectedPackets,
        string unsteppedFrame120Hash, string steppedFrame120Hash)
    {
        (string Frame0, string Frame120, uint[][] Packets) Run(bool steppingDisabled)
        {
            var (flow, level) = OpenLevel(zone, mission);
            level.UseOrbitYawForTests = orbit;
            level.PeriodicParticlesDisabled = true;
            level.ObjectLightColourSteppingDisabledForTests = steppingDisabled;
            level.Render(flow.Camera);
            string frame0 = Sha256Hex(level.Rgb);
            Replay(flow);
            level.Render(flow.Camera);
            Assert.Empty(level.PeriodicEmitters);
            Assert.Equal(0, level.PeriodicParticleTiles);
            return (frame0, Sha256Hex(level.Rgb), level.MapCellNodePackets.Select(p => (uint[])p.Clone()).ToArray());
        }

        var unstepped = Run(steppingDisabled: true);
        var stepped = Run(steppingDisabled: false);
        Assert.Equal(unstepped.Frame0, stepped.Frame0);
        Assert.Equal(unsteppedFrame120Hash, unstepped.Frame120);
        Assert.Equal(steppedFrame120Hash, stepped.Frame120);
        Assert.NotEqual(unstepped.Frame120, stepped.Frame120);
        Assert.Equal(expectedPackets, unstepped.Packets.Length);
        Assert.Equal(expectedPackets, stepped.Packets.Length);
        Assert.All(unstepped.Packets, p => Assert.Equal(0x3E20207Fu, p[1]));
        Assert.All(stepped.Packets, p => Assert.Equal(0x3E000000u, p[1]));
    }

    // ---------------------------------------------------------------------------------------------
    // flags1A & 0x100: the gGetObjectTransform block of the point-tile pass
    // ---------------------------------------------------------------------------------------------

    private const string M4A1Mission = "CW/M4A1.MIS";

    /// <summary>
    /// The owner block of a weapon-fire spawn in the port's shape: the arm instance for a muzzle
    /// spawn, the shot's flight basis otherwise (<c>gWeaponFireDispatch.c:283-296</c> hands the shot
    /// to gSpawnTypeAtOwner, whose anchor node points its <c>+0x34</c> shadow block at the owner's
    /// <c>+0x28</c>, <c>gCreateModelNode.c:175-181</c>). 37 degrees off the model Z axis keeps the
    /// rotated nodes away from the unrotated ones.
    /// </summary>
    private static Gte.Mat ShotOwnerBlock() => new(ShotMotion.FlightBasis(Shot.Aim(37.0)), 0, 0, 0);

    /// <summary>
    /// A kind-<c>0x5E</c> definition with <paramref name="flags32"/> at <c>+0x32</c>
    /// (<c>gInitSpawnMotionState.c:118</c> copies that word into the object's <c>+0x1A</c>) and a
    /// non-zero burst radius at <c>+0x5C</c> (object <c>+0xA0</c>,
    /// <c>gSpawnEmitterParticles.c:170-186</c>), so the nodes sit off the block origin and the
    /// block rotation moves them.
    /// </summary>
    private static byte[] RadialEmitterPayload(ushort flags32)
    {
        var payload = EmitterPayload(unk34: 5, unk36: 40, flags32: flags32);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x3E), 0x400); // heading
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x46), 0x1000); // life
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x4C), 0x400); // pitch low
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x4E), 0x400); // pitch high
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x50), 0x20);  // colour-delta scale
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x5C), 0x400); // burst radius
        return payload;
    }

    /// <summary>
    /// The kind-<c>0x5E</c> definition anchored to a fired shot: long-lived (127 periodic bursts at
    /// the <c>(0x100 * 75) &gt;&gt; 10 = 18</c>-tick interval, a <c>(0x8000 * 75) &gt;&gt; 14 = 150</c>-tick
    /// countdown at <c>+0x04</c> and child type <c>0x33</c> at <c>+0x06</c>, gInitSpawnMotionState.c:105-107)
    /// with <c>+0x32</c> bit <c>0x1000</c> clear, so an owner retirement must drain the live
    /// particles instead of retiring the emitter on the spot (gStepSpawnNodeTimers.c:131-141).
    /// </summary>
    private static byte[] AnchoredEmitterPayload()
    {
        var payload = EmitterPayload(unk28: 0x7F);
        payload[0x15] = 0x33;                                                    // child type
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x24), 0x8000);   // countdown source
        return payload;
    }

    /// <summary>
    /// Spawns one kind-<c>0x5E</c> record through the production factory of the M4A1 mission - the
    /// shipped record when <paramref name="payload"/> is null, else a full <c>0x60</c>-byte
    /// definition - at bank <paramref name="row"/> with <paramref name="ownerBlock"/> as the owner's
    /// transform block, registers the emitter with the scene's own spawn hook and renders one frame.
    /// <paramref name="withOwner"/> and <paramref name="withBlock"/> pick the three owner cases:
    /// owner plus block, no owner, and an owner whose request carries no block.
    /// </summary>
    private static (LevelScene Scene, PeriodicParticleEmitter Emitter, List<(int X, int Y, int Z)> Tiles)
        RenderSpawnedEmitter(byte[] mission, byte[]? payload, byte column, Gte.Mat ownerBlock, int offset,
            bool withOwner = true, bool withBlock = true, int row = 1)
    {
        var factory = payload is null
            ? SpawnTableFactory.FromMission(mission)
            : new SpawnTableFactory(new[]
            {
                new SpawnTableRecord(PeriodicParticleEmitter.KindByte, column, 0, row, payload),
            });
        factory.Random = () => 0x12345678u;
        var scene = new LevelScene(Path.Combine(LevelTerrainTests.FindDisc()!, M4A1Mission));
        var (mx, my, mz) = scene.MechWorld;
        var at = (mx + offset, my, mz + offset);
        var created = new List<SpawnedTableObject>();
        var outcome = factory.SpawnTypeAtOwner(column, row, at, new[] { (at.Item1, at.Item3) }, created,
            owner: withOwner ? at : null, ownerBlock: withOwner && withBlock ? ownerBlock.W : null);
        Assert.True(SpawnTableFactory.IsCreated(outcome), outcome.ToString());
        var emitter = Assert.Single(created).PeriodicEmitter!;
        scene.RegisterPeriodicEmitter(emitter);
        scene.Render(new LevelCamera());
        Assert.Equal(scene.PeriodicParticleTiles, scene.LastPointTiles.Count);
        return (scene, emitter, scene.LastPointTiles.Select(t => (t.X, t.Y, t.Sz3)).ToList());
    }

    /// <summary>
    /// <c>gDrawObjectPointTiles.c:57-105</c>: with <c>flags1A &amp; 0x100</c> the C builds the GTE
    /// matrix from the block <c>gGetObjectTransform</c> returns - camera rotation composed with the
    /// block's basis, translation from the block position (<c>:84-105</c>,
    /// <c>func_8001006C(slot, sp+0x10, 3)</c> rotates the basis rows) - and the node words at
    /// <c>+0x04..+0x08</c> stay the rtps vertex, so the block rotation turns each node around the
    /// block origin. Without the flag (<c>:108-158</c>) only the camera rotation and the object
    /// position <c>+0x28..+0x30</c> enter and the node stays unrotated.
    /// </summary>
    [MissionFact(M4A1Mission)]
    public void NodesRotateByTheOwnerBlockOnlyWithFlags1A0x100()
    {
        byte[] mission = File.ReadAllBytes(RetailMissions.Find(M4A1Mission)!);
        var flagged = RadialEmitterPayload(0x100);
        var unflagged = RadialEmitterPayload(0x0000);

        var (_, flaggedRotated, rotatedTiles) =
            RenderSpawnedEmitter(mission, flagged, 0x61, ShotOwnerBlock(), 0x900);
        var (_, flaggedPlain, plainTiles) =
            RenderSpawnedEmitter(mission, flagged, 0x61, Gte.Mat.Identity(0, 0, 0), 0x900);
        var (_, unflaggedRotated, unflaggedRotatedTiles) =
            RenderSpawnedEmitter(mission, unflagged, 0x61, ShotOwnerBlock(), 0x900);
        var (_, unflaggedPlain, unflaggedPlainTiles) =
            RenderSpawnedEmitter(mission, unflagged, 0x61, Gte.Mat.Identity(0, 0, 0), 0x900);

        Assert.Equal((ushort)0x0100, flaggedRotated.Flags1A);
        Assert.Equal((ushort)0x0000, unflaggedRotated.Flags1A);
        Assert.True(flaggedRotated.HasOwner);
        // The block the wiring recorded is the owner's: the shot basis, at the spawn position.
        Assert.Equal(ShotOwnerBlock().W, flaggedRotated.OwnerBlock[..9]);
        Assert.Equal(flaggedRotated.OwnerBlock[..9], unflaggedRotated.OwnerBlock[..9]);
        // The nodes really sit off the block origin, so the rotation acts on them.
        Assert.All(flaggedRotated.ActiveParticles, n => Assert.NotEqual((0, 0, 0), (n.X4, n.Y6, n.Z8)));

        // Flags1A & 0x100 taken: 5 nodes of size tier 7, every one rotated by the 37-degree block.
        Assert.Equal(5, rotatedTiles.Count);
        Assert.All(rotatedTiles, t => Assert.Equal((108, 117, 0x1DEE), t));
        // The same record with the identity block: the unrotated projection of the same nodes.
        Assert.Equal(5, plainTiles.Count);
        Assert.All(plainTiles, t => Assert.Equal((210, 175, 0x19B0), t));
        Assert.NotEqual(plainTiles, rotatedTiles);

        // Flags1A & 0x100 not taken: the block basis is ignored, rotated or not.
        Assert.Equal(5, unflaggedPlainTiles.Count);
        Assert.All(unflaggedPlainTiles, t => Assert.Equal((210, 175, 0x19B0), t));
        Assert.Equal(unflaggedPlainTiles, unflaggedRotatedTiles);
        Assert.NotEqual(Gte.Mat.Identity(0, 0, 0).W, unflaggedRotated.OwnerBlock[..9]);
    }

    /// <summary>
    /// The one shipped record with <c>flags1A &amp; 0x100</c> (M4A1, bank 0, column <c>0x61</c> - todo
    /// 314: it is a standalone-Cact definition and installs at row 0 under retail loading,
    /// <c>gLoadActorChunk.c:121-144</c> while <c>gSpawnTableRow == 0</c>; the raw scan had bled it into
    /// bank 1): its 80 nodes carry a zero offset (<c>+0x5C</c> is 0, so
    /// <c>gSpawnEmitterParticles.c:170-173</c> stores <c>0, 0, 0</c>), so the block rotation turns them
    /// around themselves and the tile is the block origin. The block position equals the emitter
    /// position for a table spawn (<c>gSpawnObjectFromTable.c:368-381</c> copies the placement block
    /// over <c>+0x34</c>), so the 0x1FFFF cull measures the same point either way; the frame still
    /// shows the emitted tiles because the draw now places the nodes relative to the block instead of
    /// adding the block position a second time.
    /// </summary>
    [MissionFact(M4A1Mission)]
    public void ShippedM4A1Column61RecordDrawsItsNodesAtTheOwnerBlockThroughTheFramePath()
    {
        byte[] mission = File.ReadAllBytes(RetailMissions.Find(M4A1Mission)!);
        // Bank 0 holds a second column-0x61 record, so select the flags1A-0x100 one.
        var record = EnemySpawnTable.ScanBankRecords(mission, 0).Single(r =>
            r.Column == 0x61 && (BinaryPrimitives.ReadUInt16LittleEndian(r.Payload.AsSpan(0x32)) & 0x100) != 0);
        Assert.Equal(PeriodicParticleEmitter.KindByte, record.Kind);
        Assert.Equal((ushort)0x0100, BinaryPrimitives.ReadUInt16LittleEndian(record.Payload.AsSpan(0x32)));
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(record.Payload.AsSpan(0x5C)));

        var (_, emitter, tiles) = RenderSpawnedEmitter(mission, null, 0x61, ShotOwnerBlock(), 0x900, row: 0);

        Assert.Equal(80, emitter.ActiveCount);
        Assert.All(emitter.ActiveParticles, n => Assert.Equal((0, 0, 0), (n.X4, n.Y6, n.Z8)));
        Assert.Equal(80, tiles.Count);
        Assert.All(tiles, t => Assert.Equal((171, 134, 0x1C92), t));

        // The 0x1FFFF cut measures the block position: the same record spawned 0x30000 units away
        // from the view anchor queues no tile, although its own player-range gate passed.
        var (fartherScene, farther, fartherTiles) =
            RenderSpawnedEmitter(mission, null, 0x61, ShotOwnerBlock(), 0x30000, row: 0);
        Assert.True(farther.ActiveCount > 0);
        Assert.Empty(fartherTiles);
        Assert.Equal(0, fartherScene.PeriodicParticleTiles);
    }

    /// <summary>
    /// <c>gGetObjectTransform</c> never answers an identity block at the world origin: an owned spawn
    /// whose request carries no basis still culls on the owner position, the point the object
    /// position <c>+0x28..+0x30</c> gave before the owner block existed. The shipped
    /// <c>flags1A &amp; 0x100</c> record (M4A1 bank 0, column <c>0x61</c>) queues its 80 tiles for
    /// owner plus block, for no owner and for an owner without a block; without the factory's
    /// owner-position fallback the third case keeps <c>(0,0,0)</c> and queues none.
    /// </summary>
    [MissionFact(M4A1Mission)]
    public void OwnedSpawnWithoutAnOwnerBlockCullsOnTheOwnerPosition()
    {
        byte[] mission = File.ReadAllBytes(RetailMissions.Find(M4A1Mission)!);

        var (_, withBlockEmitter, withBlockTiles) =
            RenderSpawnedEmitter(mission, null, 0x61, ShotOwnerBlock(), 0x900, row: 0);
        var (_, noOwnerEmitter, noOwnerTiles) =
            RenderSpawnedEmitter(mission, null, 0x61, ShotOwnerBlock(), 0x900, withOwner: false, row: 0);
        var (scene, noBlockEmitter, noBlockTiles) =
            RenderSpawnedEmitter(mission, null, 0x61, ShotOwnerBlock(), 0x900, withBlock: false, row: 0);

        Assert.True(withBlockEmitter.HasOwner);
        Assert.False(noOwnerEmitter.HasOwner);
        Assert.True(noBlockEmitter.HasOwner);
        // The third case records the owner position under the identity rotation, not the origin.
        var (mx, my, mz) = scene.MechWorld;
        Assert.Equal(new[] { mx + 0x900, my, mz + 0x900 }, noBlockEmitter.OwnerBlock[9..12]);
        Assert.Equal(Gte.Mat.Identity(0, 0, 0).W[..9], noBlockEmitter.OwnerBlock[..9]);
        // A supplied block still wins unchanged.
        Assert.Equal(ShotOwnerBlock().W, withBlockEmitter.OwnerBlock[..9]);

        // The same non-zero tile count for all three.
        Assert.Equal(80, withBlockEmitter.ActiveCount);
        Assert.Equal(80, withBlockTiles.Count);
        Assert.Equal(withBlockTiles, noOwnerTiles);
        Assert.Equal(withBlockTiles, noBlockTiles);
    }

    /// <summary>
    /// The <see cref="LevelWeapons"/> wiring of the owner block. An owned weapon-effect spawn reaches
    /// its emitter through <c>SpawnEffect</c>'s <c>CreateFromTable</c> call, which hands the owner basis
    /// it already built for the ribbon emitter to gSpawnTypeAtOwner, and <c>SyncPeriodicEmitters</c>
    /// then re-reads the live shot every frame. No shipped weapon spawns the disc's one
    /// <c>flags1A &amp; 0x100</c> record (M4A1 bank 0, column <c>0x61</c>; see the board file's
    /// <c>## Open</c>), so the test installs that record's shape - kind <c>0x5E</c> with
    /// <c>+0x32 = 0x0100</c> - at the secondary column of the shipped weapon <c>0x13</c>, whose
    /// effect spawn is owned by the projectile it just created.
    /// </summary>
    [ConftFact]
    public void WeaponEffectSpawnCarriesTheShotBasisAndTheSyncFollowsTheLiveShot()
    {
        var (_, scene) = OpenLevel(0, "CONFT.MIS");
        var weapons = scene.Weapons!;
        weapons.SpawnFactory = new SpawnTableFactory(new[]
        {
            new SpawnTableRecord(PeriodicParticleEmitter.KindByte, 0x6E, 0, 1, RadialEmitterPayload(0x0100)),
        });
        weapons.SpawnFactory.Random = () => 0x12345678u;
        weapons.Equip(new byte[] { 0x13, 1, 0 });
        Assert.Equal(0x6E, weapons.RecordOf(0)!.HalfA.SecondaryColumn);

        Assert.Equal(1, weapons.Advance(scene.Walker!, scene.Parts, WeaponInput.PrimaryMask));

        var shot = Assert.Single(weapons.Shots);
        var effect = Assert.Single(weapons.EffectSpawns);
        Assert.Equal((0x6E, shot), (effect.Column, effect.AnchorShot));
        var emitter = Assert.IsType<PeriodicParticleEmitter>(effect.PeriodicEmitter);
        Assert.Equal((ushort)0x0100, emitter.Flags1A);
        Assert.True(emitter.HasOwner);
        // The block gGetObjectTransform walks to: the shot's flight basis, not the identity, and its
        // position at the muzzle rather than a bare translation.
        Assert.Equal(ShotMotion.FlightBasis(shot.Direction), emitter.OwnerBlock[..9]);
        Assert.NotEqual(Gte.Mat.Identity(0, 0, 0).W[..9], emitter.OwnerBlock[..9]);
        var spawnAt = (shot.X, shot.Y, shot.Z);
        Assert.Equal(new[] { spawnAt.X, spawnAt.Y, spawnAt.Z }, emitter.OwnerBlock[9..12]);

        // The re-sync reads the live shot: the block translation follows it away from the spawn point.
        weapons.AdvanceShots(4);
        var moved = Assert.Single(weapons.Shots);
        Assert.NotEqual(spawnAt, (moved.X, moved.Y, moved.Z));
        weapons.SyncPeriodicEmitters(RetailClock.TicksPerFrame, advanceStandalone: false, null);
        Assert.Equal(new[] { moved.X, moved.Y, moved.Z }, emitter.OwnerBlock[9..12]);
        Assert.Equal(ShotMotion.FlightBasis(moved.Direction), emitter.OwnerBlock[..9]);
    }

    /// <summary>
    /// The owner-retirement transition through the scene instead of a direct call: the shipped weapon
    /// <c>0x13</c> fires a shot that carries its kind-<c>0x5E</c> secondary spawn, the shot dies on its
    /// leash through <see cref="LevelWeapons.AdvanceShots"/>, and the scene's own
    /// <see cref="LevelWeapons.SyncPeriodicEmitters"/> (the call of
    /// <c>LevelSceneParticles.AdvancePeriodicEmitters</c>) retires the emitter owner through
    /// <c>gStepSpawnNodeTimers.c:131-141</c>. That retirement is the full <c>func_8003CA80</c>
    /// (<c>gRetireSpawnSlot.c:41-52</c>, host <c>tests/host/leaf_thirty_harness.c:609-639</c>,
    /// <c>@leaf 8003CA80</c>): message 7, <c>Unk07 (+0x07) = -1</c>, <c>IntervalTicks (+0x14) = 0</c>,
    /// <c>Unk06 (+0x06) = 0</c>, <c>Unk04 (+0x04) = -1</c> and <c>Flags0F (+0x0F) |= 2</c>, keeping an
    /// unrelated flag bit. <c>+0x32</c> bit <c>0x1000</c> stays clear, so only the teardown branch
    /// runs and the live particles still drain (<c>gStepSpawnNodeTimers.c:131-141</c> raises bit 0
    /// only with that flag); the assertions run right after the synchronization, before any further
    /// emitter tick could hide a missed reset.
    /// </summary>
    [ConftFact]
    public void ShotRetirementThroughAdvanceShotsResetsTheAnchoredEmitterThroughTheSceneSync()
    {
        var (_, scene) = OpenLevel(0, "CONFT.MIS");
        var weapons = scene.Weapons!;
        weapons.SpawnFactory = new SpawnTableFactory(new[]
        {
            new SpawnTableRecord(PeriodicParticleEmitter.KindByte, 0x6E, 0, 1, AnchoredEmitterPayload()),
        });
        weapons.SpawnFactory.Random = () => 0x12345678u;
        weapons.Equip(new byte[] { 0x13, 1, 0 });
        Assert.Equal(0x6E, weapons.RecordOf(0)!.HalfA.SecondaryColumn);

        Assert.Equal(1, weapons.Advance(scene.Walker!, scene.Parts, WeaponInput.PrimaryMask));

        var shot = Assert.Single(weapons.Shots);
        var effect = Assert.Single(weapons.EffectSpawns);
        Assert.Equal((0x6E, shot), (effect.Column, effect.AnchorShot));
        var emitter = Assert.IsType<PeriodicParticleEmitter>(effect.PeriodicEmitter);
        Assert.Equal((ushort)0x0000, emitter.Flags1A); // the drain branch, not the immediate retire
        Assert.True(emitter.HasOwner);

        // Distinguishing pre-retirement values, seeded once the owner link above holds: a long-lived
        // emitter (127 bursts, 18-tick interval, 150-tick countdown, child type 0x33), so every field
        // func_8003CA80 writes differs from its reset value. Flags0F bit 0x10 belongs to no timer
        // branch of func_8003CAE4, so a flags assignment instead of the OR would drop it.
        emitter.Flags0F |= 0x10;
        byte flagsBefore = emitter.Flags0F;
        Assert.Equal(0, flagsBefore & 2);
        Assert.Equal(0x33, emitter.Unk06);
        Assert.Equal((short)150, emitter.Unk04);
        Assert.Equal(127, emitter.Unk07);
        Assert.Equal((short)18, emitter.IntervalTicks);

        // Retire the shot the way the level does, one 60 Hz frame at a time. Nothing touches the
        // emitter until the scene's synchronization runs.
        int frames = 0;
        while (weapons.Shots.Count > 0 && frames++ < 600) weapons.AdvanceShots(1);
        Assert.Empty(weapons.Shots);
        Assert.True(shot.Expired);
        Assert.Single(weapons.EffectSpawns);
        Assert.False(emitter.OwnerRetired);
        Assert.False(emitter.IsRetired);

        weapons.SyncPeriodicEmitters(RetailClock.TicksPerFrame, advanceStandalone: false, null);

        Assert.True(emitter.OwnerRetired);
        Assert.Equal(-1, emitter.Unk04);
        Assert.Equal(0, emitter.Unk06);
        Assert.Equal(-1, emitter.Unk07);
        Assert.Equal((short)0, emitter.IntervalTicks);
        Assert.Equal((byte)(flagsBefore | 2), emitter.Flags0F);
        Assert.Equal(0, emitter.Flags0F & 1);
        // The drain-branch entry stays registered until its live particles are gone.
        Assert.Same(emitter, Assert.Single(weapons.EffectSpawns).PeriodicEmitter);
    }

    /// <summary>
    /// Census of the shipped weapon seam for the <c>flags1A &amp; 0x100</c> owner-block path (todo 255
    /// item 3). Exactly one shipped kind-<c>0x5E</c> record carries the bit - M4A1 bank 0 column
    /// <c>0x61</c> (<c>flags32 = 0x0100</c>; the reassembly: the standalone-Cact definition installs at
    /// row 0, <c>gLoadActorChunk.c:121-144</c>, where the raw scan had bled it into bank 1) - and no
    /// shipped weapon half names that column, so the
    /// branch stays covered by the installed shape of
    /// <see cref="WeaponEffectSpawnCarriesTheShotBasisAndTheSyncFollowsTheLiveShot"/>: no shipped seam
    /// spawns the <c>0x100</c> record with an owner.
    /// </summary>
    [ConftFact]
    public void ShippedFlags1A0x100EmitterRecordIsTheM4A1Column61AndNoWeaponHalfNamesIt()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        int records = 0, halves = 0, seamHalves = 0;
        var flagged = new List<string>();
        var seamColumns = new SortedSet<int>();
        bool anyHalfNames61 = false;
        foreach (var path in Directory.GetFiles(disc, "*.MIS", SearchOption.AllDirectories).OrderBy(p => p))
        {
            string name = Path.GetFileName(path);
            var bytes = File.ReadAllBytes(path);
            var emitterColumns = new HashSet<byte>();
            for (int row = 0; row < 2; row++)
                foreach (var record in EnemySpawnTable.ScanBankRecords(bytes, row))
                {
                    if (record.Kind != PeriodicParticleEmitter.KindByte) continue;
                    records++;
                    emitterColumns.Add(record.Column);
                    var def = PeriodicEmitterDefinition.FromPayload(record.Payload)!;
                    if ((def.Flags32 & 0x100) != 0)
                        flagged.Add($"{name} bank {row} column 0x{record.Column:X2}");
                }
            // The player's slots come from the registry (payload 0x63), the actor weapons from the
            // fired-shot parse; union both, then test the two column bytes the fire path reads.
            var file = new MisFile(path);
            var defs = WeaponCatalog.LoadRegistry(file).Values.SelectMany(r =>
                r.HalfB is null ? new[] { r.HalfA } : new[] { r.HalfA, r.HalfB }).ToList();
            defs.AddRange(WeaponCatalog.Load(file));
            foreach (var half in defs)
            {
                halves++;
                if (half.SecondaryColumn == 0x61 || half.ObjWord0E == 0x61) anyHalfNames61 = true;
                foreach (int column in new[] { half.SecondaryColumn, half.ObjWord0E })
                    if (column != 0 && emitterColumns.Contains((byte)column))
                    {
                        seamHalves++;
                        seamColumns.Add(column);
                    }
            }
        }
        _output.WriteLine($"census: 5E records {records}, halves {halves}, seam halves {seamHalves}, " +
            $"seam columns {string.Join(",", seamColumns.Select(c => $"0x{c:X2}"))}, " +
            $"flagged {string.Join("; ", flagged)}");
        Assert.Equal(431, records);
        Assert.Equal(new[] { "M4A1.MIS bank 0 column 0x61" }, flagged);
        Assert.False(anyHalfNames61, "a shipped weapon half names the flags1A-0x100 record's column");
        // Every column a shipped half names that resolves to a kind-0x5E record of the same mission.
        Assert.Equal(new[] { 0x15, 0x1B, 0x20, 0x2D, 0x35, 0x8E, 0x9E }, seamColumns.ToArray());
        Assert.DoesNotContain(0x61, seamColumns.ToArray());
    }

    /// <summary>
    /// The shipped CONFT frame 120 through the production replay: every queued point tile is the
    /// opaque <c>0x60</c> packet of <c>gDrawObjectPointTiles.c:173-177</c> (<c>flags8D</c> without
    /// <c>0x08</c>, so the <c>lui $t2, 0x6000</c> of the branch's delay slot survives and no
    /// <c>0xE1</c> draw-mode word is emitted). No tile of the frame is semi-transparent, so none
    /// inherits a blend mode and the retail ordering-table bucketing
    /// (<c>gSubmitRenderFrame.c:207-249</c>) cannot change one, whatever order it produces: the
    /// measured order deviation below is invisible in this frame.
    /// <para>
    /// The order deviation itself: the port orders the 65 tiles by descending <c>Key</c> with
    /// submission-order ties, retail buckets the same 16-bit depth field
    /// (<c>0x03000000 | ((SZ3 - 0x100) &amp; 0xFFFF)</c>, <c>gDrawObjectPointTiles.c:228-232</c>) into
    /// <c>((depth - min) &gt;&gt; shift) + 1</c> and links each new packet in front of the bucket head,
    /// so equal depths draw in reverse submission order. Todo 255b (retail owner-block placement
    /// basis) moves the shipped kind-0x5D emitters to their retail anchor: 65 queued tiles, 64
    /// distinct keys and one equal-key pair (64 tiles, 61 keys, three pairs pre-255b); the tie
    /// group lies on distinct 1x1 pixels, so neither tie-break moves a pixel.
    /// </para>
    /// </summary>
    [ConftFact]
    public void ConftFrame120PointTilesAreAllOpaqueSoTheRetailBucketOrderCannotChangeThem()
    {
        var (flow, level) = OpenLevel(0, "CONFT.MIS");
        Replay(flow);
        level.Render(flow.Camera);
        var tiles = level.LastPointTiles.ToList();

        Assert.Equal(65, tiles.Count);
        Assert.All(tiles, t => Assert.Equal(0x00, t.Flags8D));
        Assert.All(tiles, t => Assert.False(t.Semi));
        Assert.All(tiles, t => Assert.Equal(0, t.Abr));
        Assert.All(tiles, t => Assert.Equal(LevelScene.PointTileOrderKey(t.Sz3), t.Key));
        Assert.All(tiles, t => Assert.Equal(1, t.Size));

        // Todo 255b: 65 queued tiles, 64 distinct keys and one equal-key pair (64/61/three pairs
        // pre-255b); the tie group still lies on distinct pixels.
        Assert.Equal(64, tiles.Select(t => t.Key).Distinct().Count());
        var ties = tiles.GroupBy(t => t.Key).Where(g => g.Count() > 1).ToList();
        Assert.Equal(1, ties.Count);
        Assert.Equal(new[] { 2 }, ties.Select(g => g.Count()).ToArray());
        foreach (var tie in ties)
            Assert.Equal(tie.Count(), tie.Select(t => (t.X, t.Y)).Distinct().Count());
        _output.WriteLine($"CONFT frame 120 point tiles: {tiles.Count}, distinct keys " +
            $"{tiles.Select(t => t.Key).Distinct().Count()}, tie pairs " +
            $"{string.Join(", ", ties.Select(g => $"0x{g.Key:X4}"))}");
    }

    /// <summary>
    /// Todo 255 item 5: the retail free count of <c>gGuardEffectPoolMessage</c> is live pool cursor
    /// headroom, not an accounting word. <c>gGuardEffectPoolMessage.c:43-45</c> divides the cursors
    /// themselves: <c>(gPrimPoolEnd - gPrimPoolNext) / 52 - 50</c> against <c>+0x0A</c> and
    /// <c>(gPacketLimit - gPacketCursor) / 4 / 7 - 50</c> against <c>+0x08</c>. The window is the one
    /// <c>gAllocateRenderBuffers</c> installs for the mission (<c>gInitializeMissionModule.c:198</c>
    /// calls <c>func_8001B2C8(0x898, 0x400)</c>): <c>gFrameBlockCount = 0x898</c> 0x34-byte prim
    /// blocks (<c>gAllocateRenderBuffers.c:73</c>, bounds at <c>:100-106</c>) and
    /// <c>gNodeCapacity = 0x400</c> 0x1C-byte packet blocks (<c>:75</c>, bounds at <c>:108-112</c>),
    /// each bound one block short of the end.
    /// <para>
    /// Only a draw command moves either cursor (<c>gEmitFlatQuad.c:49</c>,
    /// <c>gEmitTexturedQuadPacket.c:62</c>, <c>gDrawObjectPointTiles.c:184-201</c>,
    /// <c>gEmitFontGlyphSprite.c:91</c>, ...), and <c>gSubmitRenderFrame.c:383-398</c> resets both
    /// bases and cursors at the end of every submitted frame, so a guard call - the first statement
    /// of every <c>func_80044610</c> message, which runs in the entity world tick and not in a draw
    /// pass (<c>gHandlePeriodicEffect.c:64</c>) - sees the full frame-start window. The 50-slot
    /// margin subtraction only wraps once fewer than 50 slots are free, which needs 2150 allocated
    /// prim blocks or 974 allocated packet blocks before the guard runs.
    /// </para>
    /// </summary>
    [Fact]
    public void MissionFrameStartHeadroomIs2199PrimAnd1023PacketSlots()
    {
        // 0x898 0x34-byte blocks starting at gPrimPoolNext, the last usable one at gPrimPoolEnd.
        Assert.Equal(2199, (0x898 - 1) * 0x34 / 52);
        // 0x400 0x1C-byte blocks from gPacketCursor to gPacketLimit.
        Assert.Equal(1023, (0x400 - 1) * 0x1C / 4 / 7);
        // What one message-0 burst may still request at that window (gGuardEffectPoolMessage.c:44-45
        // subtracts 50 from each division result).
        Assert.Equal(50, PeriodicParticlePoolState.GuardMargin);
        Assert.Equal(2149, (0x898 - 1) * 0x34 / 52 - 50);
        Assert.Equal(973, (0x400 - 1) * 0x1C / 4 / 7 - 50);
    }

    /// <summary>
    /// The shipped census of the item-5 question: every kind-<c>0x5E</c> record of the disc through
    /// the production <see cref="PeriodicParticleEmitter.Allocate"/> and
    /// <see cref="PeriodicParticleEmitter.OnMessage"/>, against the frame-start headroom of the two
    /// mission pools (<see cref="MissionFrameStartHeadroomIs2199PrimAnd1023PacketSlots"/>).
    /// <para>
    /// The request of a message-0 burst is <c>+0x0A</c> / <c>+0x08</c> of the effect object, i.e.
    /// <see cref="PeriodicParticleEmitter.Phase"/> and <see cref="PeriodicParticleEmitter.Period"/>
    /// (<c>gGuardEffectPoolMessage.c:44-45</c>). The period is the clamped pool capacity
    /// (<c>gSetupParticleEmitter.c:123-145</c>, capped at 0x2BC) doubled when <c>flags8D &amp; 0x30</c>
    /// (<c>gAllocPeriodicParticleEmitter.c:57-62</c>); the phase is 0 from the allocation and after
    /// every admitted burst (<c>gHandlePeriodicEffect.c:80-81</c>). The largest shipped request must
    /// stay under both margins, so no shipped guard call can tell the retail headroom from the
    /// port's unwritten placeholder and none can reach the wrap.
    /// </para>
    /// </summary>
    [RetailFact]
    public void EveryShippedKind5ERequestIsAdmittedAtTheRetailFrameStartHeadroom()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var headroom = new PeriodicParticlePoolState { PrimPoolFreeSlots = 2199, PacketPoolFreeSlots = 1023 };
        var placeholder = new PeriodicParticlePoolState();
        int records = 0, doubled = 0, refused = 0, differing = 0;
        int maxBasePeriod = 0, maxPeriod = 0;
        string maxRecord = "";
        foreach (var path in Directory.GetFiles(disc, "*.MIS", SearchOption.AllDirectories).OrderBy(p => p))
        {
            string name = Path.GetFileName(path);
            var bytes = File.ReadAllBytes(path);
            for (int row = 0; row < 2; row++)
                foreach (var record in EnemySpawnTable.ScanBankRecords(bytes, row))
                {
                    if (record.Kind != PeriodicParticleEmitter.KindByte) continue;
                    records++;
                    var def = PeriodicEmitterDefinition.FromPayload(record.Payload)!;
                    var emitter = PeriodicParticleEmitter.Allocate(def);
                    Assert.NotNull(emitter);
                    if ((emitter.Flags8D & 0x30) != 0) doubled++;
                    if (emitter.BasePeriod > maxBasePeriod) maxBasePeriod = emitter.BasePeriod;
                    if (emitter.Period > maxPeriod)
                    {
                        maxPeriod = emitter.Period;
                        maxRecord = $"{name} bank {row} column 0x{record.Column:X2}";
                    }
                    Assert.Equal(0, emitter.Phase);
                    // 1 = admitted, 0 = refused, exactly the C's `return 1` early exit inverted.
                    int atHeadroom = emitter.OnMessage(0, headroom);
                    int atPlaceholder = emitter.OnMessage(0, placeholder);
                    if (atHeadroom != 1) refused++;
                    if (atHeadroom != atPlaceholder) differing++;
                }
        }
        _output.WriteLine($"shipped kind-0x5E census: records {records}, flags8D-0x30 doubled {doubled}, " +
            $"max basePeriod {maxBasePeriod}, max period {maxPeriod} ({maxRecord}), " +
            $"refused at the 2199/1023 headroom {refused}, verdicts differing from the placeholder {differing}");
        Assert.Equal(431, records);
        Assert.Equal(90, doubled);
        Assert.Equal(310, maxBasePeriod);
        // 0x2BC is the clamp (gSetupParticleEmitter.c:123-130), so the doubled period can reach 1400
        // in principle; the shipped maximum stays under the 973-slot packet margin, and the phase is
        // 0 against the 2149-slot prim margin.
        Assert.Equal(620, maxPeriod);
        Assert.Equal(0, refused);
        Assert.Equal(0, differing);
    }

    /// <summary>
    /// The production frame does not write either pool free count: after the shipped CONFT replay has
    /// registered, stepped and drawn its kind-<c>0x5E</c> emitters, both words still equal the value a
    /// fresh <see cref="PeriodicParticlePoolState"/> carries. That is the measured reason item 6 of
    /// todo 255 is not taken: a faithful accounting would have to carry the two 0x34 / 0x1C pools of
    /// <c>gAllocateRenderBuffers.c:78-112</c> and every draw command of the frame that moves their
    /// cursors, and the port keeps no packet stream. The assertion is deliberately written against a
    /// fresh state, not against the literal placeholder, so wiring the accounting forces this test and
    /// the todo entry to be revisited together.
    /// </summary>
    [ConftFact]
    public void ConftReplayNeverWritesTheFramePoolFreeSlots()
    {
        var fresh = new PeriodicParticlePoolState();
        var (flow, level) = OpenLevel(0, "CONFT.MIS");
        Replay(flow);
        level.Render(flow.Camera);

        Assert.True(level.PeriodicEmitters.Count > 0, "the replay's weapon fire creates 0x5E emitters");
        Assert.Equal(fresh.PrimPoolFreeSlots, level.PeriodicParticlePool.PrimPoolFreeSlots);
        Assert.Equal(fresh.PacketPoolFreeSlots, level.PeriodicParticlePool.PacketPoolFreeSlots);
        _output.WriteLine($"CONFT frame 120 pool words untouched: prim {level.PeriodicParticlePool.PrimPoolFreeSlots}, " +
            $"packet {level.PeriodicParticlePool.PacketPoolFreeSlots}, live emitters {level.PeriodicEmitters.Count}");
    }

    /// <summary>
    /// Todo 277 census over the shipped Crime War and Precinct Assault weapon tables: which
    /// <c>SecondaryColumn</c> / <c>ObjWord0E</c> of a registry weapon half (payload <c>0x63</c>,
    /// <see cref="WeaponCatalog.LoadRegistry"/>) resolves to a kind-<c>0x5E</c> record of the same
    /// mission's player spawn bank (row 1, <see cref="LevelWeapons"/> reads only that row for a
    /// player spawn, <c>PlayerSpawnBank</c>). The second player's block equips the same registry ids
    /// (<see cref="LevelScene.SecondWeapons"/>, <c>gResetActorAndPlaceView.c:224-234</c>), so every
    /// one of these columns is P2-reachable.
    /// <para>
    /// Measured: 15 missions (<c>files/CW/*.MIS</c> and <c>files/PA/*.MIS</c>), 420 registry halves
    /// (28 with action <c>0x0E</c>), 84 row-1 kind-<c>0x5E</c> columns (6 per gameplay mission -
    /// the reassembly: the standalone-Cact kind-<c>0x5E</c> records install at row 0 under retail loading,
    /// <c>gLoadActorChunk.c:121-144</c>, where the raw scan had bled them into row 1), <b>no</b> half
    /// whose <c>SecondaryColumn</c> is one of them, and <b>84</b> halves whose <c>ObjWord0E</c> is one -
    /// the beam impact column that <c>gBeamPartUpdate.c:424-429</c> spawns at the far end. The fired
    /// shot parse (<see cref="WeaponCatalog.Load"/>, 224 halves) names none either.
    /// </para>
    /// <para>
    /// Named column: <c>0x15</c>, the impact effect of weapon id <c>0x00</c> (action <c>0x0A</c>) in
    /// every CW mission, e.g. <c>CW/LAX1.MIS</c> - <c>0x15</c> is that mission's own kind-<c>0x5E</c>
    /// record, so the second player's beam spawns a periodic emitter through
    /// <see cref="LevelWeapons.EffectSpawns"/> and <c>SyncPeriodicEmitters</c>. No shipped half
    /// spawns a shot-anchored one - a kind-<c>0x5E</c> <c>SecondaryColumn</c> exists nowhere in the
    /// shipped tables - so the owner-anchored test below installs a kind-<c>0x5E</c> definition at
    /// weapon <c>0x13</c>'s secondary column, the way the first player's owner tests do.
    /// </para>
    /// </summary>
    [RetailFact]
    public void ShippedCwPaWeaponHalvesNameTheKind5EColumnsOfTheirOwnMission()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        int missions = 0, row1Columns = 0, halves = 0, action0E = 0, secondarySeams = 0, impactSeams = 0,
            firedShots = 0, firedSeams = 0;
        var impact = new List<string>();
        foreach (var dir in new[] { "CW", "PA" })
            foreach (var path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
            {
                missions++;
                var bytes = File.ReadAllBytes(path);
                string name = dir + "/" + Path.GetFileName(path);
                var columns = new HashSet<byte>();
                foreach (var record in EnemySpawnTable.ScanBankRecords(bytes, 1))
                    if (record.Kind == PeriodicParticleEmitter.KindByte) columns.Add(record.Column);
                row1Columns += columns.Count;
                var file = new MisFile(path);
                foreach (var entry in WeaponCatalog.LoadRegistry(file).OrderBy(r => r.Key))
                    foreach (var half in new[] { entry.Value.HalfA, entry.Value.HalfB })
                    {
                        if (half is null) continue;
                        halves++;
                        if (half.Action == 0x0E) action0E++;
                        if (half.SecondaryColumn != 0 && columns.Contains((byte)half.SecondaryColumn))
                            secondarySeams++;
                        if (half.ObjWord0E != 0 && columns.Contains((byte)half.ObjWord0E))
                        {
                            impactSeams++;
                            impact.Add($"{name} weapon 0x{entry.Key:X2} action 0x{half.Action:X2} " +
                                $"impact 0x{half.ObjWord0E:X2}");
                        }
                    }
                foreach (var shot in WeaponCatalog.Load(file))
                {
                    firedShots++;
                    if (shot.SecondaryColumn != 0 && columns.Contains((byte)shot.SecondaryColumn))
                        firedSeams++;
                }
            }
        _output.WriteLine($"CW/PA weapon-table census: missions {missions}, registry halves {halves} " +
            $"(action 0x0E {action0E}), row-1 0x5E columns {row1Columns}, secondary seams {secondarySeams}, " +
            $"impact seams {impactSeams}, fired-shot halves {firedShots}, fired-shot seams {firedSeams}");
        foreach (var line in impact) _output.WriteLine("  " + line);
        Assert.Equal(15, missions);
        Assert.Equal(420, halves);
        Assert.Equal(28, action0E);
        Assert.Equal(84, row1Columns);
        // A kind-0x5E secondary column - the shot-anchored seam - is named by no shipped half.
        Assert.Equal(0, secondarySeams);
        Assert.Equal(0, firedSeams);
        Assert.Equal(224, firedShots);
        // The beam impact seam exists and names the same column in every CW mission.
        Assert.Equal(84, impactSeams);
        Assert.Contains("CW/LAX1.MIS weapon 0x00 action 0x0A impact 0x15", impact);
    }

    /// <summary>
    /// Todo 277: the second player's weapon block is stepped by the scene's one periodic-emitter
    /// pass. Retail keeps a single effect node list and one owner-agnostic tick:
    /// <c>gRunSceneListPasses.c:45</c> calls <c>gTickEffectNodes(gListHeads[2], arg)</c> once per
    /// frame, <c>gTickEffectNodes.c:92-102</c> receives only the list head and <c>dt</c> and walks
    /// every node, its only skip is the flag byte (<c>:103</c>) and the node record
    /// (<c>gTickEffectNodes.c:6-25</c>) carries no player slot - so the step lines
    /// <c>:134</c> (age), <c>:144</c> (the every-fourth-frame re-emission of the periodic node) and
    /// <c>:145-147</c> (retirement at the lifetime limit) run for a node whichever block spawned it.
    /// The port's per-block half of that step is <see cref="LevelWeapons.SyncPeriodicEmitters"/>: it
    /// moves the emitter's owner block onto the live shot and retires the owner when the shot dies, so
    /// it has to run for <see cref="LevelScene.SecondWeapons"/> in the same pass as for
    /// <see cref="LevelScene.Weapons"/>. This drives both blocks through the real split frame
    /// (<see cref="LevelScene.AdvanceSplitFrame"/>); the second player's half fails without its sync.
    /// </summary>
    [ConftFact]
    public void SecondPlayerShotAnchoredEmitterFollowsItsShotAndRetiresLikeTheFirstPlayers()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableSecondPlayer();
        var p1 = Assert.IsType<LevelWeapons>(scene.Weapons);
        var p2 = Assert.IsType<LevelWeapons>(scene.SecondWeapons);
        Assert.NotSame(p1, p2);

        // One box per frame, the two blocks share nothing but the scene's spawn factory.
        var factory = new SpawnTableFactory(new[]
        {
            new SpawnTableRecord(PeriodicParticleEmitter.KindByte, 0x6E, 0, 1, AnchoredEmitterPayload()),
        });
        factory.Random = () => 0x12345678u;
        p1.SpawnFactory = factory;
        p2.SpawnFactory = factory;
        p1.Equip(new byte[] { 0x13, 1, 0 });
        p2.Equip(new byte[] { 0x13, 1, 0 });
        Assert.Equal(0x6E, p1.RecordOf(0)!.HalfA.SecondaryColumn);
        Assert.Equal(0x6E, p2.RecordOf(0)!.HalfA.SecondaryColumn);

        // Both players' primary trigger in one split frame: each block polls its own control word
        // (gWeaponSlotInput of its own entity) and its shot carries its own secondary spawn
        // (gWeaponFireDispatch.c:279-297).
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital,
            WeaponInput.PrimaryMask, AnalogPad.Digital);

        var p1Shot = Assert.Single(p1.Shots);
        var p2Shot = Assert.Single(p2.Shots);
        Assert.NotSame(p1Shot, p2Shot);
        // The shot objects mutate in place, so the spawn point is captured here for the move check.
        var p1At = (p1Shot.X, p1Shot.Y, p1Shot.Z);
        var p2At = (p2Shot.X, p2Shot.Y, p2Shot.Z);
        var p1Emitter = Assert.IsType<PeriodicParticleEmitter>(Assert.Single(p1.EffectSpawns).PeriodicEmitter);
        var p2Emitter = Assert.IsType<PeriodicParticleEmitter>(Assert.Single(p2.EffectSpawns).PeriodicEmitter);
        Assert.NotSame(p1Emitter, p2Emitter);
        // Both carry the shot as their anchor, at the muzzle each block fired from.
        Assert.Equal((0x6E, p1Shot), (Assert.Single(p1.EffectSpawns).Column, Assert.Single(p1.EffectSpawns).AnchorShot));
        Assert.Equal((0x6E, p2Shot), (Assert.Single(p2.EffectSpawns).Column, Assert.Single(p2.EffectSpawns).AnchorShot));
        Assert.True(p1Emitter.HasOwner);
        Assert.True(p2Emitter.HasOwner);

        // Four frames of flight: each owner block sits on its own block's live shot.
        for (int f = 0; f < 4; f++)
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        var p1Moved = Assert.Single(p1.Shots);
        var p2Moved = Assert.Single(p2.Shots);
        Assert.NotEqual(p1At, (p1Moved.X, p1Moved.Y, p1Moved.Z));
        Assert.NotEqual(p2At, (p2Moved.X, p2Moved.Y, p2Moved.Z));
        Assert.Equal(new[] { p1Moved.X, p1Moved.Y, p1Moved.Z }, p1Emitter.OwnerBlock[9..12]);
        Assert.Equal(new[] { p2Moved.X, p2Moved.Y, p2Moved.Z }, p2Emitter.OwnerBlock[9..12]);
        Assert.Equal(ShotMotion.FlightBasis(p2Moved.Direction), p2Emitter.OwnerBlock[..9]);

        // Run the shot leash out: the second player's owner retires like the first player's, through
        // gRetireSpawnSlot (func_8003CA80) on the frame that sees the shot gone.
        int frames = 0;
        while ((p1.Shots.Count > 0 || p2.Shots.Count > 0) && frames++ < 600)
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Empty(p1.Shots);
        Assert.Empty(p2.Shots);
        Assert.True(p1Emitter.OwnerRetired);
        Assert.True(p2Emitter.OwnerRetired);
        foreach (var emitter in new[] { p1Emitter, p2Emitter })
        {
            Assert.Equal(-1, emitter.Unk04);
            Assert.Equal(0, emitter.Unk06);
            Assert.Equal(-1, emitter.Unk07);
            Assert.Equal((short)0, emitter.IntervalTicks);
        }
        // Drain-branch entries (gStepSpawnNodeTimers.c:131-141) stay registered until their live
        // particles are gone, for both blocks alike.
        Assert.Same(p1Emitter, Assert.Single(p1.EffectSpawns).PeriodicEmitter);
        Assert.Same(p2Emitter, Assert.Single(p2.EffectSpawns).PeriodicEmitter);
        _output.WriteLine($"split frame: P1 retired after {frames} frames, P2 owner block " +
            $"({p2Emitter.OwnerBlock[9]},{p2Emitter.OwnerBlock[10]},{p2Emitter.OwnerBlock[11]})");
    }
}
