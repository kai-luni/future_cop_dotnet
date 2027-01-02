using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The non-elevator registration sites of <c>gRegisterGroundObject</c> (<c>func_8006314C</c>) and
/// their coupling to the active-set cull. No shipped Csac record opens the gates tested here: the
/// shipped census is recorded with the close of todo 123 (commit 8149623), and the residual
/// ground-object sites live in <c>docs/todo/253-ground-object-residual-sites.md</c>. So every record
/// here is synthetic and is fed through the production loader of its path; the shipped sites are
/// covered by <see cref="ShippedGroundObjectRegistrationTests"/>.
/// </summary>
public sealed class GroundObjectRegistrationTests
{
    private const int PathId = 1;

    /// <summary>
    /// A real 3DBB model (parsed through <see cref="MisFile"/> so the part count and stride are
    /// populated): frame 0 carries the probe radius 1 in word 7, the +0x6E halfword func_8006320C
    /// reads (asm 0x80063284) and shifts left by four itself (0x8006328C), so the probe radius is
    /// 1 &lt;&lt; 4 = 16 world units (pinned by <see cref="RegisteredRailMover_ProbeRadiusIsWord7ShiftedByFour"/>);
    /// word 6, the +0x68 culling radius the probe does not read, is 0 - so a pose that passed word 6
    /// would reject every position. Box 1 spans 256 world units either side of the frame origin in
    /// x and z (half-extent 0x10 &lt;&lt; 4), with its top 2048 units up.
    /// </summary>
    private static Model PlatformModel()
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(ChunkReader.TagValue("Cobj"));
        writer.Write(new byte[52]);
        writer.Write(ChunkReader.TagValue("4DGI"));
        writer.Write(16);
        writer.Write(0);
        writer.Write(0x08000000 | 1);
        writer.Write(ChunkReader.TagValue("3DBB"));
        writer.Write(16 + 2 * 16);
        writer.Write(2);
        writer.Write(-1);
        foreach (short value in new short[] { 0, 0x10, 0, 0, 0x20, 0, 0, 1 })
            writer.Write(value);
        foreach (short value in new short[] { 0, 0x40, 0, 0x10, 0x40, 0x10, 0, 0 })
            writer.Write(value);

        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, bytes.ToArray());
            return Assert.Single(new MisFile(path).Models);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// The spawner's rail-mover path (<c>gHandleType5Entity</c> message 2 ->
    /// <c>gInitRailMoverEntity</c>) over a two-node network, with the registry attached so the
    /// registration has somewhere to land.
    /// </summary>
    private static (CsacUnitSpawner Spawner, MapObjectRegistry Registry, EntityWorld World)
        RailSpawner(Model model)
    {
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.LiveObjects.Allocate();
        var world = new EntityWorld();
        var spawner = new CsacUnitSpawner(registry, world: world)
        {
            ResolveModel = id => id == model.Id ? model : null,
            QuerySurfaceHeight = (_, _, _) => 0x1000,
        };
        spawner.PathNetworks[PathId] = new PathNetwork(PathId, new[]
        {
            new PathNode { X = 1, Y = 16, Z = 1, Neighbor0 = 1 },
            new PathNode { X = 2, Y = 16, Z = 1 },
        });
        return (spawner, registry, world);
    }

    /// <summary>
    /// Spawns one synthetic type-5 Csac record with record flags <paramref name="flags"/> through
    /// <c>TrySpawn</c> (<c>gTrySpawnRegisteredUnit</c>), which runs the message-2 arms.
    /// <paramref name="railFlag"/> sets <c>0x4000</c> in the tACT <c>+0x34</c> word, the source of
    /// the <c>+0x118</c> rail flag word <c>gInitRailSegment.c:234</c> writes (<c>800378BC.c:13-14,
    /// 104</c> -> <c>80050E0C.c:28-39</c>).
    /// </summary>
    private static SpawnedCsacUnit SpawnRail(CsacUnitSpawner spawner, Model model, uint flags, bool railFlag = true)
    {
        var source = new byte[0x54];
        source[0x34] = 0x40;
        if (railFlag) source[0x35] = 0x40;    // tACT +0x34 ushort = 0x4040 (& 0x4000 != 0)
        source[0x38] = 0x10;
        // Node (1, 16, 1) is cell (1, 1): FindCell compares x >> 8 / z >> 8, so the record sits on it.
        var record = new EntityRecord(77, BuildOrderSpawner.TankEntityType, 0x100, 0x10000, 0x100,
            flags, 0x100, 1, EntityContainer.Csac, 0, 0, source, new int[3],
            new[] { new ResourceReference("Cobj", model.Id), new ResourceReference("Cnet", PathId) });
        var slot = Assert.IsType<CsacSpawnerSlot>(spawner.Register(record,
            new CsacSpawnerParameters(-10, 4, 1, 4)));
        return Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(slot, 1));
    }

    /// <summary>
    /// gInitRailMoverEntity.c:124-126 registers a type-5 mover whose +0x118 rail flag word
    /// (<c>RailMover.Flags</c>, from tACT +0x34) carries 0x4000 as a ground object. Retail data does
    /// not exercise this path: none of the 51 shipped type-5 Csac records carries 0x4000, so the
    /// record here is synthetic and goes through the real spawner.
    /// </summary>
    [Fact]
    public void RailMoverWithFlag4000_RegistersItselfAsAGroundObject()
    {
        var model = PlatformModel();
        var (spawner, registry, world) = RailSpawner(model);
        var unit = SpawnRail(spawner, model, 0x4000);
        world.Spawn(unit);
        world.CullActive(unit.X, unit.Z);

        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(new Vec3(unit.X, unit.Y, unit.Z)));
        Assert.Same(unit, hit.Surface);
        Assert.Equal(0, hit.Id);
        // Box 1 top = (0x40 + 0x40) << 4 = 2048 above the origin, rounded to 0x100 (8006320C.c:78).
        Assert.Equal((unit.Y + 2048 + 0x80) & -0x100, hit.Height);
    }

    /// <summary>
    /// The probe radius of a registered Csac unit is frame-0 word 7 (the +0x6E halfword
    /// func_80013AF0 writes at 0x80013B44) shifted left by four once, by the probe itself
    /// (8006320C.c:58, asm 0x80063284 <c>lh</c> + 0x8006328C <c>sll 4</c>): word 7 = 1 gives 16 world
    /// units and the strict <c>func_8001A750(centre, pos) &gt;= radius</c> reject. Both probes lie
    /// inside box 1 (half-extent 256), so only the radius test separates them: XZ distance 15 hits
    /// and 16 misses. A pose that pre-shifts the halfword (256) or passes any wider value hits at 16.
    /// </summary>
    [Fact]
    public void RegisteredRailMover_ProbeRadiusIsWord7ShiftedByFour()
    {
        var model = PlatformModel();
        var (spawner, registry, world) = RailSpawner(model);
        var unit = SpawnRail(spawner, model, 0x4000);
        world.Spawn(unit);
        world.CullActive(unit.X, unit.Z);
        Assert.Equal(1, model.FrameBounds[0][7]);

        var centre = unit.GroundObjectPose().Center;
        // Along +x only, func_8001A750 reduces to |dx| (z = 0, min = 0).
        var inside = new Vec3(centre.X + 15, unit.Y, centre.Z);
        var edge = new Vec3(centre.X + 16, unit.Y, centre.Z);
        Assert.Same(unit, Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(inside)).Surface);
        Assert.Null(registry.ProbeGroundObjects(edge));
    }

    /// <summary>
    /// The 0x4000 gate of gInitRailMoverEntity.c:124: a mover without the bit spawns but does not
    /// register, which is the state of every shipped type-5 record.
    /// </summary>
    [Fact]
    public void RailMoverWithoutFlag4000_DoesNotRegister()
    {
        var model = PlatformModel();
        var (spawner, registry, world) = RailSpawner(model);
        var unit = SpawnRail(spawner, model, 0, railFlag: false);
        world.Spawn(unit);
        world.CullActive(unit.X, unit.Z);

        Assert.Null(registry.ProbeGroundObjects(new Vec3(unit.X, unit.Y, unit.Z)));
    }

    /// <summary>
    /// The gate reads only the +0x118 rail flag word (gInitRailMoverEntity.c:124-126,
    /// asm/us/main.s:46711-46717: <c>lw 0x118($s1)</c>, <c>andi 0x4000</c>). A type-5 record whose
    /// record flag word (tACT +0x14, obj +0x24) carries 0x4000 while tACT +0x34 does not spawns but
    /// does not register. No shipped Csac record of types 5/20/26/28 sets 0x4000 at +0x14 (census over
    /// CW/PA .MIS, package 1225).
    /// </summary>
    [Fact]
    public void RailMoverRecordFlag4000WithoutRailFlag_DoesNotRegister()
    {
        var model = PlatformModel();
        var (spawner, registry, world) = RailSpawner(model);
        var unit = SpawnRail(spawner, model, flags: 0x4000, railFlag: false);
        Assert.Equal(0x4000u, unit.Flags & 0x4000u);
        Assert.Equal(0u, unit.RailMover!.Flags & 0x4000u);
        world.Spawn(unit);
        world.CullActive(unit.X, unit.Z);

        Assert.Null(registry.ProbeGroundObjects(new Vec3(unit.X, unit.Y, unit.Z)));
    }

    /// <summary>
    /// gInitObjectFromDef.c:399-401 registers a linked prop whose state byte st->unk40 (tACT +0x40)
    /// carries 0x10. Retail data does not exercise this path: all 64 shipped kinds-6/8/30/33/36
    /// records carry unk40 without 0x10. The shipped CONFT type-8 record 18 is re-authored with
    /// that bit and spawned through the scene spawner, which runs LinkedTurretPlacement.Create.
    /// </summary>
    [ConftTheory]
    [InlineData(0x07, false)]
    [InlineData(0x17, true)]
    public void ConftType8Turret_Unk40Bit10_RegistersAsAGroundObject(byte unk40, bool registers)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(18, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var shipped = Assert.Single(spawner.SpawnedUnits, u => u.RecordId == 18).SourceSlot.Record;
        Assert.Equal(0x07, shipped.U8(0x40));

        byte[] src = (byte[])shipped.Source.Clone();
        src[0x40] = unk40;
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(shipped with { Id = 0x1F23, Source = src })!, 1));
        Assert.Equal(registers ? 0x39 : 0x19, unit.LinkedTurret!.PropFlags);

        scene.ObjectRegistry.CullActiveElevators(unit.X, unit.Z);
        scene.Entities!.CullActive(unit.X, unit.Z);
        // Model 20's single box spans (193 - 156) << 4 = 592 .. (193 + 156) << 4 = 5584 in local y,
        // so the probe must sit above the box floor; the bare origin is below it and misses.
        int boxTop = ((unit.LinkedTurret!.GunModel!.FrameBounds[0][1] + unit.LinkedTurret.GunModel.FrameBounds[0][4]) << 4);
        var probe = new Vec3(unit.X, unit.Y + boxTop - 0x100, unit.Z);
        if (registers)
            Assert.Same(unit, Assert.IsType<GroundObjectHit>(scene.ObjectRegistry.ProbeGroundObjects(probe)).Surface);
        else
            Assert.Null(scene.ObjectRegistry.ProbeGroundObjects(probe));
    }

    /// <summary>
    /// The cull coupling of 8006320C.c:56: the registered entry reads obj->flags live, so it is a
    /// miss while the active-set cull has not raised 0x20000000 and a hit once
    /// gCullActiveEntitiesSolo (EntityWorld.CullActive) has written it. Nothing in the test writes
    /// the flag word between the two probes.
    /// </summary>
    [Fact]
    public void RegisteredRailMover_MissesUntilTheActiveCullRaisesTheProbeBit()
    {
        var model = PlatformModel();
        var (spawner, registry, world) = RailSpawner(model);
        var unit = SpawnRail(spawner, model, 0x4000);
        world.Spawn(unit);
        var probe = new Vec3(unit.X, unit.Y, unit.Z);
        Assert.Equal(0x4000u, unit.Flags & 0x4000u);
        Assert.Equal(0u, unit.Flags & 0x20000000u);
        Assert.Null(registry.ProbeGroundObjects(probe));

        // Far from the unit: the cull clears the bit, and the entry stays a miss.
        world.CullActive(unit.X + EntityWorld.ActiveRange * 4, unit.Z);
        Assert.Equal(0u, unit.Flags & 0x20000000u);
        Assert.Null(registry.ProbeGroundObjects(probe));

        // In range: the same pass writes 0x20000000 and the entry turns into a hit.
        world.CullActive(unit.X, unit.Z);
        Assert.Equal(0x20000000u, unit.Flags & 0x20000000u);
        Assert.Same(unit, Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(probe)).Surface);
    }
}
