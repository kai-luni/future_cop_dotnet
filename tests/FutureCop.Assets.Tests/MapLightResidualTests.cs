using System.Buffers.Binary;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 323: the map-light paths beyond the plain Square muzzle light, driven through the production
/// frame - the once-per-frame clock, the packet pool limit, the billboard form and the lights whose
/// position hangs on a missile or an arm (flags1a bit 0x100).
/// </summary>
public sealed class MapLightResidualTests
{
    private const uint Square = 0x04000000; // fires slot 0
    private const uint Cross = 0x00400000;  // fires slot 1

    /// <summary>A live CONFT scene with the given loadout, facing +x in the clear lane at outpost 113.</summary>
    private static LevelScene NewScene(byte slot0, byte slot1)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()
            ?? throw new InvalidOperationException("Retail disc not found."));
        scene.EnableMechMovement();
        var session = new PrecinctAssaultSession { PlayerOption = 0, PlayerOption2 = 0, Split = 1 };
        session.Loadout[0] = slot0;
        session.Loadout[1] = slot1;
        session.Loadout[2] = 0x20;
        scene.EnableFiring(session);
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (outpost.X, outpost.Y, outpost.Z - 0xE000);
        walker.Angle = 0x400;
        (walker.AxisX, walker.AxisY, walker.AxisZ) = (0x10000, 0, 0);
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        scene.Weapons!.LockedTarget = () => null;
        return scene;
    }

    private static void Frame(LevelScene scene, uint pad = 0, int dt = 5, int steps = 1) =>
        scene.AdvanceSoloFrame(dt, steps, pad, AnalogPad.Digital);

    private static ParticleLight FireSquareLight(LevelScene scene)
    {
        scene.Weapons!.Slots.Timers[0] = 0;
        for (int i = 0; i < 9 && scene.Weapons.LightObjectNodes.Count == 0; i++)
            Frame(scene, Square);
        return Assert.Single(scene.Weapons.LightObjectNodes);
    }

    private static bool Linked(MapLightGrid grid, MapLightNode light)
    {
        for (var node = grid.Head(light.Cell); node is not null; node = node.Next)
            if (node == light) return true;
        return false;
    }

    /// <summary>
    /// The shipped records behind the reach statements of todo 323: the parent-relative lights exist and
    /// player weapons spawn them, while a negative frame needs a negative period on a record with several
    /// frames, and no shipped record combines the two. No shipped record drains its colour either.
    /// </summary>
    [RetailFact]
    public void ShippedLightRecordsReachTheParentPathButNoNegativeFrame()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        int records = 0, parentRelative = 0, negativePeriod = 0, negativeFrames = 0, draining = 0, missions = 0;
        foreach (var path in Directory.GetFiles(disc, "*.MIS", SearchOption.AllDirectories))
        {
            byte[] mis = File.ReadAllBytes(path);
            var sprites = SpriteDescriptorTable.Load(mis, new Vram());
            for (int row = 0; row < 2; row++)
                foreach (var record in EnemySpawnTable.ScanBankRecords(mis, row))
                {
                    if (record.Kind != LightObjectEffect.SpawnKind) continue;
                    records++;
                    var light = new LightObjectEffect(record);
                    if ((light.Flags1A & 0x100) != 0) parentRelative++;
                    if ((light.KindWord & 0x100) != 0) draining++;
                    int index = MapLightGrid.FindTexDescriptorIndex(light.PoolId);
                    Assert.True(index >= 0);
                    if (light.Scale >= 0) continue;
                    negativePeriod++;
                    if (sprites![index].Count > 1) negativeFrames++;
                }
            if (sprites is null) continue; // CW/FE.MIS, the front end
            missions++;
            // The 5x5 window reaches two cells past the camera's ground anchor, which stays within one
            // cell of the player bounds (border cells on every side, gInitMapFromGrdb.c:134-157): with
            // four border cells the unchecked index of gDrawCellWindowObjects.c:84 stays in the grid.
            Assert.True(LevelMap.FromMisFile(path).Header.Border >= 4, path);
        }
        Assert.Equal(14, missions);
        Assert.Equal((1135, 140), (records, parentRelative));
        Assert.True(negativePeriod > 900, $"{negativePeriod}");
        Assert.Equal((0, 0), (negativeFrames, draining));
    }

    /// <summary>
    /// gStepGameplayFrameTime.c:71 writes D_8009FAA4 at the top of the frame, so a light spawned later in
    /// the same frame is stamped with the frame's own time (gSpawnDynamicLightNode.c:144).
    /// </summary>
    [ConftFact]
    public void LightsAreStampedWithTheClockOfTheirOwnFrame()
    {
        var scene = NewScene(0x00, 0x10);
        var grid = scene.Weapons!.MapLightGrid!;
        int before = grid.FrameTime;
        Frame(scene, dt: 7);
        Assert.Equal(before + 7, grid.FrameTime);
        var light = FireSquareLight(scene);
        Assert.Equal(grid.FrameTime, light.MapLightNode!.SpawnStamp);
    }

    /// <summary>
    /// gRunGameFrameLoop.c:129-134: the clock steps before the solo/split switch. A split frame with both
    /// weapon blocks firing advances the shared grid clock by one frame delta, at any substep count, and
    /// lights of both players spawned in the same frame carry the same stamp.
    /// </summary>
    [ConftTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SplitFramesAdvanceTheSharedClockOnce(int steps)
    {
        var scene = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3).Level!;
        var first = scene.Weapons!;
        var second = scene.SecondWeapons!;
        var grid = first.MapLightGrid!;
        Assert.Same(grid, second.MapLightGrid);
        first.Slots.Timers[0] = 0;
        second.Slots.Timers[0] = 0;
        for (int i = 0; i < 9 && (first.LightObjectNodes.Count == 0 || second.LightObjectNodes.Count == 0); i++)
        {
            int start = grid.FrameTime;
            scene.AdvanceSplitFrame(5, 1, Square, AnalogPad.Digital, Square, AnalogPad.Digital);
            Assert.Equal(start + 5, grid.FrameTime);
        }
        Assert.NotEmpty(first.LightObjectNodes);
        Assert.NotEmpty(second.LightObjectNodes);
        Assert.Equal(first.LightObjectNodes[^1].MapLightNode!.SpawnStamp,
            second.LightObjectNodes[^1].MapLightNode!.SpawnStamp);

        int before = grid.FrameTime;
        scene.AdvanceSplitFrame(16, steps, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal(before + 16, grid.FrameTime);
    }

    /// <summary>
    /// gDrawMapCellNode.c:283 with the pool cursor where the terrain layer of the same view left it: a
    /// light that finds the cursor on the last slot is written there and never linked
    /// (gSubmitRenderFrame.c:137), so the frame equals one without the layer. One slot more and it draws.
    /// </summary>
    [ConftFact]
    public void ALightThatFindsThePacketPoolFullIsNotDrawn()
    {
        // The start position of the map: nothing in this view animates between two renders of one frame.
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        FireSquareLight(scene);
        while (scene.Weapons!.Beams.Count > 0) Frame(scene); // the laser itself jitters per render
        scene.Render(new LevelCamera());
        int lights = scene.MapCellNodePackets.Count;
        Assert.True(lights > 0);
        byte[] lit = (byte[])scene.Rgb.Clone();
        scene.Render(new LevelCamera());
        Assert.True(lit.AsSpan().SequenceEqual(scene.Rgb), "two renders of one frame must agree");
        int terrain = scene.TilePackets;
        Assert.InRange(terrain, 1, PrimPoolCursor.MissionSlots - 2);

        scene.PrimPoolSlotsForTests = terrain + 1; // the terrain leaves only the end slot
        scene.Render(new LevelCamera());
        Assert.Empty(scene.MapCellNodePackets);
        byte[] full = (byte[])scene.Rgb.Clone();
        Assert.False(lit.AsSpan().SequenceEqual(full));

        scene.MapCellNodesDisabledForTests = true;
        scene.Render(new LevelCamera());
        Assert.True(full.AsSpan().SequenceEqual(scene.Rgb));
        scene.MapCellNodesDisabledForTests = false;

        // Each further slot links exactly one more light.
        scene.PrimPoolSlotsForTests = terrain + 2;
        scene.Render(new LevelCamera());
        Assert.Single(scene.MapCellNodePackets);
        scene.PrimPoolSlotsForTests = terrain + 1 + lights;
        scene.Render(new LevelCamera());
        Assert.Equal(lights, scene.MapCellNodePackets.Count);
        Assert.True(lit.AsSpan().SequenceEqual(scene.Rgb));
    }

    /// <summary>
    /// The machine-gun child light (column 0x4E, kind word 0x2E) carries flag bit 2, so it takes the
    /// billboard path of gDrawMapCellNode.c:181-255: an axis-parallel screen quad around the anchor when
    /// its angle word is 0, a rotated one otherwise. Its angle word starts at -4095, bit 3 is set and the
    /// packet is POLY_GT4 with ABR 2 (bit 5).
    /// </summary>
    [ConftFact]
    public void TheMachineGunChildLightDrawsAsABillboard()
    {
        var scene = NewScene(0x00, 0x10);
        scene.Weapons!.Slots.Timers[1] = 0;
        Frame(scene, Cross);
        var light = Assert.Single(scene.Weapons.LightObjectNodes).MapLightNode!;
        Assert.Equal(0x2C, light.Flags & 0x2C);
        scene.Render(new LevelCamera());
        uint[] packet = Assert.Single(scene.MapCellNodePackets);
        Assert.Equal(0x3E000000u | (uint)(light.Red | light.Green << 8 | light.Blue << 16), packet[1]);
        Assert.Equal(2u, packet[6] >> 21 & 3);
        // Opposite corners of the billboard mirror each other around the anchor (:225-228), up to the
        // one-pixel floor of the shifts.
        static int X(uint w) => (short)w;
        static int Y(uint w) => (short)(w >> 16);
        Assert.InRange(X(packet[2]) + X(packet[11]) - X(packet[5]) - X(packet[8]), -2, 2);
        Assert.InRange(Y(packet[2]) + Y(packet[11]) - Y(packet[5]) - Y(packet[8]), -2, 2);
    }

    /// <summary>
    /// Weapon 0x14 and 0x21 missiles carry a glow (column 0x78 / 0x96) whose child light (0x79 / 0x97) has
    /// flags bit 0x100: its position stays local to the missile's instance and gUpdateObjectLights.c:99-107
    /// adds the missile's current translation on every frame. The local part is the centre of the
    /// missile model's bounds (slot -1), added without the rotation the C computes and discards.
    /// </summary>
    [ConftTheory]
    [InlineData(0x14, 0x1100)]
    [InlineData(0x21, 0x0100)]
    public void AMissileLightFollowsItsMissile(byte weapon, int flags)
    {
        var scene = NewScene(0x00, weapon);
        var weapons = scene.Weapons!;
        weapons.Slots.Timers[1] = 0;
        Frame(scene, Cross);
        var shot = Assert.Single(weapons.Shots);
        var node = Assert.Single(weapons.LightObjectNodes);
        var light = node.ObjectLight!;
        Assert.Equal(flags, light.Flags1A);
        var bounds = shot.Model.FrameBounds[0];
        var centre = (bounds[0] << 4, bounds[1] << 4, bounds[2] << 4);
        Assert.NotEqual((0, 0, 0), centre);
        Assert.Equal(centre, (light.PosX, light.PosY, light.PosZ));

        int startX = shot.X, cell = node.MapLightNode!.Cell;
        for (int frame = 0; frame < 12; frame++)
        {
            Assert.Equal(centre, (light.PosX, light.PosY, light.PosZ));
            Assert.Equal((shot.X + centre.Item1, shot.Y + centre.Item2, shot.Z + centre.Item3), light.ResolvePosition());
            AssertPlacedAt(weapons.MapLightGrid!, node.MapLightNode, light.ResolvePosition());
            Frame(scene);
        }
        Assert.True(shot.X - startX > 2000, $"the missile moved {shot.X - startX}");

        // The chain goes with the missile: its light leaves the grid instead of staying behind.
        weapons.Shots.Remove(shot);
        Frame(scene);
        Assert.Empty(weapons.LightObjectNodes);
        Assert.False(Linked(weapons.MapLightGrid!, node.MapLightNode));
        Assert.True(cell >= 0);
    }

    // The map-cell placement of gUpdateDynamicLightNode.c:104,151-172: point 0 is the light position
    // inside its cell, in 1/16 units.
    private static void AssertPlacedAt(MapLightGrid grid, MapLightNode light, (int X, int Y, int Z) at)
    {
        Assert.Equal((at.Z >> 17) + grid.Width * (at.X >> 17), light.Cell);
        Assert.True(Linked(grid, light));
        Assert.Equal(((short)((at.X & 0x1FFFF) >> 4), (short)(at.Y >> 4), (short)((at.Z & 0x1FFFF) >> 4)), light.Point(0));
    }

    /// <summary>
    /// The reserve half of weapon 0x01 spawns column 0x23 (flags 0x0100) from the arm block of
    /// gBeamPartUpdate.c:431-437: slot 0 of that block selects the arm model's first attachment point, the
    /// holder is the arm instance, and the light follows it while the mech moves. The unrotated sum keeps
    /// it off the muzzle, where the direct light of the main half (column 0x1E) sits.
    /// </summary>
    [ConftFact]
    public void AnArmLightFollowsTheArmAndKeepsTheUnrotatedOffset()
    {
        var scene = NewScene(0x01, 0x10);
        var weapons = scene.Weapons!;
        weapons.Slots.Reserve[0] = 5;
        weapons.Slots.Timers[0] = 0;
        for (int i = 0; i < 4 && weapons.LightObjectNodes.Count == 0; i++) Frame(scene, Square);
        var node = weapons.LightObjectNodes[0];
        var spawn = weapons.EffectSpawns.First(e => e.LightNodes!.Contains(node));
        Assert.Equal(0x23, spawn.Column);
        var light = node.ObjectLight!;
        Assert.Equal(0x0100, light.Flags1A);

        // The mech faces +x, so the arm's basis turns the point's z into x and the muzzle lies level with
        // the arm in z. The light does not: it keeps the point's own z.
        var local = (X: light.PosX, Y: light.PosY, Z: light.PosZ);
        Assert.Equal((0, 0), (local.X, local.Y));
        Assert.True(local.Z > 0);
        var holder = light.Parent!.Holder!;
        Assert.Equal((holder.X, holder.Y, holder.Z + local.Z), light.ResolvePosition());
        Assert.InRange(spawn.Z - holder.Z, -64, 64);
        Assert.InRange(light.ResolvePosition().Z - spawn.Z, local.Z - 64, local.Z + 64);

        var before = light.ResolvePosition();
        int walkerX = scene.Walker!.X;
        for (int i = 0; i < 3; i++) Frame(scene);
        Assert.NotEqual(walkerX, scene.Walker.X);
        var after = light.ResolvePosition();
        Assert.Equal(local, (light.PosX, light.PosY, light.PosZ));
        Assert.Equal(scene.Walker.X - walkerX, after.X - before.X);
        AssertPlacedAt(weapons.MapLightGrid!, node.MapLightNode!, after);
    }

    /// <summary>
    /// gUpdateObjectLights.c:99-119, the four arms: bit 0x100 clear takes the position as it is, with or
    /// without a parent; set, it adds the holder's translation, the anchor's own once the holder is gone
    /// (:108-115), and nothing without a parent.
    /// </summary>
    [Fact]
    public void ResolvePositionFollowsTheFourArmsOfTheUpdate()
    {
        static LightObjectEffect Light(ushort flags)
        {
            var payload = new byte[0x58];
            payload[4] = LightObjectEffect.SpawnKind;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x32), flags);
            var light = new LightObjectEffect(new SpawnTableRecord(LightObjectEffect.SpawnKind, 0, 0, 0, payload));
            light.SetSpawnPosition(10, 20, 30);
            return light;
        }
        // A quarter turn, so a rotated sum would differ.
        int[] basis = { 0, 0, -0x10000, 0, 0x10000, 0, 0x10000, 0, 0 };
        SpawnAnchorNode Anchor() => new(new SpawnModelInstance(null, basis, 1000, 2000, 3000, 0));

        Assert.Equal((10, 20, 30), Light(0x100).ResolvePosition());
        var direct = Light(0xFEFF);
        direct.Parent = Anchor();
        Assert.Equal((10, 20, 30), direct.ResolvePosition());

        var follower = Light(0x100);
        follower.Parent = Anchor();
        Assert.Equal((1010, 2020, 3030), follower.ResolvePosition());
        follower.Parent.FollowOwner(new SpawnModelInstance(null, basis, 4000, 5000, 6000, 0));
        Assert.Equal((4010, 5020, 6030), follower.ResolvePosition());

        // gSyncAttachedNodes.c:128-168: a request record with flags bit 0x40 drops the holder and freezes
        // the anchor at the owner's last position; later owner movement no longer reaches it.
        var request = new byte[0x58];
        request[4] = LightObjectEffect.SpawnKind;
        request[0x14] = 0x21;
        request[0x32] = 0x40;
        var factory = new SpawnTableFactory(new[]
            { new SpawnTableRecord(LightObjectEffect.SpawnKind, 0x21, 0, 1, request) });
        factory.DetachAnchorOwner(follower.Parent, 0x21, 1);
        Assert.Null(follower.Parent.Holder);
        follower.Parent.FollowOwner(new SpawnModelInstance(null, basis, 7, 7, 7, 0));
        Assert.Equal((4010, 5020, 6030), follower.ResolvePosition());
    }
}
