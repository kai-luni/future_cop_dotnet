using System.Globalization;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Board todos 103 (enemy dome/patch muzzle mesh) and 109 (player machine-gun muzzle) against
/// <c>golden/dome-patch-mesh.vectors</>, emitted from the unchanged decomp units of the PS1
/// reference, plus rendered-frame proof from the live CONFT scene with retail assets.
///
/// Todo 103 retail chain: the fire tail of gFireEntityWeapon (8005F6E8.c:431-441) calls
/// gSpawnTypeAtOwner(owner, s2-&gt;unk1B = 0xDC, arg2, row 0, 0); gSpawnObjectFromTable
/// (gSpawnObjectFromTable.c:321-323, kind 0x5C) dispatches to gSpawnDomeMeshEffect
/// (func_8006EB80), whose handler gHandleDomeMeshEffect (func_8006E814, message 0) builds the
/// patch with gBuildDomePatchMesh(0x100, flags) - vertices gGenDomePatchVertices.c
/// (func_8006C4C4 over gSinCos func_8001846C), faces gBuildDomeFaceIndices.c (func_8006C768) -
/// and whose draw pass gDrawAttachedModelList (func_8006E988) renders through gDrawShadedModel
/// (func_8006CB58). The lifetime tick is the record payload +0x48 seeded into the object's
/// countdown +0x86 (gSpawnDomeMeshEffect.c:137), freed by message 6 (gHandleDomeMeshEffect.c:87).
///
/// Todo 109 retail chain: the player machine gun is boot slot 1, registry id 0x10 (tACT 0x44,
/// action 0x03, model 44), fired through gWeaponFireDispatch (func_8006ACB0); its fire-record
/// effect column is def + 0x1B = 0x4F, spawned by the tail gSpawnTypeAtOwner(result, def[0x1B],
/// 0, 1, 0) (gWeaponFireDispatch.c:287-297) at row 1, where CONFT installs a kind-0x57 record:
/// gCreateEmitterObject (func_800762B0, gSpawnObjectFromTable.c:331-333) builds the particle pool,
/// gRunPolygonPass (func_80075A84) steps it, and gDrawRibbonList (func_80074104) draws the strip.
/// </summary>
public sealed class MuzzleEffectGeometryTests
{
    private static string Mission() => LevelSceneRetirementTests.FindMission()
        ?? throw new InvalidOperationException("Retail disc not found.");

    private static string VectorPath() =>
        Path.Combine(AppContext.BaseDirectory, "golden", "dome-patch-mesh.vectors");

    private sealed record GoldenVectors(
        int[] Header, List<int[]> Vertices, List<int[]> Faces, int Lifetime);

    /// <summary>Parses the HEADER/V/F/LIFETIME records of golden/dome-patch-mesh.vectors.</summary>
    private static GoldenVectors LoadVectors()
    {
        int[]? header = null;
        var vertices = new List<int[]>();
        var faces = new List<int[]>();
        int lifetime = 0;
        foreach (var raw in File.ReadAllLines(VectorPath()))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int[] nums = parts.Skip(1).Select(t =>
                t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? int.Parse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    : int.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            switch (parts[0])
            {
                case "HEADER": header = nums; break;
                case "V": vertices.Add(nums); break;
                case "F": faces.Add(nums); break;
                case "LIFETIME": lifetime = nums[0]; break;
            }
        }
        Assert.NotNull(header);
        return new GoldenVectors(header!, vertices, faces, lifetime);
    }

    private static int CountColour(byte[] rgb, byte r, byte g, byte b)
    {
        int count = 0;
        for (int i = 0; i + 2 < rgb.Length; i += 3)
            if (rgb[i] == r && rgb[i + 1] == g && rgb[i + 2] == b) count++;
        return count;
    }

    /// <summary>
    /// Todo 103: the shipped CONFT turret muzzle record (D_800A7040 row 0, column 0xDC, kind 0x5C)
    /// drives the ported gBuildDomePatchMesh; the generated patch geometry - step/count/rows/
    /// stride/cols/width/height/vertex_count/face_count/flags/mesh_width header, every vertex and
    /// every 5-byte face - must equal the retail vectors exactly. Removing the mesh build (or any
    /// of its units) fails this test.
    /// </summary>
    [ConftFact]
    public void ConftTurretMuzzleRecordBuildsTheRetailDomePatchMesh()
    {
        var bytes = File.ReadAllBytes(Mission());
        var record = EnemySpawnTable.ResolveRecord(bytes, 0, 0xDC);
        Assert.NotNull(record);
        Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, record!.Kind);

        var golden = LoadVectors();
        var mesh = DomePatchMesh.Build(0x100, DomePatchMesh.MeshFlags(record));

        // HEADER <step> <count> <rows> <stride> <cols> <width> <height> <vertex_count>
        //        <face_count> <flags> <mesh_width>
        var h = golden.Header;
        Assert.Equal(h[0], mesh.Step);
        Assert.Equal(h[1], mesh.Count);
        Assert.Equal(h[2], mesh.Rows);
        Assert.Equal(h[3], mesh.Stride);
        Assert.Equal(h[4], mesh.Cols);
        Assert.Equal(h[5], mesh.Width);
        Assert.Equal(h[6], mesh.Height);
        Assert.Equal(h[7], mesh.VertexCount);
        Assert.Equal(h[8], mesh.FaceCount);
        Assert.Equal(h[9], mesh.Flags);
        Assert.Equal(h[10], mesh.MeshWidth);

        Assert.Equal(golden.Vertices.Count, mesh.Vertices.Count);
        for (int i = 0; i < golden.Vertices.Count; i++)
        {
            var v = golden.Vertices[i];   // V <index> <x> <y> <z> <pad>
            Assert.Equal(i, v[0]);
            Assert.Equal((v[1], v[2], v[3]),
                (mesh.Vertices[i].X, mesh.Vertices[i].Y, mesh.Vertices[i].Z));
        }

        Assert.Equal(golden.Faces.Count, mesh.Faces.Count);
        for (int i = 0; i < golden.Faces.Count; i++)
        {
            var f = golden.Faces[i];       // F <index> <count> <i0> <i1> <i2> <i3>
            Assert.Equal(i, f[0]);
            var face = mesh.Faces[i];
            Assert.Equal((f[1], f[2], f[3], f[4], f[5]),
                ((int)face.Count, face.I0, face.I1, face.I2, face.I3));
        }
    }

    /// <summary>
    /// Todo 103: the effect disappears at the record's tick (payload +0x48 = 0x4CC, seeded into
    /// the object countdown +0x86 by gSpawnDomeMeshEffect.c:137 and freed by message 6 of
    /// gHandleDomeMeshEffect.c:87). Advancing one tick past it must expire the draw decision.
    /// </summary>
    [ConftFact]
    public void ConftTurretMuzzleEffectExpiresOneTickPastTheRecordTick()
    {
        var bytes = File.ReadAllBytes(Mission());
        var record = EnemySpawnTable.ResolveRecord(bytes, 0, 0xDC);
        Assert.NotNull(record);
        int tick = DomePatchMesh.RecordLifetimeTicks(record!);
        Assert.Equal(LoadVectors().Lifetime, tick);
        Assert.Equal(0x4CC, tick);
        Assert.False(DomePatchMesh.IsExpired(record!, tick - 1));
        Assert.True(DomePatchMesh.IsExpired(record!, tick));
    }

    private static void AdvanceOneSoloFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    private static LevelScene SpawnTurretScene(out SpawnedCsacUnit unit)
    {
        var scene = new LevelScene(Mission()) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        AdvanceOneSoloFrame(scene);
        unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
        scene.Walker!.X = unit.X;
        scene.Walker.Y = unit.Y;
        scene.Walker.Z = unit.Z;
        scene.AttachWalker(scene.Walker);
        return scene;
    }

    private static int RunUntilShot(LevelScene scene, SpawnedCsacUnit unit)
    {
        var drone = scene.SkyCaptain!.Drone!;
        var fire = scene.EnemyFire!;
        for (int tick = 0; tick < 600; tick++)
        {
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + 28000;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = unit.Y + 3000;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + 19000;
            AdvanceOneSoloFrame(scene);
            if (fire.ShotCount > 0) return tick;
        }
        return -1;
    }

    /// <summary>
    /// Todo 103 rendered-frame proof: in a live CONFT scene with the turret's muzzle effect spawned,
    /// the muzzle is drawn as the retail dome patch - all 8 mesh faces of gBuildDomePatchMesh
    /// projected at the barrel end, leaving a filled blob of the record's colour (payload
    /// +0x42..+0x44 = 0x60,0x40,0x10) in the raster, not the 3-line flat cross. The blob disappears
    /// again once the scene-side age passes the record's tick (0x4CC).
    /// </summary>
    [ConftFact]
    public void ConftTurretMuzzleRendersTheDomePatchPixelsInTheLiveScene()
    {
        var scene = SpawnTurretScene(out var unit);
        var fire = scene.EnemyFire!;
        Assert.True(RunUntilShot(scene, unit) >= 0, "the linked turret never fired");
        var effect = Assert.Single(fire.MuzzleEffects.Where(e => e.Column == 0xDC));
        Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, effect.EffectKind);

        // Render from many yaws; keep the frame with the most muzzle primitives.
        int bestPrims = 0;
        byte[] bestFrame = Array.Empty<byte>();
        for (int yaw = 0; yaw < 360; yaw += 15)
        {
            scene.Render(new LevelCamera(yaw, 20.0, 0x900));
            if (scene.EnemyMuzzleEffectLines > bestPrims)
            {
                bestPrims = scene.EnemyMuzzleEffectLines;
                bestFrame = (byte[])scene.Rgb.Clone();
            }
        }
        // The full patch: 2 pole triangles + 6 quads = 8 faces (the flat cross would be 3 lines).
        Assert.Equal(8, bestPrims);
        int domePixels = CountColour(bestFrame, 0x60, 0x40, 0x10);
        Assert.True(domePixels > 40,
            $"the dome patch covered only {domePixels} pixels of the record colour in the frame");

        // Age the scene-side effect past the record's tick: the dome object counts down once per
        // 60 Hz frame (gHandleDomeMeshEffect message 6) and one Render is one such frame of
        // TicksPerFrame retail ticks. Park every target far outside weapon range and retire the
        // turret first, so the fire tail (8005F6E8.c:431-441) spawns no further effects while the
        // countdown runs - the tracked dome must be gone from the raster after
        // tick / TicksPerFrame frames.
        int tick = DomePatchMesh.RecordLifetimeTicks(
            EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 0, 0xDC)!);
        unit.Flags |= LiveEntity.RetiredFlag;   // stop the turret from spawning further effects
        var walker = scene.Walker!;
        walker.X += 0x400000; walker.Z += 0x400000;
        var drone = scene.SkyCaptain!.Drone!;
        drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + 0x400000;
        drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + 0x400000;
        int guard = 0;
        int maxFrames = tick / RetailClock.TicksPerFrame + 40;
        while (guard++ < maxFrames)
        {
            AdvanceOneSoloFrame(scene);
            scene.Render(new LevelCamera(0, 20.0, 0x900));
            if (scene.EnemyMuzzleEffectLines == 0) break;
        }
        scene.Render(new LevelCamera(0, 20.0, 0x900));
        Assert.Equal(0, scene.EnemyMuzzleEffectLines);
        int remaining = CountColour(scene.Rgb, 0x60, 0x40, 0x10);
        Assert.True(remaining < domePixels,
            $"the dome blob did not disappear: {remaining} of {domePixels} record-colour pixels remain");
    }

    [ConftFact]
    public void PlayerMachineGunMuzzleRecordUsesThreeContiguousRetailColours()
    {
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 1, 0x4F);
        Assert.NotNull(record);
        Assert.Equal(0x57, record.Kind);
        var emitter = Assert.IsType<EmitterEffectParams>(EmitterEffectParams.FromRecord(record));
        byte[] source = record.Payload;
        Assert.Equal(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(0x34)),
            emitter.Size);
        for (int i = 0; i < 3; i++)
        {
            int offset = 0x38 + 3 * i; // gCreateEmitterObject.c:161-169
            Assert.Equal((source[offset], source[offset + 1], source[offset + 2]), emitter.Frames[i]);
        }
    }

    [ConftFact]
    public void PlayerMachineGunMuzzleRasterDependsOnTheRetailRibbonTexture()
    {
        var scene = new LevelScene(Mission());
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var half = weapons.RecordOf(1)!;
        Assert.Equal(0x10, half.Id);
        Assert.Equal(0x03, half.HalfA.Action);
        Assert.Equal(0x4F, half.HalfA.SecondaryColumn);
        weapons.Slots.Timers[1] = 0;
        scene.AdvanceSoloFrame(5, 1, 0x00400000, AnalogPad.Digital); // Cross
        Assert.Contains(weapons.EffectSpawns, e => e.Column == 0x4F && e.Kind == 0x57);
        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);

        // gDrawRibbonList.c:319-332 reads this entry from the executable's D_8009B234.
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 1, 0x4F)!;
        var exe = File.ReadAllBytes(Path.Combine(LevelTerrainTests.FindDisc()!, "SLUS_007.39"));
        int entry = 0x8BA34 + record.Payload[0x41] * 20;
        int ReadWord(int offset) =>
            System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(entry + offset));
        int page = ReadWord(0), u = ReadWord(4), v = ReadWord(8), width = ReadWord(12), height = ReadWord(16);
        ushort tpage = (ushort)((((page >> 1) * 128 + 384) >> 6) | ((page & 1) << 4) | 0xA0);
        ushort clut = (ushort)((((page & 3) + ((page << 5) | 0xFC)) << 6)
            | (((page << 6 & 0x100) + 384) >> 4));
        var (pageX, pageY, depth) = Vram.DecodeTpage(tpage);
        Assert.Equal(1, depth);
        Assert.Contains(Enumerable.Range(v, height), y => Enumerable.Range(u, width)
            .Any(x => scene.Vram.SampleRaw(tpage, clut, x, y) != 0));

        var before = scene.Vram.Copy();
        var effects = weapons.EffectSpawns.ToArray();
        bool foundTexturedRibbon = false;
        for (int yaw = 0; yaw < 360; yaw += 30)
        {
            var camera = new LevelCamera(yaw, 20.0, 0x600);
            scene.Render(camera);
            byte[] visible = (byte[])scene.Rgb.Clone();

            weapons.EffectSpawns.Clear();
            scene.Render(camera);
            int visiblePixels = ChangedPixels(visible, scene.Rgb);
            weapons.EffectSpawns.AddRange(effects);
            if (visiblePixels == 0) continue;

            // Clear exactly the CLUT used by the ribbon; compare with/without the effect at
            // the same pose so any other user of that palette cancels out.
            var (clutX, clutY) = Vram.DecodeClut(clut);
            scene.Vram.LoadRect(clutX, clutY, 256, 1, new byte[512]);
            scene.Render(camera);
            byte[] noTexture = (byte[])scene.Rgb.Clone();
            weapons.EffectSpawns.Clear();
            scene.Render(camera);
            int untexturedPixels = ChangedPixels(noTexture, scene.Rgb);
            weapons.EffectSpawns.AddRange(effects);
            before.CopyTo(scene.Vram);

            Assert.Equal(0, untexturedPixels);
            Assert.InRange(visiblePixels, 1, 2000);
            foundTexturedRibbon = true;
            break;
        }
        Assert.True(foundTexturedRibbon, "Firing Cross in CONFT produced no visible ribbon pixels.");
    }

    private static int ChangedPixels(byte[] a, byte[] b)
    {
        int count = 0;
        for (int p = 0; p < a.Length; p += 3)
            if (!a.AsSpan(p, 3).SequenceEqual(b.AsSpan(p, 3))) count++;
        return count;
    }
}
