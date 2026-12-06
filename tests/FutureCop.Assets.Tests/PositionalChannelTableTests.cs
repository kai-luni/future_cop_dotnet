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
}
