using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Transfer of the round-8 QEMU cases of gRunEntityScript (func_8004DEE0) -
/// tests/host/leaf_entity_r8_harness.c, test_8004DEE0 - to the managed production path:
/// <see cref="LevelScene.RunFrameEntityScript"/> guards the entity's +0x9C script (null offset,
/// zero first byte; gRunEntityScript.c:39) and enters the session-synchronized RPNS VM with
/// arg1 = health &lt; 0, arg2 = -1 and the entity as context (gRunEntityScript.c:40).
/// The scene's ScriptEntryTrace records every func_80069D68 entry with the arguments the caller
/// passed, the managed counterpart of the harness's gInterpretEntityScript call records
/// (ncalls / expect); the session-word effects come from the real CONFT.MIS RPNS pool, decoded
/// from the C VM (gInterpretEntityScript.c, cases 21/25), not from the port output.
/// </summary>
public class FrameEntityScriptWrapperTests
{
    // CONFT.MIS RPNS pool 0x4A2: 99 15 9F 15 9E 19 00 - push 25, op 21 (gGameSession[25]++),
    // push 31, op 21 (gGameSession[31]++), push 30, op 25 (gGameSession[30]--), end
    // (gInterpretEntityScript.c cases 21/25; the same decoding EntityScriptScoringTests cites
    // for Csac 33's retire script). The script never reads arg1/arg2, so its session effect is
    // identical for a live and a dead entity; the health argument is proven at the dispatch
    // record, exactly like the harness argues it at its VM stub.
    private const int SessionScript = 0x4A2;

    // The zero terminator of the pool script at offset 0 (pool[0x1B] == 0): a script offset
    // whose first byte is zero - the harness's "empty script" (script[0] = 0).
    private const int EmptyScript = 0x1B;

    private static (LevelScene Scene, ObjectiveChildPart Entity,
        List<(LiveEntity? Entity, int Script, int Arg1, int Arg2)> Calls, int[] Session) FreshScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableObjectives();
        // A real production entity of the loaded mission (the outpost 113 child part, in
        // world.Units); the harness likewise drives the wrapper with a prepared list entity.
        var entity = scene.Objectives!.Objectives.Single(o => o.Id == 113).ChildPart!;
        var calls = new List<(LiveEntity?, int, int, int)>();
        scene.ScriptEntryTrace = (e, s, a1, a2) => calls.Add((e, s, a1, a2));
        return (scene, entity, calls, scene.PurchasePads!.VmState.GameSession);
    }

    [ConftFact]
    public void NullScriptDispatchesNoVmEntry()
    {
        var (scene, entity, calls, _) = FreshScene();
        entity.FrameScript = 0; // harness: W(ent[0], 0x9C) left 0 - "null script"
        scene.RunFrameEntityScript(entity);
        Assert.Empty(calls); // harness: FCK_EQ(ncalls, 0, "null script")
    }

    [ConftFact]
    public void EmptyFirstByteDispatchesNoVmEntry()
    {
        var (scene, entity, calls, _) = FreshScene();
        Assert.Equal(0, scene.PurchasePads!.Pool.Bytes[EmptyScript]); // disc precondition
        entity.FrameScript = EmptyScript; // harness: script[0] = 0 - "empty script"
        scene.RunFrameEntityScript(entity);
        Assert.Empty(calls); // harness: FCK_EQ(ncalls, 0, "empty script")
    }

    [ConftFact]
    public void LiveHealthEntersVmWithDeadFlagZero()
    {
        var (scene, entity, calls, session) = FreshScene();
        entity.FrameScript = SessionScript;
        entity.Health = 0; // harness: H(ent[0], 0x1C) = 0 (not < 0, so alive)
        int score = session[RpnsVmState.SessionScoreP1], total = session[31], helis = session[RpnsVmState.SessionHelisP2];
        scene.RunFrameEntityScript(entity);
        // harness: expect(0, C_SCRIPT, script, 0, -1, E(0)) - arg1 = 0, arg2 = -1, entity context.
        var call = Assert.Single(calls);
        Assert.Equal(((LiveEntity?)entity, SessionScript, 0, -1), (call.Entity, call.Script, call.Arg1, call.Arg2));
        // The real VM ran the pool script: session[25]++, session[31]++, session[30]--.
        Assert.Equal(score + 1, session[RpnsVmState.SessionScoreP1]);
        Assert.Equal(total + 1, session[31]);
        Assert.Equal(helis - 1, session[RpnsVmState.SessionHelisP2]);
    }

    [ConftFact]
    public void DeadHealthEntersVmWithDeadFlagOne()
    {
        var (scene, entity, calls, session) = FreshScene();
        entity.FrameScript = SessionScript;
        entity.Health = -1; // harness: H(ent[0], 0x1C) = -1 (< 0, so dead)
        int score = session[RpnsVmState.SessionScoreP1], total = session[31], helis = session[RpnsVmState.SessionHelisP2];
        scene.RunFrameEntityScript(entity);
        // harness: expect(1, C_SCRIPT, script, 1, -1, E(0)) - arg1 = 1, arg2 = -1, entity context.
        var call = Assert.Single(calls);
        Assert.Equal(((LiveEntity?)entity, SessionScript, 1, -1), (call.Entity, call.Script, call.Arg1, call.Arg2));
        Assert.Equal(score + 1, session[RpnsVmState.SessionScoreP1]);
        Assert.Equal(total + 1, session[31]);
        Assert.Equal(helis - 1, session[RpnsVmState.SessionHelisP2]);
    }

    [ConftFact]
    public void EntityContextFollowsEachCall()
    {
        var (scene, entity, calls, _) = FreshScene();
        // The outpost itself (also a LiveEntity in world.Units) as the second call's entity.
        var other = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        entity.FrameScript = SessionScript;
        other.FrameScript = SessionScript;
        entity.Health = 0;
        other.Health = -1;
        scene.RunFrameEntityScript(entity);
        scene.RunFrameEntityScript(other);
        // The wrapper passes the called entity as the VM context every time (harness E(0)),
        // with that entity's own health flag - nothing is latched between calls.
        Assert.Equal(2, calls.Count);
        Assert.Equal(((LiveEntity?)entity, SessionScript, 0, -1), (calls[0].Entity, calls[0].Script, calls[0].Arg1, calls[0].Arg2));
        Assert.Equal(((LiveEntity?)other, SessionScript, 1, -1), (calls[1].Entity, calls[1].Script, calls[1].Arg1, calls[1].Arg2));
    }
}
