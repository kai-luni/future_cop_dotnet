using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// TODO 372: the tracked speech effect volume limit (D_8009F738 gVolumeLimitSelector).
///
/// C evidence (PS1 b0b3084d): gComputeTrackedVoiceVolume (func_80045050, gComputeTrackedVoiceVolume.c:32-45)
/// calls gEnableHalfVolumeForSoundVoices (func_800452D4, gEnableHalfVolumeForSoundVoices.c:30-35) for a
/// nonzero D_8009F338 word; that sets the selector and refreshes the class-0 list D_8009F74C and the
/// class-2 list D_8009F754 through gUpdateSoundVoiceListMix (func_8004530C, gUpdateSoundVoiceListMix.c:35-43),
/// which skips voices whose saved base byte +0x05 is -1. gStopTrackedSoundVoice (func_80023E84,
/// gStopTrackedSoundVoice.c:62-63) calls gClearVolumeLimitAndRefreshVoices (func_80045370,
/// gClearVolumeLimitAndRefreshVoices.c:32-40), which clears the selector and refreshes the priority list
/// D_8009F744 plus both class lists. Every mix runs through gSetSoundVoiceMixParameters (func_800477D8,
/// gSetSoundVoiceMixParameters.c:36-45): the requested volume is saved as the base +0x05 and halved into
/// the effective +0x04 while the selector is set, so a repeat refresh remixes from the saved base and
/// never halves twice. Harness vectors: tests/host/leaf_flow_harness.c test_voice_volume, test_half_volume,
/// test_list_mix, test_clear_limit, test_voice_mix and tests/host/leaf_a2_harness.c t_sound (@leaf 800477D8:
/// 100 becomes 50, base stays 100).
/// </summary>
public sealed class TrackedSpeechEffectVolumeLimitTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    /// <summary>The 800223B0.c:40-48 channel balance <see cref="SoundMixer"/> applies in ComputeGains,
    /// so the expected gain derives from the adopted effective volume instead of a guessed golden.</summary>
    private static (float Left, float Right) ExpectedGains(int volume, int pan, int leftVolume, int rightVolume)
    {
        int level = Math.Clamp(volume, 0, 127);
        int product = (Math.Clamp(pan, 0, 127) - 64) * level;
        int offset = product >> 6;
        int left = (level - (offset & (-offset >> 31))) * leftVolume >> 7;
        int right = (level + (offset & (product >> 31))) * rightVolume >> 7;
        return (left / 127f * 0.7f, right / 127f * 0.7f);
    }

    /// <summary>Mixes one buffer and requires live samples: the gain assertions alone claim nothing
    /// audible. The test mixes at most four such buffers, so every one-shot stays mid-sample (the
    /// shortest is 7448 frames at a step below 1).</summary>
    private static void AssertNonSilentMix(SoundMixer mixer)
    {
        var pcm = new short[2 * 256];
        mixer.MixInto(pcm);
        Assert.Contains(pcm, s => s != 0);
    }

    private static SoundMixer.ActiveVoice PositionalVoice(SoundMixer mixer, byte bankIndex) =>
        Assert.Single(mixer.ActiveVoices, v => v.Class == 0 && v.BankIndex == bankIndex);

    [ConftFact]
    public void TrackedSpeechLimitHalvesLiveEffectGainsAndTheDeadlineRestoresThem()
    {
        var bank = SoundBank.FromMisFile(Conft);
        var mixer = new SoundMixer(bank);
        var channelEntry = bank.LookupWeaponState(0x28)!;
        var channelSample = Assert.Single(channelEntry.Samples);
        var preEntry = bank.LookupEffect(0x2F)!;
        var preSample = Assert.Single(preEntry.Samples);
        var underEntry = bank.LookupEffect(0x10)!;
        var underSample = Assert.Single(underEntry.Samples);

        // A live positional channel (gAllocPositionalSoundChannel, SoundVoicePoolTests:404-415) and a
        // separate class-1 one-shot (gPlayNonpositionalSoundEffect.c:46), both mixing at full level.
        Assert.Equal(0, mixer.AllocPositionalChannel(0x28, 0x40000001, 0x800, 0, 0, 0, 0));
        Assert.True(mixer.PlayEffect(0x2F));

        // The channel mix PlayPositionalCore derived (func_800458E8 / func_800460D4, single listener).
        var attenuation = SpatialSound.ComputeAttenuation(0x800, 0, 0, 0, mixer.MusicVolume);
        Assert.True(attenuation.Audible);
        int channelBase = attenuation.Volume;
        int channelPan = SpatialSound.ComputePan(attenuation, 0, null, 1).Pan;

        var positional = PositionalVoice(mixer, channelEntry.BankIndex);
        Assert.Equal(channelBase, positional.BaseVolume);
        Assert.Equal(channelBase, positional.Volume);
        var positionalFull = ExpectedGains(channelBase, channelPan, channelSample.LeftVolume, channelSample.RightVolume);
        Assert.Equal(positionalFull.Left, positional.LeftGain);
        Assert.Equal(positionalFull.Right, positional.RightGain);

        var preOneShot = Assert.Single(mixer.ActiveVoices, v => v.Class == 1 && v.BankIndex == preEntry.BankIndex);
        Assert.Equal(0x40, preOneShot.BaseVolume);
        Assert.Equal(0x40, preOneShot.Volume);
        var preFull = ExpectedGains(0x40, 0x40, preSample.LeftVolume, preSample.RightVolume);
        Assert.Equal(preFull.Left, preOneShot.LeftGain);
        AssertNonSilentMix(mixer);

        // Start the tracked speech voice as RetailSoundTests:117-132 does: stream 39, flag 18 clear
        // (D_800A1800 never leaves -1, todo 167) and the SPU base present.
        Assert.Equal(1, mixer.AcquireTrackedSoundVoice(39, 0x4600));
        Assert.False(mixer.TrackedVoiceFlag18);
        Assert.True(mixer.SpuBasePresent);
        Assert.True(mixer.StartTrackedSoundVoice(100));
        Assert.True(mixer.TrackedVoicePlaying);
        Assert.True(mixer.HalfVolumeLimit); // func_800452D4 set D_8009F738
        int deadline = mixer.TrackedVoiceDeadline;
        Assert.Equal(100 + mixer.TrackedVoiceDelay, deadline);

        // On entry gEnableHalfVolumeForSoundVoices walks the class-0 and class-2 lists only: the
        // positional class-0 voice drops to base >> 1 with the base kept in +0x05 ...
        positional = PositionalVoice(mixer, channelEntry.BankIndex);
        Assert.Equal(channelBase, positional.BaseVolume);
        Assert.Equal(channelBase >> 1, positional.Volume);
        var positionalHalf = ExpectedGains(channelBase >> 1, channelPan, channelSample.LeftVolume, channelSample.RightVolume);
        Assert.Equal(positionalHalf.Left, positional.LeftGain);
        Assert.Equal(positionalHalf.Right, positional.RightGain);

        // ... while the already playing class-1 one-shot sits on the priority list D_8009F744, which
        // the entry walk does not touch, so it keeps its full mix.
        preOneShot = Assert.Single(mixer.ActiveVoices, v => v.Class == 1 && v.BankIndex == preEntry.BankIndex);
        Assert.Equal(0x40, preOneShot.Volume);
        Assert.Equal(preFull.Left, preOneShot.LeftGain);

        // The unmodeled hardware voices carry the unset +5 (-1 from gAllocPrioritySoundVoice) and the
        // list walk skips them: the tracked voice itself and the two reserved D_800A1810 handles keep
        // their allocation volume and no gains - they are not live samples.
        var tracked = Assert.Single(mixer.ActiveVoices, v => v.Class == 0 && v.BankIndex == SoundMixer.AnyBankSlot);
        Assert.Equal(-1, tracked.BaseVolume);
        Assert.Equal(0x7F, tracked.Volume);
        Assert.Equal(0f, tracked.LeftGain);
        Assert.Equal(0f, tracked.RightGain);
        foreach (var handle in mixer.ActiveVoices.Where(v => v.Class == 2))
        {
            Assert.Equal(-1, handle.BaseVolume);
            Assert.Equal(0x7F, handle.Volume);
        }

        // A newly mixed effect under the limit uses base >> 1 (gPlayNextBankSample.c:63 through
        // gSetSoundVoiceMixParameters.c:38-42).
        Assert.True(mixer.PlayEffect(0x10));
        var underOneShot = Assert.Single(mixer.ActiveVoices, v => v.Class == 1 && v.BankIndex == underEntry.BankIndex);
        Assert.Equal(0x40, underOneShot.BaseVolume);
        Assert.Equal(0x40 >> 1, underOneShot.Volume);
        var underHalf = ExpectedGains(0x40 >> 1, 0x40, underSample.LeftVolume, underSample.RightVolume);
        Assert.Equal(underHalf.Left, underOneShot.LeftGain);
        Assert.Equal(underHalf.Right, underOneShot.RightGain);

        // A repeated refresh never halves twice: re-running the entry refresh (func_80023F08 re-runs
        // func_80045050 -> func_800452D4) remixes the class-0 voice from its saved base ...
        Assert.True(mixer.StartTrackedSoundVoice(100));
        positional = PositionalVoice(mixer, channelEntry.BankIndex);
        Assert.Equal(channelBase >> 1, positional.Volume);
        Assert.Equal(positionalHalf.Left, positional.LeftGain);

        // ... and so does the per-frame channel remix of gUpdateSoundVoiceAssignments.c:301-302, which
        // re-reads the channel's current attenuated volume as the base each frame.
        mixer.SetAudioPlaybackEnabled(true); // D_8009F739, required by func_800462D0
        mixer.UpdateVoiceAssignments(1, 0, 0, 0);
        mixer.UpdateVoiceAssignments(1, 0, 0, 0);
        positional = PositionalVoice(mixer, channelEntry.BankIndex);
        Assert.Equal(channelBase, positional.BaseVolume);
        Assert.Equal(channelBase >> 1, positional.Volume);
        Assert.Equal(positionalHalf.Left, positional.LeftGain);
        underOneShot = Assert.Single(mixer.ActiveVoices, v => v.Class == 1 && v.BankIndex == underEntry.BankIndex);
        Assert.Equal(0x40 >> 1, underOneShot.Volume);
        AssertNonSilentMix(mixer);

        // The deadline itself is not yet past (gUpdateTrackedSoundVoice.c:70-71 strict <): the voice
        // still plays and the limit still holds while the effects are still playing.
        mixer.UpdateTrackedSoundVoice(deadline);
        Assert.True(mixer.TrackedVoicePlaying);
        Assert.True(mixer.HalfVolumeLimit);
        positional = PositionalVoice(mixer, channelEntry.BankIndex);
        Assert.Equal(channelBase >> 1, positional.Volume);
        AssertNonSilentMix(mixer);

        // One tick later the deadline passes: gStopTrackedSoundVoice runs
        // gClearVolumeLimitAndRefreshVoices, which clears the selector and walks the priority,
        // class-0 and class-2 lists, restoring every saved base as the effective volume.
        mixer.UpdateTrackedSoundVoice(deadline + 1);
        Assert.False(mixer.TrackedVoicePlaying);
        Assert.False(mixer.HalfVolumeLimit);

        positional = PositionalVoice(mixer, channelEntry.BankIndex);
        Assert.Equal(channelBase, positional.BaseVolume);
        Assert.Equal(channelBase, positional.Volume);
        Assert.Equal(positionalFull.Left, positional.LeftGain);
        Assert.Equal(positionalFull.Right, positional.RightGain);

        // The priority voice that was started under the limit is restored too (the clear walk, unlike
        // the entry walk, includes D_8009F744).
        underOneShot = Assert.Single(mixer.ActiveVoices, v => v.Class == 1 && v.BankIndex == underEntry.BankIndex);
        Assert.Equal(0x40, underOneShot.BaseVolume);
        Assert.Equal(0x40, underOneShot.Volume);
        var underFull = ExpectedGains(0x40, 0x40, underSample.LeftVolume, underSample.RightVolume);
        Assert.Equal(underFull.Left, underOneShot.LeftGain);
        Assert.Equal(underFull.Right, underOneShot.RightGain);

        // The pre-limit one-shot never moved, and the tracked voice is released; the reserved handles
        // keep the unset +5 through the clear walk as well.
        preOneShot = Assert.Single(mixer.ActiveVoices, v => v.Class == 1 && v.BankIndex == preEntry.BankIndex);
        Assert.Equal(0x40, preOneShot.Volume);
        Assert.Equal(preFull.Left, preOneShot.LeftGain);
        Assert.DoesNotContain(mixer.ActiveVoices, v => v.Class == 0 && v.BankIndex == SoundMixer.AnyBankSlot);
        foreach (var handle in mixer.ActiveVoices.Where(v => v.Class == 2))
        {
            Assert.Equal(-1, handle.BaseVolume);
            Assert.Equal(0x7F, handle.Volume);
        }
        AssertNonSilentMix(mixer);
    }

    [ConftFact]
    public void ZeroVoiceVolumeSetsNoLimitAndRefreshesNothing()
    {
        var bank = SoundBank.FromMisFile(Conft);
        var mixer = new SoundMixer(bank);
        var channelEntry = bank.LookupWeaponState(0x28)!;
        var channelSample = Assert.Single(channelEntry.Samples);
        mixer.SetVoiceVolume(0); // D_8009F338 = 0 (func_80045294)

        Assert.Equal(0, mixer.AllocPositionalChannel(0x28, 0x40000001, 0x800, 0, 0, 0, 0));
        Assert.True(mixer.PlayEffect(0x2F));
        var attenuation = SpatialSound.ComputeAttenuation(0x800, 0, 0, 0, mixer.MusicVolume);
        int channelBase = attenuation.Volume;
        int channelPan = SpatialSound.ComputePan(attenuation, 0, null, 1).Pan;
        var positionalFull = ExpectedGains(channelBase, channelPan, channelSample.LeftVolume, channelSample.RightVolume);

        // gComputeTrackedVoiceVolume.c:37-43 skips the scaling and the func_800452D4 call at zero
        // volume, so the tracked voice still starts but no limit is set and no list is refreshed.
        Assert.Equal(1, mixer.AcquireTrackedSoundVoice(39, 0x4600));
        Assert.True(mixer.StartTrackedSoundVoice(100));
        Assert.True(mixer.TrackedVoicePlaying);
        Assert.False(mixer.HalfVolumeLimit);

        var positional = PositionalVoice(mixer, channelEntry.BankIndex);
        Assert.Equal(channelBase, positional.BaseVolume);
        Assert.Equal(channelBase, positional.Volume);
        Assert.Equal(positionalFull.Left, positional.LeftGain);
        var preOneShot = Assert.Single(mixer.ActiveVoices, v => v.Class == 1);
        Assert.Equal(0x40, preOneShot.Volume);

        // The stop runs gClearVolumeLimitAndRefreshVoices, whose set-flag gate
        // (gClearVolumeLimitAndRefreshVoices.c:34) walks nothing, so the deadline changes no mix.
        mixer.UpdateTrackedSoundVoice(mixer.TrackedVoiceDeadline + 1);
        Assert.False(mixer.TrackedVoicePlaying);
        Assert.False(mixer.HalfVolumeLimit);
        positional = PositionalVoice(mixer, channelEntry.BankIndex);
        Assert.Equal(channelBase, positional.Volume);
        Assert.Equal(positionalFull.Left, positional.LeftGain);
        preOneShot = Assert.Single(mixer.ActiveVoices, v => v.Class == 1);
        Assert.Equal(0x40, preOneShot.Volume);
        AssertNonSilentMix(mixer);
    }
}
