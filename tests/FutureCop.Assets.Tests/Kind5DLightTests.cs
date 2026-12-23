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

    [Fact]
    public void DrainAndStepColourMatchCBranches()
    {
        // gInitObjectLightColorSteps.c:45-53 + gDrainObjectLightColor.c:37-64 (flags66 & 0x100):
        // total=R, first=G, second=B drained in priority B -> G -> R; R==0 stops early.
        var drainPayload = new byte[0x58];
        drainPayload[0x04] = LightObjectEffect.SpawnKind;
        drainPayload[0x41] = 10; // R
        drainPayload[0x42] = 6;  // G
        drainPayload[0x43] = 4;  // B
        drainPayload[0x48] = 0x10; drainPayload[0x49] = 0x00; // count94 = 16 -> ((20 << 12) / 16) = 5120
        drainPayload[0x56] = 0x10; drainPayload[0x57] = 0x01; // flags66 = 0x110 (0x100 | 0x10)
        var drain = new LightObjectEffect(new SpawnTableRecord(LightObjectEffect.SpawnKind, 0, 0, 0, drainPayload));
        Assert.Equal(((short)5120, (short)5120, (short)5120), drain.ColourSteps);
        // dt=1 -> x = 5120 >> 8 = 20: drains B(4) -> G(6) -> R(10) -> (0,0,0).
        Assert.Equal(((byte)0, (byte)0, (byte)0), drain.StepColour(10, 6, 4, 1));
        // Partial drain across B -> G boundary: B=2, G=6, R=10 with dt=1 (amount=20) would drain all;
        // use smaller rate: count94=256 -> rate = (20<<12)/256 = 320, dt=5 -> x = 1600>>8 = 6.
        drainPayload[0x48] = 0x00; drainPayload[0x49] = 0x01; // 256
        var partial = new LightObjectEffect(new SpawnTableRecord(LightObjectEffect.SpawnKind, 0, 0, 0, drainPayload));
        Assert.Equal(((byte)10, (byte)4, (byte)0), partial.StepColour(10, 6, 4, 5));
        // R==0 early return leaves G/B untouched (gDrainObjectLightColor.c:39-41).
        Assert.Equal(((byte)0, (byte)6, (byte)4), partial.StepColour(0, 6, 4, 5));
    }

    private static IEnumerable<MapLightNode> Chain(MapLightNode? node)
    {
        for (; node is not null; node = node.Next) yield return node;
    }
}
