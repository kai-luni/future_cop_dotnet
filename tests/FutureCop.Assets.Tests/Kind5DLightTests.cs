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
        // Retail frame order (gRunEntityWorldTick.c:103 vs :109-112): the spawn frame runs no
        // integration - the node waits on the D_8009F314 pending list until the tick-end drain -
        // so the observed colour is the unstepped request rgb and the first step lands on the
        // next frame.
        Assert.Equal((127, 32, 32), ((int)light.Red, (int)light.Green, (int)light.Blue));
        int[][] rgb = { new[] {118,29,29}, new[] {109,26,26},
            new[] {100,23,23}, new[] {91,20,20}, new[] {82,17,17} };
        foreach (var expected in rgb)
        {
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
            Assert.Equal((expected[0], expected[1], expected[2]), ((int)light.Red, (int)light.Green, (int)light.Blue));
            scene.Render(new LevelCamera());
            Assert.Contains(scene.MapCellNodePackets, p => (p[1] & 0x00FFFFFF) ==
                (uint)(expected[0] | expected[1] << 8 | expected[2] << 16));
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

    /// <summary>
    /// gRunSoloSessionFrame.c:183 / gRunSessionFrame.c:231 -&gt; gRunEntityWorldTick.c:103 -&gt;
    /// gRunSceneListPasses.c:47 -&gt; gUpdateObjectLights.c:84-95: object-light colour stepping runs
    /// exactly once per world tick with gFrameDelta, independent of locomotion substeps (0, 1, 2+).
    /// Retail frame order (gRunEntityWorldTick.c:103 vs :109-112): the spawn frame runs no
    /// integration, so the observed colour is the unstepped request word 0x3E20207F and the first
    /// step lands on the next frame. From the CONFT Square light at (127,32,32) (ColourSteps =
    /// (-423,-106,-106)):
    /// dt=5, steps=0 -&gt; (-9,-3,-3) -&gt; (118,29,29) = 0x3E1D1D76;
    /// dt=10, steps=1 -&gt; (-17,-5,-5) -&gt; (110,27,27) = 0x3E1B1B6E;
    /// dt=5, steps=2 -&gt; single pass of dt=5 -&gt; (118,29,29) = 0x3E1D1D76;
    /// dt=16, steps=2 -&gt; (-27,-7,-7) -&gt; (100,25,25) = 0x3E191964.
    /// </summary>
    [ConftTheory]
    [InlineData(5, 0, 0x3E1D1D76u)]
    [InlineData(10, 1, 0x3E1B1B6Eu)]
    [InlineData(5, 2, 0x3E1D1D76u)]
    [InlineData(16, 2, 0x3E191964u)]
    public void ObjectLightColourSteppingUsesFrameDeltaIndependentOfLocomotionSubsteps(
        int frameDelta, int steps, uint expectedColourWord)
    {
        string mission = LevelSceneRetirementTests.FindMission() ?? throw new InvalidOperationException();
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var grid = weapons.MapLightGrid!;
        weapons.Slots.Timers[0] = 0;

        WeaponEffectSpawn? spawn = null;
        for (int frame = 0; frame < 9 && spawn is null; frame++)
        {
            scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital);
            spawn = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x14);
        }
        Assert.NotNull(spawn);
        var light = Assert.IsType<MapLightNode>(Assert.Single(spawn!.LightNodes!).MapLightNode);
        scene.Render(new LevelCamera());
        var beforePacket = Assert.Single(scene.MapCellNodePackets);
        // The spawn frame runs no integration (gRunEntityWorldTick.c:103 vs :109-112): the first
        // rendered frame shows the unstepped request colour 127/32/32.
        Assert.Equal(0x3E20207Fu, beforePacket[1]);
        int frameTimeBefore = grid.FrameTime;

        scene.AdvanceSoloFrame(frameDelta, steps, 0, AnalogPad.Digital);
        Assert.Equal(unchecked(frameTimeBefore + frameDelta), grid.FrameTime);

        scene.Render(new LevelCamera());
        // The tracked light is tail-appended first in its bucket (negative key) so it emits first
        // even when steps >= 1 lets the still-live beam spawn additional muzzle lights on the tick.
        Assert.NotEmpty(scene.MapCellNodePackets);
        var afterPacket = scene.MapCellNodePackets[0];
        Assert.Equal(expectedColourWord, afterPacket[1]);
        Assert.Equal(expectedColourWord, afterPacket[4]);
        Assert.Equal(expectedColourWord, afterPacket[7]);
        Assert.Equal(expectedColourWord, afterPacket[10]);
        Assert.Equal((byte)(expectedColourWord & 0xFF), light.Red);
        Assert.Equal((byte)((expectedColourWord >> 8) & 0xFF), light.Green);
        Assert.Equal((byte)((expectedColourWord >> 16) & 0xFF), light.Blue);
    }

    /// <summary>
    /// gRunSessionFrame.c:231 -&gt; gRunEntityWorldTick.c:103 -&gt; gRunSceneListPasses.c:47: in a
    /// two-player split frame with zero locomotion substeps, P1's object light still steps once by
    /// gFrameDelta and the shared D_8009F780 grid frame stamp advances once (not twice).
    /// </summary>
    [ConftFact]
    public void SplitFrameZeroSubstepStepsObjectLightAndSharedGridClockOnce()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var scene = flow.Level!;
        var weapons = scene.Weapons!;
        var grid = weapons.MapLightGrid!;
        weapons.Slots.Timers[0] = 0;

        WeaponEffectSpawn? spawn = null;
        for (int frame = 0; frame < 9 && spawn is null; frame++)
        {
            scene.AdvanceSplitFrame(5, 1, 0x04000000, AnalogPad.Digital, 0, AnalogPad.Digital);
            spawn = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x14);
        }
        Assert.NotNull(spawn);
        var light = Assert.IsType<MapLightNode>(Assert.Single(spawn!.LightNodes!).MapLightNode);
        // The spawn frame runs no integration (gRunEntityWorldTick.c:103 vs :109-112): unstepped.
        Assert.Equal(((byte)127, (byte)32, (byte)32), (light.Red, light.Green, light.Blue));
        int frameTimeBefore = grid.FrameTime;

        scene.AdvanceSplitFrame(10, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal(unchecked(frameTimeBefore + 10), grid.FrameTime);
        // One world tick of dt=10 from the unstepped word: (-17,-5,-5) -> (110,27,27).
        Assert.Equal(((byte)110, (byte)27, (byte)27), (light.Red, light.Green, light.Blue));
        scene.Render(new LevelCamera());
        Assert.Contains(scene.MapCellNodePackets, p => p[1] == 0x3E1B1B6Eu
            && p[4] == 0x3E1B1B6Eu && p[7] == 0x3E1B1B6Eu && p[10] == 0x3E1B1B6Eu);
    }

    /// <summary>
    /// gRunEntityWorldTick.c:103 -&gt; gRunSceneListPasses.c:47 -&gt; gUpdateObjectLights.c:64-98 on the
    /// MG child light (CONFT bank 1 column 0x4E, spawned by the slot-1 fire chain): unlike the
    /// Square column-0x14 light the shipped record carries speed 204 (src+0x3C), rate82 408
    /// (src+0x3E), rate76 326 (src+0x4A), rate7e 333 (src+0x52) and flags66 0x2E, so the velocity
    /// (:68), position (:69-76) and single-angle (:83) arms all run. With dt = 5 (step = dt &lt;&lt; 4 =
    /// 80) and the identity rotation of ang38 = ang3A = 0 (gCreateLightObject.c:75-77: work.z =
    /// 0x10000, so vz = ((0x10000 &gt;&gt; 4) * 204) &gt;&gt; 12 = 204):
    /// - :68 vy += (408 * 80) &gt;&gt; 12 = 7 per frame, before the :69-76 position step reads it;
    /// - :73-75 pos.y += (vy * 80) &gt;&gt; 8 (2, then 4), pos.z += (204 * 80) &gt;&gt; 8 = 63 per frame;
    /// - :77 size += (326 * 80) &gt;&gt; 12 = 6 per frame from the placement size 80;
    /// - :83 (flags66 0x2E &amp; 4) a7a += (5 * 333) &gt;&gt; 8 = 6 per frame, a7c untouched (rate80 = 0);
    /// - :97-98 scale = size &lt;&lt; 5 (size &gt;= 40) and :119 hands it to gUpdateDynamicLightNode as
    ///   the width/depth words, which the grid node's depth key stores.
    /// </summary>
    [ConftFact]
    public void MachineGunChildLightIntegratesVelocitySizeAndAngleFromTheRecordRates()
    {
        string mission = LevelSceneRetirementTests.FindMission() ?? throw new InvalidOperationException();
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var grid = weapons.MapLightGrid!;
        weapons.Slots.Timers[1] = 0;
        scene.AdvanceSoloFrame(5, 1, 0x00400000, AnalogPad.Digital); // Cross fires slot 1 (MG)
        var node = Assert.Single(weapons.LightObjectNodes.Where(n => n.Red == 0x60 && n.Kind == 0x6E));
        var owner = node.ObjectLight!;
        var light = node.MapLightNode!;
        // Spawn frame: the pending-drain ordering (gRunEntityWorldTick.c:103 vs :109-112) runs no
        // integration yet; gCreateLightObject.c:131-132 sets flags68 from the src+0x3C word
        // (0x019800CC != 0) and :75-77 the motion vector (0, 0, 204).
        Assert.Equal(((short)0, (short)0, (short)204), (owner.Vx, owner.Vy, owner.Vz));
        Assert.Equal((byte)1, owner.Flags68);
        Assert.Equal(80, owner.Size);
        Assert.Equal(((short)-4095, (short)0), (owner.AngleWord, owner.Unk1EWord));
        Assert.Equal(2560, owner.LightScale); // :97-98: 80 >= 40 -> 80 << 5
        Assert.Equal(2560, light.Depth);
        int x0 = owner.PosX, y0 = owner.PosY, z0 = owner.PosZ;

        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.Equal((short)7, owner.Vy);                        // :68
        Assert.Equal((x0, y0 + 2, z0 + 63), (owner.PosX, owner.PosY, owner.PosZ)); // :73-75
        Assert.Equal(86, owner.Size);                            // :77
        Assert.Equal(((short)-4089, (short)0), (owner.AngleWord, owner.Unk1EWord)); // :83
        Assert.Equal(2752, owner.LightScale);                    // :97-98: 86 << 5
        Assert.Equal(2752, light.Depth);                         // :119
        Assert.Contains(light, Chain(grid.Head(light.Cell)));

        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.Equal((short)14, owner.Vy);
        Assert.Equal((x0, y0 + 6, z0 + 126), (owner.PosX, owner.PosY, owner.PosZ));
        Assert.Equal(92, owner.Size);
        Assert.Equal(((short)-4083, (short)0), (owner.AngleWord, owner.Unk1EWord));
        Assert.Equal(2944, owner.LightScale);
        Assert.Equal(2944, light.Depth);
        Assert.Contains(light, Chain(grid.Head(light.Cell)));
    }

    /// <summary>
    /// gUpdateObjectLights.c:65: a node with flags0f bit 3 set skips the whole integration. No
    /// shipped kind-0x5D record reaches the suspend arm that raises the bit
    /// (gUpdateSpawnNodeLifecycle.c:79-88 needs a failed light allocation - gSpawnLightForEffect.c:159 -
    /// plus the child-timer lifecycle this port does not model for kind-0x5D objects), so the gate
    /// is pinned here on a synthetic record carrying the CONFT column-0x4E rates; the unblocked run
    /// pins :68/:73-75/:77/:83/:97-98 against the same arithmetic the production test above
    /// observes.
    /// </summary>
    [Fact]
    public void Flags0fBit3GateSkipsTheWholeMotionIntegration()
    {
        byte[] p = new byte[0x58];
        p[0x04] = LightObjectEffect.SpawnKind;
        p[0x36] = 80;                       // src+0x36 size word
        p[0x3C] = 0xCC;                     // src+0x3C speed 204
        p[0x3E] = 0x98; p[0x3F] = 0x01;     // src+0x3E rate82 408
        p[0x4A] = 0x46; p[0x4B] = 0x01;     // src+0x4A rate76 326
        p[0x4E] = 0x01; p[0x4F] = 0xF0;     // src+0x4E a7a 0xF001 = -4095
        p[0x52] = 0x4D; p[0x53] = 0x01;     // src+0x52 rate7e 333
        p[0x56] = 0x2E;                     // src+0x56 flags66 0x2E
        var light = new LightObjectEffect(new SpawnTableRecord(LightObjectEffect.SpawnKind, 0, 0, 0, p));
        light.SetPlacementSize(80);
        light.SetSpawnPosition(1000, 2000, 3000);
        Assert.Equal(((short)0, (short)0, (short)204), (light.Vx, light.Vy, light.Vz));
        Assert.Equal((byte)1, light.Flags68);

        light.Flags0F = 8;                   // the gUpdateSpawnNodeLifecycle.c:81 suspend arm
        Assert.False(light.IntegrateMotion(5));
        Assert.Equal((short)0, light.Vy);
        Assert.Equal((1000, 2000, 3000), (light.PosX, light.PosY, light.PosZ));
        Assert.Equal(80, light.Size);
        Assert.Equal((short)-4095, light.AngleWord);

        light.Flags0F = 0;
        Assert.True(light.IntegrateMotion(5));
        Assert.Equal((short)7, light.Vy);     // :68 (408 * 80) >> 12
        Assert.Equal((1000, 2002, 3063), (light.PosX, light.PosY, light.PosZ)); // :73-75
        Assert.Equal(86, light.Size);         // :77 (326 * 80) >> 12
        Assert.Equal((short)-4089, light.AngleWord); // :83 (5 * 333) >> 8
        Assert.Equal(2752, light.LightScale); // :97-98: 86 << 5
    }

    private static IEnumerable<MapLightNode> Chain(MapLightNode? node)
    {
        for (; node is not null; node = node.Next) yield return node;
    }
}
