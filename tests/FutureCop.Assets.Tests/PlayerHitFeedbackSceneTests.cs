using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todos 89 and 92 through the production frame path: the scene wiring of
/// <see cref="LevelScene.AttachWalker"/> (the live host reaches it through MenuFlow ->
/// EnableMechMovement -> AttachWalker and plays through <see cref="LevelScene.SfxMixer"/>, which
/// FcMainMenu assigns from LevelAudio.Mixer) feeds the hit shake into the chase camera and the
/// rendered view, and the three silent player one-shots (death 0x41, refused transform 0x2A,
/// gauge edge 0x0E) reach <see cref="SoundMixer.PlayEffect"/>. Every hit is delivered by enemy
/// fire inside <see cref="LevelScene.AdvanceSoloFrame"/>; no test calls a hook directly.
/// </summary>
public class PlayerHitFeedbackSceneTests
{
    // MechPlayer.FormChord (func_80055988 L1 + R1).
    private const uint FormChord = 0x2000000 | 0x800000;

    private static LevelScene CreateScene(out SoundMixer mixer)
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        mixer = new SoundMixer(SoundBank.FromMisFile(mission));
        scene.SfxMixer = mixer;
        return scene;
    }

    private static SpawnedCsacUnit SpawnShooter(LevelScene scene, int playerTeam)
    {
        var record = MissionEntities.Parse(File.ReadAllBytes(scene.MissionPath)).First(r =>
            r.Type == 5 && r.Container == EntityContainer.Csac &&
            r.U8(0x24) == 6 && r.U8(0x29) == 4 && r.U16(0x2A) == playerTeam);
        var spawner = scene.CsacSpawner!;
        var unit = spawner.TrySpawn(spawner.Register(record)!, 1);
        Assert.NotNull(unit);
        return unit;
    }

    private static void Pin(SpawnedCsacUnit unit, (int X, int Y, int Z) player)
    {
        // 0x3000 in front of the player and clear of his hull: a touching hull costs the tank the
        // player's +0x1A every frame (gTestEntityPairCollision.c:91-100, gApplyEntityBaseDamage.c:95-103),
        // which destroys it before its shots can destroy him.
        unit.X = player.X;
        unit.Y = player.Y;
        unit.Z = player.Z + 0x3000;
        unit.DirX = 0;
        unit.DirZ = -0x10000;
    }

    private static bool Played(SoundMixer mixer, int id) =>
        mixer.RecentPlays.Any(p => p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == id);

    [ConftFact]
    public void HitFeedsTheClampedShakeIntoTheChaseCameraAndTheRenderedViewKicksUntilItDecays()
    {
        var scene = CreateScene(out _);
        var player = scene.PlayerUnit!;
        int playerTeam = scene.Objectives!.Score.PlayerTeams[0];
        var shooter = SpawnShooter(scene, playerTeam);
        short start = player.Health;
        Assert.Equal(0, scene.ChaseCamera.Shake);

        void Frame()
        {
            Pin(shooter, scene.MechWorld);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, default);
        }

        var camera = new LevelCamera();
        scene.Render(camera);
        var baselineRotation = scene.LastView!.Value.W.ToArray();

        int frames = 0;
        while (player.Health == start && frames++ < 400) Frame();
        int damage = start - player.Health;
        Assert.Equal(50, damage);   // attack key 6's direct shot (W0C = 50), one hit this frame

        // gApplyPlayerHealthDamage:116-130 hands min(value, 0x200) to the Shake hook; the wiring's
        // gAddCameraShake (func_80057358) divides it by four, and the same frame's chase-camera step
        // (800569EC.c:535-540) already decayed it by the frame delta the player update got
        // (gUpdatePlayerEntity.c:292), which is this frame's TicksPerFrame, not the substep ticks.
        int value = ((damage * 5) << 10) / Math.Max(1, (int)player.MaxHealth);
        int expected = Math.Min(value, 0x200) / 4 - RetailClock.TicksPerFrame;
        Assert.Equal(expected, scene.ChaseCamera.Shake);
        Assert.True(scene.ChaseCamera.Shake > 0);

        // No further hits: the invulnerability word drops every later one (func_80058210:97-99).
        player.Invulnerability326 = short.MaxValue;

        // Compare the actual frame to the same frame with only the drawn shake suppressed;
        // this isolates translation from locomotion, camera easing, and simulation RNG.
        bool kicked = false;
        for (int i = 0; i < 400 && scene.ChaseCamera.Shake > 0; i++)
        {
            Frame();
            scene.SuppressDrawnShakeForTests = false;
            scene.Render(camera);
            var shaken = scene.LastView!.Value;
            scene.SuppressDrawnShakeForTests = true;
            scene.Render(camera);
            var unshaken = scene.LastView!.Value;
            Assert.Equal(unshaken.W, shaken.W);
            if ((shaken.Tx, shaken.Ty, shaken.Tz) != (unshaken.Tx, unshaken.Ty, unshaken.Tz)) kicked = true;
        }
        Assert.True(kicked, "no rendered frame differed from the unshaken control while the shake decayed");
        Assert.Equal(0, scene.ChaseCamera.Shake);
        // The last update can shake and then decay to zero; the following update clears the pair.
        Frame();
        scene.SuppressDrawnShakeForTests = false;
        scene.Render(camera);
        var final = scene.LastView!.Value;
        scene.SuppressDrawnShakeForTests = true;
        scene.Render(camera);
        var control = scene.LastView!.Value;
        Assert.Equal((control.Tx, control.Ty, control.Tz), (final.Tx, final.Ty, final.Tz));
        Assert.Equal(baselineRotation, final.W);
    }

    [ConftFact]
    public void DeathPlaysCue041AndHealthGaugeEdgePlaysCue0E()
    {
        var scene = CreateScene(out var mixer);
        var player = scene.PlayerUnit!;
        int playerTeam = scene.Objectives!.Score.PlayerTeams[0];
        var shooter = SpawnShooter(scene, playerTeam);
        short start = player.Health;

        void Frame()
        {
            Pin(shooter, scene.MechWorld);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, default);
        }

        int frames = 0;
        var cues = new List<(byte Id, PlayerUnit? Owner)>();
        scene.OnPlayerOneShot = (id, owner) => cues.Add((id, owner));
        int beforeRetireCues = 0;
        bool sawLethalHealth = false;
        bool sawHealthGaugeCue = false;
        while (!player.Dead && frames++ < 2000)
        {
            Frame();
            if (!player.Dead && player.Health < 0)
            {
                sawLethalHealth = true;
                beforeRetireCues = cues.Count(c => c.Id == 0x0E);
            }
            if (!player.Dead && Played(mixer, 0x0E)) sawHealthGaugeCue = true;
        }
        Assert.True(player.Dead, $"no death after {frames} frames, health={player.Health}");
        Assert.True(sawLethalHealth);
        // gRetirePlayerUnit.c:110-112 refills both health words after the lethal frame.
        Assert.Equal(player.MaxHealth, player.Health);
        Assert.Equal(player.MaxHealth, player.ChildDC!.Health);
        // The active-session retire branch does not empty the gauge; the next player update
        // publishes the refilled health (gRetirePlayerUnit.c:104-137, gUpdatePlayerEntity.c:210).
        Assert.Equal(2, scene.PlayerGaugeState);
        Assert.Equal(player.MaxHealth, scene.GetPlayerGauge(0).Value);
        Assert.Equal(beforeRetireCues, cues.Count(c => c.Id == 0x0E));

        // gRetirePlayerUnit.c:100: the death cue 0x41 through the non-positional mixer entry.
        Assert.True(Played(mixer, PlayerUnit.DeathSound), "no PlayEffect(0x41) on the death");
        Assert.Equal(0x41, PlayerUnit.DeathSound);
        // gUpdatePlayerEntity.c:210 publishes health and gSetEntityGaugeValue.c:55-64 plays
        // the falling-edge cue. Capture it before retirement: the active-session branch does not
        // call the gauge setter (gRetirePlayerUnit.c:104-137).
        Assert.True(sawHealthGaugeCue, "no PlayEffect(0x0E) on the health gauge edge before retirement");
        Assert.True(Played(mixer, 0x0E), "no PlayEffect(0x0E) remained in the recent plays");
    }

    [ConftFact]
    public void ActiveRetirementDoesNotPublishAnEmptyGauge()
    {
        var scene = CreateScene(out _);
        var player = scene.PlayerUnit!;
        var gauge = scene.GetPlayerGauge(0);
        int value = gauge.Value;
        byte state = gauge.State;
        var cues = new List<byte>();
        scene.OnPlayerOneShot = (id, _) => cues.Add(id);

        Assert.Equal(1, player.Retire());
        Assert.Equal(value, gauge.Value);
        Assert.Equal(state, gauge.State);
        Assert.Contains((byte)0x41, cues);
        Assert.DoesNotContain((byte)0x0E, cues);
    }

    [ConftFact]
    public void NonSessionRetirementPlaysGaugeEdgeCue0E()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(mission);
        scene.EnableMechMovement(); // No session VM: gRetirePlayerUnit.c:132-137 takes the else arm.
        var mixer = new SoundMixer(SoundBank.FromMisFile(mission));
        scene.SfxMixer = mixer;
        var player = scene.PlayerUnit!;
        var gauge = scene.GetPlayerGauge(0);
        Assert.Equal(2, gauge.State);
        Assert.False(Played(mixer, 0x0E));

        player.Health = 0; // Deferred retirement passes the current health to the gauge setter.
        Assert.Equal(1, player.Retire());
        Assert.Equal(0, gauge.Value);
        Assert.Equal(1, gauge.State); // First falling edge from state 2, gSetEntityGaugeValue.c:59-61.
        Assert.True(Played(mixer, 0x0E), "no PlayEffect(0x0E) on the non-session retire gauge edge");
        Assert.False(Played(mixer, PlayerUnit.DeathSound)); // gRetirePlayerUnit.c:100 gates 0x41.
    }

    [ConftFact]
    public void GaugeEdgeBelowTheThirdOfMaxHealthPlaysCue0E()
    {
        var scene = CreateScene(out var mixer);
        var player = scene.PlayerUnit!;
        int playerTeam = scene.Objectives!.Score.PlayerTeams[0];
        var shooter = SpawnShooter(scene, playerTeam);

        void Frame()
        {
            Pin(shooter, scene.MechWorld);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, default);
        }

        // Full health sits in fill state 2 (func_8005A0C4): no edge cue while nothing changes.
        for (int i = 0; i < 3; i++) Frame();
        Assert.False(Played(mixer, 0x0E));

        // Park the health exactly at the gauge limit (maxHealth / 3): still state 2, no edge.
        int limit = (int)player.MaxHealth / 3;
        player.Health = (short)limit;
        Frame();
        Assert.False(Played(mixer, 0x0E));

        // The next hit crosses the edge: state 2 -> 1 fires gPlayGaugeEdgeSound on the next tick.
        player.Invulnerability326 = 0;
        int frames = 0;
        while (player.Health >= limit && frames++ < 400) Frame();
        Assert.True(player.Health < limit, "no hit crossed the gauge limit");
        Frame();
        Assert.True(Played(mixer, 0x0E), "no PlayEffect(0x0E) on the 2 -> 1 gauge edge");
    }

    [ConftFact]
    public void RefusedFormChangePlaysCue2A()
    {
        var scene = CreateScene(out var mixer);
        var walker = scene.Walker!;
        Assert.Equal(0, walker.Form);

        // state+0x146 set: func_80055988:182 refuses the L1 + R1 chord with sound 0x2A instead of
        // requesting the form change.
        walker.Hazard = 1;
        scene.HeldPadWord = FormChord;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, FormChord, AnalogPad.Digital);

        Assert.True(Played(mixer, MechPlayer.RefusedSound), "no PlayEffect(0x2A) on the refused transform");
        Assert.Equal(0x2A, MechPlayer.RefusedSound);
        Assert.Equal(0, walker.Form);       // refused, not requested
        Assert.False(scene.FormChanged);
    }
}
