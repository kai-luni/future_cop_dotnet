using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 243: the per-frame tracked-channel pass of gUpdateSoundVoiceAssignments (func_800462D0,
/// gUpdateSoundVoiceAssignments.c:236-351) in a two-player split session.
/// </summary>
/// <remarks>
/// <para>
/// The C measures every queued channel with gComputeSpatialSoundAttenuation (func_800458E8). Its
/// case 2 (gComputeSpatialSoundAttenuation.c:125-161) reads both D_800A1920 listener records: the
/// channel is dropped only when <em>both</em> 2D distances exceed 0x1FFFF (:146), the mix keeps the
/// greater of the two attenuated volumes (:153) and retains both relative vectors (:150-158).
/// gComputeSpatialSoundPan (func_800460D4, gComputeSpatialSoundPan.c:44-48) then rotates each delta
/// by its own listener yaw and sums the two clamped [0, 0x40] halves into [0, 0x7F].
/// </para>
/// <para>
/// The alloc/position entries (gAllocPositionalSoundChannel, gSetSoundChannelPosition) reach the
/// same case-2 function in retail but take one listener in the port; that is the same defect on
/// another call site and stays outside this todo. These regressions drive the production frame
/// (LevelScene.AdvanceSplitFrame) and the per-frame mixer entry only.
/// </para>
/// </remarks>
public sealed class TrackedChannelSplitMixTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    /// <summary>The tracked channel table takes the weapon-state record id (D_800A1830).</summary>
    private const byte TrackedSoundId = 0x28;

    /// <summary>
    /// gComputeSpatialSoundAttenuation case 2 (:153) at the D_8009F330 master volume gInitSoundState
    /// sets (0x40): RAW(d) = 0x40 - ((min(d, 0x20000) * 0x40) &gt;&gt; 17).
    /// </summary>
    private static int RetailAttenuation(int distance) =>
        distance <= SpatialSound.AttenuationFullRange
            ? 0x40 - ((distance * 0x40) >> 17)
            : 0x40 - ((SpatialSound.AttenuationFullRange * 0x40) >> 17);

    private static LevelScene SplitScene(out SoundMixer mixer)
    {
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableSecondPlayer();
        mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        // The two listener records of this session: player 1 at the world origin, player 2 where the
        // test puts it. Both view yaws are zero, so each delta passes func_8001A578 unchanged.
        scene.SoundListener = () => (0, 0, 0);
        return scene;
    }

    [ConftFact]
    public void SplitFrameKeepsATrackedChannelOnlyTheSecondListenerCanHear()
    {
        const int sourceX = 0x30000; // beyond MaxAudibleDistance (0x1FFFF) of player 1
        var scene = SplitScene(out var mixer);
        scene.SecondSoundListener = () => (sourceX, 0, 0);
        Assert.Equal(0, mixer.SoundSpatialMode); // gInitSoundState leaves the count at 0

        int channel = scene.ObjectRegistry.AllocPositionalSoundChannel!(TrackedSoundId, 0x40000001, sourceX, 0);
        Assert.Equal(0, channel);
        // The alloc entry still mixes against player 1 alone (out of scope), so the channel is
        // tracked but silent before the frame.
        Assert.Empty(mixer.ActiveVoices.Where(v => v.OwnerChannel == channel));

        scene.AdvanceSplitFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        // gRunGameFrameLoop.c:184 publishes two listeners for the split frame (LevelScene.cs:1364).
        Assert.Equal(2, mixer.SoundSpatialMode);
        // func_800462D0:249-253 keeps the channel, because listener 1 is at the source.
        var voice = Assert.Single(mixer.ActiveVoices.Where(v => v.OwnerChannel == channel));
        Assert.Equal(RetailAttenuation(0), voice.Volume);
        Assert.Equal(0x40, voice.Volume);
        Assert.True(voice.Priority > 0, $"channel {channel} lost its priority in the split frame");

        // Dropping the second listener (the pre-fix call) leaves priority 0, so the same pass
        // releases the voice: that is the divergence this todo removes.
        mixer.UpdateVoiceAssignments(RetailClock.TicksPerFrame, 0, 0, 0);
        Assert.DoesNotContain(mixer.ActiveVoices, v => v.OwnerChannel == channel);
    }

    [ConftFact]
    public void SplitFrameMixesATrackedChannelAtTheGreaterOfBothAttenuations()
    {
        // Player 1 hears the source at 0x10000, player 2 at 0x8000: the greater attenuated volume
        // (func_800458E8.c:153) is player 2's. The channel's voice already runs, so the pass only
        // rewrites its gains and priority: priority = volume + (slot unk13 << 4)
        // (gUpdateSoundVoiceAssignments.c:250-252) identifies the volume it mixed at.
        const int sourceX = 0x10000;
        var scene = SplitScene(out var mixer);
        scene.SecondSoundListener = () => (0x18000, 0, 0);

        int channel = scene.ObjectRegistry.AllocPositionalSoundChannel!(TrackedSoundId, 0x40000001, sourceX, 0);
        Assert.Equal(0, channel);
        var allocated = Assert.Single(mixer.ActiveVoices.Where(v => v.OwnerChannel == channel));
        Assert.Equal(RetailAttenuation(0x10000), allocated.Volume);

        scene.AdvanceSplitFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        Assert.Equal(0x20, RetailAttenuation(0x10000)); // player 1's attenuation stays 0x20
        Assert.Equal(0x30, RetailAttenuation(0x8000));  // player 2's is greater and wins
        var mixed = Assert.Single(mixer.ActiveVoices.Where(v => v.OwnerChannel == channel));
        Assert.Equal(allocated.Priority + 0x30 - 0x20, mixed.Priority);

        // The single-listener pass returns the channel to player 1's attenuation.
        mixer.UpdateVoiceAssignments(RetailClock.TicksPerFrame, 0, 0, 0);
        Assert.Equal(allocated.Priority,
            Assert.Single(mixer.ActiveVoices.Where(v => v.OwnerChannel == channel)).Priority);
    }

    [ConftFact]
    public void SplitFramePansATrackedChannelFromBothListenerDeltas()
    {
        // Player 1 rotates the listener delta (0x10000, 0) to half pan 0x40, player 2 the delta
        // (-0x8000, 0) to 0x10; func_800460D4 sums them to 0x50, while the single-listener branch
        // would clamp (0x10000 >> 10) + 0x40 to 0x7F and leave the left channel silent. The
        // rendered balance identifies which branch ran.
        const int sourceX = 0x10000;
        var scene = SplitScene(out var mixer);
        scene.SecondSoundListener = () => (0x18000, 0, 0);

        int channel = scene.ObjectRegistry.AllocPositionalSoundChannel!(TrackedSoundId, 0x40000001, sourceX, 0);
        Assert.Equal(0, channel);
        var allocated = Assert.Single(mixer.ActiveVoices.Where(v => v.OwnerChannel == channel));
        scene.AdvanceSplitFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Single(mixer.ActiveVoices.Where(v => v.OwnerChannel == channel));
        // The pan is computed at the greater attenuation (0x30), the one the priority shows.
        Assert.Equal(allocated.Priority + 0x30 - 0x20,
            Assert.Single(mixer.ActiveVoices.Where(v => v.OwnerChannel == channel)).Priority);

        var rendered = new short[64 * 2];
        mixer.MixInto(rendered);
        int left = rendered.Where((_, i) => (i & 1) == 0).Sum(v => Math.Abs((int)v));
        int right = rendered.Where((_, i) => (i & 1) != 0).Sum(v => Math.Abs((int)v));
        Assert.True(left > 0 && right > 0, $"split pan 0x50 must keep both channels: {left}/{right}");

        // Gain ratio of gComputeStereoVoiceLevels (800223B0.c:40-48) at volume 0x30:
        // pan 0x50 -> offset 0x0C -> (0x30 - 0x0C) / 0x30; pan 0x7F -> offset 0x2F -> 0x01 / 0x30.
        Assert.InRange((double)left / right, ((0x30 - 0x0C) / (double)0x30) - 0.05,
            ((0x30 - 0x0C) / (double)0x30) + 0.05);
    }
}
