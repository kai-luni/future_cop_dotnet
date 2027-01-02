using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Active per-port controller presets through the live <see cref="MenuFlow"/> host path
/// (docs/todo/148): the confirmed selection of func_8007BFCC
/// (src/game/boot-frontend/gApplyControllerPreset.c) must reach the gameplay input word that
/// MenuFlow.Advance polls with, while the other port and the raw analog axes stay untouched.
/// The expected actions are the translated-word masks of <see cref="WeaponInput"/>
/// (func_800576A8:76-92 via gWeaponSlotInput.c:42: slot 0 on 0x04000000, slot 1 on
/// 0x00400000, the slot-2 weapon button on 0x01000000), never the port's own output. The
/// clamp boundaries and the other-port preservation follow the @leaf 8007BFCC check in
/// tests/host/leaf_fewmore_a_harness.c:371-390.
/// </summary>
public sealed class MenuFlowControllerPresetTests
{
    private const uint Down = 116, Enter = 36;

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
        return flow;
    }

    private static uint[] Masks(PadMapping m) => Enumerable.Range(0, 14).Select(m.Mask).ToArray();

    [RetailFact]
    public void BasePathSendsTheDefaultActionAndAConfirmedPresetSendsAnotherOnTheSamePort()
    {
        var flow = StartConftLevel();
        var sounds = new List<WeaponSoundEvent>();
        flow.WeaponSoundTriggered += sounds.Add;

        // Boot state (func_80076A2C applies preset 0 to both ports): Square is the slot-0 fire
        // button, translated bit 0x04000000 (WeaponInput.PrimaryMask, gWeaponSlotInput.c:42), and
        // the slot-0 trigger really runs - CONFT slot 0 is the beam weapon (id 0x00).
        flow.Advance(0.033, PadButtons.Square, AnalogPad.Digital);
        Assert.Equal(WeaponInput.PrimaryMask, flow.Level!.HeldPadWord & WeaponInput.PrimaryMask);
        Assert.Equal(0u, flow.Level.HeldPadWord & WeaponInput.WeaponMask);
        flow.Advance(0.033, PadButtons.Square, AnalogPad.Digital);
        Assert.Contains(sounds, e => e.Slot == 0);
        sounds.Clear();
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);

        // Preset 2 swaps Square and Circle (D_8009BFD4 preset 2, the PadMapping.Preset comment):
        // the confirmed selection lands on the gameplay word, so the same Square button now
        // carries Circle's original slot-2 weapon trigger (0x01000000) and no longer the slot-0
        // fire bit. Two held frames reach the slot-2 fire phase (WeaponInput.PhaseHeld == 3).
        flow.ApplyControllerPreset(0, 2);
        Assert.Equal(2, flow.ControllerPresetIndex(0));
        flow.Advance(0.033, PadButtons.Square, AnalogPad.Digital);
        flow.Advance(0.033, PadButtons.Square, AnalogPad.Digital);
        Assert.Equal(0u, flow.Level.HeldPadWord & WeaponInput.PrimaryMask);
        Assert.Equal(WeaponInput.WeaponMask, flow.Level.HeldPadWord & WeaponInput.WeaponMask);
        Assert.DoesNotContain(sounds, e => e.Slot == 0);
        Assert.Contains(sounds, e => e.Slot == 2);
    }

    [RetailFact]
    public void ApplyControllerPresetClampsPortsAndPresetsAndKeepsTheOtherPort()
    {
        var flow = StartConftLevel();

        // leaf_fewmore_a_harness.c:375-380: negative inputs map to port zero preset zero; the
        // other port's index and mapping stay untouched. Preset 0 rewrites port zero with the
        // boot default, so the polled action is still the default one.
        flow.ApplyControllerPreset(-1, -1);
        Assert.Equal(0, flow.ControllerPresetIndex(0));
        Assert.Equal(0, flow.ControllerPresetIndex(1));
        Assert.Equal(Masks(PadMapping.Default), Masks(flow.ControllerMapping(0)));
        Assert.Equal(Masks(PadMapping.Default), Masks(flow.ControllerMapping(1)));
        flow.Advance(0.033, PadButtons.Square, AnalogPad.Digital);
        Assert.Equal(WeaponInput.PrimaryMask, flow.Level!.HeldPadWord & WeaponInput.PrimaryMask);
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);

        // :382-390: high inputs map to port one preset three; port zero keeps its index, its
        // mapping and its polled action - the write touches the selected port only.
        flow.ApplyControllerPreset(2, 4);
        Assert.Equal(3, flow.ControllerPresetIndex(1));
        Assert.Equal(Masks(PadMapping.Preset(3)), Masks(flow.ControllerMapping(1)));
        Assert.Equal(0, flow.ControllerPresetIndex(0));
        Assert.Equal(Masks(PadMapping.Default), Masks(flow.ControllerMapping(0)));
        flow.Advance(0.033, PadButtons.Square, AnalogPad.Digital);
        Assert.Equal(WeaponInput.PrimaryMask, flow.Level.HeldPadWord & WeaponInput.PrimaryMask);
        Assert.Equal(0u, flow.Level.HeldPadWord & WeaponInput.WeaponMask);
    }

    [RetailFact]
    public void AConfirmedPresetLeavesTheRawAnalogAxesAlone()
    {
        var plain = StartConftLevel();
        var remapped = StartConftLevel();
        // Preset 1 swaps L1/L2 and R1/R2: button masks only, no dead zone or curve
        // (MechInput.Preset comment, func_8007BFCC writes the 14 masks and nothing else).
        remapped.ApplyControllerPreset(0, 1);
        Assert.Equal(Masks(PadMapping.Default), Masks(plain.ControllerMapping(0)));
        Assert.NotEqual(Masks(PadMapping.Default), Masks(remapped.ControllerMapping(0)));

        // func_8001E7B8 reads the stick bytes of D_800A78F0 directly (MechInput.ReadStick); the
        // layout swap must not touch them, so both walkers - same mission, same stick input -
        // move identically, and the stick really drives the locomotion (positive control).
        var stick = new AnalogPad(7, 0x80, 0xFF); // full forward, centred horizontally
        var plainStart = plain.Level!.MechWorld;
        var remappedStart = remapped.Level!.MechWorld;
        for (int i = 0; i < 60; i++)
        {
            plain.Advance(0.033, PadButtons.None, stick);
            remapped.Advance(0.033, PadButtons.None, stick);
        }
        Assert.NotEqual(plainStart, plain.Level.MechWorld);
        Assert.Equal(plain.Level.MechWorld, remapped.Level!.MechWorld);
    }
}