using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class Kind5DLightTests
{
    [ConftFact]
    public void SquareLightColourStepsThroughTheProductionFrame()
    {
        string mission = LevelSceneRetirementTests.FindMission() ?? throw new InvalidOperationException();
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        Assert.Equal(0, weapons.RecordOf(0)!.Id);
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
        var node = Assert.Single(spawn.LightNodes!);
        var light = Assert.IsType<MapLightNode>(node.MapLightNode);
        var grid = weapons.MapLightGrid!;
        Assert.Same(light, grid.Head(light.Cell));
        Assert.Equal(((short)-423, (short)-106, (short)-106), spawn.LightObject!.ColourSteps);

        // gInitObjectLightColorSteps.c:59-61: (-127,-32,-32)*4096/1228,
        // truncated toward zero to (-423,-106,-106); gUpdateObjectLights.c:85-94
        // arithmetic-shifts each signed product by eight for a 5-tick frame.
        // The spawn frame already runs the light list pass once.
        int[][] rgb = { new[] {118,29,29}, new[] {109,26,26},
            new[] {100,23,23}, new[] {91,20,20}, new[] {82,17,17} };
        foreach (var expected in rgb)
        {
            Assert.Equal((expected[0], expected[1], expected[2]), ((int)light.Red, (int)light.Green, (int)light.Blue));
            scene.Render(new LevelCamera());
            Assert.Contains(scene.MapCellNodePackets, p => (p[1] & 0x00FFFFFF) ==
                (uint)(expected[0] | expected[1] << 8 | expected[2] << 16));
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        }
        for (int frame = 0; frame < 120 && weapons.LightObjectNodes.Contains(node); frame++)
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(node, weapons.LightObjectNodes);
        Assert.DoesNotContain(light, Enumerable.Range(0, grid.Width * grid.Height)
            .SelectMany(i => Chain(grid.Head(i))));
        for (int frame = 0; frame < 120 && weapons.EffectSpawns.Any(e => e.Column == 0x14); frame++)
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(weapons.EffectSpawns, e => e.Column == 0x14);
        scene.Render(new LevelCamera());
        Assert.Empty(scene.MapCellNodePackets);
    }

    private static IEnumerable<MapLightNode> Chain(MapLightNode? node)
    {
        for (; node is not null; node = node.Next) yield return node;
    }
}
