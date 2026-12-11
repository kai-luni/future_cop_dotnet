using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 197: the split-volume rule of positional world one-shots.
/// </summary>
/// <remarks>
/// <para>
/// gComputeSpatialSoundAttenuation (func_800458E8) switches on D_8009F734. Its case 2, the count
/// gRunGameFrameLoop.c:143-172 publishes for a two-player frame, measures the source against both
/// D_800A1920 records: it rejects only when <em>both</em> distances exceed 0x1FFFF
/// (func_800458E8.c:147) and mixes at the greater of the two attenuated volumes
/// (func_800458E8.c:152). Volume and audibility only - the pan still comes from record 0 through
/// gComputeSpatialSoundPan, and the 2P origin mix, split pan, tracked loops and the second
/// viewport stay out of scope.
/// </para>
/// <para>
/// The vectors come from tests/host/leaf_runtime_harness.c:1993-2025 of the PS1 reference
/// (@leaf 800458E8, test_spatial_attenuation): with master volume 100, the stubbed distances
/// (0x10000, 0) and the reverse give 100, (0x1FFFF, 0x20000) gives 1, and two out-of-range
/// distances are silent. The harness stubs the distance returns, so every vector here is fed as
/// axis-aligned X deltas whose length is re-checked with the production distance helper
/// (func_8001A074, <see cref="SpatialSound.ApproxLength2"/>).
/// </para>
/// <para>
/// The end-to-end cases drive the real CONFT producer: a free-standing Csac unit fires its
/// definition sound (gFireEntityWeapon.c:451-453) at the live player record it engaged, through
/// AdvanceSplitFrame with both player bodies live in the scene - no listener or mixer state is
/// injected.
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
        Assert.Equal(SpatialSound.CenterPan, first.Pan); // the flag branch leaves the pan to listener 0
        Assert.True(first.PanFromListener);
        Assert.Equal(source - far, first.Dx); // mix->dx0 stays listener 0's delta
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
    /// Runs split frames until the unit's own one-shot reaches the mixer. The listener positions of
    /// the frame that produced it are snapshotted before each step, because the two player bodies
    /// step after the message-6 fire tail (gRunGameFrameLoop.c:183) and the port resolves its
    /// listeners at the play call.
    /// </summary>
    private static SoundMixer.SoundPlay? RunUntilUnitFire(LevelScene scene, SoundMixer mixer,
        SpawnedCsacUnit unit, int soundId, MechBody player1, MechBody player2,
        out (int X, int Z) player1At, out (int X, int Z) player2At, int frames = 300)
    {
        player1At = player2At = default;
        for (int tick = 0; tick < frames; tick++)
        {
            player1At = (player1.X, player1.Z);
            player2At = (player2.X, player2.Z);
            scene.AdvanceSplitFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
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

        // func_800458E8 case 2 rescues it at the second record's attenuated volume.
        var expected = SpatialSound.ComputeAttenuation(own.SourceX, own.SourceZ,
            at1.X, at1.Z, at2.X, at2.Z, mixer.MusicVolume);
        Assert.True(expected.Audible);
        Assert.True(expected.Volume > 0);
        Assert.Equal(expected.Volume, own.Volume);
        Assert.Equal(SpatialSound.ComputePan(expected.Dx, expected.Dz, 0), own.Pan);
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
        // The pan is record 0's delta, so in this order the near listener also pans the voice.
        Assert.Equal(SpatialSound.ComputePan(expected.Dx, expected.Dz, 0), own.Pan);
        Assert.NotEqual(SpatialSound.CenterPan, own.Pan);
        Assert.True(own.Started);
    }
}
