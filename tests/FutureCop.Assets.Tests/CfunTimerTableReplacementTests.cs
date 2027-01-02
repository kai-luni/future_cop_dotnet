using System;
using System.IO;
using FutureCop.Game;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// TODO 381: every accepted <c>Cfun</c> load publishes its own timer table and tEXT bytecode
/// buffer together, replacing the previous request's publication. <c>gLoadScriptTimers</c>
/// (<c>func_80049420</c>, <c>gLoadScriptTimers.c:79-81</c>) overwrites <c>gScriptTimerTicks</c>
/// and <c>gScriptTimerCount</c> (D_8009F770/D_8009F774) before scaling entries and rebasing
/// offsets to that request's tEXT; <c>gTickScriptTimers</c> (<c>func_80049564</c>,
/// <c>gTickScriptTimers.c:44-59</c>) reads only that pair. The load walk and its random draws
/// stay unchanged, including the draws of requests later superseded.
///
/// These cases extend the single-load C harnesses: <c>tests/host/leaf_engage_harness.c:907-955</c>
/// (<c>test_script_timers</c>, @leaf 80049420: publication, periods 7 -&gt; 35 and -3 -&gt; 15,
/// one draw) and <c>tests/host/leaf_thirty_harness.c:229-263</c> (@leaf 80049564: expiry,
/// trigger gating, finite versus infinite repeats). Neither C case alone exercises two loads;
/// the two-request replacement, the reversed order and the rejected-second-request cases below
/// are port-only extensions of that single-load shape (the scratch C two-load replay lives in
/// the pkg-1231 scratch harness, not in the reference checkout). The mission layout is the
/// synthetic shape of <see cref="PurchasePathTests.BuildSyntheticCfunMission"/> (one empty RPNS
/// pool, Cfun SHDR/SDAT request pairs with matching tFUN/tEXT IDs), extended to two requests
/// with distinct IDs and optional inline load scripts.
/// </summary>
public sealed class CfunTimerTableReplacementTests
{
    // A's buffer: trig@0 = push 1, end; act@2 = ScriptVars[2]++; act@5 = ScriptVars[3]++.
    // Offsets 0/2/5 are valid in both buffers, so an append-only port would execute A's
    // offsets against B's buffer and write the wrong ScriptVars slots.
    private static readonly byte[] ACode = { 0x81, 0x00, 0x82, 0x18, 0x00, 0x83, 0x18, 0x00 };

    // B's buffer: trig@0 = push 1, end; act@2 = ScriptVars[0]++; act@5 = ScriptVars[1]++.
    private static readonly byte[] BCode = { 0x81, 0x00, 0x80, 0x18, 0x00, 0x81, 0x18, 0x00 };

    // A carries the leaf's two periods (leaf_engage_harness.c:915,920): raw 7 -> 35 with one
    // random draw, raw -3 -> mirrored 15 without a draw. Both entries are finite (count 1).
    private static CfunRequest RequestA => new(42, new (int Count, int Period, int RawRem, int Trig, int Act)[]
    {
        (1, 7, 0, 0, 2),
        (1, -3, 0, 0, 5),
    }, ACode);

    // B is a single finite timer: raw 1 -> period 5, remaining = draw % 5, count 1.
    private static CfunRequest RequestB => new(43, new (int Count, int Period, int RawRem, int Trig, int Act)[]
    {
        (1, 1, 0, 0, 2),
    }, BCode);

    [Fact]
    public void SecondAcceptedCfunLoadReplacesFirstTableAndBytecode()
    {
        byte[] mission = BuildMission(RequestA, RequestB);

        // Control accounting for A's positive-period draw although B supersedes A:
        // InitRetailRandomState consumes the session/opcode draws first (80069B58.c:47-54),
        // then draw 1 scales A0 (7 -> 35), draw 2 scales B (1 -> 5); A1 (-3) draws nothing.
        var ctrl = new RetailRandom(0x457);
        new RpnsVmState().InitRetailRandomState(ctrl);
        _ = ctrl.Next(); // A0's draw, kept although A's table is replaced
        int expectedBRem = (int)((uint)ctrl.Next() % 5u);

        var sys = PurchasePadSystem.LoadFromMission(mission, random: new RetailRandom(0x457))!;

        // Only B's entry survives, with B's offsets and initial phase (80049420.c:79-94).
        var b = Assert.Single(sys.Timers);
        Assert.Equal(1, b.Count);
        Assert.Equal(5, b.Period);
        Assert.Equal(expectedBRem, b.Remaining);
        Assert.Equal(0, b.TriggerOffset);
        Assert.Equal(2, b.ActionOffset);
        // The next RNG word matches the control: exactly two timer draws across both loads.
        Assert.Equal(ctrl.Next(), sys.Random.Next());

        // Through zero: exactly zero remaining must not fire (80049564.c:51).
        Assert.Equal(0, sys.TickScriptTimers(expectedBRem));
        Assert.Equal(0, b.Remaining);
        Assert.Equal(0, sys.VmState.ScriptVars[0]);
        // One tick beyond: only B's action fires, exactly once, consuming the finite repeat.
        Assert.Equal(1, sys.TickScriptTimers(1));
        Assert.Equal(4, b.Remaining); // -1 + period 5
        Assert.Equal(0, b.Count);
        Assert.Equal(1, sys.VmState.ScriptVars[0]);

        // Execution witness: tick past A1's mirrored 15 phase. With append-only loading A1
        // would expire here and run offset 5 against B's buffer (ScriptVars[1]++); with the
        // replacement nothing fires and the zero-count timer is not stepped (80049564.c:46-48).
        Assert.Equal(0, sys.TickScriptTimers(16));
        Assert.Equal(4, b.Remaining);
        Assert.Equal(1, sys.VmState.ScriptVars[0]);
        Assert.Equal(0, sys.VmState.ScriptVars[1]);
        Assert.Equal(0, sys.VmState.ScriptVars[2]); // A's actions never run
        Assert.Equal(0, sys.VmState.ScriptVars[3]);
    }

    [Fact]
    public void ReversedRequestsPublishBothAEntriesOverB()
    {
        byte[] mission = BuildMission(RequestB, RequestA);

        var ctrl = new RetailRandom(0x457);
        new RpnsVmState().InitRetailRandomState(ctrl);
        _ = ctrl.Next(); // B's positive-period draw, kept although A supersedes B
        int expectedA0Rem = (int)((uint)ctrl.Next() % 35u); // A0 draws second; A1 (-3) draws nothing

        var sys = PurchasePadSystem.LoadFromMission(mission, random: new RetailRandom(0x457))!;

        // Both A entries replace B, with A's offsets and phases.
        Assert.Equal(2, sys.Timers.Count);
        Assert.Equal(35, sys.Timers[0].Period);
        Assert.Equal(expectedA0Rem, sys.Timers[0].Remaining);
        Assert.Equal((0, 2), (sys.Timers[0].TriggerOffset, sys.Timers[0].ActionOffset));
        Assert.Equal(15, sys.Timers[1].Period);
        Assert.Equal(15, sys.Timers[1].Remaining);
        Assert.Equal((0, 5), (sys.Timers[1].TriggerOffset, sys.Timers[1].ActionOffset));
        Assert.Equal(ctrl.Next(), sys.Random.Next()); // exactly two draws across both loads

        // Both A entries fire exactly once against A's buffer; B's action never runs.
        // A0 expires at tick expectedA0Rem+1 (<= 35), A1 at tick 16; count 1 -> 0 each.
        int fired = 0;
        for (int i = 0; i < 40; i++)
            fired += sys.TickScriptTimers(1);
        Assert.Equal(2, fired);
        Assert.Equal(1, sys.VmState.ScriptVars[2]);
        Assert.Equal(1, sys.VmState.ScriptVars[3]);
        Assert.Equal(0, sys.VmState.ScriptVars[0]); // B's action must never run
        Assert.Equal(0, sys.VmState.ScriptVars[1]);
        Assert.Equal(0, sys.Timers[0].Count);
        Assert.Equal(0, sys.Timers[1].Count);
    }

    [Fact]
    public void RejectedSecondCfunRequestLeavesFirstTableAndBufferIntact()
    {
        // B's first inline load script writes ScriptVars[7] += 1 (push 1, push 7, op 51: the
        // index is the top operand) and then pushes 0, so its low byte is 0:
        // gCreateModuleAssetFromHeader.c:79-81 jumps to done without allocating or running the
        // second script, and gLoadScriptTimers never runs for B. The sentinel write witnesses
        // that the rejection came from the script.
        var rejectedB = RequestB with { FirstLoadScript = new byte[] { 0x81, 0x87, 0x33, 0x80, 0x00 } };
        byte[] mission = BuildMission(RequestA, rejectedB);

        var ctrl = new RetailRandom(0x457);
        new RpnsVmState().InitRetailRandomState(ctrl);
        int expectedA0Rem = (int)((uint)ctrl.Next() % 35u); // only A0 draws; rejected B draws nothing

        var sys = PurchasePadSystem.LoadFromMission(mission, random: new RetailRandom(0x457))!;

        Assert.Equal(1, sys.VmState.ScriptVars[7]); // the rejecting load script ran
        // A's table is intact: both entries, A's offsets and phases.
        Assert.Equal(2, sys.Timers.Count);
        Assert.Equal(35, sys.Timers[0].Period);
        Assert.Equal(expectedA0Rem, sys.Timers[0].Remaining);
        Assert.Equal(15, sys.Timers[1].Period);
        Assert.Equal(15, sys.Timers[1].Remaining);
        Assert.Equal((0, 2), (sys.Timers[0].TriggerOffset, sys.Timers[0].ActionOffset));
        Assert.Equal((0, 5), (sys.Timers[1].TriggerOffset, sys.Timers[1].ActionOffset));
        Assert.Equal(ctrl.Next(), sys.Random.Next()); // the rejection consumes no timer draw

        // A's buffer is intact: A's actions still write ScriptVars[2]/[3] at A's offsets;
        // B's ScriptVars[0]/[1] actions must never run.
        int fired = 0;
        for (int i = 0; i < 40; i++)
            fired += sys.TickScriptTimers(1);
        Assert.Equal(2, fired);
        Assert.Equal(1, sys.VmState.ScriptVars[2]);
        Assert.Equal(1, sys.VmState.ScriptVars[3]);
        Assert.Equal(0, sys.VmState.ScriptVars[0]);
        Assert.Equal(0, sys.VmState.ScriptVars[1]);
        Assert.Equal(1, sys.VmState.ScriptVars[7]); // untouched by the timer walk
    }

    [Fact]
    public void TruncatedSecondTextDoesNotReuseFirstBytecode()
    {
        // The second request is accepted with a valid tFUN and a tEXT tag/id, but its
        // declared size is shorter than the 12-byte header. This is a synthetic malformed
        // input; unlike the retail gLoadScriptTimers, the port guards the bytecode slice.
        var truncated = RequestB with { DeclaredTextSize = 8 };
        var sys = PurchasePadSystem.LoadFromMission(BuildMission(RequestA, truncated),
            random: new RetailRandom(0x457))!;
        var timer = Assert.Single(sys.Timers);
        Assert.Equal(1, timer.Count);
        Assert.Equal(5, timer.Period);
        Assert.Equal((0, 2), (timer.TriggerOffset, timer.ActionOffset));
        int remaining = timer.Remaining;
        Assert.InRange(remaining, 0, 4);

        Assert.Equal(0, sys.TickScriptTimers(remaining + 1));
        Assert.Equal(1, timer.Count);
        Assert.Equal(remaining, timer.Remaining); // no bytecode: no timer walk
        Assert.Equal(0, sys.VmState.ScriptVars[0]);
        Assert.Equal(0, sys.VmState.ScriptVars[1]);
        Assert.Equal(0, sys.VmState.ScriptVars[2]); // A's action must not run
        Assert.Equal(0, sys.VmState.ScriptVars[3]);
    }

    private sealed record CfunRequest(
        uint ReqId,
        (int Count, int Period, int RawRem, int Trig, int Act)[] Timers,
        byte[] Bytecode,
        byte[]? FirstLoadScript = null,
        int? DeclaredTextSize = null);

    /// <summary>
    /// The single-load synthetic shape of <see cref="PurchasePathTests.BuildSyntheticCfunMission"/>
    /// (one empty RPNS pool, then a Cfun SHDR/SDAT pair whose packet carries matching tFUN/tEXT
    /// chunks), extended to any number of requests with distinct IDs. A request with a
    /// <c>FirstLoadScript</c> grows its header past 0x38 and inlines the two NUL-terminated load
    /// scripts at +0x38, the second at +0x38 + the +0x30 word (gCreateModuleAssetFromHeader.c:74-83).
    /// </summary>
    private static byte[] BuildMission(params CfunRequest[] requests)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        // RPNS pool: byte-identical to the single-load shape (empty pool, one SHDR/SDAT pair).
        bw.Write(0x53484F43u); bw.Write(0x20u); bw.Write(0u); bw.Write(0u);
        bw.Write(0x53484452u); bw.Write(0u); bw.Write(0x52504E53u); bw.Write(1u);
        bw.Write(0x53484F43u); bw.Write(24u); bw.Write(0u); bw.Write(0u);
        bw.Write(0x53444154u); bw.Write(0u);

        foreach (var r in requests)
        {
            int tfunSize = 12 + r.Timers.Length * 20;
            int paddedText = (r.Bytecode.Length + 3) & ~3;
            int textSize = 12 + paddedText;

            int headerLen = 0x30;
            int second = 0;
            byte[] region = Array.Empty<byte>();
            if (r.FirstLoadScript is not null)
            {
                // first script + NUL, then an empty second script + NUL, padded to 4 bytes.
                second = r.FirstLoadScript.Length + 1;
                int regionLen = (second + 1 + 3) & ~3;
                region = new byte[regionLen];
                Array.Copy(r.FirstLoadScript, region, r.FirstLoadScript.Length);
                headerLen = 0x38 + regionLen;
            }

            // Cfun SHDR header: tag/len at +0x00/+0x04, SHDR at +0x10, Cfun at +0x18, ID at +0x1C.
            bw.Write(0x53484F43u); bw.Write((uint)headerLen); bw.Write(0u); bw.Write(0u);
            bw.Write(0x53484452u); bw.Write(0u); bw.Write(0x4366756Eu); bw.Write(r.ReqId);
            bw.Write(0u); bw.Write(0u); bw.Write(0u); bw.Write(0u); // +0x20..+0x2C
            if (r.FirstLoadScript is not null)
            {
                bw.Write(second); bw.Write(0u); // +0x30 second-script offset, +0x34
                bw.Write(region);               // +0x38 inline load scripts
            }

            // SHOC/SDAT packet carrying the tFUN/tEXT chunks.
            bw.Write(0x53484F43u); bw.Write((uint)(20 + tfunSize + textSize)); bw.Write(0u); bw.Write(0u);
            bw.Write(0x53444154u);
            bw.Write(0x7446554Eu); bw.Write((uint)tfunSize); bw.Write(r.ReqId);
            foreach (var t in r.Timers)
            {
                bw.Write(t.Count); bw.Write(t.Period); bw.Write(t.RawRem); bw.Write(t.Trig); bw.Write(t.Act);
            }
            bw.Write(0x74455854u); bw.Write((uint)(r.DeclaredTextSize ?? textSize)); bw.Write(r.ReqId);
            bw.Write(r.Bytecode);
            for (int i = r.Bytecode.Length; i < paddedText; i++) bw.Write((byte)0);
        }
        return ms.ToArray();
    }
}
