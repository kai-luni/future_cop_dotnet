using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 220: the non-positional origin mix of gComputeSpatialSoundAttenuation (func_800458E8,
/// <c>gComputeSpatialSoundAttenuation.c:88-101</c>) pans a player's effect by the owner entity's
/// signed data +0xC1 mode byte in the split stereo frame, and centres every ownerless effect.
/// </summary>
/// <remarks>
/// <para>
/// gRetirePlayerUnit.c:100 passes the retiring entity as the effect's owner; func_80046C84
/// (gPlayNonpositionalSoundEffect) forwards it as gPlaySpatialSoundBankSlot's arg3 entity pointer
/// (gPlayNonpositionalSoundEffect.c:46) and that slot hands it to func_800458E8 as <c>extra</c>
/// (gPlaySpatialSoundBankSlot.c:79-85). The (0, 0) branch of func_800458E8 reads the mode byte
/// through <c>extra-&gt;data</c> (+0xAC -&gt; +0xC1) and only for D_8009F734 == 2 with D_8009F730
/// set: mode 0 is hard left (0), mode 1 is hard right (0x7F), any other mode stays centred (0x40).
/// </para>
/// <para>
/// The vectors come from tests/host/leaf_runtime_harness.c:1965-1991 (@leaf 800458E8,
/// test_spatial_attenuation): full master volume, no distance query, and mix-&gt;flag = 1 so
/// gComputeSpatialSoundPan (gComputeSpatialSoundPan.c:40-55) leaves the pan untouched.
/// </para>
/// </remarks>
public sealed class OriginPanTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    /// <summary>D_8009F330 word the host harness sets for the transferred vectors.</summary>
    private const int HarnessMasterVolume = 100;

    // ------------------------------------------------ func_800458E8 origin vectors

    [Fact]
    public void OriginVectorPansByTheOwnerModeOnlyInTheStereoTwoListenerFrame()
    {
        // leaf_runtime_harness.c:1976-1982: stereo 2P (spatial mode 2, pan flag set), full volume.
        var left = SpatialSound.ComputeOrigin(HarnessMasterVolume, (sbyte)0, 2, stereoSoundMode: true);
        Assert.True(left.Audible);
        Assert.Equal(HarnessMasterVolume, left.Volume);   // mix->volume = D_8009F330
        Assert.Equal(0, left.Pan);                        // mode 0 pans hard left
        Assert.False(left.PanFromListener);               // mix->flag = 1
        Assert.Equal((0, 0), (left.Dx, left.Dz));         // no distance calculation

        var right = SpatialSound.ComputeOrigin(HarnessMasterVolume, (sbyte)1, 2, stereoSoundMode: true);
        Assert.Equal(HarnessMasterVolume, right.Volume);
        Assert.Equal(127, right.Pan);                     // mode 1 pans hard right
        Assert.False(right.PanFromListener);

        // leaf_runtime_harness.c:1984-1985: any other mode (signed byte) stays centred.
        foreach (sbyte mode in new sbyte[] { 2, 3, 0x40, -1, -128 })
            Assert.Equal(SpatialSound.CenterPan,
                SpatialSound.ComputeOrigin(HarnessMasterVolume, mode, 2, stereoSoundMode: true).Pan);
    }

    [Fact]
    public void OriginVectorStaysCentredWithoutAnOwnerWithoutStereoOrInSolo()
    {
        // leaf_runtime_harness.c:1986-1987: arg3 == 0 (no entity) falls back to centre.
        Assert.Equal(SpatialSound.CenterPan,
            SpatialSound.ComputeOrigin(HarnessMasterVolume, null, 2, stereoSoundMode: true).Pan);

        // D_8009F730 == 0: the C requires the stereo pan flag, so the mode byte is not read.
        Assert.Equal(SpatialSound.CenterPan,
            SpatialSound.ComputeOrigin(HarnessMasterVolume, (sbyte)0, 2, stereoSoundMode: false).Pan);
        Assert.Equal(SpatialSound.CenterPan,
            SpatialSound.ComputeOrigin(HarnessMasterVolume, (sbyte)1, 2, stereoSoundMode: false).Pan);

        // D_8009F734 != 2: the one-listener frame has no per-player split, so it is centred.
        foreach (int spatialMode in new[] { 0, 1, 3 })
        {
            Assert.Equal(SpatialSound.CenterPan,
                SpatialSound.ComputeOrigin(HarnessMasterVolume, (sbyte)0, spatialMode, stereoSoundMode: true).Pan);
            Assert.Equal(SpatialSound.CenterPan,
                SpatialSound.ComputeOrigin(HarnessMasterVolume, (sbyte)1, spatialMode, stereoSoundMode: true).Pan);
        }

        // The origin mix is audible whatever the owner is: full volume keeps the voice alive.
        Assert.Equal(HarnessMasterVolume,
            SpatialSound.ComputeOrigin(HarnessMasterVolume, null, 1, stereoSoundMode: false).Volume);
    }

    [Fact]
    public void OriginPanIsNotRecomputedByTheSpatialPanStep()
    {
        // leaf_flow_harness.c:735-740: mix[2] != 0 skips gComputeSpatialSoundPan's rotation.
        var origin = SpatialSound.ComputeOrigin(HarnessMasterVolume, (sbyte)1, 2, stereoSoundMode: true);
        Assert.Equal(origin, SpatialSound.ComputePan(origin, 0x111, 0x222, spatialMode: 2));
        Assert.Equal(127, SpatialSound.ComputePan(origin, 0x111, 0x222, spatialMode: 2).Pan);
    }

    // ------------------------------------------------ gPlaySpatialSoundBankSlot / func_80046C84

    [ConftFact]
    public void MixerPlayEffectForOwnerAppliesTheOriginPanOnlyInStereoTwoListenerFrames()
    {
        var bank = SoundBank.FromMisFile(Conft);
        Assert.NotNull(bank.LookupEffect(PlayerUnit.DeathSound));
        var mixer = new SoundMixer(bank);
        // gInitSoundState (func_80044F8C): stereo on (D_8009F730) and the D_8009F330 word at 0x40.
        Assert.True(mixer.StereoSoundMode);
        int full = mixer.MusicVolume;

        mixer.SetSoundSpatialMode(2);
        Assert.True(mixer.PlayEffectForOwner(PlayerUnit.DeathSound, (sbyte)0));
        var left = mixer.RecentPlays[^1];
        Assert.Equal(SoundMixer.SoundPlayKind.Effect, left.Kind);
        Assert.Equal(PlayerUnit.DeathSound, left.Id);
        Assert.True(left.Started);
        Assert.Equal(full, left.Volume);          // mix->volume = the D_8009F330 word
        Assert.Equal(0, left.Pan);                 // owner mode 0
        Assert.Equal((0, 0), (left.SourceX, left.SourceZ)); // non-positional, no source position

        Assert.True(mixer.PlayEffectForOwner(PlayerUnit.DeathSound, (sbyte)1));
        Assert.Equal(127, mixer.RecentPlays[^1].Pan);

        // func_80046B04 (gAllocPrioritySoundVoice.c:70, :80-81): the CONFT death-sound bank caps at
        // unk14 = 2 voices, both at 0x40 + (7 << 4) + 0x64 = 276; a third request in the same frame
        // (priority 176) does not outrank the bank head, so retail starts no voice for it.
        Assert.False(mixer.PlayEffectForOwner(PlayerUnit.DeathSound, (sbyte)2));
        // The two held one-shots plus the two reserved D_800A1810 handles (gInitSoundPools.c:97-101).
        Assert.Equal(4, mixer.ActiveVoiceCount);
        // Each later cue plays on a later frame: one func_800462D0 update (clamped to 0x12C ticks,
        // gUpdateSoundVoiceAssignments.c:153-173, :216-225) decays the held voices below the request.
        void NextFrame() => mixer.StepTicks(SoundMixer.MaxVoiceUpdateDeltaTicks);

        NextFrame();
        Assert.True(mixer.PlayEffectForOwner(PlayerUnit.DeathSound, (sbyte)2));
        Assert.Equal(SpatialSound.CenterPan, mixer.RecentPlays[^1].Pan);

        // No owner: the anonymous non-positional entry keeps the centre pan.
        NextFrame();
        Assert.True(mixer.PlayEffectForOwner(PlayerUnit.DeathSound, null));
        Assert.Equal(SpatialSound.CenterPan, mixer.RecentPlays[^1].Pan);

        // D_8009F730 == 0 turns the per-owner pan off.
        mixer.SetStereoSoundMode(0);
        NextFrame();
        Assert.True(mixer.PlayEffectForOwner(PlayerUnit.DeathSound, (sbyte)0));
        Assert.Equal(SpatialSound.CenterPan, mixer.RecentPlays[^1].Pan);
        mixer.SetStereoSoundMode(1);

        // A one-listener frame (solo) stays centred even with the owner and stereo on.
        mixer.SetSoundSpatialMode(1);
        NextFrame();
        Assert.True(mixer.PlayEffectForOwner(PlayerUnit.DeathSound, (sbyte)1));
        Assert.Equal(SpatialSound.CenterPan, mixer.RecentPlays[^1].Pan);
    }

    // ------------------------------------------------ the split scene's death path

    private static void StepSplit(LevelScene scene) =>
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

    private static SoundMixer.SoundPlay FirstRetirementDeathCue(bool secondPlayer, out int masterVolume)
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableSecondPlayer();
        var mixer = new SoundMixer(SoundBank.FromMisFile(mission));
        scene.SfxMixer = mixer;
        // An active split frame publishes D_8009F734 = 2 (gRunGameFrameLoop.c:161-184); the mixer's
        // D_8009F730 stays at its gInitSoundState value 1.
        StepSplit(scene);
        Assert.Equal(1, scene.CsacSpawner!.SessionActive);
        Assert.Equal(2, mixer.SoundSpatialMode);
        Assert.True(mixer.StereoSoundMode);

        var unit = secondPlayer ? scene.SecondPlayerUnit! : scene.PlayerUnit!;
        Assert.Equal(secondPlayer ? (byte)1 : (byte)0, unit.SlotC1);  // info +0xC1 side byte
        Assert.Equal(0, unit.DeathCount);

        int before = mixer.RecentPlays.Count;
        unit.ApplyHit(unit.Health + 1, 0);                             // 80058210.c:101-102
        Assert.True(unit.Health < 0);
        // gProcessDeferredEntityUpdates (8004CE04.c:59-60) sends message 4, the player handler's
        // gRetirePlayerUnit (func_80058D78) retires it and plays cue 0x41 with the entity as owner.
        scene.Entities!.ProcessDeferredUpdate(unit);
        Assert.Equal(1, unit.DeathCount);

        masterVolume = mixer.MusicVolume;
        return Assert.Single(mixer.RecentPlays.Skip(before), p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == PlayerUnit.DeathSound);
    }

    [ConftFact]
    public void PlayerOneFirstRetirementPansTheDeathCueHardLeftOfTheSplitMix()
    {
        var play = FirstRetirementDeathCue(secondPlayer: false, out int masterVolume);
        Assert.True(play.Started, "the death cue did not reach a mixer voice");
        Assert.Equal(0, play.Pan);   // mode 0, func_800458E8.c:96-98
        Assert.Equal((0, 0), (play.SourceX, play.SourceZ));
        Assert.Equal(masterVolume, play.Volume);  // full D_8009F330 volume, no attenuation
    }

    [ConftFact]
    public void PlayerTwoFirstRetirementPansTheDeathCueHardRightOfTheSplitMix()
    {
        var play = FirstRetirementDeathCue(secondPlayer: true, out int masterVolume);
        Assert.True(play.Started, "the death cue did not reach a mixer voice");
        Assert.Equal(127, play.Pan); // mode 1, func_800458E8.c:99-101
        Assert.Equal((0, 0), (play.SourceX, play.SourceZ));
        Assert.Equal(masterVolume, play.Volume);
    }

    [ConftFact]
    public void SoloRetirementKeepsTheDeathCueCentred()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var mixer = new SoundMixer(SoundBank.FromMisFile(mission));
        scene.SfxMixer = mixer;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(1, mixer.SoundSpatialMode);   // one live listener record

        var unit = scene.PlayerUnit!;
        int before = mixer.RecentPlays.Count;
        unit.ApplyHit(unit.Health + 1, 0);
        scene.Entities!.ProcessDeferredUpdate(unit);
        Assert.Equal(1, unit.DeathCount);

        var play = Assert.Single(mixer.RecentPlays.Skip(before), p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == PlayerUnit.DeathSound);
        Assert.Equal(SpatialSound.CenterPan, play.Pan);
    }
}
