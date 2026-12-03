using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 119 on the primary trigger. The CONFT primary (slot 0, type 0x0A) never goes through
/// gWeaponFireDispatch: gWeaponSlotUpdate hands it to gBeamPartUpdate (func_8006B23C), which reads
/// the player's lock <c>c = b-&gt;unk6C</c> (:236, written by gAcquirePlayerLockOnTarget.c:62), aims
/// the far end at <c>c-&gt;vec</c> (:286-335) and sends the message-14 callback to <c>c</c> itself
/// unless the map trace hit (:368-385). There is no segment-versus-entity test on this path.
/// </summary>
public sealed class SkyCaptainPrimaryBeamTests
{
    // The same CONFT patrol warm-up the pair-delivery row uses: the Captain is airborne and moving.
    private const int WarmupFrames = 166;
    // Inside the 0x18000 lock range (gAcquirePlayerLockOnTarget.c:58), on open ground below the
    // Captain's flight level with a clear line to it, where a beam along the owner axis (:338-342)
    // passes under the Captain. Farther out (0x10000) the outpost plateau blocks the map trace.
    private const int FireDistance = 0x6000;

    /// <summary>
    /// The walker locks the live Captain and holds Square through the production weapon path; every
    /// beam is aimed at the lock and the Captain loses health. No beam, shot or lock is injected.
    /// </summary>
    [ConftFact]
    public void HeldPrimaryBeamOnTheLockedCaptainDamagesIt()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var primary = weapons.RecordOf(WeaponSlots.PrimarySlot)!.HalfA!;
        Assert.Equal(0x0A, primary.Action);
        Assert.Equal(0, primary.Half);
        // s3->unk0E == 0: the scatter radius is (s16)c->unk6E >> 1 (:286-290).
        Assert.Equal(0, primary.DamageWord);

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
        walker.Angle = 0x400; // +X, facing the Captain
        walker.AxisX = 0x10000;
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(lane, walker.Y);

        short health = captain.Health;
        int lockedBeams = 0, clearBeams = 0;
        for (int frame = 0; frame < 30; frame++)
        {
            scene.HeldPadWord = WeaponInput.PrimaryMask;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.NotNull(scene.HudLockedTarget);
            foreach (var beam in weapons.Beams)
            {
                Assert.Same(captain, beam.LockedTarget);
                Assert.True(beam.LockScatter);
                lockedBeams++;
                if (!beam.ClippedToGround) clearBeams++;
            }
        }

        Assert.True(lockedBeams > 0, "the held primary trigger produced no beam");
        // The callback runs only for beams whose map trace missed (:368-372).
        Assert.True(clearBeams > 0, "every primary beam hit the map");
        Assert.True(captain.Health < health,
            $"the primary beam left the locked Captain at {captain.Health} (started at {health})");
    }
}
