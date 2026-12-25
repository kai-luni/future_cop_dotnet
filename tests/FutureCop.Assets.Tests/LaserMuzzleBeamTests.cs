using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 313: the laser (slot 0, id 0x00, action 0x0A) muzzle light object and beam segment,
/// driven from the shipped CONFT records through the production fire path.
/// </summary>
public sealed class LaserMuzzleBeamTests
{
    private static string Mission() => LevelSceneRetirementTests.FindMission()
        ?? throw new InvalidOperationException("Retail disc not found.");

    private static (LevelScene Scene, LevelWeapons Weapons) FiringScene()
    {
        var scene = new LevelScene(Mission());
        scene.EnableMechMovement();
        scene.EnableFiring();
        return (scene, scene.Weapons!);
    }

    /// <summary>
    /// The Square (slot 0) muzzle spawn resolves row-1 column 0x14 to a kind-0x5D light object
    /// with the func_80040E60 constructor ported, materializes its func_80040734 request as a
    /// D_8009F784 light node, and retires its stand-in DrawWeaponEffectMarkers debug cross
    /// (gPrependSpawnNodeByKind.c:42 bucket 0 is never drawn by gRunViewScenePasses.c:90-94).
    /// </summary>
    [ConftFact]
    public void LaserMuzzleSpawnResolvesColumn14ToAPortedLightObject()
    {
        var (scene, weapons) = FiringScene();
        var laser = weapons.RecordOf(0)!;
        Assert.Equal(0x00, laser.Id);
        Assert.Equal(0x0A, laser.HalfA.Action);
        Assert.Equal(0x14, laser.HalfA.SecondaryColumn);
        byte[] mission = File.ReadAllBytes(Mission());
        var record = EnemySpawnTable.ResolveRecord(mission, 1, 0x14)!;
        Assert.Equal(0x5D, record.Kind);
        Assert.Equal(0x00, record.ChildColumn);

        weapons.Slots.Timers[0] = 0;
        scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital); // Square fires slot 0
        // The muzzle effect spawns from the live beam's per-frame gBeamPartUpdate tail
        // (gBeamPartUpdate.c:431-437), so advance until it exists.
        WeaponEffectSpawn? spawn = null;
        for (int frame = 0; frame < 8 && spawn is null; frame++)
        {
            scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital);
            spawn = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x14);
        }
        Assert.NotNull(spawn);
        Assert.Equal(0x5D, spawn!.Kind);
        Assert.Equal(1, spawn.Row);

        // func_80040E60 (gCreateLightObject.c:49-77) field copies from the shipped record.
        Assert.NotNull(spawn.LightObject);
        var light = spawn.LightObject!;
        Assert.Equal(6, light.PoolId);                       // src +0x34
        // The raw width src +0x36 is 0; gBuildNodePlacement.c:254-255 replaces the zero with the
        // anchor's +0x3C halfword - the firing arm instance's frame radius word 93
        // (gCreateModelNode.c:214-216,:228-236, gSetModelFrame.c:74) - and gSpawnObjectFromTable.c:380
        // stores it over dest->unk12 before message 0 builds the request.
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(record.Payload.AsSpan(0x36)));
        Assert.Equal(93, light.Size);                         // gSpawnObjectFromTable.c:380
        Assert.Equal(0x1A, light.KindWord);                  // src +0x56
        Assert.Equal(-1, light.Scale);                       // src +0x4C == 0
        Assert.Equal(0xF001, light.Angle);                   // src +0x4E
        Assert.Equal(0, light.Unk1E);                        // src +0x50
        Assert.Equal((0x7F, 0x20, 0x20), (light.Red, light.Green, light.Blue)); // src +0x41..43
        Assert.Equal(0xCC, light.Unk76);                     // src +0x4A
        Assert.Equal(0x14D, light.Unk7E);                    // src +0x52
        Assert.Equal(0, light.Unk80);                        // src +0x54
        Assert.Equal(0, light.Unk82);                        // src +0x3E
        Assert.Equal(0x4CC, light.Unk94);                    // src +0x48

        // func_80040734 (gSpawnLightForEffect.c:138-141): the placement size 93 >= 0x28 gives
        // width/depth 93 << 1 = 186, kind = 0x1A | 0x40, height = y >> 4, surface -1, scale -1.
        var request = light.BuildLightRequest((spawn.X, spawn.Y, spawn.Z));
        Assert.Equal(6, request.PoolId);
        Assert.Equal(186, request.Width);
        Assert.Equal(186, request.Depth);
        Assert.Equal(0x5A, request.Kind);
        Assert.Equal(spawn.Y >> 4, request.Height);
        Assert.Equal(0xF001, request.Angle);
        Assert.Equal(-1, request.Surface);
        Assert.Equal(-1, request.Scale);
        Assert.Equal((spawn.X, spawn.Y, spawn.Z), request.Position);

        // The request materializes as a D_8009F784 node (its map-light draw through
        // gDrawCellWindowObjects/gDrawMapCellNode is pinned by MapLightGridTests and
        // MapCellNodeDrawTests).
        Assert.Contains(weapons.LightObjectNodes, n =>
            n.X == spawn.X && n.Y == spawn.Y && n.Z == spawn.Z
            && n.Red == 0x7F && n.Green == 0x20 && n.Blue == 0x20
            && n.Kind == 0x5A && n.Radius == 186 << 4 && n.Lifetime == -1);

        // Production render retires the kind-0x5D debug cross (WeaponEffectLines == 0) while
        // keeping the laser beam segment active on the firing frame. Control: restoring only the
        // retired crosses via KeepLightObjectMarkersForTests proves the spawn projects on-screen
        // and would otherwise draw visible cross pixels.
        int bestLines = 0, bestControlLines = 0, bestSegments = 0, bestCrossDiff = 0;
        for (int yaw = 0; yaw < 360; yaw += 30)
        {
            var cam = new LevelCamera(yaw, 20.0, 0x600);
            scene.Render(cam);
            bestLines = Math.Max(bestLines, scene.WeaponEffectLines);
            bestSegments = Math.Max(bestSegments, scene.PlayerBeamSegmentQuads);
            byte[] retiredRgb = (byte[])scene.Rgb.Clone();

            scene.KeepLightObjectMarkersForTests = true;
            scene.Render(cam);
            bestControlLines = Math.Max(bestControlLines, scene.WeaponEffectLines);
            bestCrossDiff = Math.Max(bestCrossDiff, ChangedPixels(retiredRgb, scene.Rgb));
            scene.KeepLightObjectMarkersForTests = false;
        }
        Assert.Equal(0, bestLines);
        Assert.Equal(1, bestSegments);
        Assert.True(bestControlLines >= 3, "control cross never projected on-screen");
        Assert.True(bestCrossDiff > 0, "control cross changed no rendered pixels");
    }

    /// <summary>
    /// Kind-0x59 spawns now draw their real Gouraud disc / ray burst through <c>gDrawGlowNodeList</c>
    /// (<c>func_80070158</c>, <c>gRunViewScenePasses.c:93</c>) and retire their stand-in
    /// <c>DrawWeaponEffectMarkers</c> debug cross. CONFT weapon id 0x14 (slot 1 projectile, action
    /// 0x03) spawns row-1 column 0x78 of kind 0x59 with child column 0x79 of kind 0x5D: the child
    /// materializes its light node, while the kind-0x59 root builds <see cref="Kind59GlowActor"/>,
    /// draws zero debug cross lines, and emits real semi-transparent <c>POLY_G3</c> triangles that
    /// change rendered pixels.
    /// </summary>
    [ConftFact]
    public void Kind59SecondaryDrawsGlowDiscAndRetiresItsDebugCross()
    {
        var (scene, weapons) = FiringScene();
        weapons.Equip(new byte[] { 0x00, 0x14, 0x20 });
        var w14 = weapons.RecordOf(1)!;
        Assert.Equal(0x14, w14.Id);
        Assert.Equal(0x03, w14.HalfA.Action);
        Assert.Equal(0x78, w14.HalfA.SecondaryColumn);

        byte[] mission = File.ReadAllBytes(Mission());
        var rootRec = EnemySpawnTable.ResolveRecord(mission, 1, 0x78)!;
        Assert.Equal(Kind59GlowActor.SpawnKind, rootRec.Kind);
        Assert.Equal(0x79, rootRec.ChildColumn);
        var childRec = EnemySpawnTable.ResolveRecord(mission, 1, 0x79)!;
        Assert.Equal(LightObjectEffect.SpawnKind, childRec.Kind);

        weapons.Slots.Timers[1] = 0;
        scene.AdvanceSoloFrame(5, 1, 0x00400000, AnalogPad.Digital); // Cross fires slot 1
        var spawn = Assert.Single(weapons.EffectSpawns, e => e.Column == 0x78);
        Assert.Equal(Kind59GlowActor.SpawnKind, spawn.Kind);
        Assert.Null(spawn.LightObject);
        Assert.Null(spawn.RibbonEmitter);
        Assert.Null(spawn.PeriodicEmitter);
        Assert.NotNull(spawn.GlowActor);
        Assert.Contains(spawn.GlowActor!, scene.GlowActors);
        // Child column 0x79 (kind 0x5D) still materializes its light node.
        Assert.NotEmpty(weapons.LightObjectNodes);

        int bestLines = 0, bestGlowTris = 0, bestDiff = 0;
        for (int yaw = 0; yaw < 360; yaw += 30)
        {
            var cam = new LevelCamera(yaw, 20.0, 0x600);
            scene.Render(cam);
            bestLines = Math.Max(bestLines, scene.WeaponEffectLines);
            bestGlowTris = Math.Max(bestGlowTris, scene.GlowNodeTriangles);
            byte[] withGlow = (byte[])scene.Rgb.Clone();

            // Temporarily suspend the glow node (Flags0F bit 3, gDrawGlowNodeList.c:105) to
            // prove the real Gouraud disc draw alone changes rendered pixels.
            spawn.GlowActor!.Flags0F |= 8;
            scene.Render(cam);
            bestDiff = Math.Max(bestDiff, ChangedPixels(withGlow, scene.Rgb));
            spawn.GlowActor!.Flags0F &= unchecked((byte)~8);
        }
        Assert.Equal(0, bestLines);
        Assert.True(bestGlowTris >= 4, $"expected Gouraud disc triangles, got {bestGlowTris}");
        Assert.True(bestDiff > 0, "kind-0x59 Gouraud disc changed no rendered pixels");
    }

    /// <summary>
    /// Flag-4 kind-0x57 secondaries build their <see cref="WeaponRibbonEmitter"/> on the production
    /// spawn path and draw the retail untextured ribbon instead of the stand-in
    /// <c>DrawWeaponEffectMarkers</c> cross. CONFT weapon id 0x13 (slot 1, action 0x02) fires row-1
    /// column 0x6E, an untextured flag-4 kind-0x57 emitter (record +0x56 bit 2, copied to object
    /// +0x8E by gCreateEmitterObject.c:190-207). Retail creates the emitter with no flag gate
    /// (gSpawnObjectFromTable.c:331 -> func_800762B0), and gDrawRibbonList takes the untextured path
    /// for +0x8E bit 2 (gDrawRibbonList.c:318-334, 396-472): per segment one DR_TPAGE 0xE10006A0
    /// word then two semi-transparent POLY_G4 (0x3A) half-ribbons - exactly two quads in
    /// <see cref="LevelScene.WeaponEffectLines"/> per drawn segment, while the three-line debug
    /// cross stays retired (its skip is <c>effect.RibbonEmitter is not null</c>).
    /// </summary>
    [ConftFact]
    public void Flag4Kind57SecondaryDrawsUntexturedRibbonAndRetiresItsDebugCross()
    {
        var (scene, weapons) = FiringScene();
        weapons.Equip(new byte[] { 0x00, 0x13, 0x20 });
        var w13 = weapons.RecordOf(1)!;
        Assert.Equal(0x13, w13.Id);
        Assert.Equal(0x6E, w13.HalfA.SecondaryColumn);

        byte[] mission = File.ReadAllBytes(Mission());
        var rec = EnemySpawnTable.ResolveRecord(mission, 1, 0x6E)!;
        Assert.Equal(SpawnTableEntry.KindEmitter, rec.Kind);
        Assert.NotEqual(0, EmitterEffectParams.FromRecord(rec)!.Flags & 4);

        weapons.Slots.Timers[1] = 0;
        scene.AdvanceSoloFrame(5, 1, 0x00400000, AnalogPad.Digital); // Cross fires slot 1
        var spawn = Assert.Single(weapons.EffectSpawns, e => e.Column == 0x6E);
        Assert.Equal(SpawnTableEntry.KindEmitter, spawn.Kind);
        var emitter = Assert.IsType<WeaponRibbonEmitter>(spawn.RibbonEmitter);
        Assert.NotEqual(0, emitter.Flags & 4); // flag-4 record: untextured POLY_G4 draw
        Assert.Null(spawn.GlowActor);
        // gWeaponFireDispatch.c:287-297: the secondary is an owner spawn on the shot it just created.
        Assert.Same(Assert.Single(weapons.Shots), spawn.AnchorShot);

        // The shot flies and the gRunPolygonPass.c:198-305 distance rule (record limit word 39)
        // grows the particle chain past the seeded node.
        for (int i = 0; i < 4; i++)
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.True(emitter.Particles.Count >= 2, $"ribbon chain never grew: {emitter.Particles.Count}");

        int bestLines = 0, bestDiff = 0;
        var savedSpawns = weapons.EffectSpawns.ToArray();
        for (int yaw = 0; yaw < 360; yaw += 30)
        {
            var cam = new LevelCamera(yaw, 20.0, 0x600);
            scene.Render(cam);
            bestLines = Math.Max(bestLines, scene.WeaponEffectLines);
            byte[] withRibbon = (byte[])scene.Rgb.Clone();

            weapons.EffectSpawns.Clear();
            scene.Render(cam);
            bestDiff = Math.Max(bestDiff, ChangedPixels(withRibbon, scene.Rgb));
            weapons.EffectSpawns.AddRange(savedSpawns);
        }
        // Two POLY_G4 quads per drawn segment and no three-line cross: an even, positive count
        // (a surviving cross would add exactly 3 lines and make the total odd).
        Assert.True(bestLines > 0, "flag-4 untextured ribbon never projected on-screen");
        Assert.Equal(0, bestLines % 2);
        Assert.True(bestDiff > 0, "flag-4 untextured ribbon changed no rendered pixels");
    }

    /// <summary>
    /// CONFT weapons 0x14 and 0x24 produce kind-0x59 columns 0x78 and 0xB4 through the player
    /// fire tail. Message-0 colour state follows gInitGlowColorChannelSlopes.c:28-48: 0x78's
    /// duration is below 16, while 0xB4's 614 yields -740 and -1701 with signed division.
    /// </summary>
    [ConftTheory]
    [InlineData(0x14, 0x78, 255, 111, 0, 0, 0, 0)]
    [InlineData(0x24, 0xB4, 111, 255, 0, -740, -1701, 0)]
    public void Kind59SecondaryInitializesGlowChannels(byte weapon, byte column,
        byte red, byte green, byte blue, short redSlope, short greenSlope, short blueSlope)
    {
        var (scene, weapons) = FiringScene();
        weapons.Equip(new byte[] { 0x00, weapon, 0x20 });
        weapons.Slots.Timers[1] = 0;
        scene.AdvanceSoloFrame(5, 1, 0x00400000, AnalogPad.Digital);
        var spawn = Assert.Single(weapons.EffectSpawns, e => e.Column == column);
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 1, column)!;
        Assert.Equal(0x59, record.Kind);
        var property = typeof(WeaponEffectSpawn).GetProperty("GlowActor", BindingFlags.NonPublic | BindingFlags.Instance);
        var actor = Assert.IsType<Kind59GlowActor>(property?.GetValue(spawn));
        Assert.Equal(new[] { red, green, blue, (byte)0, (byte)0, (byte)0 }, actor.ColourValues);
        Assert.Equal(new[] { redSlope, greenSlope, blueSlope, (short)0, (short)0, (short)0 }, actor.ColourSlopes);
        Assert.Equal(weapon == 0x14
            ? new byte[] { red, green, blue, 0, 0, 0, 0, 0, 0, 0, 0, 0 }
            : new byte[] { 0, 0, 0, red, green, blue, 0, 0, 0, 0, 0, 0 }, actor.ColourRanges);
    }

    private static int ChangedPixels(byte[] a, byte[] b)
    {
        int count = 0;
        for (int i = 0; i < a.Length; i += 3)
            if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2]) count++;
        return count;
    }

    /// <summary>
    /// While Square is held the type-0x0A branch stores the firing side at the control +0x2FC word
    /// (gBeamPartUpdate.c:407-408) and the player draw path emits the gDrawBeamQuad segment
    /// (func_800596C4 via gDrawGlowDiscEffect.c:316); a non-firing frame clears the word
    /// (gUpdatePlayerEntity.c:209) and emits nothing.
    /// </summary>
    [ConftFact]
    public void LaserBeamSegmentEmitsOnFiringFramesOnly()
    {
        var (scene, weapons) = FiringScene();
        weapons.Random = () => 2u; // deterministic func_80019668 stand-in: color table index 2
        weapons.Slots.Timers[0] = 0;

        scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital); // firing frame
        var segment = weapons.EmitBeamSegment();
        Assert.NotNull(segment);
        Assert.Equal(weapons.MuzzleSide, segment!.Value.Side);
        Assert.Equal(weapons.LastMuzzle, segment.Value.From);
        Assert.Equal(BeamGeometry.BeamSparkColorTable[2], segment.Value.ColorWord);

        // to = from + ((w << 4) >> 8) per axis over the arm instance's +0x1C/+0x20/+0x24 words,
        // which are the third column of its rotation matrix (func_80010750 loads the coord block
        // column-major). Independent re-derivation from the drawn pose:
        int side = segment.Value.Side;
        var part = scene.Parts[2 + side];
        var (sin, cos) = MechMath.SinCos(scene.Walker!.Angle);
        var heading = new Gte.Mat(new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos }, 0, 0, 0);
        var arm = ScriptRender.Compose(part.Matrix, heading);
        var expectedTo = (
            unchecked(segment.Value.From.X + ((arm.W[6] << 4) >> 8)),
            unchecked(segment.Value.From.Y + ((arm.W[7] << 4) >> 8)),
            unchecked(segment.Value.From.Z + ((arm.W[8] << 4) >> 8)));
        Assert.Equal(expectedTo, segment.Value.To);

        // A non-firing frame clears the word: no segment.
        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.Null(weapons.EmitBeamSegment());

        // The draw path queues the gDrawBeamQuad packet (descriptor D_8009AF78, flags 3) on a
        // firing frame and nothing after release.
        scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital); // firing frame again
        uint[]? packet = null;
        int quads = 0;
        for (int yaw = 0; yaw < 360 && packet is null; yaw += 30)
        {
            scene.Render(new LevelCamera(yaw, 20.0, 0x600));
            quads = scene.PlayerBeamSegmentQuads;
            if (quads == 0) continue;
            packet = DrawQueue(scene).Cast<object>()
                .Select(item => (uint[]?)item.GetType().GetField("Packet")!.GetValue(item))
                .FirstOrDefault(p => p is { Length: 13 } && p[1] == 0x3E7F7F7Fu);
        }
        Assert.NotNull(packet);
        Assert.Equal(1, quads);
        // Descriptor D_8009AF78 (SLUS_007.39 file offset 0x8B778): c0 = c4 = 0x7F7F7F00 under the
        // 0x3E code byte, widths 0x40, tex 0x09 (CLUT 0x7F58, Tpage 0x00BE), flags 3.
        Assert.Equal(0x0Cu, packet![0] >> 24);                        // B3(p) = 0xC
        Assert.Equal(0x3E7F7F7Fu, packet[1]);                         // c4 under code 0x3E
        Assert.Equal(0x3E7F7F7Fu, packet[4]);                         // c0
        Assert.Equal(0x7F58u, packet[3] >> 16);                       // CLUT word of tex 0x09
        Assert.Equal(0x00BEu, packet[6] >> 16);                       // Tpage word of tex 0x09
        // The D_8009AF94 color word (index 2 = 0x34FE16F2) lands at descriptor +0x10 and its four
        // bytes are the packet's UV bytes b10..b13.
        Assert.Equal(0x16F2u, packet[3] & 0xFFFF);                    // b10 | b11 << 8
        Assert.Equal(0x34F2u, packet[6] & 0xFFFF);                    // b10 | b13 << 8
        Assert.Equal(0x16FEu, packet[9] & 0xFFFF);                    // b12 | b11 << 8
        Assert.Equal(0x34FEu, packet[12] & 0xFFFF);                   // b12 | b13 << 8

        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital); // released: word cleared
        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        scene.Render(new LevelCamera(0, 20.0, 0x600));
        Assert.Equal(0, scene.PlayerBeamSegmentQuads);
        Assert.Null(weapons.EmitBeamSegment());
    }

    /// <summary>
    /// The MG path keeps its kind-0x57 ribbon and additionally materializes the child column 0x4E
    /// light object of the gSpawnObjectFromTable.c:500 chain; the kind-0x59 constructor
    /// (func_8007043C) is ported on the shipped impact record column 0x53 (data coverage: no
    /// player fire path spawns that column yet, and its draw handler is unported).
    /// </summary>
    [ConftFact]
    public void MachineGunChainSpawnsTheChildLightObjectAndKind59ConstructorReadsColumn53()
    {
        var (scene, weapons) = FiringScene();
        var mg = weapons.RecordOf(1)!;
        Assert.Equal(0x10, mg.Id);
        Assert.Equal(0x03, mg.HalfA.Action);
        Assert.Equal(0x4F, mg.HalfA.SecondaryColumn);
        byte[] mission = File.ReadAllBytes(Mission());

        weapons.Slots.Timers[1] = 0;
        scene.AdvanceSoloFrame(5, 1, 0x00400000, AnalogPad.Digital); // Cross fires slot 1
        var spawn = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x4F);
        Assert.NotNull(spawn);
        Assert.Equal(0x57, spawn!.Kind);
        Assert.NotNull(spawn.RibbonEmitter); // the MG ribbon is unchanged

        // The child chain reaches column 0x4E (kind 0x5D): pool 5, size 80, rgb 0x60/0x60/0x60,
        // kind word 0x2E, so the request kind is 0x6E and the extent 80 << 1 << 4.
        var child = EnemySpawnTable.ResolveRecord(mission, 1, 0x4E)!;
        Assert.Equal(0x5D, child.Kind);
        Assert.Contains(weapons.LightObjectNodes, n =>
            n.X == spawn.X && n.Y == spawn.Y && n.Z == spawn.Z
            && n.Red == 0x60 && n.Green == 0x60 && n.Blue == 0x60
            && n.Kind == 0x6E && n.Radius == 160 << 4);
        // The emitter's own particle lights are a separate list and are untouched.
        Assert.NotEmpty(weapons.ParticleLights);

        // func_8007043C on the shipped MG impact record (row 1 column 0x53, kind 0x59).
        var impact = EnemySpawnTable.ResolveRecord(mission, 1, 0x53)!;
        Assert.Equal(0x59, impact.Kind);
        Assert.Equal(0x54, impact.ChildColumn);
        var actor = new Kind59GlowActor(impact);
        Assert.Equal(0, actor.Unk12);                                     // src +0x34
        Assert.Equal((614, 1638, 407), actor.Durations);                  // src +0x38/3A/3C
        Assert.Equal(new byte[] { 255, 111, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, actor.ColourRanges);
        Assert.Equal(0, actor.Unk8C);                                     // src +0x56
        Assert.Equal(8, actor.Unk8E);                                     // src +0x36
        Assert.Equal(4, actor.Unk8F);                                     // src +0x52
        Assert.Equal(0, actor.Unk90);                                     // src +0x54
        Assert.Equal(0, actor.Unk9A);                                     // src +0x50
    }

    /// <summary>
    /// PR #90 round 1 Finding 2: retail clears <c>+0x2FC</c> at the top of every
    /// <c>gUpdatePlayerEntity</c> (<c>gUpdatePlayerEntity.c:209</c>), before the death/respawn
    /// early return (<c>:228-237</c>). Firing the laser on the death frame must not leave a stale
    /// side set when the player respawns: on the respawn frame (where <c>LevelWeapons.Advance</c>
    /// is still skipped by the poll gate), <see cref="LevelWeapons.BeamControlPart"/> is <c>-1</c>,
    /// <see cref="LevelScene.Render"/> queues 0 beam segment quads, and the shared primary random
    /// stream (<c>func_80019668</c>) takes 0 extra draws.
    /// </summary>
    [ConftFact]
    public void LaserFiredOnDeathFrameDoesNotEmitSegmentOrDrawRandomOnSoloRespawn()
    {
        static (LevelScene Scene, LevelWeapons Weapons) RunToRespawnFrame()
        {
            var (scene, weapons) = FiringScene();
            var player = scene.PlayerUnit!;
            weapons.Slots.Timers[0] = 0;

            // Fire the laser on the death frame, latching BeamControlPart (+0x2FC) to the arm side,
            // then retire the player unit on that same frame (gApplyPlayerHitDamage + message 4
            // gRetirePlayerUnit).
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0x04000000, AnalogPad.Digital);
            Assert.True(weapons.BeamControlPart >= 0, "laser did not latch BeamControlPart on the death frame");
            player.ApplyHit(player.Health + 1, 0x8001);
            player.Retire();
            Assert.True(player.Dead, "player did not enter the dead state");

            // Step through the dead countdown until the exact respawn frame (wasDead && !Dead),
            // where the poll gate still skips LevelWeapons.Advance.
            int guard = 0;
            while (player.Dead && guard++ < 400)
                scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.False(player.Dead, "player did not respawn within 400 frames");
            return (scene, weapons);
        }

        var (rendered, weapons) = RunToRespawnFrame();
        var (unrendered, _) = RunToRespawnFrame();

        Assert.Equal(-1, weapons.BeamControlPart);
        Assert.Null(weapons.EmitBeamSegment());

        // Count draws taken from weapons.Random while still forwarding to the real primary stream.
        var realRandom = weapons.Random;
        int randomDrawsDuringRender = 0;
        weapons.Random = () => { randomDrawsDuringRender++; return realRandom(); };

        rendered.Render(new LevelCamera());
        Assert.Equal(0, rendered.PlayerBeamSegmentQuads);
        Assert.Equal(0, randomDrawsDuringRender);

        // Shared primary random generator did not advance during the respawn-frame render.
        Assert.Equal(unrendered.PrimaryRandom.Next(), rendered.PrimaryRandom.Next());
    }

    /// <summary>
    /// PR #90 round 1 Finding 2 (player 2 in split play): clearing <c>+0x2FC</c> at the top of
    /// player 2's <c>gUpdatePlayerEntity</c> (<c>LevelScene.StepSecondPlayer</c>) likewise prevents
    /// a laser fired on P2's death frame from emitting a stale segment or drawing from the shared
    /// primary random stream when P2 respawns.
    /// </summary>
    [ConftFact]
    public void LaserFiredOnDeathFrameDoesNotEmitSegmentOrDrawRandomOnSplitPlayer2Respawn()
    {
        static (LevelScene Scene, LevelWeapons P2Weapons) RunP2ToRespawnFrame()
        {
            var scene = new LevelScene(Mission());
            scene.EnableMechMovement();
            scene.EnableFiring(new PrecinctAssaultSession { Split = 1 });
            scene.EnableSecondPlayer();
            var p2 = scene.SecondPlayerUnit!;
            var p2Weapons = scene.SecondWeapons!;
            p2Weapons.Slots.Timers[0] = 0;

            // P2 fires its laser on the death frame, latching BeamControlPart (+0x2FC), then
            // retires on that same frame (gApplyPlayerHitDamage + message 4 gRetirePlayerUnit).
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0x04000000, AnalogPad.Digital);
            Assert.True(p2Weapons.BeamControlPart >= 0, "P2 laser did not latch BeamControlPart on the death frame");
            p2.ApplyHit(p2.Health + 1, 0x8001);
            p2.Retire();
            Assert.True(p2.Dead, "P2 did not enter the dead state");

            int guard = 0;
            while (p2.Dead && guard++ < 400)
                scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
            Assert.False(p2.Dead, "P2 did not respawn within 400 frames");
            return (scene, p2Weapons);
        }

        var (rendered, p2Weapons) = RunP2ToRespawnFrame();
        var (unrendered, _) = RunP2ToRespawnFrame();

        Assert.Equal(-1, p2Weapons.BeamControlPart);
        Assert.Null(p2Weapons.EmitBeamSegment());

        var realRandom = p2Weapons.Random;
        int randomDrawsDuringRender = 0;
        p2Weapons.Random = () => { randomDrawsDuringRender++; return realRandom(); };

        var cam = new LevelCamera();
        rendered.RenderSplit(cam, cam);
        Assert.Equal(0, rendered.PlayerBeamSegmentQuads);
        Assert.Equal(0, randomDrawsDuringRender);
        Assert.Equal(unrendered.PrimaryRandom.Next(), rendered.PrimaryRandom.Next());
    }

    private const BindingFlags SceneMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    private static IList DrawQueue(LevelScene scene) =>
        (IList)typeof(LevelScene).GetField("_drawQueue", SceneMembers)!.GetValue(scene)!;
}
