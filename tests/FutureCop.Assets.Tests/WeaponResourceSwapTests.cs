using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 233: the weapon projectile resource swap (<c>+0x44</c>/<c>+0x50</c>, aRSL slots 0 and 3)
/// must be live state on the shared registry record and consumed by the fire path, not a latent
/// cache. gRegistryLoad (func_8006A918:95-101) seeds the two words from the record's first and
/// fourth aRSL Cobj references; gWeaponSlotUpdate (func_8006BA50:215-222) exchanges them when a
/// reserve-driven shot empties <c>+0x8A</c>, and gRefillWeaponSlotReserve (func_8006BDFC:70-76)
/// exchanges them when a refill finds <c>+0x8A &lt;= 0</c>. gWeaponFireDispatch
/// (func_8006ACB0:225-265) passes <c>config + 0x44</c> to every spawner as the model pointer for
/// BOTH halves, so the live word - not the half - selects the projectile model.
/// </summary>
/// <remarks>
/// <para>
/// These tests drive the production fire path: a confirmed <see cref="PrecinctAssaultSession"/>
/// loadout through <see cref="LevelScene.EnableFiring(PrecinctAssaultSession?)"/> (the
/// gResetActorAndPlaceView.c:224-234 copy), then pad -&gt; <see cref="LevelScene.AdvanceSoloFrame"/>
/// -&gt; LevelWeapons, reading the model of every shot that leaves the muzzle. Difficulty 0
/// (session +0x08 = 0) leaves the ammunition unscaled.
/// </para>
/// <para>
/// <b>Contradiction with the todo example (reported, not bent to fit).</b> The todo acceptance
/// says "the 15 reserve shots use model 51 and the next shot uses model 52". The C and the retail
/// data give the opposite model order. gResetPlayerWeaponLoadout (func_8006AB38,
/// gResetPlayerWeaponLoadout.c:80,89) fills the reserve counter <c>+0x8A</c> from
/// <c>data-&gt;value3</c> = record <c>+0x26</c> (struct Data, :4-13), which is 0 for every shipped
/// two-model weapon - NOT from the <c>+0x28</c> reserve word. So a fresh equip has reserve 0 and
/// the authored words (slot0/slot3 = 51/52 for 0x22). The only production way to obtain the 15
/// reserve rounds is a reserve refill, and func_8006BDFC:70-76 swaps the words FIRST because it
/// finds <c>+0x8A &lt;= 0</c>, then reloads <c>+0x8A</c> from the scaled <c>+0x28</c> word (15).
/// Therefore the 15 reserve shots spawn the swapped slot-3 model 52, the exhaustion swap
/// (func_8006BA50:219-221) restores 51/52, and the next first-half shot spawns 51. A second
/// empty-reserve refill swaps back to 52/51. The assertions below pin that C-verified sequence.
/// Retail CONFT.MIS records: 0x22 (tACT 0x4E) aRSL 51/52, +0x26 = 0, +0x28 = 15; 0x13 (tACT 0x46)
/// 45/46, +0x28 = 80; 0x14 (tACT 0x47) 47/48, +0x28 = 10; 0x21 (tACT 0x4C) 47/48, +0x28 = 15.
/// </para>
/// </remarks>
public sealed class WeaponResourceSwapTests
{
    private const uint FireSlot0 = WeaponInput.PrimaryMask; // Square fires slot 0

    /// <summary>
    /// A live CONFT scene with <paramref name="primaryId"/> equipped in slot 0 through the session
    /// loadout, difficulty 0, standing in the clear lane east of outpost 113 facing +x (the
    /// GrenadeSlot3 fixture) so projectiles fly free of terrain while their models are read.
    /// </summary>
    private static LevelScene NewScene(byte primaryId, out LevelWeapons weapons, out MechBody walker)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        var session = new PrecinctAssaultSession { PlayerOption = 0, PlayerOption2 = 0, Split = 1 };
        session.Loadout[0] = primaryId;
        session.Loadout[1] = 0x10;
        session.Loadout[2] = 0x20;
        scene.EnableFiring(session);
        weapons = scene.Weapons!;
        walker = scene.Walker!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        walker.X = outpost.X;
        walker.Z = outpost.Z - 0xE000;
        walker.Y = outpost.Y;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = 0;
        walker.AxisZ = 0;
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        // No lock: action 2 falls back to 1 and posB = posA + owner axis (gWeaponFireDispatch.c:146-150).
        weapons.LockedTarget = () => null;
        return scene;
    }

    /// <summary>
    /// Holds the slot-0 trigger and advances solo frames until <paramref name="count"/> shots have
    /// left the muzzle, returning their model ids in fire order. The player's health is pinned to
    /// its maximum each frame so the production fire path keeps running through the combat; the
    /// resource swap under test is driven only by firing and refill, not by this stabilization.
    /// </summary>
    private static List<int> FireModels(LevelScene scene, LevelWeapons weapons, int count)
    {
        var models = new List<int>();
        var seen = new HashSet<Shot>(weapons.Shots);
        scene.HeldPadWord = FireSlot0;
        for (int frame = 0; frame < 4000 && models.Count < count; frame++)
        {
            if (scene.PlayerUnit is { } unit) unit.Health = unit.MaxHealth;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            foreach (var shot in weapons.Shots)
                if (seen.Add(shot)) models.Add(shot.Model.Id);
        }
        scene.HeldPadWord = 0;
        Assert.True(models.Count == count,
            $"expected {count} shots, fired {models.Count} (models: {string.Join(",", models)})");
        return models;
    }

    /// <summary>
    /// Walks over the slot-0 reserve pickup <paramref name="sectionId"/> (payload 0x03000010) until
    /// its instant payout refills the reserve. func_8002FF6C -&gt; func_8002FC90 -&gt; func_8006BDFC
    /// finds the reserve nonpositive, copies the +0x2A cycle byte and swaps +0x44/+0x50, then
    /// reloads +0x8A from the scaled +0x28 word.
    /// </summary>
    private static void RefillReserveAtPickup(LevelScene scene, MechBody walker, int sectionId)
    {
        var pickup = scene.Pickups!.Items.Single(i => i.SectionId == sectionId);
        Assert.Equal(0x03000010u, pickup.Payload);
        var slots = scene.Weapons!.Slots;
        for (int frame = 0; frame < 40 && slots.Reserve[0] <= 0; frame++)
        {
            walker.X = pickup.X;
            walker.Y = pickup.Y;
            walker.Z = pickup.Z;
            scene.AttachWalker(walker);
            if (scene.PlayerUnit is { } unit) unit.Health = unit.MaxHealth;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        }
        Assert.True(slots.Reserve[0] > 0, $"pickup {sectionId} never refilled slot 0 reserve");
    }

    /// <summary>
    /// The C-verified live-swap sequence for one two-model weapon: a fresh equip has reserve 0 and
    /// the authored words; an empty-reserve refill swaps them and establishes the reserve; the
    /// reserve shots spawn the swapped slot-3 model; the exhaustion swap restores the slot-0 model
    /// for the next first-half shot.
    /// </summary>
    private static void AssertLiveSwap(byte id, int reserveLimit, int slot0Model, int slot3Model)
    {
        var scene = NewScene(id, out var weapons, out var walker);
        var record = weapons.RecordOf(WeaponSlots.PrimarySlot)!;
        Assert.Equal(id, record.Id);
        var slots = weapons.Slots;
        // gResetPlayerWeaponLoadout.c:80,89: reserve at equip is record +0x26 (0), not +0x28.
        Assert.Equal(0, slots.Reserve[0]);
        Assert.Equal((slot0Model, slot3Model), WeaponSlots.ProjectileResourceWords(record));

        // Empty-reserve refill swaps the words first (func_8006BDFC:70-76), then reloads +0x28.
        RefillReserveAtPickup(scene, walker, 285);
        Assert.Equal(reserveLimit, slots.Reserve[0]);
        Assert.Equal((slot3Model, slot0Model), WeaponSlots.ProjectileResourceWords(record));

        // Every reserve-driven shot spawns the live +0x44 word = the swapped slot-3 model.
        var reserveShots = FireModels(scene, weapons, reserveLimit);
        Assert.All(reserveShots, m => Assert.Equal(slot3Model, m));
        // The shot that empties the reserve swaps the words back (func_8006BA50:219-221).
        Assert.Equal(0, slots.Reserve[0]);
        Assert.Equal((slot0Model, slot3Model), WeaponSlots.ProjectileResourceWords(record));

        // The next shot is first-half and spawns the restored slot-0 model.
        var nextShot = FireModels(scene, weapons, 1);
        Assert.Equal(slot0Model, nextShot[0]);
    }

    [ConftFact]
    public void Weapon0x22ReserveShotsSpawnTheSwappedModel52AndExhaustionRestores51ThenRefillSwapsBack()
    {
        var scene = NewScene(0x22, out var weapons, out var walker);
        var record = weapons.RecordOf(WeaponSlots.PrimarySlot)!;
        Assert.Equal(0x22, record.Id);
        var slots = weapons.Slots;
        Assert.Equal(0, slots.Reserve[0]);   // record +0x26
        Assert.Equal(30, slots.Ammo[0]);     // record +0x06, unscaled at difficulty 0
        Assert.Equal((51, 52), WeaponSlots.ProjectileResourceWords(record));

        // First empty-reserve refill: swaps to 52/51 and establishes the 15 reserve rounds.
        RefillReserveAtPickup(scene, walker, 285);
        Assert.Equal(15, slots.Reserve[0]);
        Assert.Equal(1, slots.Cycles[0]);    // record +0x2A cycle byte copied into +0x93
        Assert.Equal((52, 51), WeaponSlots.ProjectileResourceWords(record));

        // The 15 reserve shots spawn the swapped slot-3 model 52; exhaustion swaps back to 51/52.
        var reserveShots = FireModels(scene, weapons, 15);
        Assert.All(reserveShots, m => Assert.Equal(52, m));
        Assert.Equal(0, slots.Reserve[0]);
        Assert.Equal((51, 52), WeaponSlots.ProjectileResourceWords(record));

        // The next first-half shot spawns the restored slot-0 model 51.
        Assert.Equal(51, FireModels(scene, weapons, 1)[0]);

        // A second empty-reserve refill (pickup 293) swaps the words back to 52/51.
        RefillReserveAtPickup(scene, walker, 293);
        Assert.Equal(15, slots.Reserve[0]);
        Assert.Equal((52, 51), WeaponSlots.ProjectileResourceWords(record));
        Assert.Equal(52, FireModels(scene, weapons, 1)[0]);
    }

    [ConftFact]
    public void Weapon0x13ReserveShotsSpawnTheSwappedModel46AndExhaustionRestores45() =>
        AssertLiveSwap(0x13, reserveLimit: 80, slot0Model: 45, slot3Model: 46);

    [ConftFact]
    public void Weapon0x14ReserveShotsSpawnTheSwappedModel48AndExhaustionRestores47() =>
        AssertLiveSwap(0x14, reserveLimit: 10, slot0Model: 47, slot3Model: 48);

    [ConftFact]
    public void Weapon0x21ReserveShotsSpawnTheSwappedModel48AndExhaustionRestores47() =>
        AssertLiveSwap(0x21, reserveLimit: 15, slot0Model: 47, slot3Model: 48);
}