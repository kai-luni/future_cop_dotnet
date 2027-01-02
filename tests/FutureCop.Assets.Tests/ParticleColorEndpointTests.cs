using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 195: the particle colour endpoint step. <c>func_800428FC</c>
/// (<c>src/game/gameplay-ai/gStepParticleColor.c:28-75</c>, <c>@leaf 800428FC</c>) is ported by
/// <see cref="PeriodicParticleEmitter.StepParticleColor"/>
/// (<c>src/FutureCop.Game/PeriodicParticleEmitter.cs:1141-1213</c>). The C record's <c>+0x15</c>,
/// <c>+0x16</c> and <c>+0x17</c> positions are <see cref="PeriodicParticleNode.R"/>,
/// <see cref="PeriodicParticleNode.G"/> and <see cref="PeriodicParticleNode.B"/>, its <c>+0x14</c>
/// flag byte is <see cref="PeriodicParticleNode.B14"/>, the <c>+0x8F..+0x91</c> lower bounds are
/// <see cref="PeriodicParticleEmitter.Rgb0R"/>/<see cref="PeriodicParticleEmitter.Rgb0G"/>/
/// <see cref="PeriodicParticleEmitter.Rgb0B"/>, the <c>+0x92..+0x94</c> upper bounds are
/// <see cref="PeriodicParticleEmitter.Rgb1R"/>/<see cref="PeriodicParticleEmitter.Rgb1G"/>/
/// <see cref="PeriodicParticleEmitter.Rgb1B"/>, and the <c>+0x8C</c> mode flag is
/// <see cref="PeriodicParticleEmitter.Flags8C"/>.
/// <list type="bullet">
/// <item>The clamp vectors of <c>tests/host/leaf_extra_harness.c:928-950</c>
/// (<c>tests/host/leaf_extra_test.sh</c>): bit 1 clear sets the per-axis completion bit
/// (<c>1</c>/<c>2</c>/<c>4</c>), bit 1 set toggles the per-axis bounce bit (<c>8</c>/<c>16</c>/<c>32</c>)
/// instead, at both endpoints of every axis.</item>
/// <item>A live ping-pong emitter through the production
/// <see cref="PeriodicParticleEmitter.AdvanceFrame"/> -&gt; <c>TickChain</c> path, which reaches the
/// upper blue endpoint and then reverses on its next scheduled colour step without any manual
/// <see cref="PeriodicParticleNode.B14"/> write.</item>
/// </list>
/// </summary>
public sealed class ParticleColorEndpointTests
{
    /// <summary>
    /// Stands in for <c>func_80017EBC</c>/<c>func_800181D4</c>/<c>func_80017B88</c>: hands back the
    /// emitter object and node pools the setup asks for and answers the detail gate.
    /// </summary>
    private sealed class RecordingMemory : IPeriodicEmitterMemory
    {
        public object? Alloc(int size, int tag)
        {
            if (size == PeriodicParticleEmitter.ObjectByteSize) return new PeriodicParticleEmitter();
            var nodes = new PeriodicParticleNode[size / PeriodicParticleEmitter.NodeByteSize];
            for (int i = 0; i < nodes.Length; i++) nodes[i] = new PeriodicParticleNode();
            return nodes;
        }

        public void Free(object block) { }

        public int IsLowDetail() => 0;
    }

    /// <summary>
    /// The <c>leaf_extra_harness.c:931-933</c> bounds record: lower <c>10/20/30</c>, upper
    /// <c>50/60/70</c>, mode taken from <paramref name="flags8C"/>.
    /// </summary>
    private static PeriodicParticleEmitter BoundedEmitter(byte flags8C) => new()
    {
        Flags8C = flags8C,
        Rgb0R = 10,
        Rgb0G = 20,
        Rgb0B = 30,
        Rgb1R = 50,
        Rgb1G = 60,
        Rgb1B = 70,
    };

    /// <summary>
    /// A live ping-pong emitter: <c>+0x5A</c> bit 1 (<see cref="PeriodicParticleEmitter.Flags8C"/>),
    /// a <c>+0x58</c> fade length of 400 that gives
    /// <c>Unk9A = (5 &lt;&lt; 12) / 400 = 51</c> for the <c>65..70</c> blue span, and a <c>+0x20</c> of
    /// <c>0x8000</c> for a 600-tick particle life. Red and green have no span, so only blue moves.
    /// </summary>
    private static PeriodicEmitterDefinition PingPongDefinition() => new()
    {
        Unk20 = 0x8000,
        Unk34 = 1,
        Unk36 = 1,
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
        Unk51 = 0,
        Unk52 = 0,
        Unk53 = 65,
        Unk54 = 0,
        Unk55 = 0,
        Unk56 = 70,
        Unk58 = -400,
        Unk5A = 2,
        Unk5B = 0,
        Unk5C = unchecked((short)0x9999),
        Unk5E = 0x3F,
        Unk5F = 0x2C,
    };

    // ---------------------------------------------------------------------------------------------
    // @leaf 800428FC (leaf_extra_harness.c:928-950): the helper itself.
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>gStepParticleColor.c:30-72</c> with <c>a[0x8C] &amp; 2</c> clear: the mixed
    /// <c>(45,25,50) + (10,-10,5)</c> vector clamps x at its upper bound <c>50</c> and y at its lower
    /// bound <c>20</c>, moves z freely to <c>55</c>, and sets the x and y completion bits
    /// (<c>leaf_extra_harness.c:935-939</c>). A repeat step re-clamps the finished axes and keeps
    /// the same bits: clamp mode latches rather than reverses.
    /// </summary>
    [Fact]
    public void ClampModeMixedVectorClampsAndSetsTheCompletionBits()
    {
        var emitter = BoundedEmitter(0);
        var node = new PeriodicParticleNode { R = 45, G = 25, B = 50, B14 = 0 };

        emitter.StepParticleColor(node, 10, -10, 5);

        Assert.Equal((byte)50, node.R); // x +10 clamps at the upper bound
        Assert.Equal((byte)20, node.G); // y -10 clamps at the lower bound
        Assert.Equal((byte)55, node.B); // z +5 stays inside 30..70
        Assert.Equal(0x03, node.B14);   // x(1) | y(2)

        emitter.StepParticleColor(node, 10, -10, 5);

        Assert.Equal((byte)50, node.R);
        Assert.Equal((byte)20, node.G);
        Assert.Equal((byte)60, node.B);
        Assert.Equal(0x03, node.B14); // the same bits are re-set, not toggled away
    }

    /// <summary>
    /// <c>gStepParticleColor.c:30-72</c>: each axis clamps at its own pair of bounds and sets only
    /// its own completion bit - <c>1</c> for <c>+0x15</c>, <c>2</c> for <c>+0x16</c> and <c>4</c>
    /// for <c>+0x17</c>.
    /// </summary>
    [Theory]
    [InlineData(10, 0, 0, 45, 25, 50, 50, 25, 50, 0x01)] // x reaches 60 >= 50
    [InlineData(-10, 0, 0, 15, 25, 50, 10, 25, 50, 0x01)] // x reaches 5 <= 10
    [InlineData(0, 40, 0, 45, 25, 50, 45, 60, 50, 0x02)] // y reaches 65 >= 60
    [InlineData(0, -10, 0, 45, 25, 50, 45, 20, 50, 0x02)] // y reaches 15 <= 20
    [InlineData(0, 0, 25, 45, 25, 50, 45, 25, 70, 0x04)] // z reaches 75 >= 70
    [InlineData(0, 0, -25, 45, 25, 50, 45, 25, 30, 0x04)] // z reaches 25 <= 30
    public void ClampModeClampsEachAxisIndependently(
        int dx, int dy, int dz,
        int startR, int startG, int startB,
        int endR, int endG, int endB,
        int flags)
    {
        var emitter = BoundedEmitter(0);
        var node = new PeriodicParticleNode
        {
            R = (byte)startR,
            G = (byte)startG,
            B = (byte)startB,
            B14 = 0,
        };

        emitter.StepParticleColor(node, dx, dy, dz);

        Assert.Equal((byte)endR, node.R);
        Assert.Equal((byte)endG, node.G);
        Assert.Equal((byte)endB, node.B);
        Assert.Equal((byte)flags, node.B14);
    }

    /// <summary>
    /// <c>gStepParticleColor.c:57-72</c> with <c>a[0x8C] &amp; 2</c> set: blue starts at <c>65</c>
    /// with clear flags, <c>+10</c> clamps at the upper bound <c>70</c> and toggles the blue bounce
    /// bit on (<c>0x20</c>), and <c>-50</c> clamps at the lower bound <c>30</c> and toggles it back
    /// off (<c>leaf_extra_harness.c:941-949</c>). An OR in place of the XOR would leave
    /// <c>0x20</c> set after the second step.
    /// </summary>
    [Fact]
    public void PingPongModeTogglesTheBlueBounceBitAtBothEndpoints()
    {
        var emitter = BoundedEmitter(2);
        var node = new PeriodicParticleNode { B = 65, B14 = 0 };

        emitter.StepParticleColor(node, 0, 0, 10);

        Assert.Equal((byte)70, node.B);
        Assert.Equal(0x20, node.B14);

        emitter.StepParticleColor(node, 0, 0, -50);

        Assert.Equal((byte)30, node.B);
        Assert.Equal(0x00, node.B14);
    }

    /// <summary>
    /// <c>gStepParticleColor.c:30-56</c>: the red and green channels toggle their own bounce bits
    /// (<c>8</c>/<c>16</c>) instead of setting the completion bits, and a step that stays inside the
    /// bounds leaves the bit alone.
    /// </summary>
    [Fact]
    public void PingPongModeTogglesTheRedAndGreenBounceBits()
    {
        var emitter = BoundedEmitter(2);

        var red = new PeriodicParticleNode { R = 45, B14 = 0 };
        emitter.StepParticleColor(red, 10, 0, 0);
        Assert.Equal((byte)50, red.R);
        Assert.Equal(0x08, red.B14);
        emitter.StepParticleColor(red, -10, 0, 0);
        Assert.Equal((byte)40, red.R); // inside 10..50, so the bit stays set
        Assert.Equal(0x08, red.B14);
        emitter.StepParticleColor(red, -50, 0, 0);
        Assert.Equal((byte)10, red.R);
        Assert.Equal(0x00, red.B14);

        var green = new PeriodicParticleNode { G = 55, B14 = 0 };
        emitter.StepParticleColor(green, 0, 10, 0);
        Assert.Equal((byte)60, green.G);
        Assert.Equal(0x10, green.B14);
        emitter.StepParticleColor(green, 0, -40, 0);
        Assert.Equal((byte)20, green.G);
        Assert.Equal(0x00, green.B14);
    }

    // ---------------------------------------------------------------------------------------------
    // Production path: AdvanceFrame -> TickChain (PeriodicParticleEmitter.cs:1053-1071).
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A live ping-pong emitter built by <see cref="PeriodicParticleEmitter.Setup"/> and message 0:
    /// the single pooled node bursts at blue <c>65</c> with clear flags, and each
    /// <see cref="PeriodicParticleEmitter.AdvanceFrame"/> step colour-steps the chain members whose
    /// <c>(frame ^ index) &amp; 3 == 0</c> by <c>v9A = ((Unk9A * dt) &lt;&lt; 2) / 300 = 3</c>, signing
    /// that step from the node's own blue bounce bit. Blue therefore rises to the <c>70</c> endpoint,
    /// has the bit toggled on, and on the next scheduled frame moves back down to <c>67</c> with no
    /// test-side direction write; a fourth step clamps at <c>65</c> and toggles the bit off.
    /// Dropping the <c>B14 &amp; 0x20</c> read from <c>TickChain</c> pins blue at <c>70</c>.
    /// </summary>
    [Fact]
    public void PingPongAdvanceFrameReversesTheLiveNodeAtTheUpperBlueEndpoint()
    {
        var emitter = new PeriodicParticleEmitter();
        var src = PingPongDefinition();
        Assert.True(PeriodicParticleEmitter.Setup(emitter, src, new RecordingMemory()));

        // Authored ping-pong mode with the 51 rate gComputeEmitterColorRates.c:69-73 derives from
        // the 5-wide blue span over the 400-tick fade, and 3 index-tick units per 5-tick frame.
        Assert.Equal((byte)2, (byte)(emitter.Flags8C & 2));
        Assert.Equal((byte)0, (byte)(emitter.Flags8C & 1));
        Assert.Equal((byte)0, emitter.Rgb0R);
        Assert.Equal((byte)0, emitter.Rgb0G);
        Assert.Equal((byte)65, emitter.Rgb0B);
        Assert.Equal((byte)70, emitter.Rgb1B);
        Assert.Equal((short)0, emitter.Unk96);
        Assert.Equal((short)0, emitter.Unk98);
        Assert.Equal((short)51, emitter.Unk9A);
        int v9A = ((emitter.Unk9A * RetailClock.TicksPerFrame) << 2) / 300;
        Assert.Equal(3, v9A);

        var pool = new PeriodicParticlePoolState();
        Assert.Equal(1, emitter.OnMessage(0, pool));
        Assert.Equal(1, emitter.ActiveCount);
        var node = Assert.IsType<PeriodicParticleNode>(emitter.ActiveHead);
        Assert.Equal((byte)65, node.B);
        Assert.Equal(0x00, node.B14);

        // Frames 0..12: index 0 is scheduled on 0, 4, 8 and 12 only.
        var blue = new List<byte>();
        var flags = new List<byte>();
        for (uint frame = 0; frame <= 12; frame++)
        {
            pool.FrameCounter = frame;
            Assert.True(emitter.AdvanceFrame(RetailClock.TicksPerFrame, pool));
            blue.Add(node.B);
            flags.Add(node.B14);
        }

        Assert.Equal((byte)68, blue[0]);  // 65 + 3, still inside 65..70
        Assert.Equal(0x00, flags[0]);
        Assert.Equal((byte)68, blue[3]);  // frame 3 is not a scheduled colour step
        Assert.Equal((byte)70, blue[4]);  // 71 clamps at the upper endpoint
        Assert.Equal(0x20, flags[4]);     // and turns the bounce bit on
        Assert.Equal((byte)70, blue[7]);
        Assert.Equal((byte)67, blue[8]);  // reversed without any manual direction write
        Assert.Equal(0x20, flags[8]);
        Assert.Equal((byte)65, blue[12]); // 64 clamps at the lower endpoint
        Assert.Equal(0x00, flags[12]);    // and turns the bounce bit off again
        Assert.Equal(0x00, node.B14 & 1);
    }
}
