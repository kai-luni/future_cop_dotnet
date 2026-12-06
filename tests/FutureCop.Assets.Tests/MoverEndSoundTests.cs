using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 132: the end sound of the type-25 scripted mover, gStepMoverObject.c:217-224 (func_8002F30C,
/// reached through gHandleMoverEntityMsg message 6). The whole chain runs on the production path of
/// a retail UN scene: the loader places the mover (gInitMoverObject, func_8002EED8), the script
/// command 0x50 arrives through the scene's gSendCommandByTag hook (the callback RPNS op 56 calls,
/// 80069D68.c:382-384), the step arms the +0x21 loop sound, the active-set cull starts the loop
/// channel and sets flag 0x400000 (gCullActiveEntitiesSolo.c:150-157), and the stopping step stops
/// the channel, clears the flag and plays the +0xA4 end sound once.
/// </summary>
public sealed class MoverEndSoundTests
{
    private const int UnGateId = 348;

    private static string Un()
    {
        string? disc = LevelTerrainTests.FindDisc();
        Assert.NotNull(disc);
        string mis = Path.Combine(disc!, "CW", "UN.MIS");
        Assert.True(File.Exists(mis), mis);
        return mis;
    }

    private static void Frame(LevelScene scene)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, PadButtons.None, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = PadButtons.None;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, translated, AnalogPad.Digital);
    }

    [RetailFact]
    public void ScriptedMoverStartsItsLoopChannelAndPlaysTheEndSoundOnceWhenItStops()
    {
        string mis = Un();
        var scene = new LevelScene(mis);
        scene.EnableObjectives();
        // Retail record UN 348: mode 4 (sweep of the second angle), options 0 (at rest at the start
        // angle 0), sweep to 800, loop sound +0x21 = 0x5E, end sound +0x27 = 0x5F
        // (gInitMoverObject.c:132-148, :160-161).
        var mover = Assert.Single(scene.ObjectRegistry.Movers, m => m.Record.Id == UnGateId);
        Assert.Equal(4, mover.Mode);
        Assert.Equal(0, mover.Options);
        Assert.Equal(0x5E, mover.StartSound);
        Assert.Equal(0x5F, mover.EndSound);
        Assert.Equal(0, mover.Direction);
        Assert.Equal((0, 0, 800), (mover.StartX, mover.StartY, mover.EndX));
        Assert.Contains(mover, scene.ObjectRegistry.LiveObjects.Entries);

        var bank = SoundBank.FromMisFile(mis);
        Assert.NotNull(bank.LookupWeaponState(mover.StartSound));
        Assert.NotNull(bank.LookupEffect(mover.EndSound));
        var mixer = new SoundMixer(bank);
        scene.SfxMixer = mixer;
        scene.SoundListener = () => (mover.X + 0x800, mover.Z, 0);
        int ground = LevelGround.Height(scene.Map, mover.X, 0x100000, mover.Z, out _);
        // The mission's own walker, moved beside the gate so the cull keeps it within the 0x21FFF
        // loop-channel radius (gCullActiveEntitiesSolo.c:146).
        scene.EnableMechMovement();
        var walker = Assert.IsType<MechBody>(scene.Walker);
        (walker.X, walker.Y, walker.Z) = (mover.X + 0x1000, ground, mover.Z);

        // At rest at its start angle: no loop sound is armed, the cull starts nothing, no end sound.
        Frame(scene);
        Frame(scene);
        Assert.Equal(0, mover.SoundState);
        Assert.Equal(0u, mover.ObjectFlags & MoverObject.LoopChannelFlag);
        Assert.DoesNotContain(mixer.RecentPlays, p => p.Id == mover.EndSound);

        // Script command 0x50 with argument 1 sends it toward the end angle.
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        Assert.NotNull(pads.VmState.OnCommandByTag);
        pads.VmState.OnCommandByTag!(UnGateId, MoverObject.DirectionCommand, 1);
        Frame(scene); // the step consumes 0x50, moves and arms +0x21 (gStepMoverObject.c:208-210)
        Assert.Equal(1, mover.Direction);
        Assert.NotEqual(0, mover.StartY);
        Assert.Equal(mover.StartSound, mover.SoundState);
        Frame(scene); // the cull of the next frame starts the loop channel and latches 0x400000
        Assert.NotEqual(0u, mover.ObjectFlags & MoverObject.LoopChannelFlag);
        Assert.InRange(mover.SoundChannel, 0, SoundMixer.PositionalChannelCount - 1);
        Assert.Equal((mover.Id, mover.StartSound), mixer.PositionalChannel(mover.SoundChannel));
        int channel = mover.SoundChannel;

        int before = mixer.RecentPlays.Count;
        int frames = 0;
        while (mover.StartY != mover.EndX && frames++ < 600)
        {
            Assert.DoesNotContain(mixer.RecentPlays.Skip(before), p => p.Id == mover.EndSound);
            Frame(scene);
        }
        Assert.Equal(mover.EndX, mover.StartY);
        // The step that found the target unchanged ran the stop branch; the arrival frame itself
        // still counts as moving, so give it the one frame retail needs.
        Frame(scene);

        // gStepMoverObject.c:218-222: +0x21 cleared, the channel stopped, the flag cleared, then the
        // end sound positionally at the mover's x/z with channel -1.
        Assert.Equal(0, mover.SoundState);
        Assert.Equal(0u, mover.ObjectFlags & MoverObject.LoopChannelFlag);
        Assert.Null(mixer.PositionalChannel(channel));
        var end = Assert.Single(mixer.RecentPlays.Skip(before), p => p.Id == mover.EndSound);
        Assert.Equal(SoundMixer.SoundPlayKind.Positional, end.Kind);
        Assert.Equal((mover.X, mover.Z), (end.SourceX, end.SourceZ));
        Assert.True(end.Started, "the end sound did not reach a mixer voice");
        Assert.Equal(SpatialSound.ComputePan(-0x800, 0, 0), end.Pan);

        // Played once: the cleared latch keeps later frames silent.
        for (int i = 0; i < 5; i++) Frame(scene);
        Assert.Single(mixer.RecentPlays.Skip(before), p => p.Id == mover.EndSound);
        Assert.Null(mixer.PositionalChannel(channel));
    }
}
