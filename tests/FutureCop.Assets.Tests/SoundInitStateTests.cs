using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 176: the retail sound-state initialiser gInitSoundState (func_80044F8C) as the mixer's
/// initial state. It calls gSetStereoSoundMode(1), gSetSoundSpatialMode(0), gSetSfxVolume(0x40),
/// gSetVagmVolumeSetting(0x40), gSetVoiceVolume(0x40) and gInitSoundPools(), then sets
/// gVolumeLevels[0] = -1, gStreamAudioFlag = 0 and gSoundProcessingEnabled = 1
/// (tests/host/leaf_spu_r3_harness.c test_80044F8C, marker @leaf 80044F8C). Every SFX voice -
/// non-positional through gPlaySpatialSoundBankSlot(0, 0, ...) and positional through
/// func_80047284 - gets its volume from gComputeSpatialSoundAttenuation (func_800458E8), which
/// reads the D_8009F330 word the SFX setter wrote, never the 0x7F mixer maximum.
/// </summary>
public sealed class SoundInitStateTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;
    private static SoundBank ConftBank() => SoundBank.FromMisFile(Conft);

    // ------------------------------------------------ @leaf 80044F8C sequence

    [ConftFact]
    public void InitSoundState_ReproducesTheSixCallSequenceAndTheThreeFlags()
    {
        var mixer = new SoundMixer(ConftBank());
        // The constructor ran the initialiser: all three volume words sit at 0x40.
        Assert.Equal(new[] { "func_800451B4", "func_800451EC", "func_800451F8", "func_80045238", "func_80045294", "func_800453B8" },
            mixer.InitSoundStateCalls);
        Assert.Equal(0x40, mixer.MusicVolume);
        Assert.Equal(0x40, mixer.VagmVolumeSetting);
        Assert.Equal(0x40, mixer.VoiceVolumeBase);
        Assert.True(mixer.StereoSoundMode);
        Assert.Equal(0, mixer.SoundSpatialMode);
        Assert.Equal(-1, mixer.VolumeLevelsHead);
        Assert.False(mixer.StreamAudioFlag);
        Assert.True(mixer.SoundProcessingEnabled);

        // Like the C harness (gVolumeLevels[0] = 0x77, flags 0xAA / 0x55 before the call), the
        // options setters can move the words; the initialiser puts every one of them back.
        mixer.SetSfxVolume(0x7F);
        mixer.SetVagmVolumeSetting(0);
        mixer.SetVoiceVolume(0x11);
        mixer.SetStereoSoundMode(0);
        mixer.SetSoundSpatialMode(2);
        Assert.NotEqual(0x40, mixer.MusicVolume);
        Assert.True(mixer.PlayEffect(63));
        int playedGeneration = mixer.ActiveVoices[^1].Generation;

        mixer.InitSoundState();

        Assert.Equal(0x40, mixer.MusicVolume);
        Assert.Equal(0x40, mixer.VagmVolumeSetting);
        Assert.Equal(0x40, mixer.VoiceVolumeBase);
        Assert.True(mixer.StereoSoundMode);
        Assert.Equal(0, mixer.SoundSpatialMode);
        Assert.Equal(-1, mixer.VolumeLevelsHead);
        Assert.False(mixer.StreamAudioFlag);
        Assert.True(mixer.SoundProcessingEnabled);
        // gInitSoundPools re-links the whole pool and re-reserves the two D_800A1810 handles
        // (gInitSoundPools.c:97-101): the voice started before the re-init is gone and only the
        // freshly reserved pair remains active.
        Assert.Equal(2, mixer.ActiveVoiceCount);
        Assert.DoesNotContain(mixer.ActiveVoices, v => v.Generation == playedGeneration);
        Assert.All(mixer.ActiveVoices, v => Assert.Equal(2, v.Class));
    }

    // ------------------------------------------------ @leaf 800453B8 re-init with a live tracked voice

    [Fact]
    public void InitSoundState_DoesNotStopALiveTrackedVoiceAndClearsTheVolumeLimit()
    {
        // gInitSoundPools.c:72-104 calls no tracked stop - func_80023E84 is called only by
        // gSoundHaltAllVoices.c:70 - and sets gVolumeLimitSelector = 0 unconditionally (:103),
        // not under the flag18 condition of gStopTrackedSoundVoice.c:62-64.
        var mixer = new SoundMixer();
        int marks = 0;
        mixer.TrackedVoiceStopped = () => marks++; // the gMarkPortraitVoiceStopped tail, :68
        Assert.Equal(1, mixer.AcquireTrackedSoundVoice(39, 0x4600));
        Assert.True(mixer.StartTrackedSoundVoice(100));
        Assert.True(mixer.TrackedVoicePlaying);
        Assert.True(mixer.HalfVolumeLimit); // func_800452D4 set D_8009F738 = 1

        mixer.InitSoundState();

        Assert.Equal(0, marks);                 // no func_80023E84 reached from the re-init
        Assert.False(mixer.HalfVolumeLimit);    // gInitSoundPools.c:103 gVolumeLimitSelector = 0
        Assert.True(mixer.TrackedVoicePlaying); // the handle state is untouched by gInitSoundPools
    }

    // ------------------------------------------------ the three clamps

    [ConftTheory]
    [InlineData(-1, 0)]
    [InlineData(int.MinValue, 0)]
    [InlineData(0, 0)]
    [InlineData(0x40, 0x40)]
    [InlineData(0x7F, 0x7F)]
    [InlineData(0x80, 0x7F)]
    [InlineData(0x7FFFFFFF, 0x7F)]
    public void VolumeSetters_ClampNegativeToZeroAnd0x80AndAboveTo0x7F(int input, int expected)
    {
        // gSetSfxVolume.c:33-41, gSetVagmVolumeSetting and gSetVoiceVolume share the identical
        // three-way store (volume, 0x7F, 0).
        var mixer = new SoundMixer(ConftBank());
        mixer.SetSfxVolume(input);
        mixer.SetVagmVolumeSetting(input);
        mixer.SetVoiceVolume(input);
        Assert.Equal(expected, mixer.MusicVolume);
        Assert.Equal(expected, mixer.VagmVolumeSetting);
        Assert.Equal(expected, mixer.VoiceVolumeBase);
    }

    [ConftFact]
    public void SfxVolumeWordIsTheBoundOfEveryMixerEntryThatDefaultsItsVolume()
    {
        var mixer = new SoundMixer(ConftBank());
        mixer.SetSfxVolume(0x20);
        Assert.True(mixer.PlayEffect(63));
        Assert.True(mixer.PlayHigh(0x47));
        Assert.True(mixer.RefreshWeaponLoop(0x1A));
        Assert.Equal(0x20, Assert.Single(mixer.RecentPlays, p => p.Kind == SoundMixer.SoundPlayKind.Effect).Volume);
        Assert.Equal(0x20, Assert.Single(mixer.RecentPlays, p => p.Kind == SoundMixer.SoundPlayKind.High).Volume);
        mixer.StopAll();
        // The positional entries take the word as their attenuation bound (func_800458E8 bound).
        Assert.True(mixer.PlayPositionalEffect(0x2F, 0x800, 0, 0, 0, 0));
        Assert.Equal(SpatialSound.ComputeAttenuation(0x800, 0, 0, 0, 0x20).Volume, mixer.LastPlay!.Value.Volume);
        Assert.Equal(0, mixer.AllocPositionalChannel(0x28, 0x40000001, 0, 0, 0, 0, 0));
        Assert.Equal(0x20, mixer.LastPlay!.Value.Volume); // a (0, 0) channel source: the full word
        Assert.True(mixer.IsPositionalChannelActive(0, 0, 0, 0));
    }

    // ------------------------------------------------ production scene entries

    [ConftFact]
    public void SceneNonpositionalPlay_UsesTheInitialisedSfxVolumeNotTheMixerMaximum()
    {
        // gPlayPendingSessionSoundEffect -> func_80046C84(id, 0) -> gPlaySpatialSoundBankSlot(0, 0)
        // -> func_800458E8 at (0, 0): mix->volume = D_8009F330, which func_80044F8C set to 0x40.
        var scene = new LevelScene(Conft) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var mixer = new SoundMixer(ConftBank());
        scene.SfxMixer = mixer;

        scene.PlaySessionSfx(63); // SfxPurchaseAccepted resolves in CONFT

        var play = Assert.Single(mixer.RecentPlays);
        Assert.Equal(SoundMixer.SoundPlayKind.Effect, play.Kind);
        Assert.True(play.Started);
        Assert.Equal(0x40, play.Volume);
        Assert.NotEqual(0x7F, play.Volume);
    }

    [ConftFact]
    public void ScenePositionalPlay_AttenuatesAgainstTheInitialisedSfxVolumeAndCutsOffAtTheRetailRange()
    {
        // func_800458E8 case 1 against the 0x40 word: scaled = (d0 * 0x40) >> 17, volume = 0x40 - scaled.
        var cases = new[]
        {
            (Offset: 0x0, Volume: 0x40, Started: true),      // at the listener: the full D_8009F330 word
            (Offset: 0x10000, Volume: 0x20, Started: true),  // half range: scaled = 0x10000 >> 11 = 0x20
            (Offset: 0x1FFFF, Volume: 0x01, Started: true),  // last audible unit: scaled = 0x1FFFF >> 11 = 63
            (Offset: 0x20000, Volume: 0x00, Started: false), // C cut-off (d0 > 0x1FFFF): volume 0, no voice
        };
        foreach (var (listenerOffset, expectedVolume, expectedStarted) in cases)
        {
            var scene = new LevelScene(Conft);
            scene.EnableObjectives();
            var mixer = new SoundMixer(ConftBank());
            scene.SfxMixer = mixer;
            // CONFT record 143: Flags 0x42 (voice), Voice 84, Spin 0, at (700672, 839674).
            var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 143);
            Assert.Equal((byte)0, prop.Spin);
            var (sx, sz) = prop.SoundPosition();
            int ground = LevelGround.Height(scene.Map, prop.X, 0x100000, prop.Z, out _);
            scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
            scene.SoundListener = () => (sx + listenerOffset, sz, 0);

            scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

            var play = Assert.Single(mixer.RecentPlays, p =>
                p.Kind == SoundMixer.SoundPlayKind.Positional && p.SourceX == sx && p.SourceZ == sz);
            Assert.Equal(prop.Voice, play.Id);
            Assert.True(expectedStarted == play.Started, $"offset 0x{listenerOffset:X}: started {play.Started}");
            Assert.True(expectedVolume == play.Volume, $"offset 0x{listenerOffset:X}: volume {play.Volume}, expected {expectedVolume}");
        }
    }
}
