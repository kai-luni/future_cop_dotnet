using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Builds type-80 records in the layout <c>gHandleCameraOverrideMsg.c:25</c> reads (rail tuning at
/// +0x24, the four control bytes at +0x38..+0x3B) and spawns them through the registered Csac spawner.
/// No shipped record has this type (CameraOverrideRetailCensusTests).
/// </summary>
internal static class CameraOverrideTestRig
{
    public const int PathId = 0x7FFF;

    /// <summary>The rail tuning block at record +0x24 (<c>gInitRailSegment.c</c>, struct at arg0).</summary>
    public readonly record struct Rail(ushort Flags = 0, short Speed = 0, short Accel = 0, short Decel = 0,
        ushort RandomSkip = 0, ushort Range = 0, short TargetArg = 0, byte Mode = 0);

    public static LevelScene Scene(bool split = false)
    {
        var scene = new LevelScene(RetailMissions.Find("CW/LAX1.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring(new PrecinctAssaultSession { Split = 0 });
        if (split) scene.EnableSecondPlayer();
        return scene;
    }

    public static void Frame(LevelScene scene, uint pad = 0, int dt = RetailClock.TicksPerFrame, int steps = 0)
    {
        if (scene.SecondPlayer is null) scene.AdvanceSoloFrame(dt, steps, pad, AnalogPad.Digital);
        else scene.AdvanceSplitFrame(dt, steps, pad, AnalogPad.Digital, 0, AnalogPad.Digital);
    }

    public static EntityRecord Record(LevelScene scene, int x, int y, int z, byte[] control, Rail rail = default,
        PathNetwork? network = null, int model = 0)
    {
        var template = scene.CsacSpawner!.Slots[0].Record;
        var source = new byte[0x54];
        template.Source.AsSpan(0, Math.Min(0x24, template.Source.Length)).CopyTo(source);
        source[4] = 80;
        void Half(int at, int value) =>
            BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(at), unchecked((ushort)value));
        Half(0x24, rail.Flags);
        Half(0x26, rail.Speed);
        Half(0x2C, rail.Accel);
        Half(0x2E, rail.Decel);
        Half(0x30, rail.RandomSkip);
        Half(0x32, rail.Range);
        Half(0x34, rail.TargetArg);
        source[0x36] = rail.Mode;
        control.CopyTo(source, 0x38);
        var resources = new List<ResourceReference>();
        if (model != 0) resources.Add(new ResourceReference("Cobj", model));
        if (network is not null)
        {
            scene.CsacSpawner!.PathNetworks[network.Id] = network;
            resources.Add(new ResourceReference("Cnet", network.Id));
        }
        return new EntityRecord(template.Id, 80, x, y, z, 0, template.Health, template.Team, EntityContainer.Csac,
            template.HeaderOffset, template.ChunkOffset, source, Array.Empty<int>(), resources);
    }

    /// <summary>gRegistryLoad and gTrySpawnRegisteredUnit: message 2 runs inside the spawn.</summary>
    public static SpawnedCsacUnit Spawn(LevelScene scene, EntityRecord record)
    {
        var spawner = scene.CsacSpawner!;
        var slot = Assert.IsType<CsacSpawnerSlot>(spawner.Register(record));
        return Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(slot, 1));
    }

    public static SpawnedCsacUnit SpawnFixed(LevelScene scene, int dx, int dz, params byte[] control)
    {
        var body = scene.Walker!;
        return Spawn(scene, Record(scene, body.X + dx, body.Y + 0x1000, body.Z + dz, control));
    }

    public static PathNode Node(int x, int z, int y, int a = PathNode.None, int b = PathNode.None) =>
        new() { X = (short)x, Z = (short)z, Y = (short)y, Neighbor0 = a, Neighbor1 = b };
}
