using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// gAllocPositionalSoundChannel (func_80045678) resolves its sound id in D_800A1830 with limit 0x47
/// (gAllocPositionalSoundChannel.c:56-59), not in the one-shot table D_800A1880 of
/// gPlayPositionalSoundEffect. Below 0x46 the two CONFT tables differ.
/// </summary>
public sealed class PositionalChannelTableTests
{
    [ConftFact]
    public void AllocPositionalChannel_ResolvesTheIdInD_800A1830()
    {
        var bank = SoundBank.FromMisFile(LevelSceneRetirementTests.FindMission()!);
        // 0x28: present in D_800A1830, absent from D_800A1880.
        Assert.NotNull(bank.LookupWeaponState(0x28));
        Assert.Null(bank.LookupEffect(0x28));
        // 0x01: absent from D_800A1830, present in D_800A1880.
        Assert.Null(bank.LookupWeaponState(0x01));
        Assert.NotNull(bank.LookupEffect(0x01));

        var mixer = new SoundMixer(bank);
        Assert.Equal(0, mixer.AllocPositionalChannel(0x28, 0x40000001, 0x800, 0, 0, 0, 0));
        Assert.Equal((0x40000001, (byte)0x28), mixer.PositionalChannel(0));
        Assert.True(mixer.ActiveVoiceCount > 0);

        int voices = mixer.ActiveVoiceCount;
        Assert.Equal(-1, mixer.AllocPositionalChannel(0x01, 0x40000002, 0x800, 0, 0, 0, 0));
        Assert.Null(mixer.PositionalChannel(1));
        // The 0xFF slot returns -1 without a voice (gAllocPositionalSoundChannel.c:57-59, :73-74).
        Assert.Equal(voices, mixer.ActiveVoiceCount);
    }

    [ConftFact]
    public void StopPositionalChannel_InvalidAndRepeatedStopsLeaveOtherAllocationsAlive()
    {
        var bank = SoundBank.FromMisFile(LevelSceneRetirementTests.FindMission()!);
        var mixer = new SoundMixer(bank);

        // Audible tracked channel: the 0x800 source is inside MaxAudibleDistance (0x1FFFF,
        // func_800458E8), so the allocation starts a voice on slot 0.
        Assert.Equal(0, mixer.AllocPositionalChannel(0x28, 0x40000001, 0x800, 0, 0, 0, 0));
        // Second, distinct owner on slot 1; the 0x50000 source is beyond MaxAudibleDistance,
        // so the channel is allocated but silent with no voice.
        Assert.Equal(1, mixer.AllocPositionalChannel(0x28, 0x40000002, 0x50000, 0, 0, 0, 0));
        Assert.Equal((0x40000001, (byte)0x28), mixer.PositionalChannel(0));
        Assert.True(mixer.IsPositionalChannelActive(0, 0, 0, 0));
        Assert.Equal((0x40000002, (byte)0x28), mixer.PositionalChannel(1));
        Assert.False(mixer.IsPositionalChannelActive(1, 0, 0, 0));
        // The audible channel's voice plus the two reserved D_800A1810 handles
        // (gInitSoundPools.c:97-101).
        Assert.Equal(3, mixer.ActiveVoiceCount);

        // gStopSoundChannelByIndex (func_800457B8) aborts on a negative index before
        // touching the table (gStopSoundChannelByIndex.c:52-54); no channel or voice moves.
        mixer.StopPositionalChannel(-1);
        Assert.Equal((0x40000001, (byte)0x28), mixer.PositionalChannel(0));
        Assert.Equal((0x40000002, (byte)0x28), mixer.PositionalChannel(1));
        Assert.Equal(3, mixer.ActiveVoiceCount);

        // An index at the 0x1E table size selects no channel either.
        mixer.StopPositionalChannel(SoundMixer.MaxPositionalChannels);
        Assert.Equal((0x40000001, (byte)0x28), mixer.PositionalChannel(0));
        Assert.Equal((0x40000002, (byte)0x28), mixer.PositionalChannel(1));
        Assert.Equal(3, mixer.ActiveVoiceCount);

        // Stopping the audible channel clears its id, releases its voice and unlinks only
        // its own slot (gStopSoundChannelByIndex.c:56-62).
        mixer.StopPositionalChannel(0);
        Assert.Null(mixer.PositionalChannel(0));
        Assert.Equal(2, mixer.ActiveVoiceCount);
        // The second owner's allocation is untouched by the stop.
        Assert.Equal((0x40000002, (byte)0x28), mixer.PositionalChannel(1));
        Assert.False(mixer.IsPositionalChannelActive(1, 0, 0, 0));

        // Repeating the stop on the freed slot before reuse aborts on id == -1
        // (gStopSoundChannelByIndex.c:55-58); the second owner stays alive.
        mixer.StopPositionalChannel(0);
        mixer.StopPositionalChannel(-1);
        Assert.Null(mixer.PositionalChannel(0));
        Assert.Equal((0x40000002, (byte)0x28), mixer.PositionalChannel(1));
        Assert.Equal(2, mixer.ActiveVoiceCount);
    }

    [ConftFact]
    public void StopPositionalChannel_FreesAllocatedSilentSlotAndMakesItReusable()
    {
        var bank = SoundBank.FromMisFile(LevelSceneRetirementTests.FindMission()!);
        var mixer = new SoundMixer(bank);

        Assert.Equal(0, mixer.AllocPositionalChannel(0x28, 0x40000001, 0x800, 0, 0, 0, 0));
        Assert.Equal(1, mixer.AllocPositionalChannel(0x28, 0x40000002, 0x50000, 0, 0, 0, 0));
        // Fixture audit: the two sources really differ in audibility (func_800458E8), then
        // slot 0 is allocated and audible with a voice, slot 1 is allocated but silent
        // (no voice), each under a distinct owner key.
        Assert.True(SpatialSound.ComputeAttenuation(0x800, 0, 0, 0, 0x7F).Audible);
        Assert.False(SpatialSound.ComputeAttenuation(0x50000, 0, 0, 0, 0x7F).Audible);
        Assert.True(mixer.IsPositionalChannelActive(0, 0, 0, 0));
        Assert.False(mixer.IsPositionalChannelActive(1, 0, 0, 0));
        int voices = mixer.ActiveVoiceCount;
        Assert.Equal(3, voices); // the audible channel's voice + the 2 reserved handles (gInitSoundPools.c:97-101)

        // Stopping the silent channel frees it through the unk28 == 0 path: no voice is
        // released, but the slot is cleared and unlinked (gStopSoundChannelByIndex.c:59-61).
        mixer.StopPositionalChannel(1);
        Assert.Null(mixer.PositionalChannel(1));
        // The audible owner keeps its allocation and its voice.
        Assert.Equal((0x40000001, (byte)0x28), mixer.PositionalChannel(0));
        Assert.True(mixer.IsPositionalChannelActive(0, 0, 0, 0));
        Assert.Equal(voices, mixer.ActiveVoiceCount);

        // Repeating the stop on the freed silent slot before any reuse aborts on id == -1
        // (gStopSoundChannelByIndex.c:56-58): the audible channel and its voice are untouched.
        mixer.StopPositionalChannel(1);
        Assert.Null(mixer.PositionalChannel(1));
        Assert.Equal((0x40000001, (byte)0x28), mixer.PositionalChannel(0));
        Assert.True(mixer.IsPositionalChannelActive(0, 0, 0, 0));
        Assert.Equal(voices, mixer.ActiveVoiceCount);

        // The freed slot is reusable: the next allocation reclaims the lowest free index.
        Assert.Equal(1, mixer.AllocPositionalChannel(0x28, 0x40000003, 0x800, 0, 0, 0, 0));
        Assert.Equal((0x40000003, (byte)0x28), mixer.PositionalChannel(1));
        Assert.Equal((0x40000001, (byte)0x28), mixer.PositionalChannel(0));
        Assert.Equal(voices + 1, mixer.ActiveVoiceCount);
    }
}
