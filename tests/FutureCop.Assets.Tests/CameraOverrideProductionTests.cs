using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class CameraOverrideProductionTests
{
    [RetailFact]
    public void SpawnedType80SuppressesThePresetCutWithoutClearingTheSelection()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/LAX1.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring(new PrecinctAssaultSession { Split = 0 });
        var spawner = scene.CsacSpawner!;
        var template = spawner.Slots[0].Record;
        byte[] source = template.Source.ToArray();
        Array.Resize(ref source, Math.Max(source.Length, 0x54));
        source[4] = 80;
        source[0x4A] = 2; // gHandleCameraOverrideMsg.c:85-88: +0x11E, selects camera state 1.
        var body = scene.Walker!;
        var record = new EntityRecord(template.Id, 80, body.X + 0x30000, body.Y + 0x1000,
            body.Z - 0x20000, 0, template.Health, template.Team, EntityContainer.Csac,
            template.HeaderOffset, template.ChunkOffset, source, template.Scripts,
            Array.Empty<ResourceReference>());
        var slot = Assert.IsType<CsacSpawnerSlot>(spawner.Register(record));
        var focus = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(slot, 1));

        // The actual registered spawn dispatch runs message 2, not a direct focus setter.
        Assert.Same(focus, scene.CameraOverrideFocus);
        scene.ChaseCamera.AddShake(0x80);
        int shake = scene.ChaseCamera.Shake;
        scene.HeldPadWord = MechPlayer.FormChord;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, MechPlayer.FormChord, AnalogPad.Digital);
        Assert.NotEqual(0, body.Lock);
        Assert.InRange(scene.ChaseCamera.SelectedPreset, 9, 16); // info->selected is retained.
        Assert.Equal(RetailClock.TicksPerFrame, scene.ChaseCamera.Zoom); // focus state 2 -> preset state 1.
        Assert.Equal(shake - RetailClock.TicksPerFrame, scene.ChaseCamera.Shake); // no preset goto done.
        Assert.Equal((focus.X, focus.Z), (scene.ActiveSoundListener.X, scene.ActiveSoundListener.Z));
        // gComputeCameraEye.c:120-124 and gUpdateChaseCamera.c:506-514: focus clears
        // all three offset words after adding half of focus Y to the boom distance.
        Assert.Equal(FocusEyeFromC(scene.ChaseCamera, focus), scene.ChaseCamera.UnshakenEye);
        scene.Render(new LevelCamera());
        Assert.Equal(scene.ChaseCamera.Eye, scene.Eye);
        focus.HandleMessage(5, scene.Entities!, null);
        Assert.Null(scene.CameraOverrideFocus);
    }

    [RetailFact]
    public void CactType80LoadsThroughTheActorDispatchAndDrivesTheCamera()
    {
        string original = RetailMissions.Find("CW/M2C.MIS")!;
        var record = MissionEntities.Load(new MisFile(original)).Single(r =>
            r.Container == EntityContainer.Cact && r.Type == 26 && r.Id == 80);
        byte[] mission = File.ReadAllBytes(original);
        mission[record.ChunkOffset + 8 + 4] = 80;
        mission[record.ChunkOffset + 8 + 0x4A] = 2;
        string path = Path.Combine(Path.GetTempPath(), $"camera-override-{Guid.NewGuid():N}.MIS");
        try
        {
            File.WriteAllBytes(path, mission);
            var scene = new LevelScene(path);
            scene.EnableMechMovement();
            scene.EnableObjectives();
            var focus = Assert.IsType<SpawnedCsacUnit>(scene.CameraOverrideFocus);
            Assert.Equal(record.Id, focus.RecordId);
            Assert.Equal(0u, focus.Flags & LiveEntity.SpawnedUnitFlag);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.Equal(RetailClock.TicksPerFrame, scene.ChaseCamera.Zoom);
            Assert.Equal(FocusEyeFromC(scene.ChaseCamera, focus), scene.ChaseCamera.UnshakenEye);
        }
        finally { File.Delete(path); }
    }

    [RetailFact]
    public void Type80ConsumesCameraStateCommandBeforeFollowingFrame()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/LAX1.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring(new PrecinctAssaultSession { Split = 0 });
        var spawner = scene.CsacSpawner!;
        var template = spawner.Slots[0].Record;
        byte[] source = template.Source.ToArray();
        Array.Resize(ref source, Math.Max(source.Length, 0x54));
        source[4] = 80;
        source[0x4A] = 1;
        var body = scene.Walker!;
        const int pathId = 0x7FFF;
        int x = body.X & ~255, z = body.Z & ~255;
        short cellX = (short)(x >> 8), cellZ = (short)(z >> 8);
        short cellY = (short)(body.Y >> 8);
        spawner.PathNetworks[pathId] = new PathNetwork(pathId, new[]
        {
            new PathNode { X = cellX, Y = cellY, Z = cellZ, Neighbor0 = 1 },
            new PathNode { X = (short)(cellX + 10), Y = cellY, Z = cellZ },
        });
        var record = new EntityRecord(template.Id, 80, x, body.Y, z, 0, template.Health, template.Team,
            EntityContainer.Csac, template.HeaderOffset, template.ChunkOffset, source, template.Scripts,
            new[] { new ResourceReference("Cnet", pathId) });
        var slot = Assert.IsType<CsacSpawnerSlot>(spawner.Register(record));
        var focus = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(slot, 1));
        Assert.Same(focus, scene.CameraOverrideFocus);
        Assert.True(scene.PurchasePads!.SendEntityCommand(focus, 0x73, 2));
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        // gApplyCameraOverrideOpcode73.c:47-60 writes +0x11E and compacts the slot;
        // gUpdateChaseCamera.c:279-282 selects state 1, whose flag grows zoom.
        Assert.Equal(2, focus.CameraState);
        Assert.Equal(0, scene.PurchasePads.QueuedCommandCount(focus));
        Assert.Equal(RetailClock.TicksPerFrame, scene.ChaseCamera.Zoom);
        Assert.Equal(FocusEyeFromC(scene.ChaseCamera, focus), scene.ChaseCamera.UnshakenEye);
    }

    // Independent transcription of the focus arm of gComputeCameraEye.c:117-182,
    // then the camera-axis zoom addition of gUpdateChaseCamera.c:511-514.
    private static (int X, int Y, int Z) FocusEyeFromC(ChaseCameraState camera, SpawnedCsacUnit focus)
    {
        static int Mul(int a, int b) => unchecked((int)(((long)a * b) >> 16));
        static int MulUnsigned(uint a, uint b) => unchecked((int)(((ulong)a * b) >> 16));
        int value = 0x10000 - unchecked(((camera.CameraPitch - 0x14A) << 16) / 600);
        int boom = unchecked(2 * (0x10000 - Mul(value, value)) + 0xD800);
        if (boom <= 0x8FFF) boom = 0x9000;
        int y = unchecked(boom + focus.Y / 2);
        var (sinPitch, cosPitch) = MechMath.SinCos(camera.CameraPitch);
        int scale = cosPitch > 0
            ? sinPitch > 0
                ? MulUnsigned((uint)cosPitch, 0x80000000u / (uint)(sinPitch >> 1))
                : -MulUnsigned((uint)cosPitch, 0x80000000u / (uint)((-sinPitch) >> 1))
            : sinPitch <= 0
                ? MulUnsigned((uint)-cosPitch, 0x80000000u / (uint)((-sinPitch) >> 1))
                : -MulUnsigned((uint)-cosPitch, 0x80000000u / (uint)(sinPitch >> 1));
        scale = Mul(y, scale);
        if (scale < 0) scale = unchecked(-scale);
        var (sinAngle, cosAngle) = MechMath.SinCos(camera.CameraYaw);
        int x = unchecked(focus.X - Mul(scale, sinAngle));
        int z = unchecked(focus.Z - Mul(scale, cosAngle));
        int zoom = unchecked(camera.Zoom << 7);
        var rotation = camera.Rotation;
        return (unchecked(x + Mul(rotation[6], zoom)),
            unchecked(y + Mul(rotation[7], zoom)),
            unchecked(z + Mul(rotation[8], zoom)));
    }
}
