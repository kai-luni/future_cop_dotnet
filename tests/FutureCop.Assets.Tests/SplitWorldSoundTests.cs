using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todos 197 / 222: split-screen volume and dual-listener pan of positional world one-shots.
/// </summary>
/// <remarks>
/// <para>
/// gComputeSpatialSoundAttenuation (func_800458E8) switches on D_8009F734. Its case 2, the count
/// gRunGameFrameLoop.c:143-170 publishes for a two-player frame, measures the source against both
/// D_800A1920 records: it rejects only when <em>both</em> distances exceed 0x1FFFF
/// (func_800458E8.c:146), mixes at the greater of the two attenuated volumes
/// (func_800458E8.c:153), and retains both relative vectors (mix-&gt;dx0/dz0, mix-&gt;dx1/dz1).
/// gComputeSpatialSoundPan (func_800460D4, gComputeSpatialSoundPan.c:40-54) then rotates each
/// delta by its own live view yaw (D_800A1920[0]/[1].angle), computes
/// clamp((x &gt;&gt; 11) + 0x20, 0, 0x40) per listener and caps the sum at 0x7F. The 2P
/// non-positional origin mix, tracked loops and owner-based origin cues stay out of scope.
/// </para>
/// <para>
/// Attenuation vectors come from tests/host/leaf_runtime_harness.c:1993-2025 (@leaf 800458E8,
/// test_spatial_attenuation); dual-listener pan vectors come from tests/host/leaf_flow_harness.c:684-740
/// (@leaf 800460D4, test_spatial_pan).
/// </para>
/// <para>
/// The end-to-end cases drive the real CONFT producer: a free-standing Csac unit fires its
/// definition sound (gFireEntityWeapon.c:451-453) at the live player record it engaged, through
/// AdvanceSplitFrame with both player bodies and chase cameras live in the scene - no listener or
/// mixer state is injected.
/// </para>
/// </remarks>
public sealed class SplitWorldSoundTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    /// <summary>D_8009F330 word the harness sets for the transferred vectors.</summary>
    private const int HarnessMasterVolume = 100;

    /// <summary>
    /// The case-2 mix for a source and two listeners on one axis, so each listener's 2D distance
    /// is exactly the C harness return the vector transfers.
    /// </summary>
    private static SpatialSound.SpatialMix Split(int sourceX, int listener0X, int listener1X,
        int masterVolume = HarnessMasterVolume) =>
        SpatialSound.ComputeAttenuation(sourceX, 0, listener0X, 0, listener1X, 0, masterVolume);

    // ------------------------------------------------ func_800458E8 case 2 vectors

    [Fact]
    public void TheGreaterAttenuatedVolumeWinsInBothListenerOrders()
    {
        // Harness: distances (0x10000, 0) attenuate to 50 and 100, so both orders give 100.
        const int source = 0x40000;
        int near = source, far = source - 0x10000;
        // The axis-aligned deltas are the harness distances, checked by the production helper.
        Assert.Equal(0x10000, SpatialSound.ApproxLength2(far - source, 0));
        Assert.Equal(0, SpatialSound.ApproxLength2(near - source, 0));
        Assert.Equal(50, SpatialSound.ComputeAttenuation(source, 0, far, 0, HarnessMasterVolume).Volume);
        Assert.Equal(100, SpatialSound.ComputeAttenuation(source, 0, near, 0, HarnessMasterVolume).Volume);

        var first = Split(source, far, near);
        var second = Split(source, near, far);
        Assert.True(first.Audible && second.Audible);
        Assert.Equal(100, first.Volume);  // the louder of 50 and 100 wins
        Assert.Equal(100, second.Volume); // the order of the listeners does not matter
        Assert.Equal(SpatialSound.CenterPan, first.Pan); // the flag branch defers pan to func_800460D4
        Assert.True(first.PanFromListener);
        Assert.Equal(source - far, first.Dx);   // mix->dx0 is listener 0's delta
        Assert.Equal(source - near, first.Dx1); // mix->dx1 is listener 1's delta
    }

    [Fact]
    public void NearListenerAtTheLastAudibleStepKeepsItsResidualVolume()
    {
        // Harness: distances (0x1FFFF, 0x20000) attenuate to 1 and 0; the near listener's 1 wins.
        const int source = 0x40000;
        int near = source - 0x1FFFF, beyond = source - 0x20000;
        Assert.Equal(SpatialSound.MaxAudibleDistance, SpatialSound.ApproxLength2(near - source, 0));
        Assert.Equal(0x20000, SpatialSound.ApproxLength2(beyond - source, 0));
        Assert.Equal(1, SpatialSound.ComputeAttenuation(source, 0, near, 0, HarnessMasterVolume).Volume);
        Assert.False(SpatialSound.ComputeAttenuation(source, 0, beyond, 0, HarnessMasterVolume).Audible);

        var mix = Split(source, near, beyond);
        Assert.True(mix.Audible);
        Assert.Equal(1, mix.Volume);
    }

    [Fact]
    public void BothListenersOutOfRangeAreSilent()
    {
        // Harness: distances (0x20001, 0x20002) reject the mix even though one listener is close
        // to the boundary. This is the both-outside case on its own, not a missing play event.
        const int source = 0x40000;
        int first = source - 0x20001, second = source - 0x20002;
        Assert.Equal(0x20001, SpatialSound.ApproxLength2(first - source, 0));
        Assert.Equal(0x20002, SpatialSound.ApproxLength2(second - source, 0));

        var mix = Split(source, first, second);
        Assert.False(mix.Audible);
        Assert.Equal(0, mix.Volume);
        Assert.Equal(SpatialSound.CenterPan, mix.Pan); // the out-of-range branch forces centre pan
    }

    [Fact]
    public void OneListenerOutOfRangeKeepsTheOtherListenersVolume()
    {
        // Harness: distances (0x20001, 0) stay audible at 100.
        const int source = 0x40000;
        var mix = Split(source, source - 0x20001, source);
        Assert.True(mix.Audible);
        Assert.Equal(100, mix.Volume);
    }

    [Fact]
    public void BothRecordsAtOnePointReduceToTheSingleListenerMix()
    {
        // The mode-1 branch of the same source, so a two-record mix cannot drift from it.
        const int source = 0x40000;
        int listener = source - 0x18000;
        var single = SpatialSound.ComputeAttenuation(source, 0, listener, 0, HarnessMasterVolume);
        var both = Split(source, listener, listener);
        Assert.Equal(single.Audible, both.Audible);
        Assert.Equal(single.Volume, both.Volume);
        Assert.Equal((single.Dx, single.Dz), (both.Dx, both.Dz));
        Assert.Equal(25, both.Volume); // 100 - ((0x18000 * 100) >> 17)
    }

    // ------------------------------------------------ func_800460D4 dual-listener host vectors

    [Fact]
    public void SplitPanSumsPerListenerClampedHalvesAndCapsAt127()
    {
        // leaf_flow_harness.c:717-725: angle 0 leaves X unchanged, matching the stubbed rotation.
        // 0x2000 -> (0x2000 >> 11) + 32 = 36; 0x4000 -> (0x4000 >> 11) + 32 = 40; sum = 76.
        Assert.Equal(76, SpatialSound.ComputeSplitPan(0x2000, 0, 0, 0x4000, 0, 0));

        // leaf_flow_harness.c:729-732: -0x20000 -> -64 + 32 clamps to 0;
        // 0x100000 -> 512 + 32 clamps to 64; 0 + 64 = 64.
        Assert.Equal(64, SpatialSound.ComputeSplitPan(-0x20000, 0, 0, 0x100000, 0, 0));

        // Two saturated positive halves: 64 + 64 = 128 caps at 127 (0x7F).
        Assert.Equal(127, SpatialSound.ComputeSplitPan(0x100000, 0, 0, 0x100000, 0, 0));

        // Two saturated negative halves: 0 + 0 = 0.
        Assert.Equal(0, SpatialSound.ComputeSplitPan(-0x100000, 0, 0, -0x100000, 0, 0));
    }

    [Fact]
    public void ComputePanLeavesAlreadyComputedMixUnchanged()
    {
        // leaf_flow_harness.c:735-740: mix[2] != 0 (PanFromListener == false) skips rotation and leaves mix[1] intact.
        var computed = new SpatialSound.SpatialMix(
            Audible: true, Volume: 0x40, Pan: 0x12, PanFromListener: false,
            Dx: 0x4000, Dz: 0, Dx1: 0x4000, Dz1: 0);
        var result = SpatialSound.ComputePan(computed, listenerAngle: 0x111, secondListenerAngle: 0x222, spatialMode: 2);
        Assert.Equal(computed, result);
        Assert.Equal(0x12, result.Pan);
        Assert.False(result.PanFromListener);

        // Origin (0, 0) cues also set mix[2] = 1 (PanFromListener == false) at CenterPan (64).
        var origin = SpatialSound.ComputeAttenuation(0, 0, 0x1234, 0x5678, -0x4321, 0x2222, 0x40);
        Assert.False(origin.PanFromListener);
        Assert.Equal(origin, SpatialSound.ComputePan(origin, 0x333, 0x777, spatialMode: 2));
    }

    [Fact]
    public void SplitPanRotatesEachDeltaByItsOwnListenerAngle()
    {
        // P1 delta along +Z rotated by +90 deg (0x400) moves to -X; P2 delta along +Z rotated by -90 deg (0xC00) moves to +X.
        int p1OnlyLeft = SpatialSound.ComputeSplitPan(0, 0x10000, 0x400, 0, 0, 0);
        int p2SwingsRight = SpatialSound.ComputeSplitPan(0, 0x10000, 0x400, 0, 0x10000, 0xC00);
        Assert.True(p1OnlyLeft < SpatialSound.CenterPan);
        Assert.Equal(SpatialSound.CenterPan, p2SwingsRight);
        Assert.NotEqual(p1OnlyLeft, p2SwingsRight);
    }

    [ConftFact]
    public void MixerPlayPositionalEffectUsesSplitPanOnlyInSpatialMode2AndKeepsOriginAtCenter()
    {
        var bank = SoundBank.FromMisFile(Conft);
        var mixer = new SoundMixer(bank);
        Assert.NotNull(bank.LookupEffect(0x2F));

        // Mode 2: both deltas and both angles enter ComputeSplitPan.
        mixer.SetSoundSpatialMode(2);
        Assert.True(mixer.PlayPositionalEffect(0x2F, 0x10000, 0x10000,
            0x10000 - 0x2000, 0x10000, 0,
            0x10000 - 0x4000, 0x10000, 0));
        var splitPlay = Assert.Single(mixer.RecentPlays);
        Assert.Equal(76, splitPlay.Pan);

        // Changing only secondListenerAngle changes the recorded pan in mode 2, leaving volume unchanged.
        Assert.True(mixer.PlayPositionalEffect(0x2F, 0x10000, 0x10000,
            0x10000 - 0x2000, 0x10000, 0,
            0x10000 - 0x4000, 0x10000, 0x800));
        var turnedPlay = mixer.RecentPlays[^1];
        Assert.Equal(splitPlay.Volume, turnedPlay.Volume);
        Assert.Equal(60, turnedPlay.Pan); // 36 + ((-0x4000 >> 11) + 32 = 24) = 60

        // Origin (0, 0) stays non-positional at center pan 64 in mode 2.
        Assert.True(mixer.PlayPositionalEffect(0x2F, 0, 0, 0x2000, 0, 0x400, 0x4000, 0, 0xC00));
        Assert.Equal(SpatialSound.CenterPan, mixer.RecentPlays[^1].Pan);

        // Mode 1: falls back to single-listener attenuation & shift-10 pan from listener 0.
        mixer.SetSoundSpatialMode(1);
        // The listener count is set once per frame right before func_800462D0
        // (gRunGameFrameLoop.c:170-172), so the mode-1 cue plays on a later frame. Without that
        // update the CONFT 0x2F bank (unk14 = 3) still holds the three voices above at priority
        // 271..276 and func_80046B04 drops the request (gAllocPrioritySoundVoice.c:70, :80-81).
        mixer.StepTicks(SoundMixer.MaxVoiceUpdateDeltaTicks);
        Assert.True(mixer.PlayPositionalEffect(0x2F, 0x10000, 0x10000,
            0x10000 - 0x2000, 0x10000, 0,
            0x10000 - 0x4000, 0x10000, 0));
        Assert.Equal(72, mixer.RecentPlays[^1].Pan); // (0x2000 >> 10) + 64 = 72
    }

    // ------------------------------------------------ CONFT split-frame producer

    /// <summary>
    /// A live CONFT split session with one free-standing Csac unit of <paramref name="recordId"/>
    /// on the production spawn/scheduler path. The unit's own attack slot acquires the player
    /// record whose team matches its class-4 filter, which the scene publishes for both live
    /// players (LevelSceneArmy.SyncArmyPlayerTarget): record 75 (team 1) engages player 2,
    /// record 77 (team 2) engages player 1. The two player bodies stand at the offsets from the
    /// shooter, so the offsets decide who stays inside the slot's 0x1800 &lt;&lt; 4 target range and
    /// who is left out of it, exactly as the engagement itself does.
    /// </summary>
    private static LevelScene SplitSceneWithUnit(int recordId, (int X, int Z) player1Offset,
        (int X, int Z) player2Offset, out SpawnedCsacUnit unit, out MechBody player2)
    {
        var scene = new LevelScene(Conft) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(recordId, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == recordId));
        Assert.Null(unit.LinkedTurret); // a free-standing unit, not the linked-turret fixture
        Assert.NotNull(unit.ArmyHandler);

        var player1 = scene.Walker!;
        (player1.X, player1.Y, player1.Z) =
            (unit.X + player1Offset.X, unit.Y, unit.Z + player1Offset.Z);
        scene.AttachWalker(player1);
        scene.EnableSecondPlayer();
        player2 = Assert.IsType<MechBody>(scene.SecondPlayer);
        (player2.X, player2.Y, player2.Z) =
            (unit.X + player2Offset.X, unit.Y, unit.Z + player2Offset.Z);
        return scene;
    }

    /// <summary>
    /// Independent retail arithmetic of <c>func_800460D4</c> (<c>gComputeSpatialSoundPan.c:44-48</c>)
    /// over <c>func_8001A578</c> (<c>RetailAngles.SinCos</c>): avoids calling
    /// <see cref="SpatialSound.ComputeSplitPan"/> in the test oracle.
    /// </summary>
    private static int IndependentRetailSplitPan(int sourceX, int sourceZ,
        int listener0X, int listener0Z, int listener0Yaw,
        int listener1X, int listener1Z, int listener1Yaw)
    {
        static int Half(int dx, int dz, int yaw)
        {
            var (sin, cos) = RetailAngles.SinCos(yaw);
            int rx = unchecked((int)(((long)cos * dx) >> 16) - (int)(((long)sin * dz) >> 16));
            return Math.Clamp((rx >> 11) + 32, 0, 64);
        }

        int h0 = Half(sourceX - listener0X, sourceZ - listener0Z, listener0Yaw);
        int h1 = Half(sourceX - listener1X, sourceZ - listener1Z, listener1Yaw);
        return Math.Clamp(h0 + h1, 0, 127);
    }

    /// <summary>
    /// Runs split frames until the unit's own one-shot reaches the mixer. The listener positions and
    /// view yaws of the frame that produced it are snapshotted before each step, because the two
    /// player bodies and chase cameras step after the message-6 fire tail (gRunGameFrameLoop.c:183)
    /// and the port resolves its listeners at the play call.
    /// </summary>
    private static SoundMixer.SoundPlay? RunUntilUnitFire(LevelScene scene, SoundMixer mixer,
        SpawnedCsacUnit unit, int soundId, MechBody player1, MechBody player2,
        out (int X, int Z, int Yaw) player1At, out (int X, int Z, int Yaw) player2At,
        uint p2Flags = 0, int frames = 300)
    {
        player1At = player2At = default;
        for (int tick = 0; tick < frames; tick++)
        {
            player1At = (player1.X, player1.Z, scene.ChaseCamera.CameraYaw & 0xFFF);
            player2At = (player2.X, player2.Z, scene.SecondChaseCamera.CameraYaw & 0xFFF);
            scene.AdvanceSplitFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital, p2Flags, AnalogPad.Digital);
            // The identified one-shot of this producer: the unit's definition sound at its own
            // +0x50/+0x58 (8005F6E8.c:452), which the muzzle part leaves within 0x800 of.
            foreach (var play in mixer.RecentPlays)
            {
                if (play.Kind != SoundMixer.SoundPlayKind.Positional || play.Id != soundId) continue;
                if (play.SourceX != unit.X || Math.Abs(play.SourceZ - unit.Z) > 0x800) continue;
                return play;
            }
        }
        return null;
    }

    [ConftFact]
    public void SplitFrameKeepsTheOneShotAudibleWhileOnlyTheSecondPlayerIsInRange()
    {
        // Record 75 (team 1) engages player 2. Player 1 stands 0x40000 inward (the +X side runs
        // into the mission's world bound), well beyond the 0x1FFFF audible distance.
        var scene = SplitSceneWithUnit(75, (-0x40000, 0), (0x800, 0), out var unit, out var player2);
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        var player1 = scene.Walker!;
        int soundId = unit.ArmyHandler!.Slot.Definition!.W1C;
        Assert.NotEqual(0, soundId);

        var play = RunUntilUnitFire(scene, mixer, unit, soundId, player1, player2,
            out var at1, out var at2);
        Assert.NotNull(play);
        var own = play!.Value;

        // The engagement target is the live second player record, not a test-side listener.
        Assert.Equal(scene.SecondActor!.Id, unit.ArmyHandler.Slot.Target18?.Id);
        // The split frame published the two-listener count (gSetSoundSpatialMode, :184).
        Assert.Equal(2, mixer.SoundSpatialMode);

        // Player 1 is out of range, so the single-listener branch alone silences the source.
        int d0 = SpatialSound.ApproxLength2(own.SourceX - at1.X, own.SourceZ - at1.Z);
        Assert.True(d0 > SpatialSound.MaxAudibleDistance, $"player 1 is only {d0} from the source");
        Assert.False(SpatialSound.ComputeAttenuation(own.SourceX, own.SourceZ,
            at1.X, at1.Z, mixer.MusicVolume).Audible);
        int d1 = SpatialSound.ApproxLength2(own.SourceX - at2.X, own.SourceZ - at2.Z);
        Assert.True(d1 <= SpatialSound.MaxAudibleDistance, $"player 2 is {d1} from the source");

        // func_800458E8 case 2 rescues it at the second record's attenuated volume;
        // func_800460D4 pans from both live listener deltas and view yaws (gRunGameFrameLoop.c:150-168).
        var expected = SpatialSound.ComputeAttenuation(own.SourceX, own.SourceZ,
            at1.X, at1.Z, at2.X, at2.Z, mixer.MusicVolume);
        Assert.True(expected.Audible);
        Assert.True(expected.Volume > 0);
        Assert.Equal(expected.Volume, own.Volume);
        Assert.Equal(
            IndependentRetailSplitPan(own.SourceX, own.SourceZ, at1.X, at1.Z, at1.Yaw, at2.X, at2.Z, at2.Yaw),
            own.Pan);
        Assert.True(own.Started, "the split-volume one-shot started no voice");
        Assert.True(mixer.ActiveVoiceCount > 0, "the one-shot is not audible");
    }

    [ConftFact]
    public void SplitFrameKeepsTheOneShotAudibleWhileOnlyTheFirstPlayerIsInRange()
    {
        // The mirrored order: record 77 (team 2) engages player 1, and player 2 stands 0x40000
        // along +Z, beyond 0x1FFFF. The volume is player 1's, the order-independent half of
        // func_800458E8.c:152.
        var scene = SplitSceneWithUnit(77, (0x800, 0), (0, 0x40000), out var unit, out var player2);
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        var player1 = scene.Walker!;
        int soundId = unit.ArmyHandler!.Slot.Definition!.W1C;

        var play = RunUntilUnitFire(scene, mixer, unit, soundId, player1, player2,
            out var at1, out var at2);
        Assert.NotNull(play);
        var own = play!.Value;
        Assert.Equal(LevelEnemyFire.PlayerViewId, unit.ArmyHandler.Slot.Target18?.Id);

        int d1 = SpatialSound.ApproxLength2(own.SourceX - at2.X, own.SourceZ - at2.Z);
        Assert.True(d1 > SpatialSound.MaxAudibleDistance, $"player 2 is only {d1} from the source");
        Assert.False(SpatialSound.ComputeAttenuation(own.SourceX, own.SourceZ,
            at2.X, at2.Z, mixer.MusicVolume).Audible);

        var expected = SpatialSound.ComputeAttenuation(own.SourceX, own.SourceZ,
            at1.X, at1.Z, at2.X, at2.Z, mixer.MusicVolume);
        Assert.True(expected.Audible);
        Assert.True(expected.Volume > 0);
        Assert.Equal(expected.Volume, own.Volume);
        // func_800460D4 sums both clamped halves rotated by each player's live view yaw.
        Assert.Equal(
            IndependentRetailSplitPan(own.SourceX, own.SourceZ, at1.X, at1.Z, at1.Yaw, at2.X, at2.Z, at2.Yaw),
            own.Pan);
        Assert.NotEqual(SpatialSound.CenterPan, own.Pan);
        Assert.True(own.Started);
    }

    [ConftFact]
    public void SplitFrameChangingOnlySecondPlayerYawUpdatesPanPerRetailArithmeticWithUnchangedVolume()
    {
        static (SoundMixer.SoundPlay Play, (int X, int Z, int Yaw) At1, (int X, int Z, int Yaw) At2)
            RunTurretWithP2Yaw(int p2Yaw)
        {
            var scene = new LevelScene(Conft) { EnableCsacSpawner = true };
            scene.EnableMechMovement();
            scene.EnableFiring();
            var spawner = scene.CsacSpawner!;
            spawner.GatePredicate = (slot, _) => slot.Record.Id == 26;
            Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
            var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
            int soundId = linked.Slot.Definition!.W1C & 0xFF;
            Assert.NotEqual(0, soundId);

            var player1 = scene.Walker!;
            (player1.X, player1.Y, player1.Z, player1.Angle) = (unit.X - 0x4000, unit.Y, unit.Z, 0x100);
            scene.AttachWalker(player1);
            scene.EnableSecondPlayer();
            var player2 = Assert.IsType<MechBody>(scene.SecondPlayer);
            (player2.X, player2.Y, player2.Z, player2.Angle) =
                (unit.X - 0x8000, unit.Y, unit.Z, (ushort)(p2Yaw & 0xFFF));
            scene.SecondChaseCamera.PlaceAtSpawn(player2.X, player2.Y, player2.Z, player2.Angle);

            var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
            scene.SfxMixer = mixer;
            var drone = scene.SkyCaptain!.Drone!;

            for (int tick = 0; tick < 600; tick++)
            {
                drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + 28000;
                drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = unit.Y + 3000;
                drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + 19000;
                var at1 = (player1.X, player1.Z, scene.ChaseCamera.CameraYaw & 0xFFF);
                var at2 = (player2.X, player2.Z, scene.SecondChaseCamera.CameraYaw & 0xFFF);
                scene.AdvanceSplitFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
                foreach (var play in mixer.RecentPlays)
                {
                    if (play.Kind == SoundMixer.SoundPlayKind.Positional && play.Id == soundId
                        && (play.SourceX, play.SourceZ) == (unit.X, unit.Z))
                        return (play, at1, at2);
                }
            }
            Assert.Fail("the linked turret never fired in the split scene");
            return default;
        }

        // Fixed non-origin source, same P1/P2 positions and P1 yaw, distinct view yaws; only P2 yaw changes.
        var (playA, at1A, at2A) = RunTurretWithP2Yaw(0x000);
        var (playB, at1B, at2B) = RunTurretWithP2Yaw(0x800);

        Assert.NotEqual((0, 0), (playA.SourceX, playA.SourceZ));
        Assert.Equal((playA.SourceX, playA.SourceZ), (playB.SourceX, playB.SourceZ));
        Assert.Equal((at1A.X, at1A.Z, at1A.Yaw), (at1B.X, at1B.Z, at1B.Yaw));
        Assert.Equal((at2A.X, at2A.Z), (at2B.X, at2B.Z));
        Assert.NotEqual(at1A.Yaw, at2A.Yaw);
        Assert.NotEqual(at1B.Yaw, at2B.Yaw);
        Assert.NotEqual(at2A.Yaw, at2B.Yaw);

        Assert.True(playA.Started && playB.Started);
        Assert.Equal(playA.Volume, playB.Volume);
        Assert.NotEqual(playA.Pan, playB.Pan);
        Assert.Equal(
            IndependentRetailSplitPan(playA.SourceX, playA.SourceZ, at1A.X, at1A.Z, at1A.Yaw, at2A.X, at2A.Z, at2A.Yaw),
            playA.Pan);
        Assert.Equal(
            IndependentRetailSplitPan(playB.SourceX, playB.SourceZ, at1B.X, at1B.Z, at1B.Yaw, at2B.X, at2B.Z, at2B.Yaw),
            playB.Pan);
    }


    // ------------------------------------------------ todo 227: listener 0 of a rendered split frame

    /// <summary>
    /// The listener state of the frame that produced a rendered split frame's one-shot.
    /// </summary>
    private sealed record RenderedSplitFire(SoundMixer.SoundPlay Play, SoundMixer Mixer,
        (int X, int Z, int Yaw) At1, (int X, int Z, int Yaw) At2, (int X, int Y, int Z) Eye,
        (int X, int Y, int Z) Player1);

    /// <summary>
    /// Player 1's heading of the fixture: the chase camera mirrors it into <c>gCamera+0x20</c>, far
    /// from the 30 degree orbit yaw the drawn view of <see cref="RenderSplit"/> is built from.
    /// </summary>
    private const int Player1Heading = 0x900;

    /// <summary>
    /// The yaw the orbit camera of the drawn view would contribute in 4096-step units:
    /// <c>LevelCamera</c> default yaw 30, preset 0, no shake.
    /// </summary>
    private static int DrawnViewListenerYaw => unchecked((int)Math.Round(30.0 * 4096.0 / 360.0)) & 0xFFF;

    /// <summary>
    /// The split session of <see cref="RunTurretWithP2Yaw"/> around the linked turret of Csac
    /// record 26, with the two player bodies placed <paramref name="player1OffsetX"/> and
    /// <paramref name="player2OffsetX"/> west of the shooter.
    /// </summary>
    private static LevelScene TurretSplitScene(int player1OffsetX, int player2OffsetX,
        out SpawnedCsacUnit unit, out SoundMixer mixer, out int soundId, out MechBody player2)
    {
        var scene = new LevelScene(Conft) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == 26;
        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        soundId = linked.Slot.Definition!.W1C & 0xFF;
        Assert.NotEqual(0, soundId);

        var player1 = scene.Walker!;
        (player1.X, player1.Y, player1.Z, player1.Angle) =
            (unit.X - player1OffsetX, unit.Y, unit.Z, Player1Heading);
        scene.AttachWalker(player1);
        scene.EnableSecondPlayer();
        player2 = Assert.IsType<MechBody>(scene.SecondPlayer);
        (player2.X, player2.Y, player2.Z, player2.Angle) = (unit.X - player2OffsetX, unit.Y, unit.Z, 0);
        scene.SecondChaseCamera.PlaceAtSpawn(player2.X, player2.Y, player2.Z, player2.Angle);

        mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        return scene;
    }

    /// <summary>
    /// One split frame of the turret fixture with the sky captain's drone held inside the turret's
    /// engagement range, as <see cref="RunTurretWithP2Yaw"/> does.
    /// </summary>
    private static void StepTurretFrame(LevelScene scene, SpawnedCsacUnit unit)
    {
        var drone = scene.SkyCaptain!.Drone!;
        drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + 28000;
        drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = unit.Y + 3000;
        drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + 19000;
        scene.AdvanceSplitFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
    }

    /// <summary>The turret's own fire one-shot at its +0x50/+0x58 (8005F6E8.c:452), if it played.</summary>
    private static SoundMixer.SoundPlay? TurretFire(SoundMixer mixer, SpawnedCsacUnit unit, int soundId)
    {
        foreach (var play in mixer.RecentPlays)
        {
            if (play.Kind != SoundMixer.SoundPlayKind.Positional || play.Id != soundId) continue;
            if (play.SourceX != unit.X || Math.Abs(play.SourceZ - unit.Z) > 0x800) continue;
            return play;
        }
        return null;
    }

    /// <summary>
    /// The frame of the turret fixture that plays its one-shot, with a split frame rendered right
    /// before the step that produces it. Pass 1 locates that step without drawing, pass 2 replays
    /// it with the two orbit cameras of <see cref="RenderSplit"/>; drawing does not touch the
    /// simulation. The listener state is snapshotted before the step because the fire tail runs
    /// before the player and camera updates (gRunGameFrameLoop.c:183).
    /// </summary>
    private static RenderedSplitFire? RunRenderedSplitFire(int player1OffsetX, int player2OffsetX,
        int frames = 600)
    {
        int fireTick = -1;
        {
            var scan = TurretSplitScene(player1OffsetX, player2OffsetX, out var scanUnit, out var scanMixer,
                out var scanSoundId, out _);
            for (int tick = 0; tick < frames && fireTick < 0; tick++)
            {
                StepTurretFrame(scan, scanUnit);
                if (TurretFire(scanMixer, scanUnit, scanSoundId) is not null) fireTick = tick;
            }
        }
        if (fireTick < 0) return null;

        var scene = TurretSplitScene(player1OffsetX, player2OffsetX, out var unit, out var mixer, out var soundId,
            out var player2);
        for (int tick = 0; tick < fireTick; tick++) StepTurretFrame(scene, unit);
        var player1 = scene.Walker!;
        var at1 = (player1.X, player1.Z, scene.ChaseCamera.CameraYaw & 0xFFF);
        var at2 = (player2.X, player2.Z, scene.SecondChaseCamera.CameraYaw & 0xFFF);
        var playerAt = scene.MechWorld;
        scene.RenderSplit(new LevelCamera(), new LevelCamera());
        var eye = scene.Eye;
        scene.AdvanceSplitFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        return TurretFire(mixer, unit, soundId) is { } play
            ? new RenderedSplitFire(play, mixer, at1, at2, eye, playerAt)
            : null;
    }

    [ConftFact]
    public void RenderedSplitFramePansPlayerOneByHisOwnChaseCameraYawPerRetailArithmetic()
    {
        // Player 1 stands 0x4000 west of the firing turret, player 2 0x8000 west of it: both inside
        // the 0x18000 target range and the 0x1FFFF audible distance, with different listener legs.
        var run = RunRenderedSplitFire(0x4000, 0x8000);
        Assert.NotNull(run);
        var fire = run!;
        var play = fire.Play;
        var mixer = fire.Mixer;

        // gRunGameFrameLoop.c:151/156 selects each slot's own view record for its listener angle:
        // listener 0 carries player 1's gCamera+0x20, not the orbit yaw of the drawn view.
        Assert.Equal(2, mixer.SoundSpatialMode);
        Assert.NotEqual((play.SourceX, play.SourceZ), (fire.At1.X, fire.At1.Z));
        Assert.NotEqual(DrawnViewListenerYaw, fire.At1.Yaw);
        Assert.Equal(
            IndependentRetailSplitPan(play.SourceX, play.SourceZ, fire.At1.X, fire.At1.Z, fire.At1.Yaw,
                fire.At2.X, fire.At2.Z, fire.At2.Yaw),
            play.Pan);
        Assert.NotEqual(
            IndependentRetailSplitPan(play.SourceX, play.SourceZ, fire.At1.X, fire.At1.Z, DrawnViewListenerYaw,
                fire.At2.X, fire.At2.Z, fire.At2.Yaw),
            play.Pan);
        Assert.NotEqual(
            IndependentRetailSplitPan(play.SourceX, play.SourceZ, fire.At1.X, fire.At1.Z, (fire.At1.Yaw + 0x800) & 0xFFF,
                fire.At2.X, fire.At2.Z, fire.At2.Yaw),
            play.Pan);
        Assert.True(play.Started);
    }

    [ConftFact]
    public void RenderedSplitFrameTakesPlayerOnesListenerPositionFromThePlayerEntity()
    {
        // Same fixture: player 1 is the nearer listener, so the mix volume of func_800458E8 case 2
        // is its own leg (func_800458E8.c:146-153).
        var run = RunRenderedSplitFire(0x4000, 0x8000);
        Assert.NotNull(run);
        var fire = run!;
        var play = fire.Play;

        // gRunGameFrameLoop.c:160-163 stores the player entity's +0x50/+0x58, not the +0x7C eye of
        // the view record the renderer drew from.
        var expected = SpatialSound.ComputeAttenuation(play.SourceX, play.SourceZ,
            fire.At1.X, fire.At1.Z, fire.At2.X, fire.At2.Z, fire.Mixer.MusicVolume);
        Assert.True(expected.Audible);
        Assert.True(expected.Volume > 0);
        Assert.Equal(expected.Volume, play.Volume);

        // The eye of the drawn pass is a different point of the same frame and attenuates to a
        // different volume, so the volume above is not the camera eye's.
        Assert.Equal((fire.Player1.X, fire.Player1.Z), (fire.At1.X, fire.At1.Z));
        Assert.NotEqual((fire.Player1.X, fire.Player1.Z), (fire.Eye.X, fire.Eye.Z));
        var eyeMix = SpatialSound.ComputeAttenuation(play.SourceX, play.SourceZ,
            fire.Eye.X, fire.Eye.Z, fire.At2.X, fire.At2.Z, fire.Mixer.MusicVolume);
        Assert.NotEqual(eyeMix.Volume, expected.Volume);
        Assert.True(play.Started);
    }
}
