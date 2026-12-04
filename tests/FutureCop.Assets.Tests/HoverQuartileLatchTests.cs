using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 143: the hover-world health-quartile latch. func_8003BA50 (gFlagQuartileChange) reaches the
/// port through <see cref="IHoverEnemyWorld.FlagQuartileChange"/>; both production hover worlds
/// (<c>CsacHoverWorld</c>, <c>SkyCaptainSystem.TickWorld</c>) hand the block's +0x1C/+0x1E/+0x19/+0x20
/// words to the shared <see cref="LiveEntity.FlagQuartileChange"/> rule and latch the owning
/// LiveEntity. The deferred refresh (gProcessDeferredEntityUpdates, 8004CE04.c:61-63) then clears the
/// latch and refreshes the slot spawns exactly once. The no-op and boundary cases mirror the C host
/// block tests/host/leaf_fifty_b_harness.c:319-336 (@leaf 8003BA50).
/// </summary>
/// <remarks>
/// Reachability: the deferred refresh only consumes latches of list-eligible entities. A CSAC flyer
/// is list-eligible in production (CsacUnitSpawner.TrySpawn -> EntityWorld.Spawn). The Sky Captain
/// target block lives outside EntityWorld.Units by port boundary (LevelScene adds it to
/// ExtraRadialRecipients for the radial walk only), so the approach-reset test registers the same
/// owner block in the deferred walk to observe the consumption; no visible gameplay effect is
/// claimed for it. No shipped unit with the required +0x20 slot descriptor is identified here.
/// </remarks>
public sealed class HoverQuartileLatchTests
{
    private const int SlotWord = 1;   // the authored descriptor index (tACT +0x20, 8002A5F4.c:127)

    /// <summary>An authored slot-descriptor world: <see cref="EntityWorld.HasSlotDescriptor"/> and a counting refresh hook.</summary>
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
        unit.SlotIndex = (byte)slot;   // TrySpawn binds the record's +0x20 slot (8002A5F4.c:127)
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
    /// The type-0x25 ground impact of gUpdateHoverEnemy (gUpdateHoverEnemy.c:252-259) through the
    /// production <c>CsacHoverWorld</c>: the hook passes the literal 0, the shared rule latches the
    /// owning unit, and the deferred tick clears the latch and refreshes the footprint exactly once.
    /// </summary>
    [Fact]
    public void ImpactHook_ThroughCsacHoverWorld_LatchesOwner_AndDeferredTickRefreshesExactlyOnce()
    {
        var (unit, world, fixture) = MakeCsacFlyer();
        var hover = unit.HoverMover!;
        Assert.NotNull(unit.HoverWorld);

        // Author the retail impact gate: shipped type-9 flyers carry type 9 and never reach the
        // 0x25 impact branch (gUpdateHoverEnemy.c:251); the type-0x25 block is the drone family.
        hover.Type = 0x25;
        hover.FA = 3;                       // dive state -> TickDive
        hover.F1C = 10;                     // damaged block; the impact restores +0x1C from +0x1E first
        hover.F68 = 0x10000;
        hover.Pos[1] = 0x8000;              // ground(0) + F68/2 >= Pos[1] -> ground impact
        hover.Flags24 = 0;

        HoverEnemyTick.Tick(hover, 16, unit.HoverWorld!);

        Assert.NotEqual(0u, unit.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(0, fixture.RefreshCount);            // the hook only latches; the refresh is deferred

        var (cx, cz) = unit.GroundPosition;
        world.CullActive(cx, cz);
        world.ProcessDeferredUpdates();
        Assert.Equal(0u, unit.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(1, fixture.RefreshCount);
        Assert.Same(unit, fixture.RefreshedEntity);
        Assert.Equal(0, fixture.RefreshedMask);           // (Flags19 >> 3) & 0x1E of the untouched +0x19

        world.ProcessDeferredUpdates();
        Assert.Equal(1, fixture.RefreshCount);            // exactly once: the first tick consumed the latch
    }

    /// <summary>
    /// The approach reset gResetDroneApproach.c:59-67 through the production
    /// <c>SkyCaptainSystem.TickWorld</c>: a damaged drone restores +0x1C from +0x1E and the old word
    /// crosses a quarter of +0x1E, so the shared rule latches the Sky Captain target. The deferred
    /// tick then clears the latch and refreshes exactly once.
    /// </summary>
    [Fact]
    public void ApproachReset_ThroughSkyCaptainTickWorld_LatchesTarget_AndDeferredTickRefreshesExactlyOnce()
    {
        var (system, world, fixture) = MakeSkyCaptain();
        var drone = system.Drone!;
        var captain = system.Target!;
        // AdvanceCore syncs +0x1C from the target block at the frame start, so the damaged word
        // lives on the captain: +0x1E is the spawn maximum the approach reset restores.
        captain.Health = 10;

        system.Advance(16, _ => 0);

        Assert.NotEqual(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(0, fixture.RefreshCount);

        // The shipped scene keeps the captain outside EntityWorld.Units (LevelScene registers it in
        // ExtraRadialRecipients for the radial walk only), so the deferred walk reaches the block
        // here once the test makes it list-eligible; the hook itself is the production TickWorld.
        world.Spawn(captain);
        var (cx, cz) = captain.GroundPosition;
        world.CullActive(cx, cz);
        world.ProcessDeferredUpdates();
        Assert.Equal(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(1, fixture.RefreshCount);
        Assert.Same(captain, fixture.RefreshedEntity);

        world.ProcessDeferredUpdates();
        Assert.Equal(1, fixture.RefreshCount);            // exactly once
    }

    /// <summary>
    /// The type-0x25 ground impact through the production drone tick (Final -> UpdateHoverEnemy ->
    /// func_800324E0): the drone body is type 0x25 by record, so the impact hook fires with the
    /// literal 0 and latches the target. The dead body then takes the message-4 branch of the
    /// deferred pass (8004CE04.c:59-62), exactly like retail; the latch itself is the assertion.
    /// </summary>
    [Fact]
    public void SkyCaptainGroundImpact_ThroughTickWorld_LatchesTarget()
    {
        var (system, _, _) = MakeSkyCaptain();
        var drone = system.Drone!;
        var captain = system.Target!;
        // Undamaged block (+0x1C = +0x1E after func_800331CC): the approach block is skipped and
        // the tick tail runs the mover; the dive state reaches TickDive through the mirror sync.
        drone.Body.FA = 3;
        drone.Body.F68 = 0x10000;
        drone.Body.Pos[1] = 0x8000;      // ground(0) + F68/2 >= Pos[1] -> ground impact

        system.Advance(16, _ => 0);

        Assert.NotEqual(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(-1, (int)drone.Body.F1C);            // the impact kills the block (gUpdateHoverEnemy.c:260)
    }

    /// <summary>leaf_fifty_b: "negative unk1C never flags" - the rule reads the block's current +0x1C.</summary>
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

    /// <summary>leaf_fifty_b: "null descriptor skips flag" - no D_800A0C70 entry for the +0x20 slot.</summary>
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

    /// <summary>leaf_fifty_b: "same quarter skips flag" - 10 and 20 of 100 are both quarter 0.</summary>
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

    /// <summary>leaf_fifty_b: "unk1C==0 boundary still flags quartile change" - 0 is non-negative.</summary>
    [Fact]
    public void ZeroHealthBoundary_StillFlags()
    {
        var (unit, _, _) = MakeCsacFlyer();
        var hover = unit.HoverMover!;
        hover.F1C = 0;
        hover.F1E = 100;
        hover.F20 = SlotWord;

        unit.HoverWorld!.FlagQuartileChange(hover, 60);   // quarter 0 vs 2

        Assert.NotEqual(0u, unit.Flags & LiveEntity.QuartileFlag);
    }

    /// <summary>The impact call site passes the literal 0 (gUpdateHoverEnemy.c:256-257), not the prior +0x1C.</summary>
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
        mock.GroundHeight = 0;          // ground(0) + F68/2 >= Pos[1](0) -> impact

        HoverEnemyTick.Tick(o, 16, mock);

        Assert.Equal(1, mock.FlagCalls);
        Assert.Equal(0, mock.LastFlagValue);
    }

    /// <summary>The impact guard <c>unk20 != 0</c> (gUpdateHoverEnemy.c:255) keeps a zero slot word out of the hook.</summary>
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

    /// <summary>The impact guard <c>!(unk24 &amp; 0x40000)</c> (gUpdateHoverEnemy.c:256) keeps the self-positioned flag out.</summary>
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
    /// The approach reset keeps both original guards (gResetDroneApproach.c:62-66): a zero +0x20
    /// slot word or the +0x24 flag 0x40000 blocks the hook even with the descriptor authored.
    /// </summary>
    [Fact]
    public void ApproachReset_KeepsBothOriginalGuards()
    {
        // Guard 1: unk24 & 0x40000.
        var (system, _, fixture) = MakeSkyCaptain();
        var drone = system.Drone!;
        var captain = system.Target!;
        captain.Health = 10;
        drone.Body.Flags24 |= 0x40000;
        system.Advance(16, _ => 0);
        Assert.Equal(0u, captain.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(0, fixture.RefreshCount);

        // Guard 2: unk20 == 0 - the record carries no slot word, so the block never reaches the hook.
        var (system2, _, fixture2) = MakeSkyCaptain(slot: 0);
        var drone2 = system2.Drone!;
        var captain2 = system2.Target!;
        Assert.Equal(0, drone2.Body.F20);
        captain2.Health = 10;
        system2.Advance(16, _ => 0);
        Assert.Equal(0u, captain2.Flags & LiveEntity.QuartileFlag);
        Assert.Equal(0, fixture2.RefreshCount);
    }
}