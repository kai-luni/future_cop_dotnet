using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 189: the three-stage particle colour drain. <c>func_80042864</c>
/// (<c>src/game/renderer-scene/gDrainParticleColor.c:37-65</c>, <c>@leaf 80042864</c>) is ported by
/// <see cref="PeriodicParticleEmitter.DrainParticleColor"/>
/// (<c>src/FutureCop.Game/PeriodicParticleEmitter.cs:1115-1140</c>). The C record's <c>+0x15</c>
/// total, <c>+0x16</c> first and <c>+0x17</c> second are <see cref="PeriodicParticleNode.R"/>,
/// <see cref="PeriodicParticleNode.G"/> and <see cref="PeriodicParticleNode.B"/>.
/// <list type="number">
/// <item>The three pinned cases of <c>tests/host/leaf_extra_harness.c:888-904</c>
/// (<c>tests/host/leaf_extra_test.sh</c>) through the helper: a zero total aborts, a drain cascades
/// second -> first -> total, and the total clamps at 0 instead of wrapping as a byte.</item>
/// <item>An authored sum-mode emitter (<c>Flags8C &amp; 1</c>) through the production
/// <see cref="PeriodicParticleEmitter.AdvanceFrame"/> -&gt; <c>TickChain</c> path, which drains the
/// active chain on the scheduled <c>((frame ^ index) &amp; 3) == 0</c> steps only.</item>
/// </list>
/// </summary>
public sealed class ParticleColorDrainTests
{
    /// <summary>
    /// Stands in for <c>func_80017EBC</c>/<c>func_800181D4</c>/<c>func_80017B88</c>: records every
    /// allocation request and free, hands back prepared blocks, and answers the detail gate.
    /// </summary>
    private sealed class RecordingMemory : IPeriodicEmitterMemory
    {
        public List<(int Size, int Tag)> Allocs { get; } = new();
        public List<object> Frees { get; } = new();
        public Queue<object?> Results { get; } = new();
        public int LowDetail { get; set; }

        public object? Alloc(int size, int tag)
        {
            Allocs.Add((size, tag));
            if (Results.Count > 0) return Results.Dequeue();
            if (size == PeriodicParticleEmitter.ObjectByteSize) return new PeriodicParticleEmitter();
            var nodes = new PeriodicParticleNode[size / PeriodicParticleEmitter.NodeByteSize];
            for (int i = 0; i < nodes.Length; i++) nodes[i] = new PeriodicParticleNode();
            return nodes;
        }

        public void Free(object block) => Frees.Add(block);
        public int IsLowDetail() => LowDetail;
    }

    /// <summary>
    /// The authored <c>0x60</c>-byte kind-<c>0x5E</c> definition of the emitter tests, retuned for
    /// the drain: sum mode (<c>+0x5A</c> bit 0), a burst colour budget of <c>Rgb0 = 20/10/5</c>
    /// (<c>+0x51..+0x53</c>), a <c>+0x58</c> fade length of 2400 that gives
    /// <c>Unk96 = (35 &lt;&lt; 12) / 2400 = 59</c>, and a <c>+0x20</c> of <c>0x8000</c> for a
    /// 150-tick particle life.
    /// </summary>
    private static PeriodicEmitterDefinition DrainDefinition() => new()
    {
        Unk20 = 0x8000,
        Unk34 = 20,
        Unk36 = 10,
        Unk38 = 0x1111,
        Unk3A = 0x2222,
        Unk3C = 50,
        Unk3E = 0x40,
        Unk40 = 0x10,
        Unk42 = 0x100,
        Unk44 = 0x3333,
        Unk46 = 0x4444,
        Unk48 = 0x5555,
        Unk4A = 0x6666,
        Unk4C = 0x7777,
        Unk4E = 0x8888,
        Unk50 = 0x08,
        Unk51 = 20,
        Unk52 = 10,
        Unk53 = 5,
        Unk54 = 0xA4,
        Unk55 = 0xA5,
        Unk56 = 0xA6,
        Unk58 = -2400,
        Unk5A = 1,
        Unk5B = 0,
        Unk5C = unchecked((short)0x9999),
        Unk5E = 0x3F,
        Unk5F = 0x2C,
    };

    // ---------------------------------------------------------------------------------------------
    // @leaf 80042864 (leaf_extra_harness.c:888-904): the helper itself.
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>gDrainParticleColor.c:39-41</c>: a zero total (<c>+0x15</c>, <see
    /// cref="PeriodicParticleNode.R"/>) returns before any stage is touched, whatever the amount
    /// (<c>leaf_extra_harness.c:893-895</c>).
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(12)]
    [InlineData(255)]
    public void ZeroTotalLeavesFirstAndSecondUnchanged(int amount)
    {
        var node = new PeriodicParticleNode { R = 0, G = 8, B = 9 }; // total 0, first 8, second 9

        PeriodicParticleEmitter.DrainParticleColor(node, amount);

        Assert.Equal((byte)0, node.R);
        Assert.Equal((byte)8, node.G);
        Assert.Equal((byte)9, node.B);
    }

    /// <summary>
    /// <c>gDrainParticleColor.c:42-57</c>: the second stage absorbs the drain first and passes the
    /// remainder to the first stage, which again absorbs up to its value; the total is untouched
    /// because the drain stops on the first stage (<c>leaf_extra_harness.c:896-900</c>).
    /// </summary>
    [Fact]
    public void DrainCascadesFromSecondToFirstAndStopsBeforeTheTotal()
    {
        var node = new PeriodicParticleNode { R = 20, G = 10, B = 5 }; // total 20, first 10, second 5

        PeriodicParticleEmitter.DrainParticleColor(node, 12);

        Assert.Equal((byte)0, node.B);  // second 5 is absorbed completely
        Assert.Equal((byte)3, node.G);  // first 10 - (12 - 5) = 3
        Assert.Equal((byte)20, node.R); // the drain returned on the first stage
    }

    /// <summary>
    /// <c>gDrainParticleColor.c:58-64</c>: a second drain larger than the stages left clamps the
    /// total at 0 (<c>leaf_extra_harness.c:901-903</c>), it neither goes negative nor wraps as a
    /// byte.
    /// </summary>
    [Fact]
    public void FurtherDrainOfThirtyClampsFirstAndTotalAtZero()
    {
        var node = new PeriodicParticleNode { R = 20, G = 10, B = 5 }; // total 20, first 10, second 5
        PeriodicParticleEmitter.DrainParticleColor(node, 12);
        Assert.Equal((byte)20, node.R);
        Assert.Equal((byte)3, node.G);
        Assert.Equal((byte)0, node.B);

        PeriodicParticleEmitter.DrainParticleColor(node, 30);

        Assert.Equal((byte)0, node.G);  // first 3 is absorbed
        Assert.Equal((byte)0, node.R);  // total 20 - 27 clamps to 0, not 249 (0xF9)
    }

    // ---------------------------------------------------------------------------------------------
    // Production path: AdvanceFrame -> TickChain (PeriodicParticleEmitter.cs:897-916, 1053-1057).
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A live sum-mode emitter: message 0 bursts nodes whose colour is the authored
    /// <c>Rgb0 = 20/10/5</c>, and each <see cref="PeriodicParticleEmitter.AdvanceFrame"/> step drains
    /// the chain members whose <c>(frame ^ index) &amp; 3 == 0</c> and whose <c>B14</c> bit 0 is
    /// clear by <c>s4 = ((Unk96 * dt) &lt;&lt; 2) / 300 = 3</c>.
    /// </summary>
    [Fact]
    public void SumModeAdvanceFrameDrainsTheScheduledChainMembers()
    {
        var emitter = new PeriodicParticleEmitter();
        var src = DrainDefinition();
        Assert.True(PeriodicParticleEmitter.Setup(emitter, src, new RecordingMemory()));

        // The authored definition is sum mode, and its colour rate is the 59 computed by
        // gComputeEmitterColorRates.c:52-57 for the 20/10/5 budget.
        Assert.Equal((byte)1, (byte)(emitter.Flags8C & 1));
        Assert.Equal((byte)20, emitter.Rgb0R);
        Assert.Equal((byte)10, emitter.Rgb0G);
        Assert.Equal((byte)5, emitter.Rgb0B);
        Assert.Equal((short)59, emitter.Unk96);
        int s4 = ((emitter.Unk96 * RetailClock.TicksPerFrame) << 2) / 300;
        Assert.Equal(3, s4);

        var pool = new PeriodicParticlePoolState();
        Assert.Equal(1, emitter.OnMessage(0, pool));
        Assert.Equal(10, emitter.ActiveCount);

        var nodes = new List<PeriodicParticleNode>();
        for (var n = emitter.ActiveHead; n is not null; n = n.Next)
        {
            nodes.Add(n);
            Assert.Equal((byte)20, n.R);
            Assert.Equal((byte)10, n.G);
            Assert.Equal((byte)5, n.B);
            Assert.Equal(0, n.B14 & 1); // the drain is not blocked for this node
        }
        Assert.Equal(10, nodes.Count);

        // Frame 0: indices 0 and 4 are scheduled, 1..3 and 5..9 are not.
        pool.FrameCounter = 0;
        Assert.True(emitter.AdvanceFrame(RetailClock.TicksPerFrame, pool));

        Assert.Equal((byte)20, nodes[0].R);
        Assert.Equal((byte)10, nodes[0].G);
        Assert.Equal((byte)2, nodes[0].B); // second 5 - 3, nothing cascaded yet
        Assert.Equal((byte)2, nodes[4].B);
        for (int i = 1; i <= 3; i++)
        {
            Assert.Equal((byte)20, nodes[i].R);
            Assert.Equal((byte)10, nodes[i].G);
            Assert.Equal((byte)5, nodes[i].B);
        }

        // Frame 1: index 0 is no longer scheduled, index 1 is, so the head keeps its budget.
        pool.FrameCounter = 1;
        Assert.True(emitter.AdvanceFrame(RetailClock.TicksPerFrame, pool));

        Assert.Equal((byte)20, nodes[0].R);
        Assert.Equal((byte)10, nodes[0].G);
        Assert.Equal((byte)2, nodes[0].B);
        Assert.Equal((byte)2, nodes[1].B);
        Assert.Equal((byte)10, nodes[1].G);
    }
}
