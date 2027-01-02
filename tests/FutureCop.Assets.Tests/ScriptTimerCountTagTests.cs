using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 378: RPNS op 56 (80069D68.c:382-384) with kind 0x7E reaches gSendCommandByTag
/// (func_8004DC64, gSendCommandByTag.c:50-52), which forwards straight to gSetScriptTimerCount
/// (func_8004953C, gSetScriptTimerCount.c:34-41): only the exact kind writes the addressed
/// timer's repeat count, signed and whole, bypassing the entity list. The VM cases replay
/// tests/host/leaf_hw_free_b_harness.c:884-916 (test_8004DC64) and
/// tests/host/leaf_final_harness.c:329-352 (test_script_timer_count) against the port; the
/// expiry behaviour comes from gTickScriptTimers.c:44-59. All op-56 kind-0x7E commands here
/// are synthetic: neither the shipped CONFT.MIS RPNS pool nor its Cfun tEXT bytecode issues
/// that kind (disc scan of both payloads found no 0x7E op-56 sequence).
/// </summary>
public sealed class ScriptTimerCountTagTests
{
    /// <summary>A tag-matched type-5 entity: AcceptsEntityCommand stores every kind for it.</summary>
    private sealed class TagProbe : LiveEntity
    {
        public TagProbe(int recordId)
        {
            RecordIdValue = recordId;
            Health = 1000;
            MaxHealth = 1000;
            Coord = new CollisionCoord(0, 0, 0, 0x800, 0x400, 0x400);
        }

        public int RecordIdValue { get; }
        public override int RecordId => RecordIdValue;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) =>
            BaseHandler(message, this, world, data);
    }

    // Op 56 (0x38) pops a = value, b = kind, c = tag (80069D68.c:184-194,382-384), so the
    // stream pushes c, b, a in that order. Immediate encodings follow 80069D68.c:180-183
    // (single-byte push) and :198-218 (ops 1..4).
    private static byte[] Op56(int tag, int kind, int value)
    {
        var code = new List<byte>();
        Push(code, tag);
        Push(code, kind);
        Push(code, value);
        code.Add(0x38);
        code.Add(0x00);
        return code.ToArray();
    }

    private static void Push(List<byte> code, int v)
    {
        if (v is >= 0 and <= 127) { code.Add((byte)(0x80 | v)); return; }
        if (v is >= -256 and <= -1) { code.Add(0x01); code.Add((byte)~v); return; }
        if (v is >= 128 and <= 383) { code.Add(0x02); code.Add((byte)(v - 0x80)); return; }
        if (v is >= 0 and <= 65535) { code.Add(0x03); code.Add((byte)(v >> 8)); code.Add((byte)v); return; }
        code.Add(0x04);
        code.Add((byte)(v >> 24));
        code.Add((byte)(v >> 16));
        code.Add((byte)(v >> 8));
        code.Add((byte)v);
    }

    private static (int Count, int Period, int Remaining, int Trig, int Act)[] Snapshot(PurchasePadSystem sys) =>
        sys.Timers.Select(t => (t.Count, t.Period, t.Remaining, t.TriggerOffset, t.ActionOffset)).ToArray();

    // The three C-fixture counts of leaf_final_harness.c:330 ({1,...},{6,...},{11,...});
    // negative raw periods keep period/remaining deterministic (80049420.c:87-89). Trigger 0
    // pushes 1 (true); action at offset 2 bumps ScriptVars[0].
    private static byte[] ThreeTimerMission() => PurchasePathTests.BuildSyntheticCfunMission(
        new (int count, int period, int rawRem, int trig, int act)[]
        {
            (1, -40, 0, 0, 2),
            (6, -40, 0, 0, 2),
            (11, -40, 0, 0, 2),
        },
        new byte[] { 0x81, 0x00, 0x80, 0x18, 0x00 });

    /// <summary>
    /// VM regression: op 56 against the VM loaded by LoadFromMission writes only the addressed
    /// count, keeps the full signed value, chains the previous hook and queues no entity command.
    /// Kinds 0x7D/0x17E/0x69 leave the counts alone; the zero-tag self dispatch stays self.
    /// </summary>
    [Fact]
    public void Op56_Kind7E_WritesOnlyAddressedCount_KeepsSignedValue_ChainsHook_QueuesNothing()
    {
        var world = new EntityWorld();
        var probe1 = world.Spawn(new TagProbe(1));
        var probe2 = world.Spawn(new TagProbe(2));
        var chained = new List<(int Tag, int Op, int Arg)>();
        var vm = new RpnsVmState { OnCommandByTag = (t, o, a) => chained.Add((t, o, a)) };
        var sys = PurchasePadSystem.LoadFromMission(ThreeTimerMission(), vmState: vm, world: world)!;
        Assert.Equal(3, sys.Timers.Count);
        Assert.Equal(new[] { 1, 6, 11 }, sys.Timers.Select(t => t.Count).ToArray());
        var before = Snapshot(sys);

        // Entry 1 to -123 through the loaded VM (c=1, b=0x7E, a=-123).
        RpnsScriptVm.Execute(Op56(1, 0x7E, -123), sys.VmState);
        Assert.Equal(-123, sys.Timers[1].Count);
        Assert.Equal(1, sys.Timers[0].Count);
        Assert.Equal(11, sys.Timers[2].Count);
        // Full stride: only the addressed count moved (leaf_final_harness.c:344-346).
        var after = Snapshot(sys);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(before[i].Period, after[i].Period);
            Assert.Equal(before[i].Remaining, after[i].Remaining);
            Assert.Equal(before[i].Trig, after[i].Trig);
            Assert.Equal(before[i].Act, after[i].Act);
            if (i != 1) Assert.Equal(before[i].Count, after[i].Count);
        }
        // Hook chaining preserved; the 0x7E bypass queues nothing (8004DC64.c:50-52).
        Assert.Equal((1, 0x7E, -123), chained[^1]);
        Assert.Equal(0, sys.QueuedCommandCount(probe1));
        Assert.Equal(0, sys.QueuedCommandCount(probe2));
        Assert.Equal(0, sys.PendingCommandCount);

        // Entry 2 to 2026: only the addressed count changes.
        RpnsScriptVm.Execute(Op56(2, 0x7E, 2026), sys.VmState);
        Assert.Equal(2026, sys.Timers[2].Count);
        Assert.Equal(-123, sys.Timers[1].Count);
        Assert.Equal(1, sys.Timers[0].Count);
        Assert.Equal((2, 0x7E, 2026), chained[^1]);
        Assert.Equal(0, sys.QueuedCommandCount(probe2));
        Assert.Equal(0, sys.PendingCommandCount);

        // Kinds 0x7D, 0x17E and 0x69 leave every timer count alone.
        var counts = Snapshot(sys);
        RpnsScriptVm.Execute(Op56(1, 0x7D, 88), sys.VmState);
        RpnsScriptVm.Execute(Op56(1, 0x17E, 89), sys.VmState);
        RpnsScriptVm.Execute(Op56(1, 0x69, 66), sys.VmState);
        Assert.Equal(counts, Snapshot(sys));
        // 0x7D/0x17E are ordinary kinds: the entity walk still delivers them to the matching
        // tag (8004DC64.c:58-62), proving the bypass stayed exact; the queue stores bytes, so
        // (byte)0x17E lands as 0x7E. 0x69 bypasses without queueing.
        Assert.Equal(2, sys.QueuedCommandCount(probe1));
        Assert.Equal(((byte)0x7D, (byte)88), sys.CommandQueueOf(probe1)[0]);
        Assert.Equal(((byte)0x7E, (byte)89), sys.CommandQueueOf(probe1)[1]);
        Assert.Equal((1, 0x69, 66), chained[^1]);

        // Zero-tag self dispatch stays on the self path (80069D68.c:380-381), not the tag hook,
        // and never addresses timer 0.
        (int Op, int Arg) self = (-1, -1);
        sys.VmState.OnSelfEntityCommand = (o, a) => self = (o, a);
        int chainCount = chained.Count;
        RpnsScriptVm.Execute(Op56(0, 0x7E, 5), sys.VmState);
        Assert.Equal((0x7E, 5), self);
        Assert.Equal(chainCount, chained.Count);
        Assert.Equal(1, sys.Timers[0].Count);
    }

    /// <summary>
    /// Setter boundary replay of leaf_final_harness.c:329-352 (@leaf 8004953C): only the exact
    /// kind 0x7E writes, the signed value is retained, index zero clears at the setter (not as
    /// a tagged VM send) and the last entry exercises the full timer stride.
    /// </summary>
    [Fact]
    public void Setter_ExactKind7EOnly_SignedCount_IndexZero_AndFullStride()
    {
        var sys = PurchasePadSystem.LoadFromMission(ThreeTimerMission())!;
        Assert.Equal(new[] { 1, 6, 11 }, sys.Timers.Select(t => t.Count).ToArray());
        var expected = Snapshot(sys);

        sys.SetScriptTimerCount(1, 0x7D, 88); // preceding opcode is a no-op
        Assert.Equal(expected, Snapshot(sys));
        sys.SetScriptTimerCount(1, 0x17E, 89); // matching low byte is not the matching opcode
        Assert.Equal(expected, Snapshot(sys));

        sys.SetScriptTimerCount(1, 0x7E, -123); // only middle count changes, signed value retained
        expected[1].Count = -123;
        Assert.Equal(expected, Snapshot(sys));

        sys.SetScriptTimerCount(0, 0x7E, 0); // timer zero can be cleared
        expected[0].Count = 0;
        Assert.Equal(expected, Snapshot(sys));

        sys.SetScriptTimerCount(2, 0x7E, 2026); // last fixture entry uses the full timer stride
        expected[2].Count = 2026;
        Assert.Equal(expected, Snapshot(sys));
    }

    /// <summary>
    /// With a true trigger and an observable action, clearing then rearming a nonzero index
    /// through the VM: zero freezes remaining time (gTickScriptTimers.c:46-48), after expiry a
    /// positive count decrements once (:57-59) and a negative one persists. No entity command
    /// is queued at any step.
    /// </summary>
    [Fact]
    public void Op56_Kind7E_ClearFreezesRemaining_RearmFires_PositiveDecrementOnce_NegativePersists()
    {
        // Timer 1 starts disabled (count 0); trigger 0 pushes 1 (true), action at offset 5 bumps
        // ScriptVars[1]. Timer 0 is a disabled decoy. Raw period -40 -> period 200, remaining 200
        // (80049420.c:87-89), so expiry is deterministic.
        byte[] mission = PurchasePathTests.BuildSyntheticCfunMission(
            new (int count, int period, int rawRem, int trig, int act)[]
            {
                (0, -40, 0, 0, 2),
                (0, -40, 0, 0, 5),
            },
            new byte[] { 0x81, 0x00, 0x80, 0x18, 0x00, 0x81, 0x18, 0x00 });
        var world = new EntityWorld();
        var probe = world.Spawn(new TagProbe(1));
        var sys = PurchasePadSystem.LoadFromMission(mission, world: world)!;
        Assert.Equal(200, sys.Timers[1].Period);
        Assert.Equal(200, sys.Timers[1].Remaining);

        // Zero count freezes remaining time: the walk skips before subtracting.
        Assert.Equal(0, sys.TickScriptTimers(1000));
        Assert.Equal(200, sys.Timers[1].Remaining);
        Assert.Equal(0, sys.VmState.ScriptVars[1]);

        // Rearm through the VM, then expire: positive count decrements once.
        RpnsScriptVm.Execute(Op56(1, 0x7E, 3), sys.VmState);
        Assert.Equal(3, sys.Timers[1].Count);
        Assert.Equal(0, sys.TickScriptTimers(200)); // remaining == 0 must not fire (80049564.c:51)
        Assert.Equal(0, sys.Timers[1].Remaining);
        Assert.Equal(3, sys.Timers[1].Count);
        Assert.Equal(1, sys.TickScriptTimers(1));
        Assert.Equal(199, sys.Timers[1].Remaining);
        Assert.Equal(2, sys.Timers[1].Count);
        Assert.Equal(1, sys.VmState.ScriptVars[1]);

        // Clear again: remaining freezes at its current value, no further action runs.
        RpnsScriptVm.Execute(Op56(1, 0x7E, 0), sys.VmState);
        Assert.Equal(0, sys.Timers[1].Count);
        Assert.Equal(0, sys.TickScriptTimers(1000));
        Assert.Equal(199, sys.Timers[1].Remaining);
        Assert.Equal(1, sys.VmState.ScriptVars[1]);

        // Negative count persists across fires (only positives decrement).
        RpnsScriptVm.Execute(Op56(1, 0x7E, -123), sys.VmState);
        Assert.Equal(-123, sys.Timers[1].Count);
        Assert.Equal(1, sys.TickScriptTimers(200));
        Assert.Equal(199, sys.Timers[1].Remaining);
        Assert.Equal(-123, sys.Timers[1].Count);
        Assert.Equal(2, sys.VmState.ScriptVars[1]);
        Assert.Equal(1, sys.TickScriptTimers(200));
        Assert.Equal(-123, sys.Timers[1].Count);
        Assert.Equal(3, sys.VmState.ScriptVars[1]);

        // Only the addressed entry changed; the decoy stayed disabled; nothing was queued.
        Assert.Equal(0, sys.Timers[0].Count);
        Assert.Equal(200, sys.Timers[0].Remaining);
        Assert.Equal(0, sys.VmState.ScriptVars[0]);
        Assert.Equal(0, sys.QueuedCommandCount(probe));
        Assert.Equal(0, sys.PendingCommandCount);
    }

    /// <summary>
    /// Scene wrapper on shipped PA/CONFT.MIS (57 timers): a synthetic op 56 (33, 0x7E, 44)
    /// through the scene's chained tag hook sets entry 33's count to 44 before the next tick,
    /// leaving the other 56 counts and entry 33's remaining time untouched. The authored count
    /// of tFUN entry 33 is -1 (disc read of PA/CONFT.MIS, rawPeriod 62).
    /// </summary>
    [ConftFact]
    public void ConftSceneWrapper_Op56_Index33_Value44_AppliesBeforeNextTick()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableObjectives(); // the playable entry's purchase-pad load (MenuFlow -> EnableFiring)
        var pads = scene.PurchasePads!;
        Assert.Equal(57, pads.Timers.Count);
        Assert.Equal(-1, pads.Timers[33].Count);
        var countsBefore = pads.Timers.Select(t => t.Count).ToArray();
        int remainingBefore = pads.Timers[33].Remaining;

        RpnsScriptVm.Execute(Op56(33, 0x7E, 44), pads.VmState);

        Assert.Equal(44, pads.Timers[33].Count);
        Assert.Equal(remainingBefore, pads.Timers[33].Remaining); // before the next tick
        for (int i = 0; i < pads.Timers.Count; i++)
            if (i != 33) Assert.Equal(countsBefore[i], pads.Timers[i].Count);
        foreach (var entity in scene.Entities!.Units.Where(e => e.RecordId == 33))
            Assert.Equal(0, pads.QueuedCommandCount(entity));
        Assert.Equal(0, pads.PendingCommandCount);
    }
}
