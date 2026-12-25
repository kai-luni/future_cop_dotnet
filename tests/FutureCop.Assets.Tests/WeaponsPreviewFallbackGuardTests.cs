using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 226: <see cref="LevelWeapons"/> no longer carries the port-only emitter fallback when
/// <see cref="LevelWeapons.SpawnFactory"/> is null. This guard asserts that the production path
/// (<c>new LevelScene(...)</c> + <see cref="LevelScene.EnableFiring"/>) attaches the scene's
/// <see cref="SpawnTableFactory"/> and routes fired weapon spawns through it
/// (<c>gSpawnTypeAtOwner.c:81-94</c>, <c>gSpawnObjectFromTable.c:347-351</c>,
/// <c>gApplySpawnTypeFlags.c:38-44</c>).
/// </summary>
public sealed class WeaponsPreviewFallbackGuardTests
{
    [ConftFact]
    public void ProductionFiringWiresSpawnFactoryAndRoutesFiredEmittersThroughIt()
    {
        string mis = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(mis);
        scene.EnableMechMovement();
        scene.EnableFiring();

        var weapons = Assert.IsType<LevelWeapons>(scene.Weapons);
        var factory = Assert.IsType<SpawnTableFactory>(weapons.SpawnFactory);

        // Production frame firing of slot 1 spawns the shot's secondary effect through SpawnFactory.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 3, WeaponInput.SecondaryMask, AnalogPad.Digital);
        Assert.NotEmpty(weapons.Shots);
        Assert.NotEmpty(weapons.EffectSpawns);

        // Clear the slot-1 spawn and fire slot 0 straight down so the clipped 0x0A beam spawns its
        // shipped kind-0x5E impact emitter (bank 1, column 0x15) through SpawnFactory.
        weapons.EffectSpawns.Clear();
        var walker = scene.Walker!;
        walker.AxisX = 0;
        walker.AxisY = -0x10000;
        walker.AxisZ = 0;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(walker, scene.Parts, 0));
        weapons.AdvanceBeams();

        var impact = Assert.Single(weapons.EffectSpawns, e => e.Column == 0x15 && e.Row == 1);
        var emitter = Assert.IsType<PeriodicParticleEmitter>(impact.PeriodicEmitter);
        Assert.Contains(emitter, scene.PeriodicEmitters);
        byte expectedFlags10 = (byte)(SpawnTableFactory.ApplySpawnTypeFlags(
            0, factory.GetCellFlags(1, 0x15), recordPresent: true) | 2);
        Assert.Equal(expectedFlags10, emitter.Flags10);
    }

    [ConftFact]
    public void WithoutSpawnFactory_WeaponEffectsAndPeriodicEmittersAreNotCreated()
    {
        string mis = LevelSceneRetirementTests.FindMission()!;
        var file = new MisFile(mis);
        var scene = new LevelScene(mis);
        scene.EnableMechMovement();

        var weapons = new LevelWeapons(file);
        Assert.Null(weapons.SpawnFactory);
        weapons.BeamGroundMap = scene.Map;

        var walker = scene.Walker!;
        walker.AxisX = 0;
        walker.AxisY = -0x10000;
        walker.AxisZ = 0;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(walker, scene.Parts, 0));
        weapons.AdvanceBeams();

        Assert.Empty(weapons.EffectSpawns);
    }
}
