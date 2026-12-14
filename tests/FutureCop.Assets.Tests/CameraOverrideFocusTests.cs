using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 239: the focus-position variant of the frame loop's listener records and of the eye.
/// </summary>
/// <remarks>
/// <para>
/// gRunGameFrameLoop.c:152-163 fills one D_800A1920 record per live slot from either the focus
/// entity <c>gFocusPositions[0]</c> (<c>D_8009F9A0</c>) or that slot's player entity, always with the
/// yaw of the slot's own view record (<c>gCamera+0x20</c>). The global is written by the message
/// handler of the type-80 object class, gHandleCameraOverrideMsg (func_80039C58): message 2 and the
/// message-6 tail hand the object to it unless <c>animflags &amp; 0x40</c> is set
/// (<c>gHandleCameraOverrideMsg.c:104</c>), message 6 releases it for an object that owns it and
/// carries that bit (<c>:126</c>) and message 5 clears it when it still points at the object
/// (<c>:130</c>).
/// </para>
/// <para>
/// gComputeCameraEye.c:117-124 reads the same global: while it is set the eye offset vector is
/// dropped and the base of the eye is the override's position, so the eye follows the entity the
/// listener record names.
/// </para>
/// </remarks>
public sealed class CameraOverrideFocusTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    private static readonly LevelCamera Camera = new();

    /// <summary>
    /// A live CONFT scene on the production spawn path with one free-standing Csac unit (record 75)
    /// and, when <paramref name="split"/> is set, the second player and both chase cameras live.
    /// A <paramref name="mixer"/> attached here takes the listener count of the frame close
    /// (<c>gSetSoundSpatialMode</c>, <c>gRunGameFrameLoop.c:184</c>) like the live host does.
    /// </summary>
    private static LevelScene Scene(out SpawnedCsacUnit unit, out MechBody? second, bool split,
        SoundMixer? mixer = null)
    {
        var scene = new LevelScene(Conft) { EnableCsacSpawner = true, SfxMixer = mixer };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(75, CsacUnitSpawner.CommandQueueBurst, 1));
        if (split) scene.EnableSecondPlayer();
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        if (split)
            scene.AdvanceSplitFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 75));
        second = scene.SecondPlayer;
        Assert.True(scene.ChaseCamera.HasCamera, "player 1's chase camera has no record");
        return scene;
    }

    /// <summary>
    /// Acceptance 2 and 3: with the focus entity set, both listener records of the split frame take
    /// that entity's +0x50/+0x58 (<c>gRunGameFrameLoop.c:152-158</c>), their yaw stays the yaw of
    /// each slot's own view record, the drawn eye follows the same entity
    /// (<c>gComputeCameraEye.c:117-124</c>), and clearing the global restores the player entities
    /// (<c>:160-163</c>).
    /// </summary>
    [ConftFact]
    public void FocusEntityTakesBothListenerRecordsAndTheDrawnEyeAndClearingRestoresThePlayers()
    {
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        var scene = Scene(out var unit, out var second, split: true, mixer);
        Assert.NotNull(second);
        var player1 = scene.Walker!;
        var player2 = second!;
        scene.Render(Camera);

        // The player arm of the frame loop: each slot's own entity position and its own view yaw.
        var eyeBefore = scene.Eye;
        var origin = scene.MechWorld;
        var p1Before = scene.ActiveSoundListener;
        var p2Before = scene.ActiveSecondSoundListener(player2);
        Assert.Equal((player1.X, player1.Z), (p1Before.X, p1Before.Z));
        Assert.Equal((player2.X, player2.Z), (p2Before.X, p2Before.Z));
        Assert.Equal(scene.ChaseCamera.CameraYaw & 0xFFF, p1Before.Angle);
        Assert.Equal(scene.SecondChaseCamera.CameraYaw & 0xFFF, p2Before.Angle);

        // The focus entity stands away from both players, so every source below is discriminated.
        (unit.X, unit.Y, unit.Z) = (scene.MechWorld.X + 0x30000, scene.MechWorld.Y, scene.MechWorld.Z - 0x20000);
        scene.SetCameraOverrideFocus(2, unit);
        Assert.Same(unit, scene.CameraOverrideFocus);

        // Both slots take the same global (gRunGameFrameLoop.c:152 is outside the per-slot branch).
        scene.Render(Camera);
        var p1After = scene.ActiveSoundListener;
        var p2After = scene.ActiveSecondSoundListener(player2);
        Assert.Equal((unit.X, unit.Z), (p1After.X, p1After.Z));
        Assert.Equal((unit.X, unit.Z), (p2After.X, p2After.Z));
        // The yaw still comes from each slot's view record, not from the focus entity.
        Assert.Equal(p1Before.Angle, p1After.Angle);
        Assert.Equal(p2Before.Angle, p2After.Angle);

        // The eye keeps its boom and moves its base onto the focus entity's +0x50/+0x58.
        Assert.Equal(eyeBefore.Item1 + unit.X - origin.X, scene.Eye.Item1);
        Assert.Equal(eyeBefore.Item3 + unit.Z - origin.Z, scene.Eye.Item3);
        Assert.Equal(eyeBefore.Item2, scene.Eye.Item2);

        // The mixer of a world one-shot receives exactly those two records.
        Assert.NotNull(scene.ObjectRegistry.PlayPositionalSound);
        int sourceX = unit.X + 0x2000, sourceZ = unit.Z;
        scene.ObjectRegistry.PlayPositionalSound!(0x2F, sourceX, sourceZ, -1);
        var play = mixer.RecentPlays[^1];
        var focusMix = SpatialSound.ComputeAttenuation(sourceX, sourceZ, p1After.X, p1After.Z,
            p2After.X, p2After.Z, mixer.MusicVolume);
        focusMix = SpatialSound.ComputePan(focusMix, p1After.Angle, p2After.Angle, spatialMode: 2);
        Assert.Equal(focusMix.Volume, play.Volume);
        Assert.Equal(focusMix.Pan, play.Pan);
        var playerMix = SpatialSound.ComputeAttenuation(sourceX, sourceZ, p1Before.X, p1Before.Z,
            p2Before.X, p2Before.Z, mixer.MusicVolume);
        playerMix = SpatialSound.ComputePan(playerMix, p1Before.Angle, p2Before.Angle, spatialMode: 2);
        Assert.NotEqual((playerMix.Volume, playerMix.Pan), (play.Volume, play.Pan));

        // gHandleCameraOverrideMsg.c:130 (message 5) clears the global and the player arm returns.
        scene.SetCameraOverrideFocus(5, unit);
        Assert.Null(scene.CameraOverrideFocus);
        scene.Render(Camera);
        Assert.Equal((player1.X, player1.Z),
            (scene.ActiveSoundListener.X, scene.ActiveSoundListener.Z));
        Assert.Equal((player2.X, player2.Z),
            (scene.ActiveSecondSoundListener(player2).X, scene.ActiveSecondSoundListener(player2).Z));
        Assert.Equal(eyeBefore, scene.Eye);
    }

    /// <summary>
    /// Acceptance 4 (residual 3 of the board): a <see cref="LevelScene.SoundListener"/> override still
    /// wins while the focus entity is set and a chase camera record exists, and the mixer of a world
    /// one-shot mixes by that override rather than by the focus entity.
    /// </summary>
    [ConftFact]
    public void SoundListenerOverrideWinsOverTheFocusEntityAndTheChaseCamera()
    {
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        var scene = Scene(out var unit, out _, split: false, mixer);
        Assert.True(scene.ChaseCamera.HasCamera);
        (unit.X, unit.Z) = (scene.MechWorld.X + 0x30000, scene.MechWorld.Z - 0x20000);
        scene.SetCameraOverrideFocus(2, unit);
        Assert.Same(unit, scene.CameraOverrideFocus);
        Assert.Equal((unit.X, unit.Z), (scene.ActiveSoundListener.X, scene.ActiveSoundListener.Z));

        scene.SoundListener = () => (0x1234, 0x5678, 0x123);
        Assert.Equal((0x1234, 0x5678, 0x123), scene.ActiveSoundListener);

        const int sourceX = 0x1234 + 0x2000, sourceZ = 0x5678;
        scene.ObjectRegistry.PlayPositionalSound!(0x2F, sourceX, sourceZ, -1);
        var play = mixer.RecentPlays[^1];
        var mix = SpatialSound.ComputeAttenuation(sourceX, sourceZ, 0x1234, 0x5678, mixer.MusicVolume);
        Assert.Equal(mix.Volume, play.Volume);
        Assert.Equal(SpatialSound.ComputePan(mix.Dx, mix.Dz, 0x123), play.Pan);

        // The focus source would have mixed differently, so the override really replaced it.
        int focusAngle = scene.ChaseCamera.CameraYaw & 0xFFF;
        var focusMix = SpatialSound.ComputeAttenuation(sourceX, sourceZ, unit.X, unit.Z, mixer.MusicVolume);
        Assert.NotEqual((focusMix.Volume, SpatialSound.ComputePan(focusMix.Dx, focusMix.Dz, focusAngle)),
            (play.Volume, play.Pan));
    }

    /// <summary>
    /// The take/drop path of gHandleCameraOverrideMsg (func_80039C58) as the port carries it: message
    /// 2 does not take an object whose anim flags carry 0x40 (<c>:104</c>), message 5 only clears the
    /// object that owns the global (<c>:130</c>), and message 6 re-takes a foreign object or releases
    /// its own when the bit is set (<c>:120-127</c>).
    /// </summary>
    [ConftFact]
    public void FocusTakesAndDropsFollowTheCameraOverrideMessages()
    {
        var scene = Scene(out var unit, out _, split: false);
        var player = Assert.IsType<PlayerUnit>(scene.PlayerUnit);

        Assert.Null(scene.CameraOverrideFocus);

        // :104 - the release flag keeps the object out of the global.
        scene.SetCameraOverrideFocus(2, unit, animFlags: 0x40);
        Assert.Null(scene.CameraOverrideFocus);

        scene.SetCameraOverrideFocus(2, unit);
        Assert.Same(unit, scene.CameraOverrideFocus);

        // :130 - a message 5 of another object leaves the global alone.
        scene.SetCameraOverrideFocus(5, player);
        Assert.Same(unit, scene.CameraOverrideFocus);
        scene.SetCameraOverrideFocus(5, unit);
        Assert.Null(scene.CameraOverrideFocus);

        // :120-127 - message 6 takes a foreign object, then releases its own on the 0x40 bit.
        scene.SetCameraOverrideFocus(6, player);
        Assert.Same(player, scene.CameraOverrideFocus);
        scene.SetCameraOverrideFocus(6, player);
        Assert.Same(player, scene.CameraOverrideFocus);
        scene.SetCameraOverrideFocus(6, player, animFlags: 0x40);
        Assert.Null(scene.CameraOverrideFocus);
        // ... while the same bit on a foreign object keeps it out of the global.
        scene.SetCameraOverrideFocus(6, unit, animFlags: 0x40);
        Assert.Null(scene.CameraOverrideFocus);
    }
}
