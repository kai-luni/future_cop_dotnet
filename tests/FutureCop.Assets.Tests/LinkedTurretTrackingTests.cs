using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 58 regression: the linked type-8 turret of a shipped CONFT definition tracks its assigned
/// target through the real production tick (message 6 -> SpawnedCsacUnit.StepRetailMover ->
/// LinkedTurretPlacement.Tick -> LevelScene.FillUnitBasis/Render) and the per-tick turret basis
/// agrees with values derived independently from the PS1 source (gUpdatePropTick.c:181-291,
/// gInitObjectFromDef.c:357-397, gBuildRotationMatrix.c, func_80010750/func_80010234).
/// </summary>
public class LinkedTurretTrackingTests
{
    private static LevelScene SpawnConftScene(out CsacUnitSpawner spawner, params int[] recordIds)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        spawner = scene.CsacSpawner!;
        foreach (int id in recordIds)
            Assert.True(spawner.ApplyCommandById(id, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks); // drain: the burst spawns the units
        return scene;
    }

    private static SpawnedCsacUnit Unit(CsacUnitSpawner spawner, int recordId) =>
        Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == recordId));

    /// <summary>
    /// A production scene with the shipped CONFT type-8 definitions 18/21 turns its turret towards
    /// a valid assigned target over multiple ticks; every per-tick basis matches the independently
    /// derived PS1 result, the base pose and the attachment translation are unchanged, and the
    /// rendered frame uses the tracked basis.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_TracksAssignedTarget_OverMultipleTicks_MatchingPs1()
    {
        var scene = SpawnConftScene(out var spawner, 18, 21, 26);
        var unit = Unit(spawner, 18);
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var record = unit.SourceSlot.Record;

        // PS1 assignment fields of the shipped definitions (gInitObjectFromDef.c:357-378):
        // tACT +0x40 = 0x07 enables fixed-target tracking, pitch and steering; +0x3C = 2457
        // becomes the per-tick speed (2457*16/218)>>4 = 11; +0x38 is the authored heading.
        Assert.Equal(0x07, record.U8(0x40));
        Assert.Equal(2457, record.U16(0x3C));
        Assert.Equal(6144, record.U16(0x3E));
        Assert.Equal(0x19, linked.PropFlags);
        Assert.Equal((2457 * 16 / 218) >> 4, linked.Speed);
        Assert.Equal(11, linked.Speed);
        Assert.Equal(3072, linked.Heading);
        Assert.Equal(3072, linked.Yaw);
        Assert.Equal(0, linked.Pitch);
        var unit21 = Unit(spawner, 21);
        Assert.Equal(0x19, unit21.LinkedTurret!.PropFlags);
        Assert.Equal(11, unit21.LinkedTurret!.Speed);
        Assert.Equal(3072, unit21.LinkedTurret!.Heading);

        // The assigned target (+0xB8/+0xBC): a real spawned entity of the scene world (record 26).
        var targetUnit = Unit(spawner, 26);
        Assert.NotEqual(0, targetUnit.RuntimeId);
        var target = new LinkedTurretTarget(targetUnit.Id, targetUnit.X, targetUnit.Y, targetUnit.Z);
        linked.Target = target;
        linked.TargetId = target.Id;

        // Independent PS1 reference state: attachment translation, frame-0 vertex of the turret
        // model (model 20, 3DBB frame 0 = obj +0x5C source), authored heading and speed.
        var attachment = (linked.TurretPose.Tx, linked.TurretPose.Ty, linked.TurretPose.Tz);
        var frame = scene.ModelById(record.Model())!.FrameBounds[0];
        Assert.True(frame.Length >= 3);
        int yaw = linked.Yaw, pitch = linked.Pitch;
        var pos = linked.ReferenceVertex;
        // obj +0x5C at spawn: frame vertex transformed by the spawn matrix (gInitObjectFromDef.c:394-397).
        Assert.Equal(Ps1.Transform(attachment, Ps1.Rotation(linked.Heading, 0, 0), frame[0], frame[1], frame[2]),
            pos);

        int[] spawnBasis = linked.TurretPose.W.ToArray();
        var basePose = linked.BasePose;
        int baseW = linked.BasePose.W.Length;

        for (int tick = 1; tick <= 12; tick++)
        {
            // The target is a moving entity: shift it before the frame, like a driving unit.
            targetUnit.X += 9000 + 137 * tick;
            targetUnit.Z -= 6100 + 91 * tick;
            targetUnit.Y += 400 * tick;
            target.X = targetUnit.X;
            target.Y = targetUnit.Y;
            target.Z = targetUnit.Z;

            scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks); // one message-6 tick, dt = 8

            int[] expected = Ps1.Tick(RetailClock.LocomotionTicks, ref yaw, ref pitch,
                linked.Heading, linked.Speed, ref pos, attachment,
                frame[0], frame[1], frame[2], targetValid: true, target.X, target.Y, target.Z);

            // The production basis (what LevelScene.FillUnitBasis hands to the GTE) matches PS1.
            Assert.Equal(expected, LevelScene.UnitBasisOf(unit));
            Assert.Equal(expected, linked.TurretPose.W);
            Assert.Equal((yaw, pitch), (linked.Yaw, linked.Pitch));
            Assert.Equal(pos, linked.ReferenceVertex);
            // Attachment transform and base are untouched by the turret tick.
            Assert.Equal(attachment, (linked.TurretPose.Tx, linked.TurretPose.Ty, linked.TurretPose.Tz));
            Assert.Equal(attachment, (unit.X, unit.Y, unit.Z));
            Assert.Equal(basePose.W, linked.BasePose.W);
            Assert.Equal((basePose.Tx, basePose.Ty, basePose.Tz),
                (linked.BasePose.Tx, linked.BasePose.Ty, linked.BasePose.Tz));
            Assert.Equal(baseW, linked.BasePose.W.Length);
        }

        // The render path consumes the tracked basis: anchor the camera at the turret and draw a
        // real frame; the turret model must produce faces with the tracked basis.
        scene.Walker!.X = unit.X;
        scene.Walker.Y = unit.Y;
        scene.Walker.Z = unit.Z;
        scene.AttachWalker(scene.Walker);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.True(scene.SpawnedUnitPrimitives > 0, "linked turret produced no rendered faces");
        Assert.Equal(Ps1.Rotation(yaw, pitch, 0), LevelScene.UnitBasisOf(unit));

        // Red guard: the turret really left the authored spawn basis (a frozen turret fails here
        // and in every Assert.Equal(expected, ...) above).
        Assert.NotEqual(spawnBasis, LevelScene.UnitBasisOf(unit));
    }

    /// <summary>
    /// An absent target keeps the authored heading, and a stale cached id (target id no longer
    /// matching +0xBC) steps the turret back to the authored heading, per tick like on PS1.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_AbsentOrStaleTarget_ReturnsToAuthoredHeading()
    {
        var scene = SpawnConftScene(out var spawner, 21, 26);
        var unit = Unit(spawner, 21);
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var record = unit.SourceSlot.Record;
        var attachment = (linked.TurretPose.Tx, linked.TurretPose.Ty, linked.TurretPose.Tz);
        var frame = scene.ModelById(record.Model())!.FrameBounds[0];
        int[] spawnBasis = linked.TurretPose.W.ToArray();
        int yaw = linked.Yaw, pitch = linked.Pitch;
        var pos = linked.ReferenceVertex;

        // Absent target: gUpdatePropTick.c:232-233 fallback on every tick.
        for (int tick = 0; tick < 4; tick++)
        {
            scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks);
            int[] expected = Ps1.Tick(RetailClock.LocomotionTicks, ref yaw, ref pitch,
                linked.Heading, linked.Speed, ref pos, attachment, frame[0], frame[1], frame[2],
                targetValid: false, 0, 0, 0);
            Assert.Equal(expected, LevelScene.UnitBasisOf(unit));
        }
        Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(unit));

        // Assign a valid target far off the authored heading and let the turret turn away.
        var targetUnit = Unit(spawner, 26);
        var target = new LinkedTurretTarget(targetUnit.Id, targetUnit.X, targetUnit.Y, targetUnit.Z);
        linked.Target = target;
        linked.TargetId = target.Id;
        for (int tick = 0; tick < 8; tick++)
        {
            scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks);
            Ps1.Tick(RetailClock.LocomotionTicks, ref yaw, ref pitch, linked.Heading, linked.Speed,
                ref pos, attachment, frame[0], frame[1], frame[2],
                targetValid: true, target.X, target.Y, target.Z);
        }
        Assert.Equal(Ps1.Rotation(yaw, pitch, 0), LevelScene.UnitBasisOf(unit));
        Assert.NotEqual(spawnBasis, LevelScene.UnitBasisOf(unit));

        // Stale id: +0xBC no longer equals target->id, so the tick falls back (gUpdatePropTick.c:183)
        // and steps back towards the authored heading until it is reached.
        linked.TargetId = target.Id + 1;
        for (int tick = 0; tick < 40; tick++)
        {
            scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks);
            int[] expected = Ps1.Tick(RetailClock.LocomotionTicks, ref yaw, ref pitch,
                linked.Heading, linked.Speed, ref pos, attachment, frame[0], frame[1], frame[2],
                targetValid: false, 0, 0, 0);
            Assert.Equal(expected, LevelScene.UnitBasisOf(unit));
        }
        Assert.Equal(linked.Heading & 0xFFF, linked.Yaw);
        Assert.Equal(0, linked.Pitch);
        Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(unit));

        // A non-null target with a mismatched cached id is stale too (id validity, :183).
        linked.TargetId = target.Id;
        linked.Target = new LinkedTurretTarget(target.Id + 5, target.X, target.Y, target.Z);
        scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks);
        Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(unit));
    }

    /// <summary>
    /// Independent transcription of the PS1 math the production tick must match. Only the ported
    /// math primitives func_80095C30 (LobMotion.Atan2) and func_8001846C (RetailAngles.SinCos) are
    /// shared with the port; the aim, rate limit, matrix rebuild and GTE transform below are
    /// transcribed straight from the C source.
    /// </summary>
    private static class Ps1
    {
        /// <summary>gBuildRotationMatrix (func_800188D0), z == 0 paths used by the turret tick.</summary>
        public static int[] Rotation(int x, int y, int z)
        {
            x &= 0xFFF;
            y &= 0xFFF;
            z &= 0xFFF;
            if (z != 0) throw new NotSupportedException("the turret tick never passes z != 0");
            var (sx, cx) = RetailAngles.SinCos(x);
            var (sy, cy) = RetailAngles.SinCos(y);
            var m = new int[9];
            if (y == 0)
            {
                m[4] = 0x10000;
                m[7] = 0;
                m[5] = 0;
                m[3] = 0;
                m[1] = 0;
                if (x != 0)
                {
                    m[0] = cx;
                    m[8] = m[0];
                    m[6] = sx;
                    m[2] = -sx;
                }
                else
                {
                    m[8] = 0x10000;
                    m[0] = 0x10000;
                    m[6] = 0;
                    m[2] = 0;
                }
            }
            else if (x == 0)
            {
                m[0] = 0x10000;
                m[6] = 0;
                m[3] = 0;
                m[2] = 0;
                m[1] = 0;
                m[8] = cy;
                m[4] = cy;
                m[5] = sy;
                m[7] = -sy;
            }
            else
            {
                m[0] = cx;
                m[1] = 0;
                m[2] = -sx;
                m[4] = cy;
                m[7] = -sy;
                int sy4 = sy >> 2, cy4 = cy >> 2, sx4 = sx >> 2, cx4 = cx >> 2;
                m[3] = (sy4 * sx4) >> 12;
                m[5] = (sy4 * cx4) >> 12;
                m[6] = (cy4 * sx4) >> 12;
                m[8] = (cy4 * cx4) >> 12;
            }
            return m;
        }

        /// <summary>func_80010750 + func_80010234: engine matrix to GTE, then mvmva sf=1 with translation.</summary>
        public static (int X, int Y, int Z) Transform((int Tx, int Ty, int Tz) t, int[] w,
            short vx, short vy, short vz)
        {
            unchecked
            {
                var r = new short[9];
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        int m = w[j * 3 + i];
                        r[i * 3 + j] = i == 1 ? (short)((-m) >> 4) : (short)(m >> 4);
                    }
                int trx = t.Tx >> 4, trY = (-t.Ty) >> 4, trz = t.Tz >> 4;
                long m1 = ((long)trx * 4096 + (long)r[0] * vx + (long)r[1] * vy + (long)r[2] * vz) >> 12;
                long m2 = ((long)trY * 4096 + (long)r[3] * vx + (long)r[4] * vy + (long)r[5] * vz) >> 12;
                long m3 = ((long)trz * 4096 + (long)r[6] * vx + (long)r[7] * vy + (long)r[8] * vz) >> 12;
                return ((int)m1 << 4, (-(int)m2) << 4, (int)m3 << 4);
            }
        }

        /// <summary>
        /// gUpdatePropTick.c:181-291 for the shipped flags 0x19 (fixed target, pitch, steering):
        /// target-id validation, desired angles, rate-limited steps, matrix rebuild and the +0x5C
        /// refresh. Returns the expected turret basis for the tick.
        /// </summary>
        public static int[] Tick(int dt, ref int yaw, ref int pitch, int heading, int speed,
            ref (int X, int Y, int Z) pos, (int Tx, int Ty, int Tz) attachment,
            short fx, short fy, short fz, bool targetValid, int tx, int ty, int tz)
        {
            int desiredYaw, desiredPitch;
            if (targetValid)
            {
                int dx = tx - pos.X;
                int dy = ty - pos.Y;
                int dz = tz - pos.Z;
                desiredYaw = LobMotion.Atan2(dx, dz) & 0xFFF;                       // :203
                int a = Math.Abs(dx), b = Math.Abs(dz);                             // :206-229
                if (a < b) (a, b) = (b, a);
                if ((a >> 1) < b)
                {
                    int c = a + b;
                    int v = (c << 6) + (c << 3) + (c << 1) + a + (b << 5);
                    b = a - b;
                    a = v >> 7;
                }
                int planar = a + (b >> 2) - (b >> 6);
                desiredPitch = (-(LobMotion.Atan2(dy, planar) << 12)) >> 12;
                if (desiredPitch < -512) desiredPitch = -512;
                else if (desiredPitch > 512) desiredPitch = 512;
            }
            else
            {
                desiredYaw = heading;                                               // :232-233
                desiredPitch = 0;
            }

            if (yaw != desiredYaw || pitch != desiredPitch)                         // :236
            {
                if (yaw != desiredYaw)
                    yaw = (yaw + Step(dt, speed, desiredYaw - yaw)) & 0xFFF;        // :250-258
                if (pitch != desiredPitch)
                    pitch = (pitch + Step(dt, speed, desiredPitch - pitch)) & 0xFFF; // :273-281
                int[] w = Rotation(yaw, pitch, 0);                                  // :282
                pos = Transform(attachment, w, fx, fy, fz);                         // :283-285
                return w;
            }
            return Rotation(yaw, pitch, 0);
        }

        private static int Step(int dt, int speed, int rawDiff)
        {
            int diff = rawDiff & 0xFFF;
            if (diff > 0x800) diff -= 0x1000;
            int step = dt * speed;
            int magnitude = Math.Abs(diff);
            if (magnitude < step) step = magnitude;
            return diff < 0 ? -step : step;
        }
    }
}
