using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 177: the dome field of a kind-13 weapon belongs to the slot that carries it. Retail
/// allocates one D_800A22F0 block per kind-13 slot in gResetPlayerWeaponLoadout
/// (gResetPlayerWeaponLoadout.c:106-107, slot index in block +0x54) and the upkeep of
/// gUpdateDomeFieldEffect.c:258-287 spends from the counter of that slot. The shipped id 0x05 is
/// CONFT's kind-13 record; the loadouts below put it in slots other than the shipped one through
/// the port's equip seam, which is fixture setup. Everything after the equip runs the production
/// frame (LevelScene.AdvanceSoloFrame) with the translated pad word of the real input path.
/// </summary>
public sealed class DomeEffectLoadoutTests
{
    private static void Frame(LevelScene level, uint pad = 0) =>
        level.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, pad, AnalogPad.Digital);

    private static LevelScene ConftScene(out LevelWeapons weapons)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        weapons = scene.Weapons!;
        weapons.LockedTarget = () => null;
        return scene;
    }

    [ConftFact]
    public void DomeUpkeepSpendsFromTheSlotThatCarriesTheKind13Weapon()
    {
        var scene = ConftScene(out var weapons);
        var record = weapons.Registry[0x05];
        Assert.Equal(13, record.Kind);

        // Fixture setup: an explicitly non-shipped layout with the shipped id 0x05 in slot 1.
        weapons.Equip(new byte[] { 0x00, 0x05, 0x10 });
        int[] ammo = weapons.Slots.Ammo.ToArray();
        int[] reserve = weapons.Slots.Reserve.ToArray();
        Assert.Equal(0, reserve[1]);
        Assert.False(weapons.DomeActive);

        // Real gameplay: the Cross button fires slot 1 for one frame and toggles the dome on.
        Frame(scene, WeaponInput.SecondaryMask);
        Assert.True(weapons.DomeActive);
        Assert.Equal(ammo[1] - 1, weapons.Slots.Ammo[1]);   // the shot itself
        Assert.Equal(ammo[0], weapons.Slots.Ammo[0]);
        Assert.Equal(ammo[2], weapons.Slots.Ammo[2]);

        // Real gameplay: the upkeep starts once the 60-tick hold of the toggle has passed
        // (gWeaponEffectUpdate.c:70, gUpdateDomeFieldEffect.c:251-254) and then repeats every
        // interval of the record. Only slot 1 pays for it. Frame f runs at gFrameTime 5 * (f + 1).
        int interval = record.HalfA.GapTicks;
        Assert.True(interval > 0);
        int spends = 0;
        int nextSpend = 0;
        for (int f = 1; f <= 200; f++)
        {
            int clock = RetailClock.TicksPerFrame * (f + 1);
            if (clock > 60 + RetailClock.TicksPerFrame && clock > nextSpend)
            {
                spends++;
                nextSpend = clock + interval;
            }
        }
        Assert.True(spends > 0);
        for (int f = 0; f < 200; f++) Frame(scene);
        Assert.Equal(ammo[1] - 1 - spends, weapons.Slots.Ammo[1]);
        Assert.Equal(ammo[0], weapons.Slots.Ammo[0]);
        Assert.Equal(ammo[2], weapons.Slots.Ammo[2]);
        Assert.Equal(reserve, weapons.Slots.Reserve);
        Assert.True(weapons.DomeActive);
        // The block that paid is the one the loadout reset allocated for slot 1.
        var allocated = Assert.Single(weapons.DomePool.Blocks, b => b is not null);
        Assert.Same(weapons.Slots, allocated!.Owner);
        Assert.Equal(1, allocated.Slot);
    }

    /// <summary>
    /// The <c>@leaf 8006AB38</c> case of tests/host/leaf_render_harness.c: the record sits in
    /// slot 1 and the reset allocates exactly one block, for slot 1, owned by the control block.
    /// </summary>
    [Fact]
    public void LoadoutResetAllocatesOneBlockForTheKind13Slot()
    {
        var registry = WeaponCatalog.BuildRegistry(
            WeaponRegistryTests.SyntheticRecord(5, 0x44, 44, 13, 10), new[] { 44 });
        Assert.Equal(13, registry[0x05].Kind);
        var slots = new WeaponSlots();
        slots.Reset(new byte[] { 0x99, 0x05, 0x98 }, registry);

        var block = Assert.Single(slots.DomePool.Blocks, b => b is not null);
        Assert.Same(slots, block!.Owner);
        Assert.Equal(1, block.Slot);
        Assert.False(block.Active);
        Assert.Equal(0, block.ToggleDeadline);
        Assert.Same(block, slots.DomePool.Find(slots));
    }

    /// <summary>Two kind-13 records allocate once per slot, in loadout order (the loop index).</summary>
    [Fact]
    public void TwoKind13SlotsAllocateOneBlockEachInLoadoutOrder()
    {
        var registry = WeaponCatalog.BuildRegistry(
            WeaponRegistryTests.SyntheticRecord(5, 0x44, 44, 13, 10), new[] { 44 });
        var slots = new WeaponSlots();
        slots.Reset(new byte[] { 0x05, 0x99, 0x05 }, registry);

        var blocks = slots.DomePool.Blocks.Where(b => b is not null).Select(b => b!).ToArray();
        Assert.Equal(new[] { 0, 2 }, blocks.Select(b => b.Slot));
        Assert.All(blocks, b => Assert.Same(slots, b.Owner));
        // gWeaponEffectUpdate.c:53-60 selects the owner's first block, not the slot being fired.
        Assert.Same(blocks[0], slots.DomePool.Find(slots));
        Assert.Equal(2, slots.DomePool.Blocks.Count(b => b is null));
    }

    /// <summary>
    /// The reset runs again when a loadout is equipped; the owner still holds one block per
    /// kind-13 slot and the table does not fill with duplicates.
    /// </summary>
    [Fact]
    public void ReEquipDoesNotAllocateASecondBlockPerSlot()
    {
        var registry = WeaponCatalog.BuildRegistry(
            WeaponRegistryTests.SyntheticRecord(5, 0x44, 44, 13, 10), new[] { 44 });
        var slots = new WeaponSlots();
        slots.Reset(new byte[] { 0x05, 0x05, 0x05 }, registry);
        slots.Reset(new byte[] { 0x05, 0x05, 0x05 }, registry);
        Assert.Equal(3, slots.DomePool.Blocks.Count(b => b is not null));
        Assert.Equal(new[] { 0, 1, 2 }, slots.DomePool.Blocks.Where(b => b is not null).Select(b => b!.Slot));
    }

    /// <summary>
    /// D_800A22F0 has four entries: the fifth allocation returns null (gAllocDomeEffectBlock.c:157)
    /// and so does the lazy lookup of an owner without a block (gWeaponEffectUpdate.c:57-58).
    /// </summary>
    [Fact]
    public void FifthAllocationFailsLikeTheFourEntryTable()
    {
        var registry = WeaponCatalog.BuildRegistry(
            WeaponRegistryTests.SyntheticRecord(5, 0x44, 44, 13, 10), new[] { 44 });
        var pool = new DomeEffectPool();
        var owners = Enumerable.Range(0, 4).Select(_ => new WeaponSlots { DomePool = pool }).ToArray();
        foreach (var owner in owners) owner.Reset(new byte[] { 0x05, 0x05, 0x05 }, registry);
        // P0 takes three entries, P1 the last one; P2 and P3 get nothing.
        Assert.Equal(4, pool.Blocks.Count(b => b is not null));
        Assert.Equal(new[] { 0, 1, 2 }, pool.Blocks.Take(3).Select(b => b!.Slot));
        Assert.Same(owners[0], pool.Blocks[0]!.Owner);
        Assert.Same(owners[1], pool.Blocks[3]!.Owner);
        Assert.Equal(0, pool.Blocks[3]!.Slot);
        Assert.Null(pool.Find(owners[2]));
        Assert.Null(pool.Find(owners[3]));

        // A fifth owner fails both the allocation and the lazy lookup of gWeaponEffectUpdate.c:57-58.
        var late = new WeaponSlots { DomePool = pool };
        late.Reset(new byte[] { 0x05, 0x10, 0x20 }, registry);
        Assert.Null(pool.Find(late));
        Assert.Null(pool.FindOrAllocate(late));
    }

    /// <summary>
    /// gPrepareAndSubmitFrame.c:150-157 resets P0 then P1 into one table: the lookup of an owner
    /// skips the blocks of the other owner, and the second reset keeps the first owner's blocks.
    /// A loadout without a kind-13 record keeps the lazy slot-0 block (gWeaponEffectUpdate.c:56).
    /// </summary>
    [Fact]
    public void OwnerLookupSkipsOtherOwnersAndKeepsTheLazySlotZeroFallback()
    {
        var dome = WeaponRegistryTests.SyntheticRecord(5, 0x44, 44, 13, 10);
        var plain = WeaponRegistryTests.SyntheticRecord(0x10, 0x45, 45, 3, 10);
        var registry = WeaponCatalog.BuildRegistry(dome.Concat(plain).ToArray(), new[] { 44, 45 });
        Assert.Equal(2, registry.Count);
        var pool = new DomeEffectPool();
        var p1 = new WeaponSlots { DomePool = pool, Port = 1 };
        var p0 = new WeaponSlots { DomePool = pool };
        p0.Reset(new byte[] { 0x05, 0x10, 0x05 }, registry);
        p1.Reset(new byte[] { 0x10, 0x05, 0x20 }, registry);

        var p0Block = pool.Find(p0);
        Assert.NotNull(p0Block);
        Assert.Equal(0, p0Block!.Slot);       // P0's first block, although slot 2 also carries one
        Assert.Same(p0Block, pool.Blocks[0]);
        Assert.Same(pool.Blocks[2], pool.Find(p1));
        Assert.Equal(1, pool.Blocks[2]!.Slot);
        Assert.Equal(2, pool.Blocks.Count(b => b is not null && ReferenceEquals(b.Owner, p0)));

        var p2 = new WeaponSlots { DomePool = pool };
        p2.Reset(new byte[] { 0x10, 0x10, 0x10 }, registry);
        Assert.Null(pool.Find(p2));
        var lazy = pool.FindOrAllocate(p2);
        Assert.NotNull(lazy);
        Assert.Equal(0, lazy!.Slot);
        Assert.Same(lazy, pool.Find(p2));
    }

    private static PrecinctAssaultSession TwoPlayerSession(byte[] p0Loadout, byte[] p1Loadout)
    {
        var session = new PrecinctAssaultSession
        {
            Players = 2,
            Split = 1,
            PlayerOption = WeaponSlots.DefaultDifficulty,
            PlayerOption2 = WeaponSlots.DefaultDifficulty,
        };
        for (int i = 0; i < WeaponSlots.Count; i++)
        {
            session.Loadout[i] = p0Loadout[i];
            session.Loadout[WeaponSlots.Count + i] = p1Loadout[i];
        }
        return session;
    }

    /// <summary>
    /// Production CONFT two-player setup (EnableFiring then EnableSecondPlayer): both player control
    /// blocks share the scene's single four-entry D_800A22F0 table in P0-then-P1 order and hit the
    /// shared four-entry capacity together.
    /// </summary>
    [ConftFact]
    public void ProductionConftTwoPlayerSceneSharesOnePoolInOrderAndCapacity()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        var session = TwoPlayerSession(new byte[] { 0x05, 0x05, 0x05 }, new byte[] { 0x10, 0x05, 0x05 });
        scene.EnableFiring(session);
        scene.EnableSecondPlayer();

        var p0 = scene.Weapons!.Slots;
        var p1 = scene.Pickups!.Players[1]!.Slots;
        Assert.NotSame(p0, p1);
        Assert.Same(scene.DomePool, scene.Weapons.DomePool);
        Assert.Same(scene.DomePool, p0.DomePool);
        Assert.Same(scene.DomePool, p1.DomePool);

        // P0 claims entries 0..2 (slots 0..2); P1 claims the last free entry 3 (slot 1) and stops at capacity 4.
        Assert.All(scene.DomePool.Blocks, Assert.NotNull);
        Assert.Equal(new[] { 0, 1, 2 }, scene.DomePool.Blocks.Take(3).Select(b => b!.Slot));
        Assert.All(scene.DomePool.Blocks.Take(3), b => Assert.Same(p0, b!.Owner));
        Assert.Same(p1, scene.DomePool.Blocks[3]!.Owner);
        Assert.Equal(1, scene.DomePool.Blocks[3]!.Slot);
        Assert.Same(scene.DomePool.Blocks[0], scene.DomePool.Find(p0));
        Assert.Same(scene.DomePool.Blocks[3], scene.DomePool.Find(p1));
    }

    /// <summary>
    /// Reverse production call order (EnableSecondPlayer before EnableFiring): AttachSecondPlayerResupply
    /// still runs after P0's loadout reset in EnableFiring, so both owners share the scene's pool in
    /// P0-then-P1 order (gPrepareAndSubmitFrame.c:150-157).
    /// </summary>
    [ConftFact]
    public void ProductionConftAttachSecondPlayerBeforeEnableFiringSharesPoolInOriginalOrder()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableSecondPlayer();
        var session = TwoPlayerSession(new byte[] { 0x05, 0x10, 0x20 }, new byte[] { 0x10, 0x05, 0x20 });
        scene.EnableFiring(session);

        var p0 = scene.Weapons!.Slots;
        var p1 = scene.Pickups!.Players[1]!.Slots;
        Assert.Same(scene.DomePool, p0.DomePool);
        Assert.Same(scene.DomePool, p1.DomePool);
        Assert.Equal(2, scene.DomePool.Blocks.Count(b => b is not null));
        Assert.Same(p0, scene.DomePool.Blocks[0]!.Owner);
        Assert.Equal(0, scene.DomePool.Blocks[0]!.Slot);
        Assert.Same(p1, scene.DomePool.Blocks[1]!.Owner);
        Assert.Equal(1, scene.DomePool.Blocks[1]!.Slot);
        Assert.Same(scene.DomePool.Blocks[0], scene.DomePool.Find(p0));
        Assert.Same(scene.DomePool.Blocks[1], scene.DomePool.Find(p1));
    }

    /// <summary>
    /// Rebinding the second player through AttachSecondPlayer releases the previous P1 blocks from the
    /// scene's pool without leaking duplicates or disturbing an active P0 dome block.
    /// </summary>
    [ConftFact]
    public void ProductionConftRebindingSecondPlayerReleasesOldBlocksWithoutDisruptingP0()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        var session = TwoPlayerSession(new byte[] { 0x05, 0x10, 0x20 }, new byte[] { 0x05, 0x05, 0x10 });
        scene.EnableFiring(session);
        var weapons = scene.Weapons!;
        weapons.LockedTarget = () => null;

        Frame(scene, WeaponInput.PrimaryMask);
        Assert.True(weapons.DomeActive);
        var p0Block = scene.DomePool.Find(weapons.Slots)!;

        scene.EnableSecondPlayer();
        var p1First = scene.Pickups!.Players[1]!.Slots;
        Assert.Equal(3, scene.DomePool.Blocks.Count(b => b is not null));
        Assert.NotNull(scene.DomePool.Find(p1First));

        scene.AttachSecondPlayer(new MechBody(), 99);
        scene.AttachSecondPlayer(new MechBody(), scene.SecondActor!.Id);

        var p1Current = scene.Pickups.Players[1]!.Slots;
        Assert.NotSame(p1First, p1Current);
        Assert.Same(scene.DomePool, p1Current.DomePool);
        Assert.Null(scene.DomePool.Find(p1First));
        Assert.Equal(3, scene.DomePool.Blocks.Count(b => b is not null));
        Assert.Same(p0Block, scene.DomePool.Blocks[0]);
        Assert.Same(p0Block, scene.DomePool.Find(weapons.Slots));
        Assert.True(weapons.DomeActive);
        Assert.Equal(new[] { 0, 1 },
            scene.DomePool.Blocks.Where(b => b is not null && ReferenceEquals(b.Owner, p1Current)).Select(b => b!.Slot));
        Assert.Same(scene.DomePool.Blocks[1], scene.DomePool.Find(p1Current));
    }

    /// <summary>
    /// When P0 carries no kind-13 record in a two-player CONFT scene, P1 takes entry 0 and P0 keeps
    /// the lazy slot-0 allocation path (gWeaponEffectUpdate.c:53-60) in the same pool.
    /// </summary>
    [ConftFact]
    public void ProductionConftPlainP0KeepsLazySlotZeroFallbackBesideP1()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        var session = TwoPlayerSession(new byte[] { 0x00, 0x10, 0x20 }, new byte[] { 0x05, 0x10, 0x20 });
        scene.EnableFiring(session);
        scene.EnableSecondPlayer();

        var p0 = scene.Weapons!.Slots;
        var p1 = scene.Pickups!.Players[1]!.Slots;
        Assert.Same(scene.DomePool, p1.DomePool);
        Assert.Same(p1, scene.DomePool.Blocks[0]!.Owner);
        Assert.Null(scene.DomePool.Find(p0));

        var lazy = scene.DomePool.FindOrAllocate(p0);
        Assert.NotNull(lazy);
        Assert.Same(p0, lazy!.Owner);
        Assert.Equal(0, lazy.Slot);
        Assert.Same(lazy, scene.DomePool.Blocks[1]);
        Assert.Same(p1, scene.DomePool.Blocks[0]!.Owner);
    }
}
