using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 97, family 0x0F: the cell-event word, i.e. the definition halfword at +0x2E that
/// gWriteCellEventValue (func_8005C048) stores for a kind-0x5C cell. The previous audit concluded the
/// word reaches nothing; the original reads it from four places, and the first one is inside the
/// spawn the weapon triggers - gSpawnObjectFromTable.c:411-417, which turns it into a
/// gApplyRadialContactDamage (func_800410BC) blast with the record's +0x30 as the radius, or into
/// message 9 when that radius is not positive.
/// </summary>
public sealed class CellEventConsumptionTests
{
    private static string Disc() => Path.GetDirectoryName(Path.GetDirectoryName(
        LevelSceneRetirementTests.FindMission()!))!;

    private static SpawnTableFactory Factory(out byte[] bytes)
    {
        bytes = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        return SpawnTableFactory.FromMission(bytes);
    }

    private static List<SpawnedTableObject> Spawn(SpawnTableFactory factory, byte column, int row,
        (int X, int Y, int Z) position)
    {
        var created = new List<SpawnedTableObject>();
        // gWriteCellEventValue spawns with the firing object as the owner (:58), which the cell's
        // deferral flag routes through the owner path.
        factory.SpawnTypeAtOwner(column, row, position, new[] { (position.X, position.Z) }, created, position);
        return created;
    }

    /// <summary>
    /// The shipped record that carries both words drives func_800410BC at the spawn point: row 0
    /// column 0x47 (kind 0x57) holds +0x2E = 1000 and +0x30 = 119. A candidate inside that radius
    /// takes the message-9 hit of the falloff, one outside does not. A record with a strength but a
    /// zero radius (row 1 column 0xAA, kind 0x5C, 300 / 0) takes the message-9 branch of :415 and
    /// blasts nothing.
    /// </summary>
    [RetailFact]
    public void ShippedCellEventRecordsBlastAtTheSpawnPoint()
    {
        var factory = Factory(out _);
        var record = factory.GetCell(0, 0x47)!;
        Assert.Equal(SpawnTableEntry.KindEmitter, record.Type);
        Assert.Equal(1000, record.Unk2E);
        Assert.Equal(119, record.Unk30);

        var world = new EntityWorld();
        var inside = new BlastProbe(0x51, x: 0x2000 + 100, z: 0);
        var outside = new BlastProbe(0x52, x: 0x2000 + 500, z: 0);
        world.Spawn(inside);
        world.Spawn(outside);
        world.CullActive(0, 0);

        var calls = new List<((int X, int Y, int Z) Position, int Strength, int Radius)>();
        factory.OnRadialContact = (position, strength, radius) =>
        {
            calls.Add((position, strength, radius));
            RadialContactDamage.Apply(world, new[] { position.X, position.Y, position.Z },
                strength, radius, 0, null);
        };

        Assert.Single(Spawn(factory, 0x47, 0, (0x2000, 0, 0)));
        var call = Assert.Single(calls);
        Assert.Equal((0x2000, 0, 0), call.Position);
        Assert.Equal((1000, 119), (call.Strength, call.Radius));

        // func_800410BC :194-205: the falloff of the shipped strength reaches the near probe only.
        var hit = Assert.Single(inside.AreaHits);
        Assert.True(hit.Amount > 0);
        Assert.Empty(outside.AreaHits);

        // The shipped weapon's own column carries the strength with a zero radius.
        calls.Clear();
        var cell = factory.GetCell(1, 0xAA)!;
        Assert.Equal((0x12C, 0), (cell.Unk2E, cell.Unk30));
        Assert.Single(Spawn(factory, 0xAA, 1, (0, 0, 0)));
        Assert.Empty(calls);
    }

    /// <summary>
    /// The shipped weapon id 0x23 (action 0x0F, CONFT) spawns column 0xAA, whose record is kind 0x5C
    /// with +0x2E = 0x12C and a zero radius. gWriteCellEventValue.c:59-61 therefore lands on the
    /// installed record, and gSpawnObjectFromTable.c:412-415 takes the message-9 branch instead of the
    /// blast: no candidate of the cell ever receives the contact damage.
    /// </summary>
    [ConftFact]
    public void ShippedCellEventWritesTheInstalledRecordAndBlastsNothing()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var walker = scene.Walker!;
        weapons.Equip(new byte[] { 0x23, 1, 0 });
        var factory = weapons.SpawnFactory!;
        var cell = factory.GetCell(1, 0xAA)!;
        Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, cell.Type);
        Assert.Equal(0x12C, cell.Unk2E);
        Assert.Equal(0, cell.Unk30);

        // gWriteCellEventValue.c:59-61 writes the firing half's def + 0x00 (ObjWord00) into the word.
        Assert.Equal(0x12C, weapons.RecordOf(0)!.Half(false).ObjWord00);
        cell.Unk2E = 0;
        var candidate = new BlastProbe(0x53, walker.X, walker.Z);
        scene.Entities!.Spawn(candidate);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        Assert.Equal(0x12C, cell.Unk2E);

        // The zero radius keeps the blast branch closed for the whole life of the object.
        for (int i = 0; i < 12; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Empty(candidate.AreaHits);
    }

    /// <summary>
    /// Item 6(b) and (c) of the weapon visual/effect passes on the production frame: the kind-0x5C object a player's
    /// action-0x0F half spawns runs <c>gBuildNodePlacement.c:254-262</c> against the owner's model
    /// scale (<c>gCreateModelNode.c:235</c>: <c>FrameBounds[InstanceFrame][6]</c>), turning raw
    /// <c>+0x4C = -6554</c> into a positive width (<c>452</c> on CONFT), and <c>D_8009FA50</c>
    /// increments at round start (<c>gRunGameFrameLoop.c:128</c>), so the fourth-frame arm of
    /// <c>gTickEffectNodes.c:144</c> fires on retail frame index <c>2</c> (<c>D_8009FA50 == 3</c>)
    /// and reaches a candidate in the expanding band.
    /// </summary>
    [ConftFact]
    public void ThePlayerCellNodeFiresTheGroundMarkerEveryFourthFrame()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var walker = scene.Walker!;
        weapons.Equip(new byte[] { 0x23, 1, 0 });
        var factory = weapons.SpawnFactory!;
        var cell = factory.GetCell(1, 0xAA)!;
        Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, cell.Type);
        Assert.Equal(0x12C, cell.Unk2E);
        var record = factory.Resolve(1, 0xAA)!;
        short S16(int offset) => BinaryPrimitives.ReadInt16LittleEndian(record.Payload.AsSpan(offset));
        short rawWidth = S16(0x4C);
        int bonus = S16(0x3A), limit = S16(0x38), growth = S16(0x34);
        Assert.Equal(-6554, rawWidth);
        Assert.Equal(1228, bonus);

        // gCreateModelNode.c:235: the anchor's +0x3C scale is ModelInstance.radius >> 4.
        short anchorScale = walker.FrameBounds![walker.InstanceFrame][6];
        short builtWidth = SpawnTableFactory.BuildNodeWidth(rawWidth, anchorScale);
        Assert.Equal((short)((anchorScale * -rawWidth) >> 12), builtWidth);
        Assert.True(builtWidth > 0);
        Assert.Equal(0u, scene.PeriodicParticlePool.FrameCounter);

        int step = (growth * RetailClock.TicksPerFrame) >> 8;
        int firstBandOnly = (builtWidth << 4) + 0x100;
        var insideDeadZone = new BlastProbe(0x55, walker.X, walker.Z, y: walker.Y);
        var insideBand = new BlastProbe(0x56, walker.X + firstBandOnly, walker.Z, y: walker.Y);
        scene.Entities!.Spawn(insideDeadZone);
        scene.Entities!.Spawn(insideBand);

        var calls = new List<(int Frame, LevelScene.GroundMarkerCall Call)>();
        for (int frame = 0; frame < 12; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1,
                frame == 0 ? WeaponInput.PrimaryMask : 0u, AnalogPad.Digital);
            if (frame == 0)
                Assert.Equal(1u, scene.PeriodicParticlePool.FrameCounter);
            foreach (var call in scene.LastGroundMarkerCalls) calls.Add((frame, call));
        }

        Assert.Equal(new[] { 2, 6, 10 }, calls.Select(c => c.Frame).ToArray());
        Assert.All(calls, entry =>
        {
            Assert.Equal(1, entry.Call.Row);
            Assert.Equal((byte)0xAA, entry.Call.Column);
            Assert.Equal(0x12C, entry.Call.Strength);
        });
        // :144 runs on (D_8009FA50 & 3) == 3, with D_8009FA50 incremented at round start
        // (gRunGameFrameLoop.c:128): frame 0 fires at counter 1, frame 1 ticks at 2, frame 2 ticks at 3.
        for (int i = 1; i < calls.Count; i++)
            Assert.Equal(4, calls[i].Frame - calls[i - 1].Frame);
        // :131-134: the radius is (+0x12 + +0x70) << 4 with +0x12 initialized to gBuildNodePlacement's
        // built width and stepped by +0x34 twice before frame 2; :133 asks for +0x9A as dead zone.
        Assert.Equal(builtWidth, calls[0].Call.DeadZone >> 4);
        Assert.Equal(builtWidth + 2 * step + bonus, calls[0].Call.Radius >> 4);
        Assert.True(calls[0].Call.Radius > 0);
        for (int i = 1; i < calls.Count; i++)
        {
            Assert.Equal((calls[i].Call.Radius >> 4) - bonus, (calls[i].Call.DeadZone >> 4) + 4 * step);
            Assert.True((calls[i].Call.Radius >> 4) - bonus < limit,
                "the shipped node stays below the record's limit across the first 12 frames");
        }
        // The candidate inside the inner dead zone (d < builtWidth << 4) stays untouched; the
        // candidate inside the first expanding band receives message-9 damage on frame 2.
        Assert.Empty(insideDeadZone.AreaHits);
        var hit = Assert.Single(insideBand.AreaHits);
        Assert.True(hit.Amount > 0);

        // :116/:144/:146 gate the calls on the sub-block word, and the node reads it from the
        // installed record on every tick (gSpawnObjectFromTable.c:347), so a later store closes the
        // gate of the live node.
        Assert.True(factory.SetCellEventValue(0xAA, 1, 0));
        int before = calls.Count;
        for (int frame = 0; frame < 8; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            foreach (var call in scene.LastGroundMarkerCalls) calls.Add((frame, call));
        }
        Assert.Equal(before, calls.Count);
        Assert.True(factory.SetCellEventValue(0xAA, 1, 0x12C));
        for (int frame = 0; frame < 8 && calls.Count == before; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            foreach (var call in scene.LastGroundMarkerCalls) calls.Add((frame, call));
        }
        Assert.True(calls.Count > before, "the reopened gate made no marker call");
    }

    /// <summary>
    /// The draw half of the same node: gSpawnDomeMeshEffect builds a dome patch mesh for a record
    /// whose flags98 carries 0x40 (gHandleDomeMeshEffect.c:74-80) and the attached-model pass of
    /// func_8006E988 draws it, so the object the cell event spawns is in the frame's draw queue and
    /// no longer needs the port's viewer marker.
    /// </summary>
    [ConftFact]
    public void ThePlayerCellNodeIsDrawnAsItsDomePatch()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        weapons.Equip(new byte[] { 0x23, 1, 0 });
        var record = weapons.SpawnFactory!.Resolve(1, 0xAA)!;
        Assert.NotEqual(0, BinaryPrimitives.ReadUInt16LittleEndian(record.Payload.AsSpan(0x52)) & 0x40);

        int patches = 0, markers = 0;
        for (int frame = 0; frame < 4; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1,
                frame == 0 ? WeaponInput.PrimaryMask : 0u, AnalogPad.Digital);
            for (int yaw = 0; yaw < 360; yaw += 30)
            {
                scene.Render(new LevelCamera(yaw, 25.0, 0x900));
                patches = Math.Max(patches, scene.EnemyMuzzleEffectLines);
                markers = Math.Max(markers, scene.WeaponEffectLines);
            }
        }
        Assert.True(patches > 0, "the cell node's dome patch never reached the draw queue");
        Assert.Equal(0, markers);
    }

    [ConftFact]
    public void DeferredPlayerCellEventDoesNotWriteTheSharedWord()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        weapons.Equip(new byte[] { 0x23, 1, 0 });
        var factory = weapons.SpawnFactory!;
        Assert.True(factory.SetCellEventValue(0xAA, 1, 17));
        factory.SetCellFlags(1, 0xAA, 4);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);

        // gSpawnTypeAtOwner.c:84-91 parks the request and returns 0 for it, so the store of
        // gWriteCellEventValue.c:58-60 is not executed; the parked request is instantiated by the
        // later gStreamDeferredSpawns pass (gStreamDeferredSpawns.c:179-207), which is the port's
        // SpawnAtOwnerOutcome.Streamed and does not carry the generated value.
        Assert.Equal(17, factory.GetCell(1, 0xAA)!.Unk2E);
        Assert.Single(weapons.EffectSpawns, effect => effect.Column == 0xAA);
    }

    /// <summary>
    /// The store is guarded by the kind byte (gWriteCellEventValue.c:59): only a 0x5C record takes it,
    /// so the attachment column 0x64 (kind 0x57) keeps its word.
    /// </summary>
    [RetailFact]
    public void CellEventStoreIgnoresNonDomeMeshRecords()
    {
        var factory = Factory(out _);
        Assert.Equal(0x57, factory.GetCell(1, 0x64)!.Type);
        Assert.False(factory.SetCellEventValue(0x64, 1, 7));
        Assert.Equal(0, factory.GetCell(1, 0x64)!.Unk2E);
        Assert.True(factory.SetCellEventValue(0xAA, 1, 0x321));
        Assert.Equal(0x321, factory.GetCell(1, 0xAA)!.Unk2E);
    }

    /// <summary>
    /// Todo 97, family 0x11: gAttachPartEffect installs D_8005CA04 on its node at gAttachPartEffect.c:243-244
    /// and writes the payload words +0x1C/+0x1E/+0x2B (:253-256). Every reader of those words sits
    /// behind the <c>unk20->type == 0x57</c> gate of gHandleBeamSweepEffect.c:99/:105 (the segment
    /// sweep func_8005C344 and the contact spawn func_8005C184), which reads the spawned object's
    /// definition kind at +0x04. This enumerates the kind of every installed column a shipped
    /// action-0x11 half spawns from, across all fourteen armed retail missions.
    /// </summary>
    [RetailFact]
    public void ShippedAttachmentColumnsSpawnTheEmitterKind()
    {
        var missions = new[] { "CW", "PA" }.SelectMany(dir =>
            Directory.GetFiles(Path.Combine(Disc(), dir), "*.MIS")).ToArray();
        Assert.Equal(15, missions.Length);
        int halves = 0;
        foreach (string path in missions)
        {
            var file = new MisFile(path);
            var factory = SpawnTableFactory.FromMission(file.Bytes);
            foreach (var record in WeaponCatalog.LoadRegistry(file).Values)
            foreach (var half in new[] { record.HalfA, record.HalfB })
            {
                if (half is null || half.Action != 0x11) continue;
                var cell = factory.GetCell(1, (byte)half.SecondaryColumn);
                Assert.NotNull(cell);
                Assert.Equal(SpawnTableEntry.KindEmitter, cell!.Type);
                halves++;
            }
        }
        Assert.Equal(28, halves);

        // gParseCsfxChunks.c:115 restores row 0 before later Cact dispatches.
        var conft = SpawnTableFactory.FromMission(
            File.ReadAllBytes(Path.Combine(Disc(), "PA", "CONFT.MIS")));
        var bank = EnemySpawnTable.ScanBankRecords(
            File.ReadAllBytes(Path.Combine(Disc(), "PA", "CONFT.MIS")), 1)
            .Where(r => r.Column == 0x64).Select(r => r.Kind).ToArray();
        Assert.Equal(new byte[] { SpawnTableEntry.KindEmitter }, bank);
        Assert.Equal(0x57, conft.GetCell(1, 0x64)!.Type);
    }

    /// <summary>
    /// Todo 97 / the weapon-pass (b), family 0x0F, the ground-marker readers of the cell-event node:
    /// <c>gBuildNodePlacement.c:196-198</c> reads raw <c>+0x4C</c> (<c>-6554</c> in every shipped
    /// action-0x0F record), and <c>:254-262</c> rescales a negative word by the anchor's scale
    /// (<c>gCreateModelNode.c:235</c>: the player's <c>ModelInstance.radius &gt;&gt; 4</c>,
    /// <c>FrameBounds[restFrame][6]</c>) before <c>gSpawnObjectFromTable.c:380</c> stores it into
    /// <c>object-&gt;unk12</c>. Every action-0x0F half of every shipped mission bank therefore builds
    /// a positive node width and a positive <c>(unk12 + unk70) &lt;&lt; 4</c> marker radius; the
    /// earlier <c>NoShippedWeaponCellEventReachesTheGroundMarkerField</c> pin checked the raw
    /// <c>-6554</c> word without <c>gBuildNodePlacement</c>.
    /// </summary>
    [RetailFact]
    public void EveryShippedWeaponCellEventReachesTheGroundMarkerField()
    {
        string disc = Disc();
        var missions = new[] { "PA", "CW" }
            .Select(dir => Path.Combine(disc, dir))
            .Where(Directory.Exists)
            .SelectMany(dir => Directory.GetFiles(dir, "*.MIS"))
            .OrderBy(path => path)
            .ToArray();
        Assert.NotEmpty(missions);
        int cells = 0;
        var builtWidths = new SortedSet<(byte Column, short RawWidth, short AnchorScale, short BuiltWidth, short Bonus)>();
        var waking = new SortedSet<(string Mission, byte Column)>();
        foreach (string path in missions)
        {
            var file = new MisFile(path);
            short? anchorScale = null;
            if (file.PlayerActors.Count > 0)
            {
                var playerModel = PlayerForm.ModelOf(file.PlayerActors[0], file.Models, 0);
                int restFrame = playerModel.AnimationClips[0].Start;
                anchorScale = playerModel.FrameBounds[restFrame][6];
            }

            var candidatesByColumn = EnemySpawnTable.ScanBankRecords(file.Bytes, 1);
            var factory = SpawnTableFactory.FromMission(file.Bytes);
            var installed = candidatesByColumn.Select(r => r.Column).Distinct()
                .ToDictionary(column => column, column => factory.Resolve(1, column)!);
            short S16(SpawnTableRecord r, int offset) =>
                BinaryPrimitives.ReadInt16LittleEndian(r.Payload.AsSpan(offset));
            ushort U16(SpawnTableRecord r, int offset) =>
                BinaryPrimitives.ReadUInt16LittleEndian(r.Payload.AsSpan(offset));

            var spawned = new HashSet<byte>();
            foreach (var record in WeaponCatalog.LoadRegistry(file).Values)
            foreach (var half in new[] { record.HalfA, record.HalfB })
            {
                if (half is null || half.Action != 0x0F) continue;
                byte column = (byte)half.SecondaryColumn;
                spawned.Add(column);
                var cell = installed.GetValueOrDefault(column);
                Assert.NotNull(cell);
                Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, cell!.Kind);
                Assert.NotEqual(0, U16(cell, 0x2E));    // the gate of :144/:146 is open
                Assert.Equal(0, S16(cell, 0x30));       // and the spawn takes the message-9 branch
                short rawWidth = S16(cell, 0x4C);
                short bonus = S16(cell, 0x3A);
                Assert.Equal(-6554, rawWidth);
                Assert.True(anchorScale is > 0, $"{Path.GetFileName(path)} has no player anchor scale");
                // gBuildNodePlacement.c:256-258: negative raw width is scaled by anchorScale >> 12.
                short builtWidth = SpawnTableFactory.BuildNodeWidth(cell, anchorScale);
                Assert.Equal((short)((anchorScale!.Value * -rawWidth) >> 12), builtWidth);
                Assert.True(builtWidth > 0);
                // gDrawGroundMarker.c:131-134: (unk12 + unk70) << 4 is strictly positive.
                Assert.True(((builtWidth + bonus) << 4) > 0,
                    $"{Path.GetFileName(path)} column 0x{column:X2} asks for a non-positive built radius");
                builtWidths.Add((column, rawWidth, anchorScale.Value, builtWidth, bonus));
                cells++;
            }

            // Non-weapon row-1 records that carry a positive raw width and open +0x2E gate.
            foreach (var cell in installed.Values)
            {
                if (cell.Kind != SpawnTableEntry.KindDomeMeshEffect) continue;
                if (U16(cell, 0x2E) == 0 || S16(cell, 0x4C) + S16(cell, 0x3A) <= 0) continue;
                waking.Add((Path.GetFileName(path), cell.Column));
                Assert.DoesNotContain(cell.Column, spawned);
            }
        }
        Assert.Equal(28, cells);                        // id 0x23 of the fourteen armed banks
        // Every mission's player model carries frame-0 radius 283 -> (283 * 6554) >> 12 = 452,
        // giving built field radii (452 + 1228) << 4 = 26880 (0xAA) and (452 + 407) << 4 = 13744 (0xAF).
        Assert.Equal(new[]
        {
            ((byte)0xAA, (short)-6554, (short)283, (short)452, (short)1228),
            ((byte)0xAF, (short)-6554, (short)283, (short)452, (short)407),
        }, builtWidths.ToArray());
        // Reassembled Csfx records reveal the 0x6B blast in every armed mission; the old
        // UN 0xE8 entry was a Cact record leaked into row 1 (gParseCsfxChunks.c:115).
        Assert.Equal(new[]
        {
            "CONFT.MIS", "HK.MIS", "JOKE.MIS", "LAX1.MIS", "LAX2.MIS", "M1A1.MIS", "M2C.MIS",
            "M3A.MIS", "M3B.MIS", "M4A1.MIS", "OV.MIS", "OVMP.MIS", "SLIM.MIS", "UN.MIS",
        }.Select(name => (name, (byte)0x6B)).ToArray(), waking.ToArray());
    }

    /// <summary>
    /// Exact branch coverage of <c>gBuildNodePlacement.c:254-262</c>: positive keeps raw, zero
    /// takes <c>((s16 *)p)[0x1E]</c>, negative with anchor computes <c>(scale * -raw) &gt;&gt; 12</c>,
    /// negative without anchor returns <c>0x100</c>, and <c>flags32 &amp; 8</c> inherits the parent
    /// link's width (<c>:176-191</c>).
    /// </summary>
    [Fact]
    public void BuildNodeWidthMatchesGBuildNodePlacementArms()
    {
        Assert.Equal((short)204, SpawnTableFactory.BuildNodeWidth(204, 283));
        Assert.Equal((short)283, SpawnTableFactory.BuildNodeWidth(0, 283));
        Assert.Equal((short)452, SpawnTableFactory.BuildNodeWidth(-6554, 283));
        Assert.Equal((short)0x100, SpawnTableFactory.BuildNodeWidth(-6554, null));

        var payload = new byte[0x54];
        payload[0x04] = SpawnTableEntry.KindDomeMeshEffect;
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x32), 0x0008);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x4C), -6554);
        var record = new SpawnTableRecord(SpawnTableEntry.KindDomeMeshEffect, 0xAA, 0, 1, payload);
        Assert.Equal((short)777, SpawnTableFactory.BuildNodeWidth(record, anchorScale: 283, linkWidth: 777));
        Assert.Equal((short)452, SpawnTableFactory.BuildNodeWidth(record, anchorScale: 283, linkWidth: null));
    }
}
