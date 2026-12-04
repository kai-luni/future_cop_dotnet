using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 132: the first-team-retirement horn. gSignalFirstTeamRetirement (func_80025CFC.c:40-46) runs
/// from the non-session retire path of gRetirePlayerUnit (func_80058D78.c:134-135). The port's
/// producer is the scene handler bound to <see cref="PlayerUnitHooks.FirstTeamRetirement"/>, and the
/// sound drains through the scene's own <see cref="LevelScene.SfxMixer"/>.
/// </summary>
public sealed class RetirementHornTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    private static LevelScene StartScene()
    {
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    private static SoundMixer.SoundPlay[] Horns(SoundMixer mixer) => mixer.RecentPlays
        .Where(p => p.Kind == SoundMixer.SoundPlayKind.Positional && p.Id == LevelScene.RetirementHorn).ToArray();

    [ConftFact]
    public void FirstTeamRetirementPlaysHorn18OnceThroughTheSceneMixer()
    {
        var scene = StartScene();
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
        // gRetirePlayerUnit.c:113: an active Csac session takes the gameplay path, which has no horn.
        var session = new LevelScene(Conft) { EnableCsacSpawner = true };
        session.EnableMechMovement();
        var sessionMixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        session.SfxMixer = sessionMixer;
        Assert.Equal(1, session.PlayerUnit!.Retire());
        Assert.Empty(Horns(sessionMixer));

        // func_80025CFC.c:44: a set info+0xDE still raises the team flag but plays nothing.
        var scene = StartScene();
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        var unit = scene.PlayerUnit!;
        unit.RetireHornGateDE = 1;
        Assert.Equal(1, unit.Retire());
        unit.RetireHornGateDE = 0;
        unit.Respawn();
        Assert.Equal(1, unit.Retire());
        Assert.Empty(Horns(mixer));
    }
}
