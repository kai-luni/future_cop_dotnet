using System.Globalization;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>Retail CONFT muzzle records and live rendered frames for todos 103 and 109.</summary>
public sealed class MuzzleEffectGeometryTests
{
    private static string Mission() => LevelSceneRetirementTests.FindMission()
        ?? throw new InvalidOperationException("Retail disc not found.");

    private static string VectorPath() =>
        Path.Combine(AppContext.BaseDirectory, "golden", "dome-patch-mesh.vectors");

    private sealed record GoldenVectors(
        int[] Header, List<int[]> Vertices, List<int[]> Faces);

    /// <summary>Parses the HEADER/V/F records of golden/dome-patch-mesh.vectors.</summary>
    private static GoldenVectors LoadVectors()
    {
        int[]? header = null;
        var vertices = new List<int[]>();
        var faces = new List<int[]>();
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
            }
        }
        Assert.NotNull(header);
        return new GoldenVectors(header!, vertices, faces);
    }

    [ConftFact]
    public void ConftTurretMuzzleAllocatesAPatchOnlyWhenTheMeshBitIsSet()
    {
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 0, 0xDC)!;
        Assert.Equal(0x5C, record.Kind);
        Assert.Null(DomePatchMesh.FromEffectRecord(record));

        // The original builder vector applies to the flagged branch only; CONFT takes the ring.
        byte[] meshSource = (byte[])record.Payload.Clone();
        meshSource[0x52] |= 0x40;
        var flagged = record with { Payload = meshSource };
        Assert.Equal(0x0A, Assert.IsType<DomePatchMesh>(DomePatchMesh.FromEffectRecord(flagged)).Flags);
        meshSource[0x32] &= unchecked((byte)~0x04); // Match the builder-only fixture flags.
        var mesh = Assert.IsType<DomePatchMesh>(DomePatchMesh.FromEffectRecord(flagged));
        var golden = LoadVectors();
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

    [ConftFact]
    public void DomeMuzzleFadesBothColoursAndRetiresOnlyAfterTheLastChannelUnderflows()
    {
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 0, 0xDC)!;
        byte[] fadeSource = (byte[])record.Payload.Clone();
        // Keep the shipped fade and colours, but raise the size cap to isolate fading.
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(fadeSource.AsSpan(0x38), short.MaxValue);
        fadeSource[0x47] = fadeSource[0x42]; // Both triplets contain the peak.
        var effect = new DomeMuzzleEffect(record with { Payload = fadeSource }, null, 0, 0, 0);
        int durationSource = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(fadeSource.AsSpan(0x48));
        int rate = (int)(((0x80000000u / (uint)(durationSource * 2400) >> 4) * fadeSource[0x42]) >> 4);
        const int dt = 8;
        int amount = (rate * dt) >> 8;
        Assert.True(amount > 0);
        for (int frames = 1; frames <= fadeSource[0x42] / amount; frames++)
        {
            Assert.True(effect.Advance(dt));
            int RgbAt(int offset) =>
                Math.Max(0, fadeSource[offset] - frames * amount)
                | (Math.Max(0, fadeSource[offset + 1] - frames * amount) << 8)
                | (Math.Max(0, fadeSource[offset + 2] - frames * amount) << 16);
            Assert.Equal((uint)RgbAt(0x42), effect.InnerColour);
            Assert.Equal((uint)RgbAt(0x45), effect.OuterColour);
        }
        Assert.Equal(0u, effect.InnerColour | effect.OuterColour);
        Assert.False(effect.Advance(dt));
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

    [ConftFact]
    public void ConftTurretMuzzleRendersAnAdditiveRingThenRetiresOnSimulationTicks()
    {
        var scene = SpawnTurretScene(out var unit);
        Assert.True(RunUntilShot(scene, unit) >= 0, "the linked turret never fired");
        var effect = Assert.Single(scene.EnemyFire!.MuzzleEffects.Where(e => e.Column == 0xDC));
        Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, effect.EffectKind);
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 0, 0xDC)!;
        Assert.Equal(0x0004, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(record.Payload.AsSpan(0x52)));

        // gFinishLevelLoad.c:91-103 installs the 2x2 gray additive page used by gDrawFlatRing.
        var liveVram = scene.Vram.Copy();
        int maxPixels = 0;
        var bestCamera = new LevelCamera();
        for (int yaw = 0; yaw < 360; yaw += 30)
        {
            var camera = new LevelCamera(yaw, 35.0, 0x900);
            int pixels = GreyPagePixels(camera);
            if (pixels <= maxPixels) continue;
            maxPixels = pixels;
            bestCamera = camera;
        }
        Assert.True(maxPixels > 4, "The turret fire frame did not use the flat ring's additive texture.");
        scene.Render(bestCamera);
        byte[] first = (byte[])scene.Rgb.Clone();
        scene.Render(bestCamera);
        Assert.Equal(first, scene.Rgb); // Drawing the same frame cannot age it.

        unit.Flags |= LiveEntity.RetiredFlag;
        int ReadWord(int offset) =>
            System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(record.Payload.AsSpan(offset));
        int size = ReadWord(0x4C), limit = ReadWord(0x38);
        int growth = (ReadWord(0x34) * RetailClock.LocomotionTicks) >> 8;
        while (size + growth < limit)
        {
            AdvanceOneSoloFrame(scene);
            size += growth;
        }
        Assert.True(GreyPagePixels(bestCamera) > 4, "The ring retired before reaching its size limit.");
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0, GreyPagePixels(bestCamera));

        int GreyPagePixels(LevelCamera camera)
        {
            scene.Render(camera);
            byte[] visible = (byte[])scene.Rgb.Clone();
            scene.Vram.LoadRect(0x380, 0x100, 2, 2, new byte[8]);
            scene.Render(camera);
            int count = ChangedPixels(visible, scene.Rgb);
            liveVram.CopyTo(scene.Vram);
            return count;
        }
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
