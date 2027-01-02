using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>Production kind-0x5D requests retain the data needed by the map light renderer.</summary>
public sealed class MapLightRequestTests
{
    [ConftFact]
    public void SquareMuzzleRetainsTheCompleteLightRequestOnItsNode()
    {
        string mission = LevelSceneRetirementTests.FindMission()
            ?? throw new InvalidOperationException("Retail disc not found.");
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        Assert.Equal(0x00, weapons.RecordOf(0)!.Id);
        Assert.Equal(0x14, weapons.RecordOf(0)!.HalfA.SecondaryColumn);
        weapons.Slots.Timers[0] = 0;
        WeaponEffectSpawn? spawn = null;
        for (int frame = 0; frame < 9 && spawn is null; frame++)
        {
            scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital);
            spawn = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x14);
        }
        Assert.NotNull(spawn);
        Assert.Equal(LightObjectEffect.SpawnKind, spawn!.Kind);
        var light = Assert.IsType<LightObjectEffect>(spawn.LightObject);
        var node = Assert.Single(spawn.LightNodes!);
        Assert.Contains(node, weapons.LightObjectNodes);

        var request = Assert.IsType<LightRequest>(node.ObjectLightRequest);
        Assert.Equal(light.BuildLightRequest((spawn.X, spawn.Y, spawn.Z)), request);
        Assert.Equal(6, request.PoolId);
        Assert.Equal(0xF001, request.Angle);
        Assert.Equal(0, request.Unk1E);
    }
}
