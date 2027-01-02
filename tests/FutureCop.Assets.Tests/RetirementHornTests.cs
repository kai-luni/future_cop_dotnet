using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 132: the first-team-retirement horn. gSignalFirstTeamRetirement (func_80025CFC.c:40-46) runs
/// from the non-session arm of gRetirePlayerUnit (gRetirePlayerUnit.c:133-135, taken when
/// gGameSession->active != 1 and gScreenState != 5). The port's producer is the scene handler bound
/// to the retirement path, and the sound drains through the scene's
/// own <see cref="LevelScene.SfxMixer"/>.
///
/// Scene choice: the Csac session spawner is built by EnableObjectives, which EnableFiring runs -
/// a firing-enabled scene therefore has _csacSpawner.SessionActive == 1 (D_8009FA94 +0x5C, the
/// retail gGameSession->active) and takes the session arm with no horn. The bare
/// constructor + EnableMechMovement scene has no spawner and ScreenState 0 (!= 5), the non-session
/// arm the horn belongs to. The EnableCsacSpawner property alone only arms frame stepping; it does
/// not create the session spawner.
/// </summary>
public sealed class RetirementHornTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    /// <summary>The session-active scene: EnableFiring builds the Csac spawner with SessionActive = 1.</summary>
    private static LevelScene StartScene()
    {
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    /// <summary>The non-session scene: no EnableFiring, so no Csac spawner and ScreenState 0.</summary>
    private static LevelScene NonSessionScene()
    {
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        return scene;
    }

    private static SoundMixer.SoundPlay[] Horns(SoundMixer mixer) => mixer.RecentPlays
        .Where(p => p.Kind == SoundMixer.SoundPlayKind.Positional && p.Id == 0x18).ToArray();

    [ConftFact]
    public void FirstTeamRetirementPlaysHorn18OnceThroughTheSceneMixer()
    {
        var scene = NonSessionScene();
        var bank = SoundBank.FromMisFile(Conft);
        Assert.NotNull(bank.LookupEffect(0x18));
        var mixer = new SoundMixer(bank);
        scene.SfxMixer = mixer;
        scene.SoundListener = () => (0x1234, 0x5678, 0);
        var unit = Assert.IsType<PlayerUnit>(scene.PlayerUnit);

        Assert.Equal(1, unit.Retire());
        var play = Assert.Single(Horns(mixer));
        Assert.Equal(0x18, play.Id);
        // func_80025CFC.c:45: the literal argument pair (0, 0), not a world position.
        Assert.Equal((0, 0), (play.SourceX, play.SourceZ));
        Assert.True(play.Started);
        Assert.True(mixer.ActiveVoiceCount > 0, "the horn did not drain into a mixer voice");

        // func_80025CFC.c:42-43: gTeamFlag[slot] is raised, so the same team's next retirement is silent.
        unit.Respawn();
        Assert.Equal(1, unit.Retire());
        Assert.Single(Horns(mixer));
    }

    [ConftFact]
    public void RetirementHornIsSuppressedByTheSessionPathAndUsesTheClearedByteDE()
    {
        // gRetirePlayerUnit.c:105-133: an active session takes the gameplay arm, which plays the
        // 0x41 death cue (:100) but never the horn - func_80025CFC only runs in the else arm (:133).
        var session = StartScene();
        var sessionMixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        session.SfxMixer = sessionMixer;
        Assert.Equal(1, session.PlayerUnit!.Retire());
        Assert.Empty(Horns(sessionMixer));
        Assert.Contains(sessionMixer.RecentPlays,
            p => p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == 0x41); // the session arm ran

        // gRetirePlayerUnit.c:93-94 clears info+0xDE before the non-session arm calls
        // gSignalFirstTeamRetirement.c:43, so this first retirement sounds even when it entered
        // with Grab set. The team flag then suppresses a later retirement.
        var scene = NonSessionScene();
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        var unit = scene.PlayerUnit!;
        scene.Walker!.Grab = 1;
        Assert.Equal(1, unit.Retire());
        Assert.Equal(0, scene.Walker!.Grab);
        Assert.Single(Horns(mixer));
        unit.Respawn();
        Assert.Equal(1, unit.Retire()); // silent: the first retire already raised gTeamFlag[slot]
        Assert.Single(Horns(mixer));
    }

    // ---- todo 161: the production writer of info+0xDE -------------------------------------------------

    /// <summary>
    /// CW/M2C.MIS ground whose func_80066F78 probe under the walker yields surface attribute 1
    /// (section 7, grid cell (4, 6), tile (2, 3)): gApplyPlayerSurfaceEffect case 1
    /// (gApplyPlayerSurfaceEffect.c:158-180) then writes info+0xDE for a walker in form 0 that is
    /// neither in a session nor invulnerable. The mission's walker spawn is not on it.
    /// </summary>
    private const int M2cSinkingX = 542720, M2cSinkingZ = 813056;

    private static string M2cMission()
    {
        string disc = LevelTerrainTests.FindDisc()
            ?? throw new InvalidOperationException("Retail disc not found.");
        return Path.Combine(disc, "CW", "M2C.MIS");
    }

    /// <summary>The non-session M2C scene with the horn drained through its own mixer.</summary>
    private static (LevelScene Scene, SoundMixer Mixer) M2cScene()
    {
        string mis = M2cMission();
        var scene = new LevelScene(mis);
        scene.EnableMechMovement();
        var bank = SoundBank.FromMisFile(mis);
        Assert.NotNull(bank.LookupEffect(0x18));
        var mixer = new SoundMixer(bank);
        scene.SfxMixer = mixer;
        scene.SoundListener = () => (0x1234, 0x5678, 0);
        return (scene, mixer);
    }

    [RetailFact]
    public void RetirementOnASinkingSurfaceClearsGrabAndPlaysHorn()
    {
        var (scene, mixer) = M2cScene();
        var walker = scene.Walker!;
        var unit = scene.PlayerUnit!;
        Assert.Equal(0, walker.Grab);
        walker.X = M2cSinkingX;
        walker.Y = MechGround.Probe(scene.Map, new Vec3(M2cSinkingX, 0x100000, M2cSinkingZ)).Height;
        walker.Z = M2cSinkingZ;

        // The walker update of the frame (func_80055988 -> gTickOnFootPhysics -> func_80053188 case 1)
        // is the only writer of +0xDE; nothing here sets the byte.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(1, walker.Grab);
        Assert.Equal(1, walker.Hazard);

        Assert.Equal(1, unit.Retire());
        Assert.Equal(0, walker.Grab); // gRetirePlayerUnit.c:94, before gSignalFirstTeamRetirement.
        Assert.Single(Horns(mixer));
    }

    [RetailFact]
    public void RetirementOnSolidGroundAfterTheSameFramesPlaysTheHornOnce()
    {
        var (scene, mixer) = M2cScene();
        var walker = scene.Walker!;
        var unit = scene.PlayerUnit!;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(0, walker.Grab);

        Assert.Equal(1, unit.Retire());
        var play = Assert.Single(Horns(mixer));
        Assert.Equal((0, 0), (play.SourceX, play.SourceZ));
        Assert.True(play.Started);
    }
}
