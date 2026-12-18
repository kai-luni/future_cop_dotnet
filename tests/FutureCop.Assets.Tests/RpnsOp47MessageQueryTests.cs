using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// RPNS opcode 47 (<c>80069D68.c:372-378</c>): a zero tag asks the script-owning entity itself
/// (<c>ent-&gt;update(0xC, ent, a, 0)</c>), any other tag the first D_8009FA40 entry whose +0x14 word
/// matches (<c>gSendMessageByTag</c>, <c>func_8004DE80</c>, <c>gSendMessageByTag.c:40-49</c>). Both push
/// the signed answer, so a branch in the script consumes the return value itself - no queued entity
/// command stands in for it. The C leaf fixture is <c>tests/host/leaf_hundred_a_harness.c:755-765</c>
/// of the decompilation repository; docs/todo/265-rpns-self-and-tag-query.md.
/// </summary>
public class RpnsOp47MessageQueryTests
{
    /// <summary>
    /// CONFT.MIS RPNS pool offset of the action script of <c>Cfun</c> timer 100 (0x5BB). Its 40 bytes
    /// up to the next entry point (0x5E3) are the widest slot no other pad, timer or entity record
    /// enters, and the test below ticks no frame, so the timer body never runs the patched bytes on
    /// its own path.
    /// </summary>
    private const int PatchedScriptOffset = 1467;

    /// <summary>Message 12 of the base handler (<c>gEntityBaseHandler.c:101-102</c>).</summary>
    private const int FieldQueryMessage = 12;

    /// <summary>
    /// A unit that answers message 12 with <c>argument + offset</c> and records every query it
    /// received, standing in for the entity handlers whose field query the port does not model.
    /// </summary>
    private sealed class QueryProbe : LiveEntity
    {
        private readonly int _tag;
        private readonly int _offsetFromArgument;

        public QueryProbe(int tag, int offsetFromArgument)
        {
            _tag = tag;
            _offsetFromArgument = offsetFromArgument;
        }

        /// <summary>Every (message, argument) pair the probe was asked for.</summary>
        public List<(int Message, int Argument)> Queries { get; } = new();

        public override int RecordId => _tag;

        public override int DispatchType => 0;

        public override (int X, int Z) GroundPosition => (0, 0);

        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message != FieldQueryMessage)
                return BaseHandler(message, this, world, data);
            int argument = data is int value ? value : 0;
            Queries.Add((message, argument));
            return argument + _offsetFromArgument;
        }
    }

    /// <summary>
    /// The bytecode every scene-path query below runs, 22 bytes into the patched pool slot:
    /// <c>push arg1</c> (the tag), <c>push -32</c> (the query argument), op 47, store the answer in
    /// gScriptVmVars[60], then branch on <c>answer == -91</c> into gScriptVmVars[61]. Both words are
    /// outside the session words the scene syncs around an entity script, so they keep the answer.
    /// </summary>
    private static byte[] Op47Script() => new byte[]
    {
        0x05,                   // op 5: push the caller operand arg1 = the tag
        0x01, 0x1F,             // op 1: push ~0x1F = -32 = the query argument
        0x2F,                   // op 47: a = the entity's (or tag match's) message-12 answer
        0xBC, 0x20,             // op 32: gScriptVmVars[60] = answer
        0xBC, 0x13,             // op 19: push gScriptVmVars[60]
        0x01, 0x5A,             // op 1: push ~0x5A = -91
        0x21,                   // op 33: a = (answer == -91)
        0x14, 0x06,             // op 20 (0x14): a == 0 -> jump to the false arm
        0x81,                   // op 0x80 | 1: push 1
        0xBD, 0x20,             // op 32: gScriptVmVars[61] = 1
        0x08, 0x04,             // op 8: jump over the false arm
        0x80,                   // op 0x80 | 0: push 0
        0xBD, 0x20,             // op 32: gScriptVmVars[61] = 0
        0x00,                   // stop
    };

    /// <summary>
    /// gSendMessageByTag (func_8004DE80): the walk in list order stops at the first +0x14 match and
    /// sends it message 12 with the script operand, so the second entry of the same tag and the head
    /// are never asked. The assertions mirror the C leaf case
    /// (leaf_hundred_a_harness.c:756-764: <c>gSendMessageByTag(0xfedc, -32) == -91</c> once,
    /// <c>0x1fedc</c> and an empty list miss, and a miss invokes no callback).
    /// </summary>
    [Fact]
    public void SendMessageByTagAsksOnlyTheFirstMatchWithMessageTwelve()
    {
        var world = new EntityWorld();
        var head = new QueryProbe(tag: 1, offsetFromArgument: 0);
        var winner = new QueryProbe(tag: 0xFEDC, offsetFromArgument: -59);
        var second = new QueryProbe(tag: 0xFEDC, offsetFromArgument: 0);
        world.Spawn(head);
        world.Spawn(winner);
        world.Spawn(second);
        Assert.Equal(new LiveEntity[] { head, winner, second }, world.Units.ToArray());

        Assert.Equal(-91, world.SendMessageByTag(0xFEDC, -32));
        Assert.Equal(new[] { (FieldQueryMessage, -32) }, winner.Queries);
        Assert.Empty(second.Queries);
        Assert.Empty(head.Queries);

        // A tag wider than the u16 at +0x14 cannot match, and a miss reaches no receiver.
        Assert.Equal(0, world.SendMessageByTag(0x1FEDC, 55));
        Assert.Empty(head.Queries);
        Assert.Single(winner.Queries);

        Assert.Equal(0, new EntityWorld().SendMessageByTag(0xFEDC, 55));
    }

    /// <summary>
    /// Op 47 of the production interpreter pops the tag first and the argument second, pushes the
    /// signed answer of the tag query and leaves no other stack effect: the script returns -91
    /// instead of the tag or the argument it popped.
    /// </summary>
    [Fact]
    public void Op47PushesTheSignedAnswerOfTheTagQuery()
    {
        var state = new RpnsVmState();
        var queries = new List<(int Tag, int Argument)>();
        state.OnQueryMessageByTag = (tag, argument) =>
        {
            queries.Add((tag, argument));
            return -91;
        };

        // push 0xFEDC, push -32, op 47, stop.
        var script = new byte[] { 0x04, 0x00, 0x00, 0xFE, 0xDC, 0x01, 0x1F, 0x2F, 0x00 };
        Assert.Equal(-91, RpnsScriptVm.Execute(script, state));
        Assert.Equal(new[] { (0xFEDC, -32) }, queries);

        // Without a tag hook the same script pushes 0, the C behaviour behind the host stub
        // (tests/host/rpns-purchase/harness.c:80, golden row op47_tag_query_stub_zero).
        state.OnQueryMessageByTag = null;
        Assert.Equal(0, RpnsScriptVm.Execute(script, state));
    }

    /// <summary>
    /// Production-path regression: the scene's own entity-script runner
    /// (<see cref="EntityWorld.OnScript"/>, wired in <c>LevelScene.EnableObjectives</c>) executes an
    /// RPNS script whose op 47 is fed by its caller operand. A zero tag must reach the script-owning
    /// entity only, a tag must reach the first unit carrying it, and a miss must push 0; each answer is
    /// then consumed by the script's own branch. Restoring the default fall-through of op 47 leaves
    /// both evidence words untouched and fails here.
    /// </summary>
    [ConftFact]
    public void SceneEntityScriptAsksTheOwnerForZeroTagAndTheFirstTagMatchOtherwise()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        byte[] bytes = File.ReadAllBytes(mission);
        var pool = RpnsPool.Extract(bytes)!;
        byte[] script = Op47Script();

        // The pool is copied out of the SDAT packet, so patch the slot in the file the scene reads.
        int poolStart = bytes.AsSpan().IndexOf(pool.Slice(0)[..64]);
        Assert.True(poolStart > 0, "the RPNS pool of CONFT.MIS was not found in the file");
        script.CopyTo(bytes.AsSpan(poolStart + PatchedScriptOffset));

        string patched = Path.Combine(Path.GetTempPath(), $"conft-op47-{Guid.NewGuid():N}.MIS");
        try
        {
            File.WriteAllBytes(patched, bytes);
            var scene = new LevelScene(patched);
            scene.EnableObjectives();
            var pads = scene.PurchasePads!;
            var world = scene.Entities!;
            Assert.Equal(script, pads.Pool.Slice(PatchedScriptOffset)[..script.Length].ToArray());

            // Nothing may enter the patched window: a pad, timer or record script that started inside
            // it would run the injected bytes on another path.
            int[] inside = pads.Pads.SelectMany(p => new[] { p.Script0Offset, p.Script2Offset })
                .Concat(pads.Timers.SelectMany(t => new[] { t.TriggerOffset, t.ActionOffset }))
                .Concat(MissionEntities.Parse(bytes).SelectMany(r => r.Scripts))
                .Where(offset => offset > PatchedScriptOffset && offset < PatchedScriptOffset + script.Length)
                .ToArray();
            Assert.Empty(inside);

            // The scene placed these units first; the probes are the only carriers of the tag.
            var owner = new QueryProbe(tag: 5, offsetFromArgument: -1);
            var tagged = new QueryProbe(tag: 0xFEDC, offsetFromArgument: -59);
            world.Spawn(owner);
            world.Spawn(tagged);
            Assert.Single(world.Units, unit => (unit.RecordId & 0xFFFF) == 0xFEDC);
            var scriptVars = pads.VmState.ScriptVars;
            scriptVars[60] = 0;
            scriptVars[61] = 0;

            // Zero tag: the script-owning entity answers its own message 12 with the script operand,
            // and the walk never runs.
            world.OnScript!(owner, PatchedScriptOffset, 0, -1);
            Assert.Equal(new[] { (FieldQueryMessage, -32) }, owner.Queries);
            Assert.Empty(tagged.Queries);
            Assert.Equal(-33, scriptVars[60]);            // the owner's answer, argument - 1
            Assert.Equal(0, scriptVars[61]);              // not the -91 the branch tests for

            // Tag 0xFEDC: the probe carrying it answers, the owner is not asked again.
            world.OnScript!(owner, PatchedScriptOffset, 0xFEDC, -1);
            Assert.Single(owner.Queries);
            Assert.Equal(new[] { (FieldQueryMessage, -32) }, tagged.Queries);
            Assert.Equal(-91, scriptVars[60]);
            Assert.Equal(1, scriptVars[61]);              // the branch consumed the return value

            // Tag 0x1FEDC matches no +0x14 word: the query pushes 0 and reaches no receiver.
            scriptVars[60] = 7;
            scriptVars[61] = 7;
            world.OnScript!(owner, PatchedScriptOffset, 0x1FEDC, -1);
            Assert.Single(owner.Queries);
            Assert.Single(tagged.Queries);
            Assert.Equal(0, scriptVars[60]);
            Assert.Equal(0, scriptVars[61]);
        }
        finally
        {
            File.Delete(patched);
        }
    }
}
