using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 246: retail has one primary random stream, func_80019668 (gAdvancePrimaryPrng.c: one state
/// table, one cursor), seeded once per mission (gInitializeMissionModule.c:193). Every consumer of a
/// level - weapons, spawn factory, map tile animations, walker world, Sky Captain, Csac spawner with
/// its script VM, purchase pads and army world - must draw from that one sequence, so a draw by one
/// consumer shifts the values every later consumer receives.
/// </summary>
public sealed class PrimaryRandomStreamTests
{
    private static LevelScene CreateScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    private static void Frame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

    /// <summary>Acceptance 1: the production level path hands every consumer the same instance.</summary>
    [ConftFact]
    public void EveryPrimaryStreamConsumerOfTheLevelSharesOneGenerator()
    {
        var scene = CreateScene();
        var primary = scene.PrimaryRandom;
        Assert.Same(primary, scene.CsacSpawner!.Random);
        Assert.Same(primary, scene.PurchasePads!.Random);
        Assert.Same(primary, scene.SkyCaptain!.Random);
        Assert.Same(primary, scene.WalkerWorld!.Random);
        // The chase cameras jitter by drawing func_80019668 inside their update
        // (gUpdateChaseCamera.c:525,531), so they share the level stream too (todo 247).
        Assert.Same(primary, scene.ChaseCamera.Random);
        Assert.Same(primary, scene.SecondChaseCamera.Random);
        // The VM's op-11 source (RpnsVmState.InitRetailRandomState, 80069B58.c:47-54) is bound to it.
        Assert.Same(primary, scene.PurchasePads.VmState.RandomSource!.Target);
    }

    /// <summary>
    /// Acceptance 2: one frame with the primary trigger held draws the weapon values
    /// (<see cref="LevelWeapons.Random"/>) from the shared stream, so the next value the Csac spawner
    /// receives after that frame is the one an identical frame without fire hands out <c>k</c> draws
    /// later, where <c>k</c> counts exactly the weapon delegate's draws. With one generator per
    /// consumer the spawner's next value would not move at all. The trigger holds the 0x0B beam
    /// (record 0x03), whose strip of gBuildRibbonBeamStrip.c:354-356 is the draw the firing frame
    /// makes: 3 * (segments - 1) values per accepted shot (gBeamPartUpdate.c:389-402).
    /// </summary>
    [ConftFact]
    public void AWeaponDrawShiftsTheValueTheCsacSpawnerReceivesNext()
    {
        var quiet = CreateScene();
        var firing = CreateScene();
        firing.Weapons!.Equip(new byte[] { 0x03, 0x03, 0x03 });
        quiet.Weapons!.Equip(new byte[] { 0x03, 0x03, 0x03 });
        for (int i = 0; i < 3; i++)
        {
            Frame(quiet);
            Frame(firing);
        }
        Assert.Equal(quiet.CsacSpawner!.Random.Next(), firing.CsacSpawner!.Random.Next());

        var weapons = firing.Weapons!;
        int fireDraws = 0;
        var weaponRandom = weapons.Random;
        weapons.Random = () => { fireDraws++; return weaponRandom(); };
        firing.HeldPadWord = WeaponInput.PrimaryMask;
        Frame(firing);
        Frame(quiet);
        Assert.True(fireDraws > 0, "the held trigger drew nothing from the weapon delegate");
        int perShot = 3 * ((weapons.RibbonParameters(weapons.RecordOf(0)!.HalfA) ?? RibbonParams.Default).Segments - 1);
        Assert.Equal(0, fireDraws % perShot);

        int next = firing.CsacSpawner.Random.Next();
        var quietSequence = Enumerable.Range(0, fireDraws + 1).Select(_ => quiet.CsacSpawner.Random.Next()).ToArray();
        Assert.NotEqual(quietSequence[0], next);
        Assert.Equal(quietSequence[fireDraws], next);
    }

    /// <summary>
    /// gStepGameplayFrameTime.c:111-113 steps the map tile animations in the frame-time step, before
    /// the session frame, so their func_80019668 draws (the D_800A2730 counter reloads once SLFX is on;
    /// the CONFT raster replay draws 256 of them in 120 frames) come ahead of the Sky Captain's
    /// message-6 draws and of the registered spawners on the shared stream.
    /// </summary>
    [ConftFact]
    public void MapTileAnimationsStepBeforeTheSessionFrame()
    {
        var scene = CreateScene();
        var order = new List<string>();
        scene.MapTileAnimationTrace = () => order.Add("tiles");
        scene.SkyCaptainTickTrace = _ => order.Add("captain");
        scene.FramePhaseTrace = phase => order.Add(phase.ToString());
        Frame(scene);
        Assert.Equal("tiles", order[0]);
        Assert.Equal(1, order.Count(o => o == "tiles"));
        Assert.True(order.IndexOf("captain") > 0, "the Captain did not tick after the tile step");
        Assert.True(order.IndexOf(nameof(LevelScene.FramePhase.RegisteredSpawners)) > order.IndexOf("captain"));
    }
}
