using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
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

    [ConftFact]
    public void ConftTurretMuzzleAllocatesAPatchOnlyWhenTheMeshBitIsSet()
    {
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 0, 0xDC)!;
        Assert.Equal(0x5C, record.Kind);
        Assert.Null(DomePatchMesh.FromEffectRecord(record));

        byte[] meshSource = (byte[])record.Payload.Clone();
        meshSource[0x52] |= 0x40;
        var flagged = record with { Payload = meshSource };
        Assert.Equal(0x0A, Assert.IsType<DomePatchMesh>(DomePatchMesh.FromEffectRecord(flagged)).Flags);
    }

    [ConftFact]
    public void FlatRingPacketsMatchTheOriginalRenderer()
    {
        string mission = Mission();
        var scene = new LevelScene(mission);
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(mission), 0, 0xDC)!;
        var matrix = Gte.Load(new Gte.Mat(new[] { 65536, 0, 0, 0, 0, 65536, 0, -65536, 0 },
            0, 0, 1024 << 4));
        var actual = new List<string>();
        var ring = new DomeMuzzleEffect(record, null, 0, 0, 0);
        Draw("ring-retail-start", 0);
        Draw("ring-retail-tick", 5);

        // The shipped record takes the solid branch. The other cases isolate atlas
        // stepping/wrapping and the two-band branch using the same retail dimensions.
        byte[] atlas = (byte[])record.Payload.Clone();
        atlas[0x52] |= 0x11;
        BinaryPrimitives.WriteInt16LittleEndian(atlas.AsSpan(0x38), short.MaxValue);
        ring = new DomeMuzzleEffect(record with { Payload = atlas }, null, 0, 0, 0);
        Draw("ring-atlas-start", 0);
        Draw("ring-atlas-step", 41);
        Draw("ring-atlas-wrap", 60);
        // Fresh node like the harness's re-init: from the armed 20, dt 40 lands exactly on
        // the timer reload (BeamGeometry.cs:428) and dt 39 then advances one frame; a 19
        // reload would advance two frames on the second step.
        ring = new DomeMuzzleEffect(record with { Payload = atlas }, null, 0, 0, 0);
        Draw("ring-atlas-reload-a", 40);
        Draw("ring-atlas-reload-b", 39);

        var expected = MuzzleVectors("ring-").ToArray();
        Assert.Equal(expected.Length, actual.Count);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], actual[i]);

        void Draw(string name, int dt)
        {
            if (dt != 0) Assert.True(ring.Advance(dt, 0, NoGroundMarker));
            var queue = DrawQueue(scene);
            queue.Clear();
            InvokeScene(scene, "QueueFlatRing", ring, matrix, 0);
            foreach (var (depth, packet) in QueuedPackets(queue))
                actual.Add($"{name} {depth & 0xFFFFFF:x6} " +
                    string.Join(" ", packet.Skip(1).Select(word => $"{word:x8}")));
        }
    }

    [ConftFact]
    public void MachineGunRibbonPacketsMatchTheOriginalRenderer()
    {
        string mission = Mission();
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(mission), 1, 0x4F)!;
        var view = new Gte.Mat(new[] { 0, 0, 65536, 0, 65536, 0, 65536, 0, 0 }, 0, 0, 0);
        var actual = new List<string>();
        Draw("ribbon-retail", 12, false, false);
        Draw("ribbon-atlas-before", 74, true, false);
        Draw("ribbon-atlas-step", 75, true, false);
        Draw("ribbon-atlas-wrap", 75, true, false, wrap: true);
        Draw("ribbon-clamp-equal", 52, false, true);
        // Texture frames 3 and 4 of the animated atlas (D_8009B234 entries 3 and 4) drawn
        // as the particle chain steps through them with the 75-tick reload; the harness
        // keeps one emitter running across frame3 and frame4.
        Draw("ribbon-atlas-frame3", 1, true, false, wrap: true, pre: new[] { 75, 75 });
        Draw("ribbon-atlas-frame4", 1, true, false, wrap: true, pre: new[] { 75, 75, 1, 75 });
        // Minimum ribbon width (LevelScene.cs:3155): a size-4 vertex at depth 1024 gives
        // (4 << 9) / 1024 = 2, which the clamp lifts to 3.
        Draw("ribbon-min-width", 12, false, false, tiny: true);

        var expected = MuzzleVectors("ribbon-").ToArray();
        Assert.Equal(expected.Length, actual.Count);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], actual[i]);

        void Draw(string name, int dt, bool animated, bool exactClamp, bool wrap = false,
            int[]? pre = null, bool tiny = false)
        {
            byte[] data = (byte[])record.Payload.Clone();
            // The shipped MG is fixed-texture and only fades downward. Keep its movement
            // and dimensions, changing only the fields needed to hit the other branches.
            if (animated) data[0x41] = 0xFF;
            if (exactClamp)
            {
                data[0x3B] = data[0x38];
                data[0x3C] = (byte)(data[0x39] + 32);
            }
            if (tiny) BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x34), 4);

            if (wrap)
            {
                BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0x48), short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0x4E), 128);
                BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0x42), 8192);
            }
            var parameters = Assert.IsType<EmitterEffectParams>(
                EmitterEffectParams.FromRecord(record with { Payload = data }));
            var (mx, my, mz) = scene.MechWorld;
            var anchor = (mx + (1024 << 4), my, mz + 4096);
            var emitter = new WeaponRibbonEmitter(parameters, anchor, Gte.Mat.Identity(0, 0, 0),
                () => throw new InvalidOperationException("The MG record has no jitter."));
            var steps = pre ?? (wrap ? new[] { 75, 75, 75 } : Array.Empty<int>());
            foreach (int step in steps) Assert.True(emitter.Advance(step, anchor, false, null));
            Assert.True(emitter.Advance(dt, anchor, false, null));
            var particle = Assert.Single(emitter.Particles);
            actual.Add($"{name} state {particle.Size} {particle.Stage} {particle.TextureFrame} " +
                $"{particle.TextureTimer} {particle.R} {particle.G} {particle.B}");

            scene.Weapons!.EffectSpawns.Clear();
            scene.Weapons.EffectSpawns.Add(new WeaponEffectSpawn(0x4F, 0x57, 1, 0, 96,
                anchor.Item1, anchor.Item2, anchor.Item3, null, 0, false) { RibbonEmitter = emitter });
            var queue = DrawQueue(scene);
            queue.Clear();
            InvokeScene(scene, "QueueWeaponRibbonEmitters", view, 0);
            var (depth, packet) = Assert.Single(QueuedPackets(queue));
            actual.Add($"{name} packet {depth & 0xFFFFFF:x6} " +
                string.Join(" ", packet.Skip(1).Select(word => $"{word:x8}")));
        }
    }

    private static IEnumerable<string> MuzzleVectors(string prefix) =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden", "muzzle-draw.vectors"))
            .Where(line => line.StartsWith(prefix, StringComparison.Ordinal));

    private const BindingFlags SceneMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>
    /// A func_8006D520 stand-in for the effect-geometry cases: those compare the node's own state and
    /// packets, not the contact field the marker applies.
    /// </summary>
    private static void NoGroundMarker(DomeMuzzleEffect effect) { }

    private static IList DrawQueue(LevelScene scene) =>
        (IList)typeof(LevelScene).GetField("_drawQueue", SceneMembers)!.GetValue(scene)!;

    private static void InvokeScene(LevelScene scene, string name, params object[] args) =>
        typeof(LevelScene).GetMethod(name, SceneMembers)!.Invoke(scene, args);

    private static IEnumerable<(int Depth, uint[] Packet)> QueuedPackets(IList queue)
    {
        foreach (object item in queue)
        {
            var type = item.GetType();
            yield return ((int)type.GetField("Key")!.GetValue(item)!,
                (uint[])type.GetField("Packet")!.GetValue(item)!);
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
            Assert.True(effect.Advance(dt, 0, NoGroundMarker));
            int RgbAt(int offset) =>
                Math.Max(0, fadeSource[offset] - frames * amount)
                | (Math.Max(0, fadeSource[offset + 1] - frames * amount) << 8)
                | (Math.Max(0, fadeSource[offset + 2] - frames * amount) << 16);
            Assert.Equal((uint)RgbAt(0x42), effect.InnerColour);
            Assert.Equal((uint)RgbAt(0x45), effect.OuterColour);
        }
        Assert.Equal(0u, effect.InnerColour | effect.OuterColour);
        Assert.False(effect.Advance(dt, 0, NoGroundMarker));
    }

    /// <summary>
    /// Weapon-pass item 6: the three func_8006D520 calls of gTickEffectNodes and their <c>+0x2E</c> gate,
    /// pinned on the shipped row-1 cell-event record. :116 calls the marker on the tick the colour
    /// drain retires the node, :144 every fourth frame of D_8009FA50 and :146 once more when the
    /// width reaches the record's limit after moving (<c>+0x9A != +0x12</c>).
    /// </summary>
    [ConftFact]
    public void TheEffectNodeGatesAndCallsTheGroundMarkerOnEachOfItsThreeSites()
    {
        var shipped = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 1, 0xAA)!;
        int hits = 0;
        void Marker(DomeMuzzleEffect effect) => hits++;
        short S16(SpawnTableRecord source, int offset) =>
            BinaryPrimitives.ReadInt16LittleEndian(source.Payload.AsSpan(offset));
        int dt = RetailClock.TicksPerFrame;

        // :144 - the fourth frame of D_8009FA50 only, and not at all while +0x2E is 0.
        var cadence = new DomeMuzzleEffect(shipped, null, 0, 0, 0) { Strength = 0x12C };
        foreach (int counter in new[] { 0, 1, 2 })
            Assert.True(cadence.Advance(dt, counter, Marker));
        Assert.Equal(0, hits);
        Assert.True(cadence.Advance(dt, 3, Marker));
        Assert.Equal(1, hits);
        cadence.Strength = 0;
        Assert.True(cadence.Advance(dt, 3, Marker));
        Assert.Equal(1, hits);

        // :115-118 - the drain of all six colour bytes retires the node and applies the field once.
        byte[] quick = (byte[])shipped.Payload.Clone();
        BinaryPrimitives.WriteInt16LittleEndian(quick.AsSpan(0x48), 0x10);
        BinaryPrimitives.WriteInt16LittleEndian(quick.AsSpan(0x38), short.MaxValue);
        var fast = shipped with { Payload = quick };
        var drained = new DomeMuzzleEffect(fast, null, 0, 0, 0) { Strength = 0x12C };
        hits = 0;
        Assert.False(drained.Advance(0x100, 0, Marker));
        Assert.Equal(1, hits);
        var spent = new DomeMuzzleEffect(fast, null, 0, 0, 0) { Strength = 0 };
        hits = 0;
        Assert.False(spent.Advance(0x100, 0, Marker));
        Assert.Equal(0, hits);

        // :145-148 - the width reaches the limit on its first growth step, which differs from the
        // width +0x9A still holds, so the retiring tick calls the marker a second time.
        int width = S16(shipped, 0x4C);
        byte[] capped = (byte[])shipped.Payload.Clone();
        BinaryPrimitives.WriteInt16LittleEndian(capped.AsSpan(0x38), (short)(width + ((S16(shipped, 0x34) * dt) >> 8)));
        var grown = new DomeMuzzleEffect(shipped with { Payload = capped }, null, 0, 0, 0) { Strength = 0x12C };
        hits = 0;
        Assert.False(grown.Advance(dt, 0, Marker));
        Assert.Equal(1, hits);
        Assert.Equal(grown.Size, grown.PreviousWidth);
    }

    private static void AdvanceOneSoloFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    private static LevelScene SpawnTurretScene(out SpawnedCsacUnit unit)
    {
        var scene = new LevelScene(Mission()) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        // Only the turret under test spawns (todo 183): an ambient turret's fire would be the
        // muzzle effect read back.
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == 26;
        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        AdvanceOneSoloFrame(scene);
        unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
        // The walker stands 0x2000 beside the turret, not on it (todo 183): the player pair runs the
        // retail part test (gTestEntityPairCollision.c:91-95, gTestPartPairHit 80061CAC.c:126-162)
        // and the bolt model's box extends 4480 units (extent 280 << 4) behind its position along the
        // flight, so a walker on the turret's base takes the first bolt on its spawn frame and the
        // flight these tests follow never exists. 0x2000 kept the camera anchor on the turret only
        // while the phantom spawn wall push (negative-heading start: zero func_800518A8 corner history) carried
        // the walker about 0x600 back towards the turret onto the ledge beside it (X = unit - 0x1A07
        // when the shot fires). At rest the walker dropped 0x2000 beside it falls about 10700 units
        // to the ground and the ring leaves the anchored view, so it now stands 0x1C00 beside the
        // turret, on that ledge (0x1800..0x1C00 all keep the ring in view; 0x2000 does not).
        scene.Walker!.X = unit.X - 0x1C00;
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
