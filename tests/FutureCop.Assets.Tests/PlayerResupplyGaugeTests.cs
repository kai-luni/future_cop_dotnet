using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 212: the gauge side of <c>gApplyPlayerResupply</c> (<c>func_8002FC90</c>). After the health
/// word <c>+0x1C</c> is written the original calls <c>gSetEntityGaugeValue(obj-&gt;unkAC, 0, value)</c>
/// (<c>gApplyPlayerResupply.c:163-169</c>), the same fill machine the damage path feeds through
/// <c>PlayerUnit.Tick</c> (<c>gSetEntityGaugeValue.c</c>, <c>func_8005A190</c>), so a collected health
/// pickup puts the HUD gauge back to its full state and re-arms the quartile edge sound the next drop
/// below <c>MaxHealth / 3</c> plays.
/// </summary>
public sealed class PlayerResupplyGaugeTests
{
    /// <summary>The gauge record's edge sound byte <c>+0x13</c> (D_8009AFA0 word 0x0E140002).</summary>
    private const int EdgeSound = 0x0E;

    /// <summary>CONFT's health pickup: type-0x10 section 103 carries the <c>0x00020000</c> bit.</summary>
    private const int HealthSection = 103;

    /// <summary>Damage that leaves the player strictly below the <c>MaxHealth / 3</c> gauge limit.</summary>
    private const int Hit = 700;

    private static int EdgeSounds(SoundMixer mixer, int from) =>
        mixer.RecentPlays.Skip(from).Count(p => p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == EdgeSound);

    [ConftFact]
    public void HealthPickupRefreshesTheGaugeStateAndTheNextDropPlaysTheEdgeSoundAgain()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var mixer = new SoundMixer(SoundBank.FromMisFile(mission));
        scene.SfxMixer = mixer;
        var player = scene.PlayerUnit!;
        var walker = scene.Walker!;
        int limit = (int)player.MaxHealth / 3;
        Assert.Equal(2, scene.PlayerGaugeState); // gInitHudGauge (func_8005A0C4): full, state 2

        // Below the limit through the production damage path: the next player tick republishes the
        // gauge from the live health word and the 2 -> 1 edge plays the gauge record's sound.
        player.ApplyHit(Hit, 0x8001);
        Assert.True(player.Health < limit);
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        Assert.Equal(1, scene.PlayerGaugeState);
        Assert.Equal(1, EdgeSounds(mixer, 0));

        // Collect the health pickup: the resupply writes +0x1C and then refreshes the gauge with the
        // value it wrote, so the fill machine is back in state 2 in the same frame (the frame's own
        // player tick already ran, so only the resupply call can raise it).
        var item = Assert.Single(scene.Pickups!.Items, i => i.SectionId == HealthSection);
        (walker.X, walker.Y, walker.Z) = (item.X, item.Y, item.Z);
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);

        Assert.Equal(player.MaxHealth, player.Health);
        Assert.True(item.Collected);
        Assert.Equal(2, scene.PlayerGaugeState);   // gSetEntityGaugeValue from the resupply
        Assert.Equal(1, EdgeSounds(mixer, 0));     // a heal is not an edge: no extra sound

        // The next drop below the limit is a fresh 2 -> 1 edge, which only happens because the
        // pickup put the gauge back to state 2.
        player.Invulnerability326 = 0;
        player.ApplyHit(Hit, 0x8001);
        Assert.True(player.Health < limit);
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        Assert.Equal(1, scene.PlayerGaugeState);
        Assert.Equal(2, EdgeSounds(mixer, 0));
    }
}
