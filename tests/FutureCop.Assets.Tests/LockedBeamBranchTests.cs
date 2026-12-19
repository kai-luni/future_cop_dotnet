using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 133: the remaining gBeamPartUpdate (func_8006B23C) branches of the player's beam path, each
/// driven through the shipped weapon path (held trigger on <see cref="LevelScene"/>, registry record,
/// production lock-on). No beam, lock or hit is injected.
/// <list type="bullet">
/// <item>Locked 0x0B with an s1 record (:271-281): the scatter radius is the s1 word, not the
/// definition's; below 4 the s1 aim byte selects a part vertex of the lock instead.</item>
/// <item>Locked half-1 radial (:356-360): the blast is centred on the lock's instance origin
/// <c>c + 0x50</c>, not on the beam end.</item>
/// <item>Unlocked first-half beam: retail skips the callback (<c>c == 0</c>, :376-377), even
/// when the visual segment crosses another entity.</item>
/// </list>
/// </summary>
public sealed class LockedBeamBranchTests
{
    private const int WarmupFrames = 166;
    private const byte RibbonRegistryId = 0x03;   // tACT 0x42: 0x0B, s1 column 0x32
    private const byte RibbonS1Column = 0x32;

    private static (LevelScene Scene, LevelWeapons Weapons, SkyCaptainTarget Captain) Load(string path,
        int warmupFrames = WarmupFrames)
    {
        var scene = new LevelScene(path);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        for (int frame = 0; frame < warmupFrames; frame++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        return (scene, scene.Weapons!, captain);
    }

    /// <summary>Parks the walker on the lane 0x6000 -X of the Captain, facing it (the 119 test lane).</summary>
    private static void Park(LevelScene scene, SkyCaptainTarget captain)
    {
        var (gx, gz) = captain.GroundPosition;
        var walker = scene.Walker!;
        int x = gx - 0x6000;
        int lane = MechGround.Probe(scene.Map, new Vec3(x, captain.PairCoord!.Value.Y, gz)).Height;
        walker.X = x;
        walker.Y = lane;
        walker.Z = gz;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.NotNull(scene.HudLockedTarget);
    }

    /// <summary>
    /// gBeamPartUpdate.c:276-281 with c != 0 and an s1 record: <c>t = s1-&gt;unk34</c> is positive for
    /// column 0x32, so the scatter radius is <c>s1-&gt;unk34 &lt;&lt; 4</c> = 204 &lt;&lt; 4, not the
    /// <c>s3-&gt;unk0E</c> / <c>c-&gt;unk6E &gt;&gt; 1</c> radius of the unlocked-definition path (:286-290).
    /// Both trigger draws are pinned to angle 0x400 so the offset of :294-317 is exactly the radius
    /// along z, and the callback of the 0x0B half (<c>unk0E</c> == 0, <c>chk_s5</c>) still lands.
    /// </summary>
    [ConftFact]
    public void LockedRibbonBeamScattersByTheS1RadiusAndStillCallsBack()
    {
        var (scene, weapons, captain) = Load(LevelSceneRetirementTests.FindMission()!);
        Park(scene, captain);
        weapons.Equip(new byte[] { RibbonRegistryId, 0x10, 0x20 });
        var half = weapons.RecordOf(WeaponSlots.PrimarySlot)!.HalfA!;
        Assert.Equal(0x0B, half.Action);
        Assert.Equal(RibbonS1Column, half.SecondaryColumn);
        Assert.Equal(0, half.DamageWord);
        var s1 = RibbonParams.FromSpawnRecord(EnemySpawnTable.ResolveRecord(
            new MisFile(LevelSceneRetirementTests.FindMission()!).Bytes, 1, RibbonS1Column));
        Assert.NotNull(s1);
        Assert.True(s1!.AimPart >= 4, "the shipped record takes the radius branch, not the part-vertex aim");
        Assert.True(s1.RadiusWord > 0);
        int radius = s1.RadiusWord << 4;
        int definitionRadius = (short)weapons.LockedTarget!.Invoke()!.Value.Width >> 1;
        Assert.True(radius > definitionRadius * 4 + 0x400, "the two radii must tell the branches apart");

        // func_80019668 & 0xFFF == 0x400 twice: sin = 1.0, cos = 0, so the offset is the radius on z.
        weapons.Random = () => 0x400;
        short health = captain.Health;
        int checkedBeams = 0;
        Beam? previous = null;
        // The 0x0B half reloads for 18 ticks after each shot (file word 1 of the 0x03 record, scaled by
        // gScaleRegistryObjectFields.c:43-44), so the trigger fires on frames 0, 4 and 8.
        for (int frame = 0; frame < 10; frame++)
        {
            scene.HeldPadWord = WeaponInput.PrimaryMask;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            var aim = weapons.LockedTarget!.Invoke()!.Value;
            // The Captain drifts a few hundred units per frame; only the beams born this frame are
            // compared with the aim point read right after it. A beam lives one frame's worth of the
            // segment tail, so the list does not grow: the newest entry is the new beam.
            if (weapons.Beams.Count > 0 && !ReferenceEquals(weapons.Beams[^1], previous))
            {
                var beam = weapons.Beams[^1];
                previous = beam;
                Assert.Same(captain, beam.LockedTarget);
                Assert.True(beam.LockScatter);
                Assert.InRange(Math.Abs((long)beam.End.X - aim.X), 0, 0x400);
                Assert.InRange(Math.Abs((long)beam.End.Y - aim.Y), 0, 0x100);
                Assert.InRange(Math.Abs(Math.Abs((long)beam.End.Z - aim.Z) - radius), 0, 0x400);
                checkedBeams++;
            }
        }

        Assert.True(checkedBeams >= 2, "no locked 0x0B beam was fired");
        Assert.True(captain.Health < health, "the s1 beam's message-14 callback did not reach the lock");
    }

    [ConftFact]
    public void AReleasedTriggerDoesNotRepeatTheLockedCallbackDuringTheVisualTail()
    {
        var (scene, weapons, captain) = Load(LevelSceneRetirementTests.FindMission()!);
        Park(scene, captain);
        weapons.Equip(new byte[] { RibbonRegistryId, 0x10, 0x20 });
        weapons.Random = () => 0x400;

        short before = captain.Health;
        scene.HeldPadWord = WeaponInput.PrimaryMask;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Same(captain, Assert.Single(weapons.Beams).LockedTarget);
        scene.HeldPadWord = 0;
        // The scene processes the queued beam at the next beam tick, before polling input.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.True(captain.Health < before, "the queued trigger must deliver a callback");
        short after = captain.Health;

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Same(captain, Assert.Single(weapons.Beams).LockedTarget);
        Assert.NotNull(scene.HudLockedTarget);
        Assert.Equal(after, captain.Health);
    }

    /// <summary>
    /// gBeamPartUpdate.c:273-275: with <c>s1-&gt;unk1E &lt; 4</c> the far end is part
    /// <c>(s8)s1-&gt;unk1E</c> of the lock's instance (<c>c + 0x28</c> through func_80017668) and the
    /// part jumps past the scatter with fp still 0. The shipped column 0x32 carries 0xFF there, so the
    /// test loads the retail mission with that one byte set to 0; everything else is the retail data.
    /// </summary>
    [ConftFact]
    public void LockedRibbonBeamAimsAtThePartVertexOfItsLock()
    {
        string mis = LevelSceneRetirementTests.FindMission()!;
        byte[] bytes = File.ReadAllBytes(mis);
        int offset = FindSpawnRecordPayload(bytes, RibbonS1Column) + 0x1E;
        Assert.Equal(0xFF, bytes[offset]);
        bytes[offset] = 0;
        string patched = Path.Combine(Path.GetTempPath(), $"conft-s1-aim-{Guid.NewGuid():N}.MIS");
        try
        {
            File.WriteAllBytes(patched, bytes);
            var (scene, weapons, captain) = Load(patched);
            Park(scene, captain);
            weapons.Equip(new byte[] { RibbonRegistryId, 0x10, 0x20 });

            short health = captain.Health;
            int aimed = 0;
            for (int frame = 0; frame < 6; frame++)
            {
                int before = weapons.Beams.Count;
                scene.HeldPadWord = WeaponInput.PrimaryMask;
                scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
                var aim = weapons.LockedTarget!.Invoke()!.Value;
                var part = weapons.LockedPartVertex!(captain, 0);
                Assert.NotNull(part);
                for (int i = before; i < weapons.Beams.Count; i++)
                {
                    var beam = weapons.Beams[i];
                    Assert.Same(captain, beam.LockedTarget);
                    // fp stays clear on this branch: no scatter, no impact flag from the aim.
                    Assert.False(beam.LockScatter);
                    Assert.InRange(Math.Abs((long)beam.End.X - part!.Value.X), 0, 0x400);
                    Assert.InRange(Math.Abs((long)beam.End.Y - part!.Value.Y), 0, 0x100);
                    Assert.InRange(Math.Abs((long)beam.End.Z - part!.Value.Z), 0, 0x400);
                    // The part vertex is not the +0x5C centre the stand-in would return.
                    Assert.True(Math.Abs((long)beam.End.Z - aim.Z) > 0x800);
                    aimed++;
                }
            }

            Assert.True(aimed > 0, "no locked 0x0B beam was fired");
            Assert.True(captain.Health < health, "the part-vertex beam's callback did not reach the lock");
        }
        finally
        {
            File.Delete(patched);
        }
    }

    /// <summary>
    /// gBeamPartUpdate.c:356-360: the radial half of a locked beam blasts around <c>c + 0x50</c>, the
    /// lock's instance origin, while the beam end sits on the +0x5C centre (:286-335). A bystander
    /// just behind the origin - inside the 512 &lt;&lt; 4 radius of the origin, outside it of the
    /// beam end - receives message 9 only from the origin-centred blast.
    /// </summary>
    /// <summary>
    /// Warm-up of the radial-half scenario: the patrol frame at which the Captain's lock origin and
    /// +0x5C centre lie more than 0xC00 apart on the ground. Re-measured for todo 246 (the Captain's
    /// patrol draws now come from the level's one primary stream): after the shared 166 frames they are
    /// 2989 apart, from 184 frames on about 3400 to 3700.
    /// </summary>
    private const int RadialHalfWarmupFrames = 186;

    [ConftFact]
    public void LockedRadialHalfCentresItsBlastOnTheLockOrigin()
    {
        var (scene, weapons, captain) = Load(LevelSceneRetirementTests.FindMission()!, RadialHalfWarmupFrames);
        Park(scene, captain);
        var half = weapons.RecordOf(WeaponSlots.PrimarySlot)!.HalfB!;
        Assert.Equal(0x0A, half.Action);
        Assert.Equal(1, half.Half);
        Assert.Equal(512, half.DamageWord);
        int radius = half.DamageWord << 4;

        var (ox, oz) = captain.GroundPosition;
        var aim = weapons.LockedTarget!.Invoke()!.Value;
        long dx = ox - aim.X, dz = oz - aim.Z;
        long apart = (long)Math.Sqrt(dx * dx + dz * dz);
        // The beam end stays within the scatter radius (c->unk6E >> 1 = 323) of the centre, so the
        // bystander is beyond the zero-strength distance of a centre-based blast when the origin is
        // far enough from the centre; the control blast below checks that on the real geometry.
        Assert.True(apart > 0xC00, $"origin and centre are only {apart} apart; the test cannot tell them");
        // 0x800 behind the origin, away from the centre: inside the origin-centred blast with a
        // non-zero strength, beyond the zero-strength distance of any beam end near the centre
        // (the blast reaches d < 0x1000 with this strength and radius).
        var bystander = new BlastProbe(77, ox + (int)(dx * 0x800 / apart), oz + (int)(dz * 0x800 / apart),
            y: captain.Coord!.Value.Y);
        scene.Entities!.Spawn(bystander);
        // A positive reserve counter selects the second half (func_8006BA50).
        weapons.Slots.Reserve[0] = 7;

        for (int frame = 0; frame < 3 && bystander.AreaHits.Count == 0; frame++)
        {
            scene.HeldPadWord = WeaponInput.PrimaryMask;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            foreach (var beam in weapons.Beams)
            {
                Assert.Same(captain, beam.LockedTarget);
                Assert.Equal(1, beam.Definition.Half);
                Assert.False(beam.ClippedToGround);
                // Control: the same blast centred on this beam's end does not reach the bystander,
                // so the assertion below really separates the two centres.
                var control = new BlastProbe(78, bystander.GroundPosition.X, bystander.GroundPosition.Z,
                    y: captain.Coord.Value.Y);
                var scratch = new EntityWorld();
                scratch.Spawn(control);
                scratch.CullActive(ox, oz);
                RadialContactDamage.Apply(scratch, new[] { beam.End.X, beam.End.Y, beam.End.Z },
                    half.ObjWord00, radius, 0x8000, null);
                Assert.Empty(control.AreaHits);
            }
        }

        var hit = Assert.Single(bystander.AreaHits.Distinct());
        Assert.Equal(weapons.BeamSourceWord & 0xFFFFu, hit.SourceWord);
    }

    /// <summary>
    /// With <c>c == 0</c>, gBeamPartUpdate.c:376-377 skips message 14, even when a target
    /// lies on the beam's visual segment.
    /// </summary>
    [ConftFact]
    public void AnUnlockedFirstHalfDoesNotHitAnEntityOnTheBeamSegment()
    {
        var (scene, weapons, captain) = Load(LevelSceneRetirementTests.FindMission()!);
        // Out of the 0x18000 lock range (gAcquirePlayerLockOnTarget.c:58): no lock exists.
        var (gx, gz) = captain.GroundPosition;
        var walker = scene.Walker!;
        int x = gx - 0x30000;
        int lane = MechGround.Probe(scene.Map, new Vec3(x, 0x200000, gz)).Height;
        walker.X = x;
        walker.Y = lane;
        walker.Z = gz;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Null(scene.HudLockedTarget);

        scene.HeldPadWord = WeaponInput.PrimaryMask;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Null(scene.HudLockedTarget);
        var beam = Assert.Single(weapons.Beams);
        Assert.Null(beam.LockedTarget);
        Assert.False(beam.ClippedToGround);

        // Place a probe on the visual segment after the shot, without injecting a lock or hit.
        var target = new BlastProbe(79, beam.X + (beam.End.X - beam.X) / 16, beam.Z + (beam.End.Z - beam.Z) / 16,
            y: beam.Y + (beam.End.Y - beam.Y) / 16, radius: 0x1000);
        scene.Entities!.Spawn(target);
        for (int frame = 0; frame < 3; frame++)
        {
            scene.HeldPadWord = WeaponInput.PrimaryMask;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.Null(scene.HudLockedTarget);
            Assert.Contains(target, scene.Entities.Active);
        }

        Assert.Empty(target.DirectHits);
        Assert.Empty(target.AreaHits);
    }

    /// <summary>
    /// File offset of the payload of the kind-0x58 spawn record of bank 1 column
    /// <paramref name="column"/>, located with the chunk walk of <see cref="EnemySpawnTable.ScanBankRecords"/>.
    /// </summary>
    private static int FindSpawnRecordPayload(byte[] mission, byte column)
    {
        int activeRow = 0;
        for (int p = 0; p + 12 <= mission.Length; p += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(mission.AsSpan(p)) != 0x74414354u) continue;
            int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(mission.AsSpan(p + 4));
            if (length < 0x18 || p + length > mission.Length) continue;
            int data = p + 8;
            byte type = mission[data + 4];
            if (type == 0x56)
            {
                activeRow = (int)BinaryPrimitives.ReadUInt32LittleEndian(mission.AsSpan(data + 0x14));
                continue;
            }
            if (type == 0x58 && activeRow == 1 && mission[data + 0x14] == column) return data;
        }
        throw new InvalidOperationException($"no kind-0x58 record for bank 1 column 0x{column:X2}");
    }
}
