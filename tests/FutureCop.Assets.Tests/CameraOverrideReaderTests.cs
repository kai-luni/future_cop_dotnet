using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;
using static FutureCop.Assets.Tests.CameraOverrideTestRig;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 316: the readers of <c>D_8009F9A0</c> beyond the eye and the listener, each reached by a
/// type-80 object that took the global through its own spawn and by the production frame.
/// </summary>
public sealed class CameraOverrideReaderTests
{
    /// <summary>
    /// <c>gStepGameplayFrameTime.c:89-95</c> and <c>gUpdatePlayerEntity.c:238-242</c>: the delta becomes
    /// byte +0x11D times 5, at most 0x3C, and the substeps are (delta + remainder) &gt;&gt; 3. The clock
    /// <c>gFrameTime</c> (<c>:71</c>) keeps the real delta. The host's frames are 5 ticks here.
    /// </summary>
    [RetailFact]
    public void FocusBytesOverrideTheFrameDeltaAndItsSubsteps()
    {
        var scene = Scene();
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital); // unkB6 = 5
        var focus = SpawnFixed(scene, 0x8000, 0, 1, 4, 1, 0);
        int clock = scene.PurchaseFrameTime;

        var first = scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.Equal((20, 3), (first.Ticks, first.Steps));   // 20 + 5 = 25: 3 steps, 1 left
        Assert.Equal(20, focus.LastDelta);                   // message 6 carries gFrameDelta
        var second = scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        Assert.Equal((20, 2), (second.Ticks, second.Steps)); // 21: 2 steps, 5 left
        Assert.Equal(clock + 10, scene.PurchaseFrameTime);

        LiveEntity.Retire(focus, scene.Entities!);
        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);  // 25: 3 steps, 1 left; the sweep ends it
        Assert.Null(scene.CameraOverrideFocus);
        var after = scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.Equal((5, 0), (after.Ticks, after.Steps));    // 6: the player's own remainder, not the host's
        after = scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        Assert.Equal((5, 1), (after.Ticks, after.Steps));    // 11
    }

    /// <summary>
    /// <c>gStepGameplayFrameTime.c:67-72</c> against <c>:89-95</c>, with <c>gStepAnimations.c:79-80</c>:
    /// the type-80 override rebinds only <c>gFrameDelta</c>, while the model waves follow the raw
    /// <c>gFrameTime</c>. One initial 5-tick frame plus four focus-overridden 5-tick frames (control
    /// bytes { 1, 4, 1, 0 }: delta 4*5 = 20 each) leave the raw clock at 25, so the wave bytes must
    /// equal those of a no-focus scene that ran the same five raw frames - the raw-channel
    /// expectation, not a value read back from this scene.
    /// </summary>
    [RetailFact]
    public void FocusDeltaLeavesTheModelWavesOnTheRawClock()
    {
        var scene = Scene();
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        SpawnFixed(scene, 0x8000, 0, 1, 4, 1, 0);
        int clock = scene.PurchaseFrameTime;
        for (int i = 0; i < 4; i++)
            Assert.Equal(20, scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital).Ticks); // override engages
        Assert.Equal(clock + 20, scene.PurchaseFrameTime); // raw gFrameTime keeps the host's 5 ticks

        // Reference: the same five raw frames with no focus, where the delta is never rebound, so
        // its wave bytes are the raw-channel expectation at wave time 25.
        var reference = Scene();
        for (int i = 0; i < 5; i++)
            reference.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);

        var waves = new MisFile(RetailMissions.Find("CW/LAX1.MIS")!).Models
            .Where(m => m.WaveAnimation is not null && m.WaveAnimation.Count > 0
                && m.WaveAnimation.Entries.Length >= 8)
            .ToArray();
        Assert.NotEmpty(waves);
        (int Id, int V1, int V2, int V3)[] WaveBytes(LevelScene s)
        {
            var bytes = new List<(int, int, int, int)>();
            foreach (var wave in waves)
            {
                var model = s.ModelById(wave.Id)!;
                int index = wave.WaveAnimation!.Entries[0];
                if (index >= model.Polygons.Count) continue; // func_800135C0 skips the same way
                var p = model.Polygons[index];
                bytes.Add((wave.Id, p.V1, p.V2, p.V3));
            }
            return bytes.ToArray();
        }
        Assert.Equal(WaveBytes(reference), WaveBytes(scene));
    }

    /// <summary>Both bytes must be set (<c>:89</c>), and the 0x3C cap comes after the override (<c>:93</c>).</summary>
    [ConftTheory]
    [InlineData(0, 4, 5)]
    [InlineData(1, 0, 5)]
    [InlineData(1, 12, 60)]
    [InlineData(1, 13, 60)]
    [InlineData(2, 1, 5)]
    [InlineData(0xFF, 3, 15)]
    public void FrameDeltaOverrideNeedsBothBytesAndIsCapped(byte enable, byte value, int expected)
    {
        var scene = Scene();
        Frame(scene);
        SpawnFixed(scene, 0x8000, 0, enable, value, 1, 0);
        Assert.Equal(expected, scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital).Ticks);
    }

    /// <summary>
    /// <c>gCullActiveEntitiesSolo.c:92-99,121-142</c> and <c>gCullActiveEntitiesSplit.c:86-91</c>: the
    /// active set is measured from the focus instead of the players.
    /// </summary>
    [ConftTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActiveSetIsMeasuredFromTheFocus(bool split)
    {
        var scene = Scene(split);
        Frame(scene);
        var body = scene.Walker!;
        // The free unit farthest from the players: around it the two centres disagree.
        var far = scene.Entities!.Units.Where(u => u.RuntimeId != 0 && (u.Flags & LiveEntity.AlwaysActiveFlag) == 0)
            .MaxBy(u => Distance(u, body.X, body.Z))!;
        Assert.DoesNotContain(far, scene.Entities.Active);
        var at = far.GroundPosition;
        var focus = Spawn(scene, Record(scene, at.X, body.Y, at.Z, new byte[] { 0, 0, 1, 0 }));

        var units = scene.Entities.Units.Where(u => u.RuntimeId != 0).ToArray();
        LiveEntity[] Within(int x, int z) => units.Where(u =>
            (u.Flags & LiveEntity.AlwaysActiveFlag) != 0 || Distance(u, x, z) < 0x38000).ToArray();
        var expected = Within(focus.X, focus.Z);
        Assert.NotEqual(Within(body.X, body.Z), expected);
        Frame(scene);
        Assert.Equal(expected, scene.Entities.Active.Where(units.Contains));
        Assert.Contains(far, scene.Entities.Active);
    }

    private static int Distance(LiveEntity unit, int x, int z)
    {
        int adx = Math.Abs(unit.GroundPosition.X - x), adz = Math.Abs(unit.GroundPosition.Z - z);
        return adx + adz - Math.Min(adx, adz) / 2;
    }

    /// <summary>
    /// <c>gRunViewScenePasses.c:80-93</c>: the list passes cull at 0x1FFFF from the focus. The glow of a
    /// real shot impact stays drawn when the player is far away and the focus is next to it.
    /// </summary>
    [ConftFact]
    public void ScenePassesCullFromTheFocus()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var (gx, gz) = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target).GroundPosition;
        var walker = scene.Walker!;
        (walker.X, walker.Z, walker.Angle) = (gx - 0x6000, gz, 0x400);
        (walker.AxisX, walker.AxisY, walker.AxisZ, walker.VelocityY) = (0x10000, 0, 0, 0);
        Frame(scene, steps: 1);
        weapons.Slots.Timers[1] = 0;
        Frame(scene, 0x00400000, steps: 1);
        for (int i = 0; i < 60 && scene.GlowActors.Count == 0; i++) Frame(scene, steps: 1);
        var glow = Assert.IsType<Kind59GlowActor>(scene.GlowActors[0]);
        var at = glow.ResolveWorldPosition();

        SpawnedCsacUnit focus = Spawn(scene, Record(scene, at.X, at.Y, at.Z, new byte[] { 0, 0, 1, 0 }));
        walker.X += 0x30000; // past 0x1FFFF from the glow
        Frame(scene);
        Assert.Contains(glow, scene.GlowActors);
        Assert.True(Math.Abs(scene.MechWorld.X - at.X) > 0x1FFFF + (glow.Unk12 << 4));
        scene.Render(new LevelCamera());
        Assert.True(scene.GlowNodeTriangles > 0);

        // The same frame from the player alone: beyond the range, nothing is drawn.
        focus.HandleMessage(5, scene.Entities!, null);
        scene.Render(new LevelCamera());
        Assert.Equal(0, scene.GlowNodeTriangles);
    }

    /// <summary>
    /// <c>gRunSoloSessionFrame.c:196-199</c>: byte +0x11F of the focus keeps the solo frame from calling
    /// <c>gDrawInGameHud</c>. Painted through the host's own HUD entry.
    /// </summary>
    [ConftFact]
    public void FocusByteHidesTheSoloHud()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(mission))!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 116, 36, 36, 36, 36, 36 }) flow.HandleKey(key);
        var scene = Assert.IsType<LevelScene>(flow.Level);
        Frame(scene);
        int Painted()
        {
            var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
            flow.PaintLevelHud(rgb);
            return rgb.Count(b => b != 0);
        }

        Assert.True(Painted() > 0);
        var shown = SpawnFixed(scene, 0x8000, 0, 0, 0, 1, 0);
        Assert.True(Painted() > 0);
        shown.HandleMessage(5, scene.Entities!, null);
        var hidden = SpawnFixed(scene, 0x8000, 0, 0, 0, 1, 1);
        Assert.Equal(0, Painted());
        hidden.HandleMessage(5, scene.Entities!, null);
        Assert.True(Painted() > 0);
    }

    /// <summary><c>gRunSessionFrame.c</c> does not read the global: the split HUDs stay.</summary>
    [RetailFact]
    public void FocusByteLeavesTheSplitHudAlone()
    {
        var scene = Scene(split: true);
        SpawnFixed(scene, 0x8000, 0, 0, 0, 1, 1);
        Assert.False(scene.HudGlobals(new HudGlobals()).Hidden);
    }

    /// <summary>
    /// <c>gUpdatePlayerFormAndMotion.c:179</c> refuses the form change while a focus is set, and
    /// <c>:258-261</c> retires the focus on Start with control word +0x320 = 3. The global itself falls
    /// with message 5 of that frame's sweep.
    /// </summary>
    [RetailFact]
    public void FocusBlocksTheFormChangeAndStartRetiresIt()
    {
        var scene = Scene();
        Frame(scene);
        var focus = SpawnFixed(scene, 0x8000, 0, 0, 0, 1, 0);
        var body = scene.Walker!;
        Frame(scene, MechPlayer.FormChord, steps: 1);
        Assert.Equal(0, body.Lock);
        Assert.Same(focus, scene.CameraOverrideFocus);

        Frame(scene, 0x80000, steps: 1);
        Assert.Equal(3, body.Status320);
        Assert.Equal(0, focus.RuntimeId);
        Assert.Null(scene.CameraOverrideFocus);
        Assert.DoesNotContain(focus, scene.Entities!.Units);
        Frame(scene, MechPlayer.FormChord, steps: 1);
        Assert.NotEqual(0, body.Lock);
    }

    /// <summary>
    /// <c>gPrepareAndSubmitFrame.c:161-164</c>, <c>gPlacePlayerViews.c:95-119</c>: a focus entity from the
    /// load places the view through table entry +0x11E - 1 (byte 2: pitch 0x212) with the entity's heading
    /// as the stored yaw. A frame of delta 0 keeps the easing from hiding it. Without a focus the view
    /// keeps the pitch 0x14A of <c>gResetActorAndPlaceView</c>.
    /// </summary>
    [RetailFact]
    public void FocusFromTheLoadPlacesTheFirstView()
    {
        WithPlacedCamera(new byte[] { 0, 0, 2, 0 }, split: false, scene =>
        {
            var focus = Assert.IsType<SpawnedCsacUnit>(scene.CameraOverrideFocus);
            Assert.Equal(0x14A, scene.ChaseCamera.CameraPitch);
            Frame(scene, dt: 0);
            Assert.Equal(0x212, scene.ChaseCamera.CameraPitch);
            Assert.Equal(focus.CameraHeading & 0xFFF, scene.ChaseCamera.CameraYaw & 0xFFF);
            Assert.NotEqual(scene.Walker!.Angle & 0xFFF, focus.CameraHeading & 0xFFF);
        });
        var plain = Scene();
        Frame(plain, dt: 0);
        Assert.Equal(0x14A, plain.ChaseCamera.CameraPitch);
    }

    /// <summary>
    /// The single table of <c>gBroadcastEntityMessage.c:47-53</c>. In CW/M2C.MIS Cact record 80 lies
    /// between the records of player 1 and player 2, so its message 6 runs after the first player's update
    /// and before the second's. A camera state command it consumes there reaches player 2's camera in the
    /// same frame and player 1's in the next one: state 2 grows the zoom, state 1 does not.
    /// </summary>
    [RetailFact]
    public void PlayersSeeTheFocusAsOfTheirPlaceInTheEntityTable()
    {
        WithPlacedCamera(new byte[] { 0, 0, 1, 0 }, split: true, scene =>
        {
            var focus = Assert.IsType<SpawnedCsacUnit>(scene.CameraOverrideFocus);
            var records = MissionEntities.Load(new MisFile(RetailMissions.Find("CW/M2C.MIS")!))
                .Where(r => r.Container == EntityContainer.Cact).ToArray();
            int Offset(int type, int id) => records.First(r => r.Type == type && r.Id == id).HeaderOffset;
            Assert.True(Offset(1, scene.PlayerUnit!.RecordId) < focus.SourceSlot.Record.HeaderOffset);
            Assert.True(Offset(1, scene.SecondPlayerUnit!.RecordId) > focus.SourceSlot.Record.HeaderOffset);

            Frame(scene);
            Assert.Equal((0, 0), (scene.ChaseCamera.Zoom, scene.SecondChaseCamera.Zoom));
            Assert.True(scene.PurchasePads!.SendEntityCommand(focus, 0x73, 2));
            Frame(scene);
            Assert.Equal(2, focus.CameraState);
            Assert.Equal((0, 5), (scene.ChaseCamera.Zoom, scene.SecondChaseCamera.Zoom));
            Frame(scene);
            Assert.Equal((5, 10), (scene.ChaseCamera.Zoom, scene.SecondChaseCamera.Zoom));
        });
    }

    /// <summary>
    /// <c>gHandleCameraOverrideMsg.c:122,104</c>: every message 6 takes the global from another owner, so
    /// after the walk it belongs to the last type-80 object of the list. A spawner unit is appended after
    /// the archive's actors (<c>gAppendEntityToList</c>), and a later one after it.
    /// </summary>
    [RetailFact]
    public void LastObjectOfTheListOwnsTheFocusAfterTheWalk()
    {
        WithPlacedCamera(new byte[] { 0, 0, 1, 0 }, split: false, scene =>
        {
            var placed = Assert.IsType<SpawnedCsacUnit>(scene.CameraOverrideFocus);
            // Next to the placed one: message 6 only reaches what the cull keeps around the owner.
            var control = new byte[] { 0, 0, 1, 0 };
            var spawned = Spawn(scene, Record(scene, placed.X + 0x4000, placed.Y, placed.Z, control));
            var last = Spawn(scene, Record(scene, placed.X, placed.Y, placed.Z + 0x4000, control));
            for (int i = 0; i < 3; i++)
            {
                Frame(scene);
                Assert.Same(last, scene.CameraOverrideFocus);
            }
            // id 0 drops an object from the walk (gBroadcastEntityMessage.c:50): the one before it takes
            // the global in the same frame, ahead of the sweep's message 5 to the retired object.
            LiveEntity.Retire(last, scene.Entities!);
            Frame(scene);
            Assert.Same(spawned, scene.CameraOverrideFocus);
            LiveEntity.Retire(spawned, scene.Entities!);
            Frame(scene);
            Assert.Same(placed, scene.CameraOverrideFocus);
        });
    }

    /// <summary>
    /// CW/M2C.MIS with Cact record 80 turned into a type-80 record at rest: the loader dispatches it
    /// (<c>gLoadActorChunk.c:145-164</c>) at its place in the archive.
    /// </summary>
    private static void WithPlacedCamera(byte[] control, bool split, Action<LevelScene> check)
    {
        string original = RetailMissions.Find("CW/M2C.MIS")!;
        var record = MissionEntities.Load(new MisFile(original)).Single(r =>
            r.Container == EntityContainer.Cact && r.Type == 26 && r.Id == 80);
        byte[] mission = File.ReadAllBytes(original);
        int source = record.ChunkOffset + 8;
        mission[source + 4] = 80;
        mission.AsSpan(source + 0x24, 0x13).Clear();
        control.CopyTo(mission, source + 0x38);
        string path = Path.Combine(Path.GetTempPath(), $"camera-override-{Guid.NewGuid():N}.MIS");
        try
        {
            File.WriteAllBytes(path, mission);
            var scene = new LevelScene(path) { EnableCsacSpawner = true };
            scene.EnableMechMovement();
            scene.EnableObjectives();
            if (split) scene.EnableSecondPlayer();
            check(scene);
        }
        finally { File.Delete(path); }
    }
}
