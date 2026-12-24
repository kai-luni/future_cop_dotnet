using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 313: kind-0x59 glow actor lifecycle (<c>gCreateKind59Actor</c>, <c>gHandleActor59Msg</c>,
/// <c>gInitGlowColorChannelSlopes</c>, <c>gIntegrateActor59List</c>, <c>gStepBoundedByteChannels</c>),
/// <see cref="SpawnTableFactory"/> PRNG seam and retail construction order, draw pass
/// (<c>gDrawGlowNodeList</c> -&gt; <c>gEmitGouraudDisc</c> / <c>gEmitRayBurst</c> in
/// <c>gRunViewScenePasses.c:91-94</c> order), and MG col-0x53 player projectile impact through
/// the production contact path.
/// </summary>
public sealed class Kind59GlowActorTests
{
    private const BindingFlags SceneMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    private static string Mission() => LevelSceneRetirementTests.FindMission()
        ?? throw new InvalidOperationException("Retail disc not found.");

    private static byte[] MakeKind59Payload(
        byte column, byte childColumn = 0, ushort flags32 = 0,
        short unk34 = 0x100, byte unk36 = 8,
        short unk38 = 0, short unk3A = 0, short unk3C = 0,
        byte[]? colourRanges = null,
        short unk4A = 0, short unk4C = 0, short unk4E = 0,
        short unk50 = 0, byte unk52 = 0, short unk54 = 0, ushort unk56 = 0,
        int unk20 = 32768, int unk24 = 0, sbyte unk28 = -1, ushort unk2A = 0,
        ushort unk2E = 0, short unk30 = 0)
    {
        var p = new byte[0x58];
        p[0x04] = Kind59GlowActor.SpawnKind;
        p[0x14] = column;
        p[0x15] = childColumn;
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(0x20), unk20);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(0x24), unk24);
        p[0x28] = unchecked((byte)unk28);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x2A), unk2A);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x2E), unk2E);
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x30), unk30);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x32), flags32);
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x34), unk34);
        p[0x36] = unk36;
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x38), unk38);
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x3A), unk3A);
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x3C), unk3C);
        if (colourRanges is not null)
            Array.Copy(colourRanges, 0, p, 0x3E, Math.Min(12, colourRanges.Length));
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x4A), unk4A);
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x4C), unk4C);
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x4E), unk4E);
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x50), unk50);
        p[0x52] = unk52;
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x54), unk54);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x56), unk56);
        return p;
    }

    /// <summary>
    /// Production-path regression: fires default slot 1 (id 0x10, action 0x03, MG/rocket) at the
    /// live Sky Captain in CONFT, flies the shot into contact (<c>DeliverShotContacts</c>), retires
    /// the <see cref="ProjectileContact"/> on the next deferred update (<c>OnRetireFootprint</c> -&gt;
    /// <c>gSpawnEntitySlotTypes.c:75-76</c>), and verifies that row-1 impact column 0x53 (kind 0x59)
    /// spawns its glow actor with Cobj-44 radius 94, initializes its colour slopes, materializes
    /// child column 0x54 (kind 0x5D) into <see cref="LevelWeapons.LightObjectNodes"/>, renders an
    /// 8-triangle <c>gEmitGouraudDisc</c> burst with zero debug cross lines, integrates radius and
    /// colour across frames (<c>gIntegrateActor59List</c>), and retires after 150 ticks.
    /// </summary>
    [ConftFact]
    public void MachineGunProjectileContactSpawnsIntegratesDrawsAndRetiresColumn53GlowActor()
    {
        var scene = new LevelScene(Mission());
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        Assert.Equal(0x10, weapons.Slots.SlotIds[1]);
        var mg = weapons.RecordOf(1)!;
        Assert.Equal(0x03, mg.HalfA.Action);
        Assert.Equal(0x53, mg.HalfA.ObjWord0E);

        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        var (gx, gz) = captain.GroundPosition;
        var walker = scene.Walker!;
        walker.X = gx - 0x6000;
        walker.Z = gz;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Same(captain, weapons.LockedEntity!.Invoke());

        weapons.Slots.Timers[1] = 0;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0x00400000, AnalogPad.Digital); // Cross
        var shot = Assert.Single(weapons.Shots);
        Assert.Equal(0x53, shot.Definition.ObjWord0E);

        // Fly the shot into contact through the production solo frame loop.
        int guard = 0;
        while (weapons.Shots.Contains(shot) && guard++ < 60)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(shot, weapons.Shots);

        // One more solo frame runs RunDeferredUpdates -> message 4 -> gRetireEntityBase ->
        // OnRetireFootprint -> SpawnProjectileImpact(0x53), then FlushPendingGlowActors.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

        var impactSpawn = Assert.Single(weapons.EffectSpawns, e => e.Column == 0x53);
        Assert.Equal(Kind59GlowActor.SpawnKind, impactSpawn.Kind);
        var actor = Assert.IsType<Kind59GlowActor>(impactSpawn.GlowActor);
        Assert.Contains(actor, scene.GlowActors);

        // gBuildNodePlacement + gCreateModelNode.c:235: src+0x34 == 0 adopts Cobj 44 radius = 94.
        Assert.Equal(94, actor.Unk12);
        Assert.Equal(150, actor.Unk0C); // (32768 * 75) >> 14
        // gInitGlowColorChannelSlopes.c:28-48 on shipped col 0x53 (d0=1638, R 255->0, G 111->0).
        Assert.Equal(new byte[] { 255, 111, 0, 0, 0, 0 }, actor.ColourValues);
        Assert.Equal(new short[] { -637, -277, 0, 0, 0, 0 }, actor.ColourSlopes);
        // Child col 0x54 (kind 0x5D) materialized into LightObjectNodes at its own placement: the
        // projectile's position plus the centre of its bounding record (gBuildNodePlacement.c:277,
        // 306-309, gResolveModelEffectPoint.c:83-95), unrotated because the record has no flag 4. The
        // glow's record 0x53 has it, so its own offset turns with the projectile (:283-298).
        var bounds = shot.Model!.FrameBounds[0];
        var centre = (X: bounds[0] << 4, Y: bounds[1] << 4, Z: bounds[2] << 4);
        Assert.NotEqual((0, 0, 0), centre);
        var turned = ScriptRender.ComposeTranslation(centre.X, centre.Y, centre.Z,
            new Gte.Mat(ShotMotion.FlightBasis(shot.Direction), 0, 0, 0));
        Assert.Equal((impactSpawn.X + turned.Item1, impactSpawn.Y + turned.Item2, impactSpawn.Z + turned.Item3),
            actor.ResolveWorldPosition());
        Assert.NotNull(impactSpawn.LightNodes);
        Assert.Single(impactSpawn.LightNodes!);
        Assert.Contains(impactSpawn.LightNodes![0], weapons.LightObjectNodes);
        var childRecord = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 1, 0x54)!;
        var request = new LightObjectEffect(childRecord).BuildLightRequest(
            (impactSpawn.X + centre.X, impactSpawn.Y + centre.Y, impactSpawn.Z + centre.Z));
        Assert.Equal(request, impactSpawn.LightNodes[0].ObjectLightRequest);

        // Render on spawn frame: gDrawGlowNodeList emits 8 Gouraud disc triangles, 0 debug crosses.
        var impactPos = actor.ResolveWorldPosition();
        int bestTris = 0, bestLines = 0, bestPixelDiff = 0;
        uint[]? drawModePacket = null;
        uint[]? triPacket = null;
        for (int yaw = 0; yaw < 360; yaw += 30)
        {
            var cam = new LevelCamera(yaw, 20.0, 0x600);
            scene.Render(cam);
            bestLines = Math.Max(bestLines, scene.WeaponEffectLines);
            if (scene.GlowNodeTriangles > bestTris)
            {
                bestTris = scene.GlowNodeTriangles;
                var packets = DrawQueuePackets(scene);
                drawModePacket = packets.FirstOrDefault(p => p.Length == 2 && p[1] == GlowNodeGeometry.AdditiveDrawModeWord);
                triPacket = packets.FirstOrDefault(p => p.Length == 7 && (p[1] >> 24) == 0x32u);
            }
            byte[] withGlow = (byte[])scene.Rgb.Clone();
            actor.Flags0F |= 8;
            scene.Render(cam);
            bestPixelDiff = Math.Max(bestPixelDiff, ChangedPixels(withGlow, scene.Rgb));
            actor.Flags0F &= unchecked((byte)~8);
        }
        Assert.Equal(0, bestLines);
        Assert.True(bestTris >= 4, $"expected Gouraud disc triangles for MG col 0x53, got {bestTris}");
        Assert.NotNull(drawModePacket);
        Assert.NotNull(triPacket);
        Assert.Equal(0x32006FFFu, triPacket![1]); // centre RGB = (255, 111, 0) under GP0 code 0x32
        Assert.Equal(0x00000000u, triPacket[3]);  // rim RGB = (0, 0, 0)
        Assert.True(bestPixelDiff > 0, "MG col 0x53 Gouraud disc changed no rendered pixels");

        // Next solo frame integrates radius (+11 from (614 * 80) >> 12) and colour channels (-10 R, -4 G).
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(105, actor.Unk12);
        Assert.Equal(new byte[] { 245, 107, 0, 0, 0, 0 }, actor.ColourValues);
        Assert.Equal(145, actor.Unk0C);

        // Advance remaining 29 frames (145 ticks / 5 ticks per frame) -> Unk0C reaches 0 -> retired & freed.
        for (int f = 0; f < 29; f++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.True(actor.IsRetired);
        Assert.True(actor.IsFreed);
        Assert.DoesNotContain(actor, scene.GlowActors);
        Assert.DoesNotContain(impactSpawn, weapons.EffectSpawns);
        Assert.DoesNotContain(impactSpawn.LightNodes![0], weapons.LightObjectNodes);
    }

    /// <summary>
    /// Verifies the <see cref="SpawnTableFactory"/> PRNG seam and exact <c>gSpawnObjectFromTable</c>
    /// construction order: parent kind-0x59 constructor jitter draws (<c>:173-183,193-197</c>) and
    /// message 0 (<c>:383-386</c>) execute BEFORE parent radial contact (<c>:411-413</c>) and
    /// BEFORE child constructors (<c>:500</c>), and child kind-0x59 actors also initialize their
    /// colour slopes and velocity.
    /// </summary>
    [ConftFact]
    public void SpawnTableFactoryConstructsKind59AndDrawsJitterBeforeRadialContactAndChildren()
    {
        byte[] mission = File.ReadAllBytes(Mission());
        // Shipped CONFT row-0 col 0x70 carries negative 4A (-4095) and 4C (-1024), nonzero 4E (614),
        // and child 0x76; row-0 col 0x3D carries negative 54 (-1024) and child 0x3E (also kind 0x59!).
        var rec70 = EnemySpawnTable.ResolveRecord(mission, 0, 0x70)!;
        Assert.Equal(Kind59GlowActor.SpawnKind, rec70.Kind);

        var parentPayload = MakeKind59Payload(
            column: 0x01, childColumn: 0x02, flags32: 0x0004,
            unk34: 0x120, unk36: 8, unk38: 256, unk3A: 1024, unk3C: 512,
            colourRanges: new byte[] { 200, 100, 50, 0, 0, 0, 255, 255, 255, 10, 20, 30 },
            unk4A: -4096, unk4C: -1024, unk4E: 1024, unk50: 128, unk52: 3, unk54: -512, unk56: 0x0003,
            unk2E: 40, unk30: 0x200);
        var childPayload = MakeKind59Payload(
            column: 0x02, childColumn: 0x00, flags32: 0x0000,
            unk34: 0x80, unk36: 12, unk38: 0, unk3A: 614, unk3C: 0,
            colourRanges: new byte[] { 111, 255, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            unk4A: -2048, unk4C: 0, unk4E: 512, unk54: -256);

        var factory = new SpawnTableFactory(new[]
        {
            new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x01, 0x02, 0, parentPayload),
            new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x02, 0x00, 0, childPayload),
        });

        var events = new List<string>();
        uint[] rngValues = { 1234u, 567u, 89u, 1500u, 77u };
        int rngIndex = 0;
        factory.Random = () =>
        {
            events.Add($"rng:{rngIndex}");
            return rngValues[rngIndex++];
        };
        factory.OnRadialContact = (_, strength, radius) => events.Add($"radial:{strength}:{radius}");
        factory.OnGlowActorSpawned = actor => events.Add($"glow:0x{actor.Column:X2}");

        // 90-degree Y rotation basis so Flags1A & 4 visibly rotates the parent's velocity triple.
        var ownerBasis = new int[9];
        MechWalker.RotationMatrix(0x400, 0, 0, ownerBasis);
        var created = new List<SpawnedTableObject>();
        var outcome = factory.SpawnTypeAtOwner(0x01, 0, (0x1000, 0x200, 0x3000),
            new[] { (0x1000, 0x3000) }, created, owner: (0x1000, 0x200, 0x3000), ownerBlock: ownerBasis);

        Assert.Equal(SpawnAtOwnerOutcome.Created, outcome);
        Assert.Equal(2, created.Count);
        Assert.Equal(5, rngIndex);

        // Exact retail order: 3 parent jitter draws -> parent radial contact -> parent link ->
        // 2 child jitter draws -> child link.
        Assert.Equal(
            new[] { "rng:0", "rng:1", "rng:2", "radial:40:512", "glow:0x01", "rng:3", "rng:4", "glow:0x02" },
            events);

        var parent = Assert.IsType<Kind59GlowActor>(created[0].GlowActor);
        var child = Assert.IsType<Kind59GlowActor>(created[1].GlowActor);

        // Parent jitter values & velocity rotated by 90-deg Y basis in message 0 (Flags1A & 4).
        Assert.Equal((int)(89u % 512u), parent.Unk90);
        int[] expectedWork = new int[9];
        MechWalker.RotationMatrix((int)(1234u % 4096u), -(int)(567u % 1024u), 0, expectedWork);
        short rawVx = unchecked((short)(((expectedWork[6] >> 4) * 1024) >> 12));
        short rawVy = unchecked((short)(((expectedWork[7] >> 4) * 1024) >> 12));
        short rawVz = unchecked((short)(((expectedWork[8] >> 4) * 1024) >> 12));
        // Under 90-deg Y rotation: (x, y, z) -> (z, y, -x) via gRotateS16PointArray.
        short rotVx = unchecked((short)((rawVx * (ownerBasis[0] >> 4) + rawVy * (ownerBasis[3] >> 4) + rawVz * (ownerBasis[6] >> 4)) >> 12));
        short rotVy = unchecked((short)((rawVx * (ownerBasis[1] >> 4) + rawVy * (ownerBasis[4] >> 4) + rawVz * (ownerBasis[7] >> 4)) >> 12));
        short rotVz = unchecked((short)((rawVx * (ownerBasis[2] >> 4) + rawVy * (ownerBasis[5] >> 4) + rawVz * (ownerBasis[8] >> 4)) >> 12));
        Assert.Equal((rotVx, rotVy, rotVz), (parent.Vx, parent.Vy, parent.Vz));
        Assert.NotEqual((rawVx, rawVy, rawVz), (parent.Vx, parent.Vy, parent.Vz));

        // Child kind-0x59 also initialized its jitter and colour slopes through SpawnFactory!
        Assert.Equal((int)(77u % 256u), child.Unk90);
        Assert.Equal(new byte[] { 111, 255, 0, 0, 0, 0 }, child.ColourValues);
        Assert.Equal(new short[] { -740, -1701, 0, 0, 0, 0 }, child.ColourSlopes);
    }

    /// <summary>
    /// Verifies <c>gHandleActor59Msg</c> (pool guard, messages 0/1/6/7/8/10),
    /// <c>gIntegrateActor59List</c> (acceleration, velocity, radius growth, bit-3 suspend skip),
    /// and <c>gStepBoundedByteChannels</c> (including <c>Unk8C &amp; 1</c> ping-pong reversal).
    /// </summary>
    [Fact]
    public void HandleActor59MsgAndIntegratorMatchRetailArithmetic()
    {
        var payload = MakeKind59Payload(
            column: 0x10, flags32: 0x0000, unk34: 100, unk36: 8,
            unk38: 1024, unk3A: 200, unk3C: 0,
            colourRanges: new byte[] { 20, 200, 10, 40, 100, 10, 0, 0, 0, 0, 0, 0 },
            unk4A: 0, unk4C: 0, unk4E: 2048, unk50: 512, unk56: 0x0001);
        var rec = new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x10, 0, 0, payload);
        var actor = new Kind59GlowActor(rec);

        // Pool guard refuses message 0 when packet pool lacks unk08 (= 9) + 50 margin slots.
        var tightPool = new PeriodicParticlePoolState { PacketPoolFreeSlots = 58 };
        Assert.Equal(0, actor.OnMessage(0, tightPool));

        // Succeeds with enough headroom; message 6 returns 1, message 1 returns 0 and clears bit 2.
        var okPool = new PeriodicParticlePoolState { PacketPoolFreeSlots = 59 };
        Assert.Equal(1, actor.OnMessage(0, okPool));
        Assert.Equal(1, actor.OnMessage(6, okPool));
        actor.Flags0F = 0x04;
        Assert.Equal(0, actor.OnMessage(1, okPool));
        Assert.Equal(0, actor.Flags0F & 0x04);

        // Message 7 only sets bit 0 when Flags10 & 4 is set; message 8 sets bit 0 unconditionally.
        Assert.Equal(1, actor.OnMessage(7, okPool));
        Assert.False(actor.IsRetired);
        actor.Flags10 |= 4;
        Assert.Equal(1, actor.OnMessage(7, okPool));
        Assert.True(actor.IsRetired);
        actor.Flags0F = 0;

        // Initial velocity from RotationMatrix(0, 0, 0) = (0, 0, 0x10000) scaled by 2048 => (0, 0, 2048).
        Assert.Equal((short)0, actor.Vx);
        Assert.Equal((short)0, actor.Vy);
        Assert.Equal((short)2048, actor.Vz);

        // Integrate(dt = 10): scale = 160; Vy += (512 * 160) >> 12 = 20;
        // Matrix[10] += (20 * 160) >> 8 = 12; Matrix[11] += (2048 * 160) >> 8 = 1280;
        // Unk12 += (1024 * 160) >> 12 = 40 -> 140.
        actor.Integrate(10);
        Assert.Equal((short)20, actor.Vy);
        Assert.Equal(0, actor.Matrix[9]);
        Assert.Equal(12, actor.Matrix[10]);
        Assert.Equal(1280, actor.Matrix[11]);
        Assert.Equal(140, actor.Unk12);

        // Channel 0: slope = ((40 - 20) << 12) / 200 = 409; delta = (409 * 10) / 300 = 13 -> 20 + 13 = 33.
        Assert.Equal((short)409, actor.ColourSlopes[0]);
        Assert.Equal((byte)33, actor.ColourValues[0]);
        // Second step clamps at hi=40 and reverses slope because Unk8C & 1 is set!
        actor.Integrate(10);
        Assert.Equal((byte)40, actor.ColourValues[0]);
        Assert.Equal((short)-409, actor.ColourSlopes[0]);

        // Flags0F & 8 skips integration completely (gIntegrateActor59List.c:59).
        int savedZ = actor.Matrix[11];
        int savedSize = actor.Unk12;
        actor.Flags0F |= 8;
        actor.Integrate(10);
        Assert.Equal(savedZ, actor.Matrix[11]);
        Assert.Equal(savedSize, actor.Unk12);

        // Message 10 frees the actor and returns 0.
        Assert.Equal(0, actor.OnMessage(10, okPool));
        Assert.True(actor.IsFreed);
    }

    /// <summary>
    /// Verifies <c>gEmitGouraudDisc</c> (<c>func_8001484C</c>), <c>gEmitRayBurst</c>
    /// (<c>func_80014490</c>), <c>gTestFrustumFixedNear</c> (<c>func_80019D90</c>), and the
    /// <c>gDrawGlowNodeList.c:134-142</c> flag dispatch on shipped CONFT records (including
    /// row-1 col 0xC1 with <c>unk8C == 4</c> ray burst).
    /// </summary>
    [ConftFact]
    public void GouraudDiscRayBurstAndFrustumMatchRetailGeometry()
    {
        // Frustum near plane, in-bounds, and out-of-bounds (solo vs split).
        Assert.Equal(1, GlowNodeGeometry.TestFrustumFixedNear(0, 0, 0x100, 0, playerCount: 1));
        Assert.Equal(2, GlowNodeGeometry.TestFrustumFixedNear(0, 0, 0x200, 0x100, playerCount: 1));
        Assert.Equal(0, GlowNodeGeometry.TestFrustumFixedNear(0x400, 0, 0x200, 0, playerCount: 1));
        // Split-screen doubles extentX (<< 9 vs << 8) so a point inside solo can fail split.
        Assert.Equal(2, GlowNodeGeometry.TestFrustumFixedNear(0x90, 0, 0x200, 0, playerCount: 1));
        Assert.Equal(0, GlowNodeGeometry.TestFrustumFixedNear(0x90, 0, 0x200, 0, playerCount: 2));

        // Depth <= offsetZ emits nothing for both emitters.
        Assert.Empty(GlowNodeGeometry.EmitGouraudDisc(160, 120, 0x200, 0x0000FF00u, 0u, 8, 100, 0x200, 0));
        Assert.Empty(GlowNodeGeometry.EmitRayBurst(160, 120, 0x200, 0x0000FF00u, 0u, 8, 100, 0x200, 0));

        // Gouraud disc: 1 draw-mode packet (0xE10006A0) + 8 POLY_G3 (0x32) packets.
        var disc = GlowNodeGeometry.EmitGouraudDisc(160, 120, 0x400, 0x11223300u, 0x44556600u, 8, 200, 0x200, 0);
        Assert.Equal(9, disc.Count);
        Assert.Equal(0x01000200u, disc[0][0]);
        Assert.Equal(0xE10006A0u, disc[0][1]);
        for (int i = 1; i < disc.Count; i++)
        {
            Assert.Equal(0x06000200u, disc[i][0]);
            Assert.Equal(0x32112233u, disc[i][1]); // centre colour under code 0x32
            Assert.Equal((uint)((120 << 16) | 160), disc[i][2]);
            Assert.Equal(0x00445566u, disc[i][3]); // rim colour
            Assert.Equal(0x00445566u, disc[i][5]);
        }

        // Shipped CONFT row-1 col 0xC1 has unk8C == 4 -> dispatches to gEmitRayBurst!
        var recC1 = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 1, 0xC1)!;
        Assert.Equal(Kind59GlowActor.SpawnKind, recC1.Kind);
        Assert.Equal(4, BinaryPrimitives.ReadUInt16LittleEndian(recC1.Payload.AsSpan(0x56)));
        var rayActor = new Kind59GlowActor(recC1);
        rayActor.Unk12 = 180;
        Assert.Equal(1, rayActor.OnMessage(0));

        var rayPackets = GlowNodeGeometry.EmitForNode(rayActor, 160, 120, 0x400);
        Assert.Equal(rayActor.Unk8E + 1, rayPackets.Count);
        Assert.Equal(0xE10006A0u, rayPackets[0][1]);
        // gEmitRayBurst swaps tip (color1, vertex 0) vs centre-base (color0, vertices 1 & 2).
        Assert.Equal((rayActor.Color1Word >> 8) | 0x32000000u, rayPackets[1][1]);
        Assert.Equal(rayActor.Color0Word >> 8, rayPackets[1][3]);
        Assert.Equal(rayActor.Color0Word >> 8, rayPackets[1][5]);
        // Spike tip is displaced away from centre (160, 120), while base vertices are reflections around centre.
        short tx = unchecked((short)(rayPackets[1][2] & 0xFFFF));
        short ty = unchecked((short)(rayPackets[1][2] >> 16));
        short b1x = unchecked((short)(rayPackets[1][4] & 0xFFFF));
        short b1y = unchecked((short)(rayPackets[1][4] >> 16));
        short b2x = unchecked((short)(rayPackets[1][6] & 0xFFFF));
        short b2y = unchecked((short)(rayPackets[1][6] >> 16));
        Assert.True(tx != 160 || ty != 120);
        Assert.Equal(320, b1x + b2x);
        Assert.Equal(240, b1y + b2y);
    }

    /// <summary>
    /// Verifies <c>gRunViewScenePasses.c:92-94</c> pass submission order in <see cref="LevelScene.Render"/>:
    /// bucket 3 (<c>QueuePeriodicParticles</c>) submits before bucket 1 (<c>QueueGlowNodes</c>),
    /// which submits before bucket 5 (<c>QueueWeaponRibbonEmitters</c>).
    /// </summary>
    [ConftFact]
    public void RenderPassSubmitsGlowNodesAfterPointTilesAndBeforeWeaponRibbons()
    {
        var scene = new LevelScene(Mission());
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;

        // 1. Aim the laser downward into the floor so impact col 0x15 (kind 0x5E point tiles)
        //    spawns right at the mech's feet (same production clip as PlayerSecondaryEffectTests).
        var walker = scene.Walker!;
        walker.AxisX = 0;
        walker.AxisY = -0x10000;
        walker.AxisZ = 0;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(walker, scene.Parts, 0));
        weapons.AdvanceBeams();
        Assert.NotEmpty(scene.PeriodicEmitters);

        // 2. Fire MG (0x10) to spawn a kind-0x57 weapon ribbon emitter (col 0x4F).
        walker.AxisX = 0x10000;
        walker.AxisY = 0;
        walker.AxisZ = 0;
        weapons.Slots.Timers[1] = 0;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0x00400000, AnalogPad.Digital);

        // 3. Equip weapon 0x14 and fire on the next frame so col 0x78 (kind 0x59) spawns
        //    while the MG ribbon has grown >= 2 points and col 0x15 tiles are still alive.
        weapons.Equip(new byte[] { 0x00, 0x14, 0x20 });
        weapons.Slots.Timers[1] = 0;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0x00400000, AnalogPad.Digital);
        Assert.NotEmpty(scene.GlowActors);
        Assert.NotEmpty(scene.PeriodicEmitters);
        // The MG muzzle chain also creates the kind-0x5C dome 0x51 (gSpawnObjectFromTable.c:500). Its
        // quads are the same 0x3E packet as a ribbon's but belong to bucket 2, drawn before the tiles
        // (gRunViewScenePasses.c:91), so they are taken out before the ribbon packets are ordered.
        ((IList)typeof(LevelScene).GetField("_domeMuzzleEffects", SceneMembers)!.GetValue(scene)!).Clear();

        int maxTileOrder = -1, minGlowOrder = int.MaxValue, maxGlowOrder = -1, minRibbonOrder = int.MaxValue;
        int bestTiles = 0, bestGlows = 0, bestRibbons = 0;
        for (int yaw = 0; yaw < 360; yaw += 15)
        {
            scene.Render(new LevelCamera(yaw, 20.0, 0x1400));
            bestTiles = Math.Max(bestTiles, scene.PeriodicParticleTiles);
            bestGlows = Math.Max(bestGlows, scene.GlowNodeTriangles);
            bestRibbons = Math.Max(bestRibbons, scene.WeaponEffectLines);
            if (scene.PeriodicParticleTiles == 0 || scene.GlowNodeTriangles == 0) continue;
            var queue = DrawQueue(scene);
            int curMaxTile = -1, curMinGlow = int.MaxValue, curMaxGlow = -1, curMinRibbon = int.MaxValue;
            foreach (var item in queue)
            {
                var t = item.GetType();
                int order = (int)t.GetField("Order")!.GetValue(item)!;
                bool isTile = (bool)t.GetField("PointTile")!.GetValue(item)!;
                var packet = (uint[]?)t.GetField("Packet")!.GetValue(item);
                if (isTile)
                    curMaxTile = Math.Max(curMaxTile, order);
                else if (packet is { Length: 7 } && (packet[1] >> 24) == 0x32u
                         && t.GetField("Model")!.GetValue(item) is null)
                {
                    // Glow-node fans only: a model type-8 disc (gPrepareModelPart case 8, todo 347)
                    // shares the POLY_G3 shape but is submitted by the model pass, not
                    // gDrawGlowNodeList, and carries its model on the queue item.
                    curMinGlow = Math.Min(curMinGlow, order);
                    curMaxGlow = Math.Max(curMaxGlow, order);
                }
                // The map-cell layer's POLY_GT4 light packets (todo 323, gDrawMapCellNode) share the
                // 0x3E code but belong to the environment pass, not to gDrawRibbonList.
                else if (packet is { Length: 13 } && (packet[1] >> 24) == 0x3Eu && packet[1] != 0x3E7F7F7Fu
                         && !scene.MapCellNodePackets.Contains(packet))
                {
                    curMinRibbon = Math.Min(curMinRibbon, order);
                }
            }
            if (curMaxTile >= 0 && curMinGlow < int.MaxValue && curMinRibbon < int.MaxValue)
            {
                maxTileOrder = curMaxTile;
                minGlowOrder = curMinGlow;
                maxGlowOrder = curMaxGlow;
                minRibbonOrder = curMinRibbon;
                break;
            }
        }
        Assert.True(maxTileOrder >= 0, $"no simultaneous frame: bestTiles={bestTiles}, bestGlows={bestGlows}, bestRibbons={bestRibbons}");
        Assert.True(minGlowOrder < int.MaxValue, "no glow triangle queued");
        Assert.True(minRibbonOrder < int.MaxValue, "no weapon ribbon quad queued");
        Assert.True(maxTileOrder < minGlowOrder,
            $"point tiles ({maxTileOrder}) must precede glow nodes ({minGlowOrder}) per gRunViewScenePasses.c:92-93");
        Assert.True(maxGlowOrder < minRibbonOrder,
            $"glow nodes ({maxGlowOrder}) must precede ribbons ({minRibbonOrder}) per gRunViewScenePasses.c:93-94");
    }

    private static IList DrawQueue(LevelScene scene) =>
        (IList)typeof(LevelScene).GetField("_drawQueue", SceneMembers)!.GetValue(scene)!;

    private static List<uint[]> DrawQueuePackets(LevelScene scene)
    {
        var result = new List<uint[]>();
        foreach (var item in DrawQueue(scene))
        {
            if (item.GetType().GetField("Packet")!.GetValue(item) is uint[] p)
                result.Add(p);
        }
        return result;
    }

    private static int ChangedPixels(byte[] a, byte[] b)
    {
        int count = 0;
        for (int i = 0; i < a.Length; i += 3)
            if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2]) count++;
        return count;
    }
}
