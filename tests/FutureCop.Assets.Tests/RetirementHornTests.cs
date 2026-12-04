using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 132: the first-team-retirement horn. gSignalFirstTeamRetirement (func_80025CFC.c:40-46) runs
/// from the non-session arm of gRetirePlayerUnit (gRetirePlayerUnit.c:133-135, taken when
/// gGameSession->active != 1 and gScreenState != 5). The port's producer is the scene handler bound
/// to <see cref="PlayerUnitHooks.FirstTeamRetirement"/>, and the sound drains through the scene's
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
        .Where(p => p.Kind == SoundMixer.SoundPlayKind.Positional && p.Id == LevelScene.RetirementHorn).ToArray();

    [ConftFact]
    public void FirstTeamRetirementPlaysHorn18OnceThroughTheSceneMixer()
    {
        var scene = NonSessionScene();
        var bank = SoundBank.FromMisFile(Conft);
        Assert.NotNull(bank.LookupEffect(LevelScene.RetirementHorn));
        var mixer = new SoundMixer(bank);
        scene.SfxMixer = mixer;
        scene.SoundListener = () => (0x1234, 0x5678, 0);
        var unit = Assert.IsType<PlayerUnit>(scene.PlayerUnit);
        Assert.Equal(0, unit.RetireHornGateDE);

        Assert.Equal(1, unit.Retire());
        var play = Assert.Single(Horns(mixer));
        Assert.Equal(LevelScene.RetirementHorn, play.Id);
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
    public void RetirementHornIsSuppressedByTheSessionPathAndByByteDE()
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

        // func_80025CFC.c:44: a set info+0xDE still raises the team flag but plays nothing. The
        // scene must be non-session, or the session arm would suppress the horn and the DE byte
        // would never be the deciding gate.
        var scene = NonSessionScene();
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        var unit = scene.PlayerUnit!;
        unit.RetireHornGateDE = 1;
        Assert.Equal(1, unit.Retire());
        unit.RetireHornGateDE = 0;
        unit.Respawn();
        Assert.Equal(1, unit.Retire()); // silent: the DE=1 retire already raised gTeamFlag[slot]
        Assert.Empty(Horns(mixer));
    }
}
