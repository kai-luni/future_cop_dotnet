using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The own-emplacement half of the own-fire question, pinned on the producing path.
/// The player's own <em>captured</em> outpost is damaged by the player's own fire exactly like the
/// own Csac unit <see cref="PlayerFireOwnTeamTests"/> measures, because a type-0x24 outpost reaches
/// the same damage routine through the same pair pass: the sweep sends message 11 to both sides once
/// the part test reports a hit (<c>gTestEntityPairCollision.c:91-100</c>), the outpost's message-11
/// arm hands it to the base handler (<c>gHandleLinkedPropEntity.c:150-153</c>) and the handler
/// subtracts the other body's <c>+0x1A</c> without ever reading the victim's team byte
/// <c>+0x18</c> (<c>gApplyEntityBaseDamage.c:86-103</c>). No C function keeps the player's own
/// emplacement out of that path.
/// <para>
/// The shot also touches the outpost's type-11 child part, whose message 11 forwards to the outpost
/// (<c>gHandleType11EntityMessages.c:84-90</c>), so one 25-damage bullet costs the outpost 50 - the
/// same doubling <c>RocketSlotHitTests.FacingRocketHitReducesOutpostHealth</c> pins for a neutral
/// outpost. The outpost then mirrors its health onto the part
/// (<c>gHandleLinkedPropEntity.c:154-161</c>), which is why both words end 50 lower.
/// </para>
/// </summary>
public sealed class PlayerFireOwnEmplacementTests
{
    /// <summary>Translated pad word of the Cross button, which fires slot 1 (func_80055E10:89-90).</summary>
    private const uint FirePad = WeaponInput.SecondaryMask;

    /// <summary>CONFT type-0x24 outpost record 113: neutral at spawn, teams 1 and 2 may capture it.</summary>
    private const int OutpostId = 113;

    [ConftFact]
    public void OwnCapturedEmplacementTakesThePlayersBulletDamage()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var walker = scene.Walker!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == OutpostId);
        Assert.Equal(500, outpost.Health);
        Assert.NotNull(outpost.ChildPart);

        // Capture on the production path: the L1 press edge on the frame after the walker steps onto
        // the outpost runs gTryCaptureObjective (8002D1A0.c:140-148, :196-211), so the emplacement is
        // the player's own from here on.
        (walker.X, walker.Y, walker.Z) = (outpost.X, outpost.Y, outpost.Z);
        var player = scene.PlayerUnit!;
        var companion = player.ChildDC!;
        var part = outpost.ChildPart!;
        var touches = new List<(LiveEntity Source, LiveEntity Receiver)>();
        scene.WalkerWorld!.Candidates.HitTrace = (receiver, partner, _) =>
        {
            if (receiver == outpost || receiver == part) touches.Add((partner, receiver));
        };
        void AssertTouches(int perPair)
        {
            Assert.Equal(perPair, touches.Count(t => t == (player, outpost)));
            Assert.Equal(perPair, touches.Count(t => t == (player, part)));
            Assert.Equal(perPair, touches.Count(t => t == (companion, outpost)));
            Assert.Equal(perPair, touches.Count(t => t == (companion, part)));
            Assert.Equal(4 * perPair, touches.Count);                     // and nothing else touches them
        }

        PadFrame(scene, PadButtons.None);
        AssertTouches(1);
        PadFrame(scene, PadButtons.L1, steps: 0);
        AssertTouches(2);
        Assert.Equal(1, outpost.CaptureMode);
        Assert.Equal(weapons.OwnerTeam, outpost.Team);
        Assert.Equal(1, outpost.Team);
        // Standing on it costs the outpost 1 (the player's +0x1A) per contact. In each of the two frames
        // the player and his companion (gInitPlayerUnit.c:205) both touch the outpost
        // (gHandleLinkedPropEntity.c:150-153) and its part, which forwards the hit
        // (gHandleType11EntityMessages.c:84-90): 2 frames x 2 sources x 2 receivers.
        Assert.Equal((1, 1), ((int)player.Word1A, (int)companion.Word1A));
        Assert.Equal(500 - 8, outpost.Health);
        // 8002C584.c:301: the outpost carries 0x800000, so the pair pass does ask its message 10 -
        // and gets the identity answer of gHandleLinkedPropEntity.c:141-149 back, i.e. approval.
        Assert.NotEqual(0u, outpost.Flags & LiveEntity.PairGateFlag);

        // On the facing axis, 0xC000 south of the emplacement: the slot-1 shot flies into it.
        (walker.X, walker.Y, walker.Z) = (outpost.X, outpost.Y, outpost.Z - 0xC000);
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        for (int i = 0; i < 3; i++) Frame(scene);

        short before = outpost.Health;
        Shot? shot = null;
        for (int frame = 0; frame < 80; frame++)
        {
            scene.HeldPadWord = FirePad;
            Frame(scene);
            if (shot is null && weapons.Shots.Count > 0) shot = weapons.Shots[0];
            if (outpost.Health != before) break;
        }
        scene.HeldPadWord = 0;

        // The slot-1 projectile's +0x1A is def + 0x0C (gSpawnDirectShot.c:101, gProjectileInit.c:209)
        // and it lands on the own emplacement unchanged.
        Assert.NotNull(shot);
        Assert.Equal(25, shot!.Definition.ObjWord00);
        int lost = before - outpost.Health;
        Assert.Equal(50, lost);
        Assert.Equal(2 * shot.Definition.ObjWord00, lost);
        // 8002D664.c:154-161 mirrors the outpost's health onto the type-11 child part.
        Assert.Equal(outpost.Health, outpost.ChildPart!.Health);
        Assert.Equal(500 - 8 - 50, outpost.ChildPart.Health);
        AssertTouches(2);                                                 // no contact since the capture
    }

    /// <summary>One frame with the pad word the caller stored in <see cref="LevelScene.HeldPadWord"/>.</summary>
    private static void Frame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

    /// <summary>One frame of the translated pad buttons, as the capture path reads them.</summary>
    private static void PadFrame(LevelScene scene, PadButtons buttons, int steps = 1)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, steps, translated, AnalogPad.Digital);
    }
}
