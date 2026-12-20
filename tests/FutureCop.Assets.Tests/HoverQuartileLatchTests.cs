using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 143: the hover-world health-quartile latch. func_8003BA50 (gFlagQuartileChange) reaches the
/// port through <see cref="IHoverEnemyWorld.FlagQuartileChange"/>; both production hover worlds
/// (<c>CsacHoverWorld</c>, <c>SkyCaptainSystem.TickWorld</c>) forward the block's words to the
/// shared <see cref="LiveEntity.FlagQuartileChange"/> rule and latch the owning <see cref="LiveEntity"/>.
/// No-op and boundary cases mirror <c>tests/host/leaf_fifty_b_harness.c:319-336</c> (<c>@leaf 8003BA50</c>).
/// </summary>
public sealed class HoverQuartileLatchTests
{
    private const int SlotWord = 1;

    private sealed class QuartileFixture
    {
        public readonly HashSet<byte> Descriptors = new() { (byte)SlotWord };
        public int RefreshCount;
        public LiveEntity? RefreshedEntity;
        public int RefreshedMask;

        public EntityWorld Build() => new()
        {
            HasSlotDescriptor = slot => Descriptors.Contains(slot),
            OnRefreshSlotSpawns = (entity, mask) =>
            {
                RefreshCount++;
                RefreshedEntity = entity;
                RefreshedMask = mask;
            },
        };
    }

    private static EntityRecord MakeRecord(int type, int health, int slot)
    {
        var source = new byte[0x54];
        source[0x20] = (byte)slot;
        return new EntityRecord(42, type, 0, 0x10000, 0, 0, health, 2,
            EntityContainer.Csac, 0, 0, source, new[] { 0x10, 0x20, 0x30 },
            new[] { new ResourceReference("Cobj", 30) });
    }

    private static (SpawnedCsacUnit unit, EntityWorld world, QuartileFixture fixture) MakeCsacFlyer(int slot = SlotWord)
    {
        var fixture = new QuartileFixture();
        var world = fixture.Build();
        var record = MakeRecord(BuildOrderSpawner.AircraftEntityType, 100, slot);
        var definition = new CsacSpawnerSlot(record, EntityHandlerKind.TumblingFlyer, 0, 1, 0, -1, 0);
        var unit = new SpawnedCsacUnit(1, definition, spawnMode: 1, messageHandler: null,
            groundSampler: (x, z) => 0, pathNetwork: null, nextRandom: () => 0x400,
            querySurfaceHeight: null, world: world, heightGrid: null,
            animationClips: null, attackTable: null, attackWorld: null);
        unit.SlotIndex = (byte)slot;
        world.Spawn(unit, targetable: true);
        return (unit, world, fixture);
    }

    private static (SkyCaptainSystem system, EntityWorld world, QuartileFixture fixture) MakeSkyCaptain(int slot = SlotWord)
    {
        var fixture = new QuartileFixture();
        var world = fixture.Build();
        var system = new SkyCaptainSystem();
        system.SpawnFromRecords(new[] { MakeRecord(SkyCaptainSystem.SkyCaptainType, 256, slot) },
            (0, 0x10000, 0), _ => 0);
        system.SourceWorld = world;
        return (system, world, fixture);
    }

    /// <summary>
    /// Type-0x25 ground impact (gUpdateHoverEnemy.c:252-260) through <c>CsacHoverWorld</c>:
    /// the hook latches 0x4000 using comparison value 0 against restored +0x1E, then
    /// HoverEnemyTick sets o.F1C = -1. Because unit.Health reads o.F1C live, ProcessDeferredUpdates
    /// takes the retail unk1C &lt; 0 message-4 branch rather than refreshing slot spawns.
    /// </summary>
    [Fact]
    public void ImpactHook_ThroughCsacHoverWorld_LatchesAndTakesMessage4BranchAfterNegativeF1C()
    {
        var (unit, world, fixture) = MakeCsacFlyer();
        var hover = unit.HoverMover!;
        Assert.NotNull(unit.HoverWorld);

        hover.Type = 0x25;
        hover.FA = 3;
        hover.F1C = 10;
        hover.F68 = 0x10000;
        hover.Pos[1] = 0x8000;
        hover.Flags24 = 0;

        HoverEnemyTick.Tick(hover, 16, unit.HoverWorld!);

        Assert.NotEqual(0u, unit.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(-1, unit.Health);
        Assert.Equal(0, fixture.RefreshCount);

        var (cx, cz) = unit.GroundPosition;
        world.CullActive(cx, cz);
        world.ProcessDeferredUpdates();

        Assert.Equal(0, fixture.RefreshCount);
        Assert.NotEqual(0u, unit.Flags & LiveEntity.RetiredFlag);
        Assert.Equal(0, unit.RuntimeId);
        Assert.NotEqual(0u, unit.Flags & LiveEntity.QuartileFlag);

        world.ProcessDeferredUpdates();
        Assert.Equal(0, fixture.RefreshCount);
    }

    /// <summary>
    /// Same type-0x25 ground impact driven through <see cref="SpawnedCsacUnit.OnMessage"/>
    /// (<c>MessageFrameTick</c> -> <c>StepRetailMover</c>) and <see cref="EntityWorld.ProcessDeferredUpdates"/>.
    /// </summary>
    [Fact]
    public void ImpactHook_ThroughSpawnedCsacUnitTick_TakesMessage4Branch()
    {
        var (unit, world, fixture) = MakeCsacFlyer();
        var hover = unit.HoverMover!;

        hover.Type = 0x25;
        hover.FA = 3;
        hover.F1C = 10;
        hover.F68 = 0x10000;
        unit.Y = 0x8000;
        hover.Flags24 = 0;

        unit.OnMessage(LiveObjectRegistry.MessageFrameTick, 16, 0);

        Assert.NotEqual(0u, unit.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(-1, unit.Health);

        var (cx, cz) = unit.GroundPosition;
        world.CullActive(cx, cz);
        world.ProcessDeferredUpdates();

        Assert.Equal(0, fixture.RefreshCount);
        Assert.NotEqual(0u, unit.Flags & LiveEntity.RetiredFlag);
        Assert.Equal(0, unit.RuntimeId);
    }

    /// <summary>
    /// Non-lethal quartile crossing through <c>CsacHoverWorld</c>: sets 0x4000, and
    /// <see cref="EntityWorld.ProcessDeferredUpdates"/> clears it and refreshes the footprint once.
    /// </summary>
    [Fact]
    public void Crossing_ThroughCsacHoverWorld_ClearsFlagAndRefreshesFootprintOnce()
    {
        var (unit, world, fixture) = MakeCsacFlyer();
        var hover = unit.HoverMover!;
        hover.F1C = 10;
        hover.F1E = 100;
        hover.F19 = 0x10;   // (0x10 >> 3) & 0x1E = 0x02
        hover.F20 = SlotWord;

        unit.HoverWorld!.FlagQuartileChange(hover, 60);

        Assert.NotEqual(0u, unit.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(0, fixture.RefreshCount);

        var (cx, cz) = unit.GroundPosition;
        world.CullActive(cx, cz);
        world.ProcessDeferredUpdates();

        Assert.Equal(0u, unit.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(1, fixture.RefreshCount);
        Assert.Same(unit, fixture.RefreshedEntity);
        Assert.Equal(0x02, fixture.RefreshedMask);

        world.ProcessDeferredUpdates();
        Assert.Equal(1, fixture.RefreshCount);
    }

    /// <summary>
    /// Approach reset (gResetDroneApproach.c:62-68) through <c>SkyCaptainSystem.Advance</c>:
    /// a damaged drone restores +0x1C from +0x1E and crosses a quartile, latching 0x4000, and the
    /// production deferred pass at the tail of Advance clears 0x4000 and refreshes slot spawns once
    /// without placing the captain in <see cref="EntityWorld.Units"/>.
    /// </summary>
    [Fact]
    public void ApproachReset_ThroughSkyCaptainAdvance_ClearsLatchAndRefreshesOnce()
    {
        var (system, world, fixture) = MakeSkyCaptain();
        var captain = system.Target!;
        Assert.Empty(world.Units);
        captain.Health = 10;

        system.Advance(16, _ => 0);

        Assert.Equal((short)system.Drone!.Body.F1E, captain.Health);
        Assert.Equal(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(1, fixture.RefreshCount);
        Assert.Same(captain, fixture.RefreshedEntity);

        for (int i = 0; i < 5; i++)
            system.Advance(16, _ => 0);

        Assert.Equal(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(1, fixture.RefreshCount);
    }

    /// <summary>
    /// Type-0x25 ground impact through <c>SkyCaptainSystem.Advance</c>:
    /// the hook latches 0x4000 and the impact sets F1C = -1 on both the body and target,
    /// so the production deferred pass takes the unk1C &lt; 0 message-4 branch rather than
    /// clearing 0x4000 or refreshing slots.
    /// </summary>
    [Fact]
    public void SkyCaptainGroundImpact_ThroughSkyCaptainAdvance_TakesMessage4BranchWithoutRefreshingSlots()
    {
        var (system, world, fixture) = MakeSkyCaptain();
        var drone = system.Drone!;
        var captain = system.Target!;
        Assert.Empty(world.Units);
        drone.Body.FA = 3;
        drone.Body.F68 = 0x10000;
        drone.Body.Pos[1] = 0x8000;

        system.Advance(16, _ => 0);

        Assert.NotEqual(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(-1, (int)drone.Body.F1C);
        Assert.Equal(-1, captain.Health);
        Assert.Equal(0, fixture.RefreshCount);
        ushort expectedCountdown = (ushort)((10 - system.Difficulty) * 150 + 600 - 16);
        Assert.Equal(expectedCountdown, drone.Body.F100);

        system.Advance(16, _ => 0);

        Assert.Equal(0, fixture.RefreshCount);
        Assert.NotEqual(0u, captain.Flags & LiveEntity.QuartileFlag);
    }

    /// <summary>
    /// Non-lethal quartile damage on <see cref="SkyCaptainTarget"/> followed by
    /// <see cref="SkyCaptainSystem.Advance"/> clears 0x4000 and refreshes slot spawns once with
    /// the entity's <c>(+0x19 &gt;&gt; 3) &amp; 0x1E</c> column mask, even though the captain is
    /// not in <see cref="EntityWorld.Units"/>.
    /// </summary>
    [Fact]
    public void SkyCaptainDamage_ThroughSkyCaptainAdvance_ClearsLatchAndRefreshesWithMaskOnce()
    {
        var (system, world, fixture) = MakeSkyCaptain();
        var captain = system.Target!;
        Assert.Empty(world.Units);

        // A fresh system holds round word 0 (gGameMain.c:207): the 256 health word becomes
        // 256 - 3 * 64 = 64 (gInitStrategicDrone.c:184-187), so 20 damage crosses the 48 quartile
        // without killing (100 did at the former fixed strategy level 4's 192).
        Assert.Equal(64, captain.Health);
        captain.HandleMessage(14, world, new DirectHit(0, 20, 2, null));

        Assert.NotEqual(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(0, fixture.RefreshCount);

        system.Advance(16, _ => 0);

        Assert.Equal(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(1, fixture.RefreshCount);
        Assert.Same(captain, fixture.RefreshedEntity);
        Assert.Equal(0x02, fixture.RefreshedMask);

        for (int i = 0; i < 5; i++)
            system.Advance(16, _ => 0);

        Assert.Equal(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(1, fixture.RefreshCount);
    }

    /// <summary>@leaf 8003BA50: "negative unk1C never flags".</summary>
    [Fact]
    public void NegativeCurrentHealth_NeverFlags()
    {
        var (unit, _, _) = MakeCsacFlyer();
        var hover = unit.HoverMover!;
        hover.F1C = -1;
        hover.F1E = 100;
        hover.F20 = SlotWord;

        unit.HoverWorld!.FlagQuartileChange(hover, 90);

        Assert.Equal(0u, unit.Flags & LiveEntity.QuartileFlag);
    }

    /// <summary>@leaf 8003BA50: "null descriptor skips flag" (D_800A0C70[slot] == null).</summary>
    [Fact]
    public void MissingSlotDescriptor_SkipsTheFlag()
    {
        var (unit, _, fixture) = MakeCsacFlyer();
        fixture.Descriptors.Clear();
        var hover = unit.HoverMover!;
        hover.F1C = 10;
        hover.F1E = 100;
        hover.F20 = SlotWord;

        unit.HoverWorld!.FlagQuartileChange(hover, 90);

        Assert.Equal(0u, unit.Flags & LiveEntity.QuartileFlag);
    }

    /// <summary>@leaf 8003BA50: "same quarter skips flag" (10 and 20 of 100 are both quarter 0).</summary>
    [Fact]
    public void SameQuarter_SkipsTheFlag()
    {
        var (unit, _, _) = MakeCsacFlyer();
        var hover = unit.HoverMover!;
        hover.F1C = 20;
        hover.F1E = 100;
        hover.F20 = SlotWord;

        unit.HoverWorld!.FlagQuartileChange(hover, 10);

        Assert.Equal(0u, unit.Flags & LiveEntity.QuartileFlag);
    }

    /// <summary>@leaf 8003BA50: "quarter change sets 0x4000" (10 vs 60 of 100).</summary>
    [Fact]
    public void QuarterChange_SetsQuartileFlag()
    {
        var (unit, _, _) = MakeCsacFlyer();
        var hover = unit.HoverMover!;
        hover.F1C = 10;
        hover.F1E = 100;
        hover.F20 = SlotWord;

        unit.HoverWorld!.FlagQuartileChange(hover, 60);

        Assert.Equal(LiveEntity.QuartileFlag, unit.Flags & LiveEntity.QuartileFlag);
    }

    /// <summary>@leaf 8003BA50: "unk1C==0 boundary still flags quartile change".</summary>
    [Fact]
    public void ZeroHealthBoundary_StillFlags()
    {
        var (unit, _, _) = MakeCsacFlyer();
        var hover = unit.HoverMover!;
        hover.F1C = 0;
        hover.F1E = 100;
        hover.F20 = SlotWord;

        unit.HoverWorld!.FlagQuartileChange(hover, 60);

        Assert.NotEqual(0u, unit.Flags & LiveEntity.QuartileFlag);
    }

    /// <summary>The impact call site passes literal 0 (gUpdateHoverEnemy.c:256-258), not the prior +0x1C.</summary>
    [Fact]
    public void ImpactCallSite_PassesTheLiteralZero()
    {
        var mock = new MockHoverWorld();
        var o = HoverTestValues.NewEnemy();
        o.FA = 3;
        o.F20 = SlotWord;
        o.Flags24 = 0;
        o.F1E = 100;
        o.F1C = 10;
        mock.GroundHeight = 0;

        HoverEnemyTick.Tick(o, 16, mock);

        Assert.Equal(1, mock.FlagCalls);
        Assert.Equal(0, mock.LastFlagValue);
    }

    /// <summary>The impact guard <c>unk20 != 0</c> (gUpdateHoverEnemy.c:256) keeps a zero slot word out of the hook.</summary>
    [Fact]
    public void ImpactGuard_ZeroSlotWord_SkipsTheHook()
    {
        var mock = new MockHoverWorld();
        var o = HoverTestValues.NewEnemy();
        o.FA = 3;
        o.F20 = 0;
        o.Flags24 = 0;
        mock.GroundHeight = 0;

        HoverEnemyTick.Tick(o, 16, mock);

        Assert.Equal(0, mock.FlagCalls);
    }

    /// <summary>The impact guard <c>!(unk24 &amp; 0x40000)</c> (gUpdateHoverEnemy.c:257) keeps the self-positioned flag out.</summary>
    [Fact]
    public void ImpactGuard_SelfPositionedFlag_SkipsTheHook()
    {
        var mock = new MockHoverWorld();
        var o = HoverTestValues.NewEnemy();
        o.FA = 3;
        o.F20 = SlotWord;
        o.Flags24 = 0x40000;
        mock.GroundHeight = 0;

        HoverEnemyTick.Tick(o, 16, mock);

        Assert.Equal(0, mock.FlagCalls);
    }

    /// <summary>
    /// The approach reset keeps both original guards (gResetDroneApproach.c:66-68):
    /// a zero +0x20 slot word or +0x24 flag 0x40000 blocks the hook even with an authored descriptor.
    /// </summary>
    [Fact]
    public void ApproachReset_KeepsBothOriginalGuards()
    {
        var (system, _, fixture) = MakeSkyCaptain();
        var drone = system.Drone!;
        var captain = system.Target!;
        captain.Health = 10;
        drone.Body.Flags24 |= 0x40000;
        system.Advance(16, _ => 0);
        Assert.Equal(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(0, fixture.RefreshCount);

        var (system2, _, fixture2) = MakeSkyCaptain(slot: 0);
        var drone2 = system2.Drone!;
        var captain2 = system2.Target!;
        Assert.Equal(0, drone2.Body.F20);
        captain2.Health = 10;
        system2.Advance(16, _ => 0);
        Assert.Equal(0u, captain2.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(0, fixture2.RefreshCount);
    }

    /// <summary>Approach reset with no D_800A0C70 descriptor for +0x20 does not flag 0x4000.</summary>
    [Fact]
    public void ApproachReset_MissingDescriptor_SkipsTheFlag()
    {
        var (system, _, fixture) = MakeSkyCaptain();
        fixture.Descriptors.Clear();
        var captain = system.Target!;
        captain.Health = 10;

        system.Advance(16, _ => 0);

        Assert.Equal(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(0, fixture.RefreshCount);
    }
}
