using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// TODO 364: solo second-pad input retention through the live <see cref="MenuFlow.Advance"/> path.
/// Retail refreshes both controller ports whatever the player count (gUpdateMappedPadWords.c:32-33
/// via gStepGameplayFrameTime.c:97) and the one-player translate merges the second word's three
/// weapon bits (gTranslatePadButtons.c:101-112; the @leaf 800576A8 solo check of
/// tests/host/leaf_more_harness.c:713-715 maps (0, 0x8E080000) to 0x05400000). The port formerly
/// replaced the second supplied button set with <see cref="PadButtons.None"/> whenever
/// <see cref="LevelScene.SecondPlayer"/> was null, so every second-pad action was dropped before
/// the translator could merge it. These tests drive the real host path - no HeldPadWord fixture,
/// no injected words - and read the mapped word back through <see cref="MenuFlow.MappedPadWord"/>.
/// </summary>
public sealed class SoloSecondPadInputTests
{
    private const uint Down = 116, Enter = 36, PlayerTwoReady = 43;

    /// <summary>
    /// Digital P2 Square+Cross+Circle+Down+Start through PadMapping.Default: Square, Cross and
    /// Circle land on the mapped bits 0x08000000/0x04000000/0x02000000, Down on 0x80000000 and
    /// Start on 0x00080000 (MechInput.MapPadButtons, func_8001E620).
    /// </summary>
    private const uint SecondPadMappedWord = 0x8E080000;

    /// <summary>The solo translate of neutral P1 with that second word (leaf_more_harness.c:713-715).</summary>
    private const uint SoloMergedWord = 0x05400000;

    private static string? FrontEndPath()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (path == null || !File.Exists(path))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return null;
        }
        return path;
    }

    /// <summary>Main menu -> Precinct Assault 1P -> setup -> hub -> zone list -> CONFT loadout -> scene.</summary>
    private static MenuFlow StartConftLevel()
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Enter); // Setup
        flow.HandleKey(Enter); // Hub
        flow.HandleKey(Enter); // Zone list
        flow.HandleKey(Enter); // Loadout (CONFT)
        flow.HandleKey(Enter); // Scene
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level);
        Assert.Null(flow.Level!.SecondPlayer);
        return flow;
    }

    /// <summary>The shipped two-player entry: main menu -> Precinct Assault 2P -> both ready -> CONFT.</summary>
    private static MenuFlow StartCompetitiveConftLevel()
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Enter);              // gSelectPrecinctAssault2P
        flow.HandleKey(Enter);              // P1 ready
        flow.HandleKey(PlayerTwoReady);     // P2 ready -> split hub
        flow.HandleKey(Enter);              // zone list
        flow.HandleKey(Enter);              // loadout (CONFT, Loadout2P)
        flow.HandleKey(Enter);              // P1 confirms its three slots
        flow.HandleKey(PlayerTwoReady);     // P2 confirms -> scene
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level);
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.NotNull(flow.Level!.SecondPlayer);
        return flow;
    }

    [RetailFact]
    public void SoloAdvanceRetainsTheSecondPadWordAndMergesOnlyTheThreeWeaponActions()
    {
        var flow = StartConftLevel();
        const PadButtons secondPad = PadButtons.Square | PadButtons.Cross | PadButtons.Circle
            | PadButtons.Down | PadButtons.Start;

        // Neutral P1, digital P2 with all five buttons: the per-port refresh keeps the second word
        // and the one-player translate merges only its three weapon bits.
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, secondPad, AnalogPad.Digital);
        Assert.Equal(0u, flow.MappedPadWord(0));
        Assert.Equal(SecondPadMappedWord, flow.MappedPadWord(1));
        // The translated word MenuFlow stored before the frame's action masking (LevelScene sets
        // nothing itself): 0x05400000, exactly the @leaf 800576A8 solo expectation.
        Assert.Equal(SoloMergedWord, flow.Level!.HeldPadWord);
        // Down (0x80000000) and Start (0x00080000) sit in the mapped word but do not transfer.
        Assert.Equal(0u, flow.Level.HeldPadWord & 0x80000000u);
        Assert.Equal(0u, flow.Level.HeldPadWord & 0x00080000u);
    }

    [RetailFact]
    public void SoloSecondPadActionsTranslateSeparatelyReleaseAndKeepConcurrentP1Input()
    {
        var flow = StartConftLevel();

        // Each of the three permitted actions alone carries only its own translated bit, the same
        // bit the matching P1 button produces (func_800576A8:76-92 via gWeaponSlotInput.c:42).
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.Square, AnalogPad.Digital);
        Assert.Equal(0x08000000u, flow.MappedPadWord(1));
        Assert.Equal(WeaponInput.PrimaryMask, flow.Level!.HeldPadWord);

        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.Cross, AnalogPad.Digital);
        Assert.Equal(0x04000000u, flow.MappedPadWord(1));
        Assert.Equal(WeaponInput.SecondaryMask, flow.Level.HeldPadWord);

        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.Circle, AnalogPad.Digital);
        Assert.Equal(0x02000000u, flow.MappedPadWord(1));
        Assert.Equal(WeaponInput.WeaponMask, flow.Level.HeldPadWord);

        // Next-frame release: the refreshed second word drops back to zero and nothing lingers.
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
        Assert.Equal(0u, flow.MappedPadWord(1));
        Assert.Equal(0u, flow.Level.HeldPadWord);

        // Concurrent P1 input is preserved and OR-ed with the merged second-pad bit.
        flow.Advance(0.033, PadButtons.Square, AnalogPad.Digital, PadButtons.Cross, AnalogPad.Digital);
        Assert.Equal(WeaponInput.PrimaryMask | WeaponInput.SecondaryMask, flow.Level.HeldPadWord);
    }

    [RetailFact]
    public void SoloSecondPadSquareReachesTheRealSlotZeroUpdateAndConsumesAmmo()
    {
        var flow = StartConftLevel();
        var sounds = new List<WeaponSoundEvent>();
        flow.WeaponSoundTriggered += sounds.Add;
        var weapons = flow.Level!.Weapons!;
        int ammoBefore = weapons.Slots.CounterOf(WeaponSlots.PrimarySlot, out _);
        Assert.True(ammoBefore > 0, "CONFT slot 0 must start stocked");

        // P2 Square alone, held across frames: the merged PrimaryMask bit drives P1's own slot-0
        // update through gWeaponSlotInput (LevelWeapons.cs:496 -> WeaponInput.Poll), not a fixture.
        for (int i = 0; i < 4; i++)
            flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.Square, AnalogPad.Digital);

        Assert.True(weapons.Slots.CounterOf(WeaponSlots.PrimarySlot, out _) < ammoBefore,
            "P2 Square must consume P1 slot-0 ammo");
        // The counter that dropped belongs to P1's own weapon block (flow.Level.Weapons), so the
        // merged bit really reached P1's slot-0 update; the beam's loop-refresh cue carries no owner
        // (LevelWeapons.TryFireSlot), so the slot index is the corroborating evidence here.
        Assert.Contains(sounds, e => e.Slot == WeaponSlots.PrimarySlot);
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
    }

    [RetailFact]
    public void TwoPlayerSessionDoesNotFireP1FromTheSecondPad()
    {
        var flow = StartCompetitiveConftLevel();
        var sounds = new List<WeaponSoundEvent>();
        flow.WeaponSoundTriggered += sounds.Add;
        int p1AmmoBefore = flow.Level!.Weapons!.Slots.CounterOf(WeaponSlots.PrimarySlot, out _);
        int p2AmmoBefore = flow.Level.SecondWeapons!.Slots.CounterOf(WeaponSlots.PrimarySlot, out _);

        // Split translate (players == 2) never merges the second word into P1: P2's Square drives
        // P2's own slot 0 through the split frame's secondFlags, and P1 stays untouched.
        for (int i = 0; i < 4; i++)
            flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.Square, AnalogPad.Digital);

        Assert.Equal(0u, flow.Level.HeldPadWord & WeaponInput.PrimaryMask);
        Assert.NotEqual(0u, flow.Level.SecondHeldPadWord & WeaponInput.PrimaryMask);
        Assert.Equal(p1AmmoBefore, flow.Level.Weapons!.Slots.CounterOf(WeaponSlots.PrimarySlot, out _));
        Assert.True(flow.Level.SecondWeapons!.Slots.CounterOf(WeaponSlots.PrimarySlot, out _) < p2AmmoBefore,
            "P2 Square must still fire P2's own slot 0 in split play");
        // P1's trigger word never carried the fire bit, so its slot-0 update never ran: every slot-0
        // cue below came from P2's own weapon block (the beam loop-refresh cue carries no owner).
        Assert.Contains(sounds, e => e.Slot == WeaponSlots.PrimarySlot);
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
    }

    [RetailFact]
    public void SoloWithoutSecondaryInputKeepsTheOldBehavior()
    {
        var flow = StartConftLevel();

        // No second pad supplied: the retained port-1 word is zero, so the translate is exactly the
        // P1-only word it always was and no weapon action appears from nowhere.
        flow.Advance(0.033, PadButtons.Square, AnalogPad.Digital);
        Assert.Equal(0u, flow.MappedPadWord(1));
        Assert.Equal(WeaponInput.PrimaryMask, flow.Level!.HeldPadWord);

        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
        Assert.Equal(0u, flow.MappedPadWord(1));
        Assert.Equal(0u, flow.Level.HeldPadWord);
    }
}
