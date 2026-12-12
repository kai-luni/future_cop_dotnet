using System.Reflection;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 190: the effect pool headroom guard <c>gGuardEffectPoolMessage</c> (<c>@leaf 8003C7B8</c>),
/// whose C leaf case is <c>tests/host/leaf_century_a_harness.c:406-452</c>, run by
/// <c>tests/host/leaf_century_a_test.sh</c>, against <c>gGuardEffectPoolMessage.c:36-64</c>.
/// The port is <see cref="PeriodicParticleEmitter.OnMessage"/> calling the private
/// <c>GuardEffectPoolMessage</c>, with the pools in <see cref="PeriodicParticlePoolState"/>.
/// <para>
/// The object words map as follows: <c>+0x0A</c> (prim count) is <see cref="PeriodicParticleEmitter.Phase"/>
/// against <see cref="PeriodicParticlePoolState.PrimPoolFreeSlots"/>, and <c>+0x08</c> (packet count) is
/// <see cref="PeriodicParticleEmitter.Period"/> against
/// <see cref="PeriodicParticlePoolState.PacketPoolFreeSlots"/>. Message 0 subtracts the 50-slot reserve
/// from each pool and refuses when either remainder compares strictly less than the request; both the
/// remainder and the request are compared as unsigned words (<c>sltu</c>, todo 192), the request after
/// an <c>s16</c> sign extension. Otherwise it fills the definition-derived words. Message 1 masks
/// <c>flags0f</c> with 0x0B.
/// </para>
/// <para>
/// <see cref="PeriodicParticleEmitter.OnMessage"/> clears <c>Unk0C</c>/<c>Unk16</c> after an admitted
/// message-0 burst, so the intermediate guard state is read through the guard itself, which the two
/// pool-verdict/burst tests also pin through the public handler. No arithmetic is repeated here: every
/// expectation is a harness value.
/// </para>
/// </summary>
public sealed class EffectPoolGuardTests
{
    private static readonly MethodInfo Guard = typeof(PeriodicParticleEmitter)
        .GetMethod("GuardEffectPoolMessage", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>The guard's verdict: 1 = refused, 0 = admitted (i.e. the C early return 1).</summary>
    private static int Verdict(PeriodicParticleEmitter emitter, int message, PeriodicParticlePoolState pool) =>
        (int)Guard.Invoke(emitter, new object[] { message, pool })!;

    /// <summary>
    /// A live emitter whose definition carries the harness words (x = 0x4000, y = 0x8000, z = 0x400)
    /// and a scene pool with the given free slots.
    /// </summary>
    private static (PeriodicParticleEmitter Emitter, PeriodicParticlePoolState Pool) Guarded(
        int primFreeSlots = 100, int packetFreeSlots = 100, int x = 0x4000)
    {
        var definition = new PeriodicEmitterDefinition
        {
            Unk20 = x,
            Unk24 = 0x8000,
            Unk2A = 0x400,
            Unk34 = 5,
            Unk36 = 40,
        };
        var emitter = PeriodicParticleEmitter.Allocate(definition);
        Assert.NotNull(emitter);
        var pool = new PeriodicParticlePoolState
        {
            PrimPoolFreeSlots = primFreeSlots,
            PacketPoolFreeSlots = packetFreeSlots,
        };
        return (emitter!, pool);
    }

    /// <summary>Sets the requested prim/packet counts read at <c>+0x0A</c> and <c>+0x08</c>.</summary>
    private static void Request(PeriodicParticleEmitter emitter, int primCount, int packetCount)
    {
        emitter.Phase = (short)primCount;
        emitter.Period = (ushort)packetCount;
    }

    // ---------------------------------------------------------------------------------------------
    // @leaf 8003C7B8: the 50-slot reserve and the per-pool refusal
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void GuardReservesFiftyFreeSlotsOfEachPool()
    {
        // gGuardEffectPoolMessage.c:44-45 subtracts 50 from both remainders.
        Assert.Equal(50, PeriodicParticlePoolState.GuardMargin);
    }

    /// <summary>
    /// The harness boundary (leaf_century_a_harness.c:436-439): 100 free slots minus the reserve leaves
    /// exactly 50, and "50 &lt; 50" is false, so the request of 50 is admitted; 51 is refused.
    /// </summary>
    [Theory]
    [InlineData(50, 50, 0)]
    [InlineData(51, 50, 1)]
    [InlineData(50, 51, 1)]
    [InlineData(51, 51, 1)]
    public void MessageZeroRefusesWhenEitherPoolLacksTheRequestedSlots(int primCount, int packetCount, int expected)
    {
        var (emitter, pool) = Guarded();
        Request(emitter, primCount, packetCount);

        Assert.Equal(expected, Verdict(emitter, 0, pool));
    }

    /// <summary>
    /// Each pool refuses on its own: the primitive pool alone (100 - 50 = 50 &lt; 50 is false, 49 - 50
    /// &lt; 50 is not) and the packet pool alone. Either check alone must trigger.
    /// </summary>
    [Theory]
    [InlineData(100, 100, 0)]
    [InlineData(99, 100, 1)]
    [InlineData(100, 99, 1)]
    [InlineData(99, 99, 1)]
    [InlineData(0x7FFFFFFF / 2, 100, 0)]
    [InlineData(100, 0x7FFFFFFF / 2, 0)]
    public void MessageZeroChecksThePrimitiveAndPacketPoolsIndependently(int primFreeSlots, int packetFreeSlots, int expected)
    {
        var (emitter, pool) = Guarded(primFreeSlots, packetFreeSlots);
        Request(emitter, 50, 50);

        Assert.Equal(expected, Verdict(emitter, 0, pool));
    }

    /// <summary>
    /// An admitted message 0 runs the initial burst, so <see cref="PeriodicParticleEmitter.BurstCountTriggered"/>
    /// increments; a refused one returns before the burst and leaves the counter alone
    /// (gGuardEffectPoolMessage.c:47-51 precedes func_80042AF4 in func_80044610).
    /// </summary>
    [Theory]
    [InlineData(100, 100, 50, 50, 1, 1)]
    [InlineData(99, 100, 50, 50, 0, 0)]
    [InlineData(100, 99, 50, 50, 0, 0)]
    [InlineData(100, 100, 51, 50, 0, 0)]
    [InlineData(100, 100, 50, 51, 0, 0)]
    public void OnMessageZeroBurstsOnlyWhenTheGuardAdmits(
        int primFreeSlots, int packetFreeSlots, int primCount, int packetCount, int expectedReturn, int expectedBursts)
    {
        var (emitter, pool) = Guarded(primFreeSlots, packetFreeSlots);
        Request(emitter, primCount, packetCount);

        Assert.Equal(expectedReturn, emitter.OnMessage(0, pool));
        Assert.Equal(expectedBursts, emitter.BurstCountTriggered);
    }

    // ---------------------------------------------------------------------------------------------
    // @leaf 8003C7B8: unsigned operand widths (gGuardEffectPoolMessage.c:44-45, sltu at 0x8003C820)
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Retail compares the <c>u32</c> <c>free - 50</c> result with the request, so a headroom below
    /// zero wraps to a huge value: 10 free slots minus the 50-slot margin is 0xFFFFFFD8 as unsigned,
    /// which is not less than the request, and the branch to the refusal exit is not taken.
    /// </summary>
    [Theory]
    [InlineData(10, 1000)] // primitive pool wraps alone
    [InlineData(1000, 10)] // packet pool wraps alone
    [InlineData(0, 0)]     // 0 - 50 = -50 wraps in both pools
    public void MessageZeroAdmitsWhenTheMarginSubtractionWrapsNegative(int primFreeSlots, int packetFreeSlots)
    {
        var (emitter, pool) = Guarded(primFreeSlots, packetFreeSlots);
        Request(emitter, 4, 4);

        Assert.Equal(0, Verdict(emitter, 0, pool));
    }

    /// <summary>
    /// The request counts are <c>s16</c> (<c>lh</c> at 0x8003C810 / 0x8003C880) and the compare is
    /// <c>sltu</c>, so a negative count sign-extends to a huge unsigned operand and is refused.
    /// </summary>
    [Theory]
    [InlineData(-1, 4)]  // +0x0A negative
    [InlineData(-50, 4)] // +0x0A negative, far below the headroom
    [InlineData(4, -1)]  // +0x08 negative after the s16 sign extension of 0xFFFF
    public void MessageZeroRefusesANegativeRequest(int primCount, int packetCount)
    {
        var (emitter, pool) = Guarded(1000, 1000);
        Request(emitter, primCount, packetCount);

        Assert.Equal(1, Verdict(emitter, 0, pool));
    }

    /// <summary>
    /// The exact boundary of each pool in unsigned space, at the margin itself and at a larger
    /// headroom: <c>free - 50 == request</c> admits and <c>free - 50 == request - 1</c> refuses.
    /// </summary>
    [Theory]
    [InlineData(50, 1000, 0, 0, 0)]       // primitive: 0 == 0 admits
    [InlineData(50, 1000, 1, 0, 1)]       // primitive: 0 < 1 refuses
    [InlineData(1000, 50, 0, 0, 0)]       // packet: 0 == 0 admits
    [InlineData(1000, 50, 0, 1, 1)]       // packet: 0 < 1 refuses
    [InlineData(450, 1000, 400, 400, 0)]  // primitive: 400 == 400 admits
    [InlineData(449, 1000, 400, 400, 1)]  // primitive: 399 < 400 refuses
    [InlineData(1000, 450, 400, 400, 0)]  // packet: 400 == 400 admits
    [InlineData(1000, 449, 400, 400, 1)]  // packet: 399 < 400 refuses
    public void MessageZeroPinsTheUnsignedHeadroomBoundary(
        int primFreeSlots, int packetFreeSlots, int primCount, int packetCount, int expected)
    {
        var (emitter, pool) = Guarded(primFreeSlots, packetFreeSlots);
        Request(emitter, primCount, packetCount);

        Assert.Equal(expected, Verdict(emitter, 0, pool));
    }

    /// <summary>
    /// The wrapped admission also reaches the public handler: the guard does not refuse, so message 0
    /// runs the burst and <see cref="PeriodicParticleEmitter.BurstCountTriggered"/> increments.
    /// </summary>
    [Fact]
    public void OnMessageZeroBurstsWhenTheMarginSubtractionWrapsNegative()
    {
        var (emitter, pool) = Guarded(10, 10);
        Request(emitter, 4, 4);

        Assert.Equal(1, emitter.OnMessage(0, pool));
        Assert.Equal(1, emitter.BurstCountTriggered);
    }

    // ---------------------------------------------------------------------------------------------
    // @leaf 8003C7B8: definition-derived field initialisation (leaf_century_a_harness.c:428-434)
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The harness words: x = 0x4000 gives (0x4000 * 75) &gt;&gt; 14 = 75 into <c>+0x16</c>, y = 0x8000 gives
    /// (0x8000 * 75) &gt;&gt; 14 = 150 into <c>+0x04</c>, z = 0x400 gives (0x400 * 75) &gt;&gt; 10 = 75 into <c>+0x14</c>
    /// (<see cref="PeriodicParticleEmitter.IntervalTicks"/>); <c>+0x0C</c> mirrors <c>+0x16</c> and
    /// <c>flags0f</c> is cleared.
    /// </summary>
    [Fact]
    public void MessageZeroFillsTheDefinitionDerivedWordsAtTheGuardBoundary()
    {
        var (emitter, pool) = Guarded();
        Request(emitter, 50, 50);
        emitter.Unk16 = 0x1234;
        emitter.Unk04 = 0x1234;
        emitter.Unk0C = 0x1234;
        emitter.IntervalTicks = 0x1234;
        emitter.Flags0F = 0xFF;

        Assert.Equal(0, Verdict(emitter, 0, pool));

        Assert.Equal(75, emitter.Unk16);
        Assert.Equal(150, emitter.Unk04);
        Assert.Equal(75, emitter.Unk0C);
        Assert.Equal(75, emitter.IntervalTicks);
        Assert.Equal(0, emitter.Flags0F);
    }

    /// <summary>
    /// <c>+0x0C</c> is a copy of <c>+0x16</c>, not a coincidence of the harness value: x = 0x2000 gives
    /// (0x2000 * 75) &gt;&gt; 14 = 37 in both, while <c>+0x14</c> keeps its own z-derived 75.
    /// </summary>
    [Fact]
    public void MessageZeroMirrorsUnk16IntoUnk0C()
    {
        var (emitter, pool) = Guarded(x: 0x2000);
        Request(emitter, 50, 50);

        Assert.Equal(0, Verdict(emitter, 0, pool));

        Assert.Equal(37, emitter.Unk16);
        Assert.Equal(emitter.Unk16, emitter.Unk0C);
        Assert.Equal(75, emitter.IntervalTicks);
    }

    /// <summary>
    /// A refusal returns at gGuardEffectPoolMessage.c:47-48, before any of the word writes, so the
    /// definition-derived fields keep their previous values.
    /// </summary>
    [Theory]
    [InlineData(99, 100, 50, 50)]
    [InlineData(100, 99, 50, 50)]
    public void RefusedMessageZeroLeavesTheDerivedWordsUntouched(int primFreeSlots, int packetFreeSlots, int primCount, int packetCount)
    {
        var (emitter, pool) = Guarded(primFreeSlots, packetFreeSlots);
        Request(emitter, primCount, packetCount);
        emitter.Unk16 = 0x0123;
        emitter.Unk04 = 0x0456;
        emitter.Unk0C = 0x0789;
        emitter.IntervalTicks = 0x0ABC;
        emitter.Flags0F = 0xFF;

        Assert.Equal(1, Verdict(emitter, 0, pool));

        Assert.Equal(0x0123, emitter.Unk16);
        Assert.Equal(0x0456, emitter.Unk04);
        Assert.Equal(0x0789, emitter.Unk0C);
        Assert.Equal(0x0ABC, emitter.IntervalTicks);
        Assert.Equal(0xFF, emitter.Flags0F);
    }

    // ---------------------------------------------------------------------------------------------
    // @leaf 8003C7B8: message 1 flag mask (leaf_century_a_harness.c:445-447)
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void MessageOneMasksFlags0FWith0x0B()
    {
        var (emitter, pool) = Guarded();
        emitter.Flags0F = 0xFF;

        Assert.Equal(0, Verdict(emitter, 1, pool));

        Assert.Equal(0x0B, emitter.Flags0F);
    }

    /// <summary>Message 1 is not gated by the pools: a packet-pool refusal does not reach the mask.</summary>
    [Fact]
    public void MessageOneMaskIsNotGatedByThePools()
    {
        var (emitter, pool) = Guarded(packetFreeSlots: 0);
        Request(emitter, 50, 51);
        emitter.Flags0F = 0xFF;

        Assert.Equal(0, Verdict(emitter, 1, pool));

        Assert.Equal(0x0B, emitter.Flags0F);
    }
}
