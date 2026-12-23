using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 91 residual (a): a true two-listener split-pan frame for the hover loops. Retail attaches
/// the loop on the emitting entity's own stream slot - gSetEntityLoopingSound.c:52 selects
/// D_800A1810[object-&gt;info-&gt;stream], the +0xC1 slot byte gInitPlayerUnit.c:189-190 stores - and
/// both player units tick the hover path in a two-viewport frame (gRunSessionFrame.c:228 broadcasts
/// message 6 to every entity; gUpdatePlayerEntity.c:248-259 runs func_80055988 for c1 &lt; 2, i.e.
/// slots 0 and 1; gUpdatePlayerFormAndMotion.c:271-275 dispatches to gTickHoverPhysics, whose :234
/// calls gSetEntityLoopingSound). The frame loop publishes two listeners
/// (gRunGameFrameLoop.c:158-170: gSetPositionAngleEntry per live player, then
/// gSetSoundSpatialMode(work) with work == 2), so the (0, 0) origin mix of
/// gComputeSpatialSoundAttenuation.c:69-87 pans each loop by its owner's +0xC1 byte: mode 0 hard
/// left (pan 0), mode 1 hard right (pan 127).
/// </summary>
/// <remarks>
/// The port wires this through the shared <see cref="FutureCop.Game.Mech.MechWorld"/>: the split
/// frame steps the second body on port 1 (<see cref="LevelScene.AdvanceSplitFrame"/> ->
/// StepSecondPlayer -> MechPlayer.Update, LevelScene.cs:3921-3922,4151-4190), MechHover.cs:61 calls
/// SetLoopingSound(o.Port, anim), and the LoopingSound hook of LevelScene.AttachWalker
/// (LevelScene.cs:3389-3394) resolves the owner from the stream slot (PlayerEntityOf,
/// LevelScene.cs:3728-3734) and forwards its SlotC1 byte as ownerMode to
/// SoundMixer.SetEntityLoop (SoundMixer.cs:1122-1157), which pans through
/// SpatialSound.ComputeOrigin (SpatialSound.cs:161-176) once AdvanceFrame published
/// D_8009F734 == 2 (LevelScene.cs:2008). AttachWalker's port-0 reject (LevelScene.cs:3299) guards
/// the walker-world attach only; the second player enters through EnableSecondPlayer /
/// AttachSecondPlayer (body.Port = 1, LevelScene.cs:2581), so it is not on the hover-loop attach
/// path. OwnerCueSplitPanTests already covers P2's loop hard right with P1 a silent walker; these
/// cases pin the per-owner pan with both loops live in one frame.
/// </remarks>
public sealed class HoverLoopTwoListenerTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    private static LevelScene StartSplitScene(out SoundMixer mixer)
    {
        string mission = Conft;
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableSecondPlayer();
        mixer = new SoundMixer(SoundBank.FromMisFile(mission));
        scene.SfxMixer = mixer;
        StepSplit(scene, flags: 0, secondFlags: 0);
        Assert.Equal(2, mixer.SoundSpatialMode);   // gRunGameFrameLoop.c:170, D_8009F734 == 2
        Assert.True(mixer.StereoSoundMode);        // D_8009F730 from gInitSoundState (func_80044F8C)
        return scene;
    }

    private static void StepSplit(LevelScene scene, uint flags, uint secondFlags) =>
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, flags, AnalogPad.Digital,
            secondFlags, AnalogPad.Digital);

    private static void FinishMorph(LevelScene scene, MechBody body, uint flags, uint secondFlags)
    {
        StepSplit(scene, flags, secondFlags);
        for (int i = 0; i < 60 && body.Lock != 0; i++)
            StepSplit(scene, flags: 0, secondFlags: 0);
        Assert.Equal(0, body.Lock);
        Assert.Equal(1, body.Form);
    }

    /// <summary>
    /// Player 1 morphs to hover in the split frame while player 2 stays a silent walker: the loop
    /// keys on the retained D_800A1810[0] handle and the origin mix pans it by P1's +0xC1 byte 0 -
    /// hard left (gComputeSpatialSoundAttenuation.c:74), so the right channel stays exactly zero.
    /// </summary>
    [ConftFact]
    public void FirstPlayerHoverLoopPansHardLeftOfTheSplitMix()
    {
        var scene = StartSplitScene(out var mixer);
        var first = Assert.IsType<MechBody>(scene.Walker);
        Assert.Equal(0, first.Port);               // D_8009FA58[0], info +0xC1 == 0
        FinishMorph(scene, first, MechPlayer.FormChord, secondFlags: 0);

        var world = scene.WalkerWorld!;
        for (int i = 0; i < 10 && !world.StreamPlaying[0]; i++)
            StepSplit(scene, flags: 0, secondFlags: 0);
        Assert.True(world.StreamPlaying[0]);
        Assert.Equal(0x28, world.LoopingTracks[0]); // the idle drive track of gTickHoverPhysics
        Assert.False(world.StreamPlaying[1]);       // P2 never left the walker form

        // Drain the morph one-shots so the mix carries the retained pair only.
        mixer.MixInto(new short[65536]);
        Assert.Equal(2, mixer.ActiveVoiceCount);    // the reserved pair (gInitSoundPools.c:97-101)

        var pcm = new short[8192];
        mixer.MixInto(pcm);
        long left = 0, right = 0;
        for (int i = 0; i < pcm.Length; i += 2)
        {
            left += Math.Abs((int)pcm[i]);
            right += Math.Abs((int)pcm[i + 1]);
        }
        Assert.True(left > 0, "no audible left channel from P1's hover loop");
        Assert.Equal(0, right); // hard-left pan: the right gain is exactly zero
    }

    /// <summary>
    /// Both players hover in the same split frame, each loop on its own retained handle
    /// (D_800A1810[0] and [1]) and each panned by its own owner byte. One frame re-keys both
    /// handles on distinct tracks - P1 drive 0x29, P2 lift 0x2A (gTickHoverPhysics.c:200-224) -
    /// resetting both sample positions to 0 (the stop-then-start order of
    /// gSetEntityLoopingSound.c:56-65); the mixed left channel must then equal a reference of
    /// track 0x29 at the mode-0 pan (0) and the right channel a reference of track 0x2A at the
    /// mode-1 pan (127), each mixed for the same frame count from position 0. A centred or swapped
    /// pan puts the wrong track (or both) in a channel and fails the comparison.
    /// </summary>
    [ConftFact]
    public void BothHoverLoopsPanByTheirOwnOwnerByteInTheSplitFrame()
    {
        var scene = StartSplitScene(out var mixer);
        var first = Assert.IsType<MechBody>(scene.Walker);
        var second = Assert.IsType<MechBody>(scene.SecondPlayer);
        Assert.Equal(0, first.Port);
        Assert.Equal(1, second.Port);              // gInitPlayerUnit.c:189-190 slot byte
        Assert.Equal((byte)0, Assert.IsType<PlayerUnit>(scene.PlayerUnit).SlotC1);
        Assert.Equal((byte)1, Assert.IsType<PlayerUnit>(scene.SecondPlayerUnit).SlotC1);

        // func_800588D4 runs per entity (gUpdatePlayerEntity.c:256-259, c1 < 2): both chords in
        // one frame, then both morphs finish.
        StepSplit(scene, MechPlayer.FormChord, MechPlayer.FormChord);
        for (int i = 0; i < 60 && (first.Lock != 0 || second.Lock != 0); i++)
            StepSplit(scene, flags: 0, secondFlags: 0);
        Assert.Equal(0, first.Lock);
        Assert.Equal(0, second.Lock);
        Assert.Equal(1, first.Form);
        Assert.Equal(1, second.Form);

        var world = scene.WalkerWorld!;
        for (int i = 0; i < 10 && !(world.StreamPlaying[0] && world.StreamPlaying[1]); i++)
            StepSplit(scene, flags: 0, secondFlags: 0);
        Assert.True(world.StreamPlaying[0]);
        Assert.True(world.StreamPlaying[1]);
        Assert.Equal(0x28, world.LoopingTracks[0]);
        Assert.Equal(0x28, world.LoopingTracks[1]);

        // Drain the morph one-shots so the comparison mix carries the retained pair only.
        mixer.MixInto(new short[65536]);
        Assert.Equal(2, mixer.ActiveVoiceCount);

        // Re-key both handles on distinct tracks in one frame; each start resets its sample
        // position to 0 (SoundMixer.SetEntityLoop, SoundMixer.cs:1150-1153).
        StepSplit(scene, 0x40000000, 0x08000000);  // P1 drive -> 0x29, P2 lift -> 0x2A
        Assert.Equal(0x29, world.LoopingTracks[0]);
        Assert.Equal(0x2A, world.LoopingTracks[1]);
        Assert.Equal(2, mixer.ActiveVoiceCount);   // the frame queued no one-shot

        // The C arithmetic the mix is asserted against (gComputeSpatialSoundAttenuation.c:69-87),
        // evaluated at the listener count and stereo flag this split frame published.
        int level = mixer.MusicVolume;
        Assert.Equal(0, SpatialSound.ComputeOrigin(level, 0, mixer.SoundSpatialMode,
            mixer.StereoSoundMode).Pan);           // mode 0 -> pan 0 (:74)
        Assert.Equal(127, SpatialSound.ComputeOrigin(level, 1, mixer.SoundSpatialMode,
            mixer.StereoSoundMode).Pan);           // mode 1 -> pan 127 (:77)

        const int frames = 4096;
        var actual = new short[frames * 2];
        mixer.MixInto(actual);

        // References: the same tracks on the retained handles with the explicit pans the C
        // arithmetic yields, from position 0, for the same frame count.
        var refLeft = new SoundMixer(SoundBank.FromMisFile(Conft));
        refLeft.SetEntityLoop(0, 0x29, volume: level, pan: 0);
        var refRight = new SoundMixer(SoundBank.FromMisFile(Conft));
        refRight.SetEntityLoop(1, 0x2A, volume: level, pan: 127);
        var expectedLeft = new short[frames * 2];
        var expectedRight = new short[frames * 2];
        refLeft.MixInto(expectedLeft);
        refRight.MixInto(expectedRight);

        long left = 0, right = 0;
        for (int i = 0; i < frames; i++)
        {
            // P1's loop and only P1's loop in the left channel, hard left...
            Assert.Equal(expectedLeft[2 * i], actual[2 * i]);
            Assert.Equal(0, expectedLeft[2 * i + 1]);   // pan 0: right gain exactly zero
            // ...and P2's loop and only P2's loop in the right channel, hard right.
            Assert.Equal(expectedRight[2 * i + 1], actual[2 * i + 1]);
            Assert.Equal(0, expectedRight[2 * i]);      // pan 127: left gain exactly zero
            left += Math.Abs((int)actual[2 * i]);
            right += Math.Abs((int)actual[2 * i + 1]);
        }
        Assert.True(left > 0, "no audible left channel from P1's hover loop");
        Assert.True(right > 0, "no audible right channel from P2's hover loop");
    }
}
