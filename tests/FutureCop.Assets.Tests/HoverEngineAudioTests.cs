using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class HoverEngineAudioTests
{
    [ConftFact]
    public void SceneMixesIdleDriveAndLiftUntilTheWalkerMorphFinishes()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var bank = SoundBank.FromMisFile(mission);
        var mixer = new SoundMixer(bank);
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.SfxMixer = mixer; // FcMainMenu attaches its output mixer after constructing the scene.

        Step(MechPlayer.FormChord);
        FinishMorph();
        Assert.Equal(1, scene.Walker!.Form);

        // gTickHoverPhysics selects these tracks; func_80046E88 resolves them through D_800A1830
        // and uses centered full SE volume for the solo player (func_800458E8 with (0, 0)).
        AssertTrack(0, 0x28);
        AssertTrack(0x40000000, 0x29);
        AssertTrack(0x08000000, 0x2A);
        AssertTrack(0, 0x28);

        // gUpdatePlayerFormAndMotion sends 0xFF when the reverse morph finishes, not when it starts.
        Step(MechPlayer.FormChord);
        Assert.Equal(1, scene.Walker.Form);
        // The loop keys on the retained D_800A1810 handle, so the active set is the reserved pair
        // (gInitSoundPools.c:97-101), not a freshly allocated loop voice.
        Assert.Equal(2, mixer.ActiveVoiceCount);
        FinishMorph();
        Assert.Equal(0, scene.Walker.Form);
        // The 0xFF stop keys the handle off but retains it (func_800243F8 queues the key-off,
        // gQueueVoiceChannelRelease.c:29-30), so the pair stays active and silent.
        Assert.Equal(2, mixer.ActiveVoiceCount);
        var silence = new short[1024];
        mixer.MixInto(silence);
        Assert.DoesNotContain(silence, static sample => sample != 0);

        void Step(uint flags = 0) =>
            scene.AdvanceSoloFrame(2 * RetailClock.LocomotionTicks,
                2, flags, AnalogPad.Digital);

        void FinishMorph()
        {
            for (int i = 0; i < 60 && scene.Walker!.Lock != 0; i++) Step();
            Assert.Equal(0, scene.Walker!.Lock);
        }

        void AssertTrack(uint flags, byte track)
        {
            var sample = Assert.Single(bank.LookupWeaponState(track)!.Samples);
            Assert.True(sample.Loops);
            // Use the existing low-table playback as a PCM reference, without advancing its
            // timeout. The scene voice must keep playing even after that timeout would expire.
            var reference = new SoundMixer(bank);
            Assert.True(reference.RefreshWeaponLoop(track));

            Step(flags);
            Assert.Equal(2, mixer.ActiveVoiceCount); // the reserved pair; the loop keys on stream 0's handle
            Assert.Equal(0, mixer.ActiveWeaponLoopCount);
            AssertPcm(1024);
            mixer.StepTicks(1);
            mixer.StepTicks(SoundMixer.WeaponLoopRefreshTicks);
            Step(flags); // Same track: another update must not reset the sample position.
            AssertPcm(2 * ((int)Math.Ceiling(sample.Pcm.Length * mixer.OutputSampleRate / sample.SampleRateHz) + 1024));

            void AssertPcm(int frames)
            {
                var actual = new short[frames * 2];
                var expected = new short[actual.Length];
                mixer.MixInto(actual);
                reference.MixInto(expected);
                Assert.Contains(actual, static value => value != 0);
                Assert.Equal(expected, actual);
            }
        }
    }
}
