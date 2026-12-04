using System.Buffers.Binary;
using System.Reflection;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 133: the remaining locked-beam branches of gBeamPartUpdate (func_8006B23C). Every test
/// locks the live Captain through the production lock, holds the trigger through the scene frame
/// and reads the beam the shipped weapon produced; no beam or lock is injected. The random stream
/// is pinned to zero so the scatter offset is reproducible.
/// </summary>
public sealed class LockedBeamBranchTests
{
    private const int WarmupFrames = 166;
    private const int FireDistance = 0x6000;

    private static LevelScene LockedScene(byte id)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        weapons.Equip(new byte[] { id, id, id });
        weapons.Random = () => 0u;
        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        for (int frame = 0; frame < WarmupFrames; frame++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

        var (gx, gz) = captain.GroundPosition;
        var start = captain.PairCoord!.Value;
        var walker = scene.Walker!;
        int x = gx - FireDistance;
        int lane = MechGround.Probe(scene.Map, new Vec3(x, start.Y, gz)).Height;
        walker.X = x;
        walker.Y = lane;
        walker.Z = gz;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        return scene;
    }

    private static Beam FireHeld(LevelScene scene)
    {
        int before = scene.Weapons!.Beams.Count;
        scene.HeldPadWord = WeaponInput.PrimaryMask;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.True(scene.Weapons.Beams.Count > before, "the held trigger produced no beam");
        return scene.Weapons.Beams[^1];
    }

    /// <summary>The far end of :296-337 for a pinned zero random stream and the radius s0.</summary>
    private static (int X, int Y, int Z) ScatteredEnd(Beam beam, CollisionCoord centre, int s0)
    {
        var (sin1, cos1) = RetailAngles.SinCos(0);
        var (sin2, cos2) = RetailAngles.SinCos(0);
        int ma = sin1 >> 2, mb = cos2 >> 2;
        int p1 = unchecked(mb * ma) >> 12;
        int p2 = unchecked(mb * (cos1 >> 2)) >> 12;
        int ox = unchecked((int)(((long)p1 * s0) >> 16));
        int oy = unchecked((int)(((long)p2 * s0) >> 16));
        int oz = unchecked((int)(((long)sin2 * s0) >> 16));
        int dot = MechMath.Dot(beam.X - centre.X, beam.Y - centre.Y, beam.Z - centre.Z, ox, oy, oz);
        return dot < 0 ? (centre.X - ox, centre.Y - oy, centre.Z - oz)
            : (centre.X + ox, centre.Y + oy, centre.Z + oz);
    }

    private static SpawnTableRecord Row1(LevelWeapons weapons, byte column)
    {
        var row = (Dictionary<byte, SpawnTableRecord>)typeof(LevelWeapons)
            .GetField("_spawnRow1", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(weapons)!;
        return row[column];
    }

    /// <summary>
    /// gBeamPartUpdate.c:277-282: a locked 0x0B beam with an s1 record whose unk1E is not below 4
    /// takes the radius <c>s1-&gt;unk34 &lt;&lt; 4</c>. The shipped id 0x03 record (column 0x32) carries
    /// unk1E 0xFF and unk34 0x00CC, so its locked far end is scattered around c-&gt;vec with s0 = 0xCC0,
    /// not with the s3 radius the 0x0A path uses (:289-293), and fp is set (:296).
    /// </summary>
    [ConftFact]
    public void Locked0x0BWithAnS1RecordScattersByTheS1RadiusWord()
    {
        var scene = LockedScene(0x03);
        var weapons = scene.Weapons!;
        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        var beam = FireHeld(scene);
        Assert.Equal(0x0B, beam.Definition.Action);
        Assert.Same(captain, beam.LockedTarget);
        Assert.True(beam.LockScatter);
        Assert.False(beam.ClippedToGround);

        CollisionCoord centre = weapons.LockedTarget!()!.Value;
        var s1 = RibbonParams.FromSpawnRecord(Row1(weapons, 0x32))!;
        Assert.Equal(0xFF, s1.PartVertex);
        Assert.Equal(0x00CC, s1.RadiusWord);
        int s3Radius = (short)centre.Width >> 1;
        Assert.NotEqual(0x00CC << 4, s3Radius);

        Assert.Equal(ScatteredEnd(beam, centre, s1.RadiusWord << 4), beam.End);
        Assert.NotEqual(ScatteredEnd(beam, centre, s3Radius), beam.End);
    }

    /// <summary>
    /// gBeamPartUpdate.c:273-276: a locked 0x0B beam with an s1 record whose unk1E is below 4 ends
    /// on that vertex of the target's model instance (c + 0x28, gTransformPartVertex) and skips the
    /// scatter, so fp stays clear (:270). No shipped s1 record carries such a byte, so this test
    /// fires the shipped id 0x03 weapon with its row-1 record's +0x1E byte set to 1.
    /// </summary>
    [ConftFact]
    public void Locked0x0BWithAnS1PartVertexEndsOnThatTargetVertex()
    {
        var scene = LockedScene(0x03);
        var weapons = scene.Weapons!;
        var row = (Dictionary<byte, SpawnTableRecord>)typeof(LevelWeapons)
            .GetField("_spawnRow1", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(weapons)!;
        byte[] payload = (byte[])row[0x32].Payload.Clone();
        payload[0x1E] = 1;
        row[0x32] = row[0x32] with { Payload = payload };

        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        var beam = FireHeld(scene);
        Assert.Same(captain, beam.LockedTarget);
        Assert.False(beam.LockScatter);
        Assert.False(beam.ClippedToGround);

        // Re-run the frame's aim by hand so the end and the lock point belong to the same pose.
        weapons.AdvanceBeams();
        CollisionCoord centre = weapons.LockedTarget!()!.Value;
        Assert.NotNull(centre.PartPose);
        var pose = centre.PartPose!.Value;
        var vertex = PlayerAssembly.Point(pose.Model, pose.Frame, 1, pose.Matrix);
        Assert.NotEqual((centre.X, centre.Y, centre.Z), vertex);
        Assert.Equal(vertex, beam.End);
    }

    /// <summary>
    /// gBeamPartUpdate.c:356-358: the locked second-half radial is centred on the target's
    /// <c>c + 0x50</c> record, not on the beam end. A recipient inside the radius from c + 0x50 but
    /// outside it from the beam end receives message 9 only because of that centre.
    /// </summary>
    [ConftFact]
    public void LockedSecondHalfRadialIsCentredOnTheTargetOriginRecord()
    {
        var scene = LockedScene(0x00);
        var weapons = scene.Weapons!;
        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        weapons.Slots.Reserve[0] = 7;
        var beam = FireHeld(scene);
        Assert.Equal(1, beam.Definition.Half);
        Assert.Equal(0x200, beam.Definition.DamageWord);
        Assert.Same(captain, beam.LockedTarget);
        Assert.False(beam.ClippedToGround);
        var origin = beam.LockedOrigin!.Value;
        int radius = beam.Definition.DamageWord << 4;
        // func_8001A750 measures the radius: |dx| + |dz| - min(|dx|, |dz|) / 2 (EnemyMath.ApproxDistanceXz).
        int[] o = { origin.X, 0, origin.Z }, e = { beam.End.X, 0, beam.End.Z };
        int originToEnd = EnemyMath.ApproxDistanceXz(o, e);
        Assert.True(originToEnd > 0x200, $"c + 0x50 {origin} and the beam end {beam.End} are too close to tell apart");

        // On the far side of c + 0x50 from the beam end. The falloff of :194-205 is
        // (radius - distance) >> 12 for strength 2 and is skipped when zero: the probe sits where
        // that is 1 from the record and 0 from the beam end.
        int reach = radius - 0x1000 - originToEnd / 2;
        int px = origin.X + (origin.X - beam.End.X) * reach / originToEnd;
        int pz = origin.Z + (origin.Z - beam.End.Z) * reach / originToEnd;
        int[] p = { px, 0, pz };
        Assert.Equal(1, (radius - EnemyMath.ApproxDistanceXz(o, p)) >> 12);
        Assert.Equal(0, (radius - EnemyMath.ApproxDistanceXz(e, p)) >> 12);
        var probe = new BlastProbe(3, px, pz, y: origin.Y);
        scene.Entities!.Spawn(probe);

        scene.HeldPadWord = WeaponInput.PrimaryMask;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        scene.Entities.CullActive(scene.Walker!.X, scene.Walker.Z);
        Assert.Contains(probe, scene.Entities.Active);
        weapons.DeliverBeamHits(scene.Entities);
        Assert.NotEmpty(probe.AreaHits);
        Assert.All(probe.AreaHits, hit => Assert.Equal((ushort)1, hit.Amount));
    }

    /// <summary>
    /// gBeamPartUpdate.c:270-343 run inside every call, so the aim point and its scatter follow a
    /// moving lock for the beam's whole life. The pinned stream gives the same offset every frame;
    /// the end must keep that offset to the lock point of the current frame, not to the one of the
    /// frame the beam was fired in.
    /// </summary>
    [ConftFact]
    public void LockedBeamIsReAimedAtTheLockOfEveryFrame()
    {
        var scene = LockedScene(0x00);
        var weapons = scene.Weapons!;
        var beam = FireHeld(scene);
        Assert.Same(scene.SkyCaptain!.Target, beam.LockedTarget);
        Assert.True(beam.LockScatter);
        CollisionCoord firedAt = weapons.LockedTarget!()!.Value;
        var firedEnd = beam.End;

        scene.HeldPadWord = WeaponInput.PrimaryMask;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.False(beam.Expired);
        Assert.False(beam.ClippedToGround);
        CollisionCoord now = weapons.LockedTarget!()!.Value;
        Assert.NotEqual((firedAt.X, firedAt.Y, firedAt.Z), (now.X, now.Y, now.Z));

        Assert.Equal((firedEnd.X - firedAt.X, firedEnd.Y - firedAt.Y, firedEnd.Z - firedAt.Z),
            (beam.End.X - now.X, beam.End.Y - now.Y, beam.End.Z - now.Z));
    }

    /// <summary>
    /// PORT-ONLY DEVIATION, pinned here so that it cannot pass for retail behaviour: retail
    /// delivers no direct hit for a beam without a lock - <c>if (c == 0) goto skip_callback;</c>
    /// (gBeamPartUpdate.c:376-377) runs before <c>do_cb</c> (:380), so message 14 never reaches an
    /// entity that is not the lock. The port's segment test still delivers it to an entity on an
    /// unlocked beam's segment; see the remarks of <see cref="LevelWeapons.DeliverBeamHits"/>.
    /// </summary>
    [ConftFact]
    public void UnlockedBeamStillDeliversThePortOnlySegmentHit()
    {
        var scene = LockedScene(0x00);
        var weapons = scene.Weapons!;
        weapons.LockedEntity = () => null;
        var beam = FireHeld(scene);
        Assert.Null(beam.LockedTarget);
        Assert.False(beam.ClippedToGround);

        var probe = new BlastProbe(3, beam.End.X, beam.End.Z, y: beam.End.Y);
        scene.Entities!.Spawn(probe);
        scene.Entities.CullActive(scene.Walker!.X, scene.Walker.Z);
        Assert.Contains(probe, scene.Entities.Active);
        weapons.DeliverBeamHits(scene.Entities);

        Assert.NotEmpty(probe.DirectHits);
    }
}
