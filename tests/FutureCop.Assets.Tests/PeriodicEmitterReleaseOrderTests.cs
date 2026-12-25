using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 354: successful kind-<c>0x5E</c> emitter teardown releases the secondary buffer, the
/// primary pool and the emitter in retail order with the correct shared live count at each free.
/// Retail <c>gFreeEmitterObject</c> (<c>func_800427E8</c>, <c>gFreeEmitterObject.c:35-40</c>)
/// subtracts the emitter's live count from <c>D_8009FAB0</c> first, then frees the optional
/// <c>+0xA8</c> secondary block, the <c>+0x6C</c> primary pool and the object
/// (<c>tests/host/leaf_hw_free_b_harness.c:1565-1597</c>, <c>test_800427E8</c>). The port's
/// <see cref="PeriodicParticleEmitter.FreeEmitter"/> (<c>PeriodicParticleEmitter.cs:779-798</c>)
/// keeps that order; this fixture proves it on the production path - factory spawn, initial
/// burst, owner retirement and the first retirement frame - instead of a direct
/// <see cref="PeriodicParticleEmitter.FreeEmitter"/> call. The harness's negative-count case
/// (<c>40 - (-5)</c>) is C-only: no real producer drives a negative active count here.
/// </summary>
public sealed class PeriodicEmitterReleaseOrderTests
{
    /// <summary>
    /// Observing <see cref="IPeriodicEmitterMemory"/>: hands back real emitter and node
    /// allocations like the production default, records every allocation identity, and captures
    /// the freed block together with the shared live count (<see cref="PeriodicParticlePoolState.RemainingCounter"/>)
    /// at the moment of each free. Normal detail (<c>func_80017B88</c> answers 0).
    /// </summary>
    private sealed class ObservingMemory : IPeriodicEmitterMemory
    {
        private readonly PeriodicParticlePoolState _pool;

        public ObservingMemory(PeriodicParticlePoolState pool) => _pool = pool;

        public List<object> Allocated { get; } = new();
        public List<(object Block, int LiveCount)> Frees { get; } = new();

        public object? Alloc(int size, int tag)
        {
            object? block;
            if (size == PeriodicParticleEmitter.ObjectByteSize) block = new PeriodicParticleEmitter();
            else
            {
                var nodes = new PeriodicParticleNode[size / PeriodicParticleEmitter.NodeByteSize];
                for (int i = 0; i < nodes.Length; i++) nodes[i] = new PeriodicParticleNode();
                block = nodes;
            }
            Allocated.Add(block!);
            return block;
        }

        public void Free(object block) => Frees.Add((block, _pool.RemainingCounter));

        public int IsLowDetail() => 0;
    }

    private const byte RetiredColumn = 0x15;
    private const byte SurvivorColumn = 0x16;

    /// <summary>
    /// An authored <c>0x60</c>-byte kind-<c>0x5E</c> definition, mirroring the factory fixture of
    /// <see cref="PeriodicParticleEmitterTests"/>: kind at +0x04, column +0x14, child +0x15, sound
    /// +0x16, burst interval +0x28/+0x2A, burst count +0x34, pool capacity +0x36, owner flags at
    /// +0x32 (<c>Flags32</c>, read into <c>Flags1A</c> by <c>gInitSpawnMotionState.c:121</c>).
    /// </summary>
    private static byte[] EmitterPayload(byte column, short unk34, short unk36, ushort flags32)
    {
        var payload = new byte[PeriodicEmitterDefinition.RequiredByteSize];
        payload[0x04] = PeriodicParticleEmitter.KindByte;
        payload[0x14] = column;
        payload[0x15] = 0;
        payload[0x16] = 0x2A;
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x20), 0x8000);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x28), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2A), 0x100);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x32), flags32);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x34), unk34);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x36), unk36);
        return payload;
    }

    /// <summary>
    /// Spawns the emitter under test (owner flag <c>0x1000</c> at +0x32) and a second live emitter
    /// sharing the factory's pool, both through the production <see cref="SpawnTableFactory.SpawnTypeAtOwner"/>
    /// path (<c>SpawnTableFactory.cs:818</c> supplies the allocator and the shared pool). Returns
    /// the factory, the observing memory, both emitters and their captured block identities.
    /// </summary>
    private static (SpawnTableFactory Factory, ObservingMemory Memory, PeriodicParticleEmitter Retired,
        PeriodicParticleEmitter Survivor, object? RetiredSecondary, object RetiredPrimary) SpawnPair(
        short retiredBurst, short retiredCapacity, short survivorBurst, short survivorCapacity)
    {
        var factory = new SpawnTableFactory(new[]
        {
            new SpawnTableRecord(PeriodicParticleEmitter.KindByte, RetiredColumn, 0, 1,
                EmitterPayload(RetiredColumn, retiredBurst, retiredCapacity, 0x1000)),
            new SpawnTableRecord(PeriodicParticleEmitter.KindByte, SurvivorColumn, 0, 1,
                EmitterPayload(SurvivorColumn, survivorBurst, survivorCapacity, 0x0000)),
        });
        factory.Random = () => 0x12345678u;
        var memory = new ObservingMemory(factory.ParticlePoolState);
        factory.EmitterMemory = memory;

        var created = new List<SpawnedTableObject>();
        var at = (0x1000, 0x2000, 0x3000);
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factory.SpawnTypeAtOwner(RetiredColumn, 1, at, new[] { (0, 0) }, created, owner: at));
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factory.SpawnTypeAtOwner(SurvivorColumn, 1, at, new[] { (0, 0) }, created, owner: at));
        Assert.Equal(2, created.Count);
        var retired = created[0].PeriodicEmitter!;
        var survivor = created[1].PeriodicEmitter!;
        return (factory, memory, retired, survivor,
            retired.SecondaryBuffer, retired.PrimaryPool!);
    }

    /// <summary>
    /// Burst/capacity 5/40: <c>gSetupParticleEmitter.c:208-212</c> selects the extra allocation
    /// because the burst count is below the capacity, so teardown must free exactly
    /// [secondary, primary, emitter] by identity (<c>gFreeEmitterObject.c:37-40</c>), each free
    /// already seeing only the survivor's contribution to the shared live count because the
    /// subtraction (<c>gFreeEmitterObject.c:35</c>) precedes every free.
    /// </summary>
    [Fact]
    public void TwoBufferTeardownFreesSecondaryThenPrimaryThenEmitterWithSurvivorCountOnly()
    {
        var (factory, memory, retired, survivor, secondary, primary) = SpawnPair(5, 40, 5, 5);
        var pool = factory.ParticlePoolState;

        // Initial burst through production message 0, and the secondary block present for 5/40.
        Assert.Equal(1, retired.BurstCountTriggered);
        Assert.Equal(5, retired.ActiveCount);
        Assert.Equal(5, survivor.ActiveCount);
        Assert.Equal(10, pool.RemainingCounter);
        var secondaryNodes = Assert.IsType<PeriodicParticleNode[]>(secondary);
        Assert.Equal(5, secondaryNodes.Length);
        Assert.Equal(40, Assert.IsType<PeriodicParticleNode[]>(primary).Length);
        Assert.Null(survivor.SecondaryBuffer); // survivor runs 5/5: no secondary block
        // Allocation identities: emitter object, primary pool, secondary buffer per spawn.
        Assert.Same(retired, memory.Allocated[0]);
        Assert.Same(primary, memory.Allocated[1]);
        Assert.Same(secondary, memory.Allocated[2]);

        // Owner retirement (the LevelWeapons.SyncPeriodicEmitters call) and the first retirement
        // frame; FreeEmitter is never called directly.
        retired.RetireOwner(pool);
        Assert.True(retired.IsRetired);
        Assert.False(retired.AdvanceFrame(RetailClock.TicksPerFrame, pool));

        Assert.True(retired.IsFreed);
        Assert.Equal(3, memory.Frees.Count);
        Assert.Same(secondary, memory.Frees[0].Block);
        Assert.Same(primary, memory.Frees[1].Block);
        Assert.Same(retired, memory.Frees[2].Block);
        // The counter subtraction precedes every free: the first free already sees 10 - 5 = 5,
        // the survivor's contribution alone, not the pre-free total of 10.
        Assert.All(memory.Frees, f => Assert.Equal(5, f.LiveCount));
        Assert.Equal(5, memory.Frees[0].LiveCount);

        // The survivor is untouched and still holds the whole shared count.
        Assert.False(survivor.IsFreed);
        Assert.Equal(5, survivor.ActiveCount);
        Assert.NotNull(survivor.PrimaryPool);
        Assert.All(memory.Frees, f =>
        {
            Assert.False(ReferenceEquals(f.Block, survivor));
            Assert.False(ReferenceEquals(f.Block, survivor.PrimaryPool));
        });
        Assert.Equal(5, pool.RemainingCounter);
    }

    /// <summary>
    /// Burst/capacity 5/5: burst count equals capacity, so <c>gSetupParticleEmitter.c:208-212</c>
    /// selects no secondary block and teardown frees exactly [primary, emitter] by identity
    /// (<c>gFreeEmitterObject.c:39-40</c>), again with the survivor-only live count at each free.
    /// </summary>
    [Fact]
    public void SingleBufferTeardownFreesPrimaryThenEmitterWithSurvivorCountOnly()
    {
        var (factory, memory, retired, survivor, secondary, primary) = SpawnPair(5, 5, 5, 40);
        var pool = factory.ParticlePoolState;

        Assert.Equal(1, retired.BurstCountTriggered);
        Assert.Equal(5, retired.ActiveCount);
        Assert.Equal(5, survivor.ActiveCount);
        Assert.Equal(10, pool.RemainingCounter);
        Assert.Null(secondary); // 5/5: no secondary block
        Assert.Equal(5, Assert.IsType<PeriodicParticleNode[]>(primary).Length);
        Assert.NotNull(survivor.SecondaryBuffer); // survivor runs 5/40
        Assert.Same(retired, memory.Allocated[0]);
        Assert.Same(primary, memory.Allocated[1]);

        retired.RetireOwner(pool);
        Assert.False(retired.AdvanceFrame(RetailClock.TicksPerFrame, pool));

        Assert.True(retired.IsFreed);
        Assert.Equal(2, memory.Frees.Count);
        Assert.Same(primary, memory.Frees[0].Block);
        Assert.Same(retired, memory.Frees[1].Block);
        Assert.All(memory.Frees, f => Assert.Equal(5, f.LiveCount));

        Assert.False(survivor.IsFreed);
        Assert.Equal(5, survivor.ActiveCount);
        Assert.All(memory.Frees, f =>
        {
            Assert.False(ReferenceEquals(f.Block, survivor));
            Assert.False(ReferenceEquals(f.Block, survivor.PrimaryPool));
            Assert.False(ReferenceEquals(f.Block, survivor.SecondaryBuffer));
        });
        Assert.Equal(5, pool.RemainingCounter);
    }
}
