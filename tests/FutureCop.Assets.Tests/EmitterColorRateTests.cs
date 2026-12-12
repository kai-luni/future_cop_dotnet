using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Transfers the three C harness cases of <c>gComputeEmitterColorRates</c> (<c>func_80043250</c>,
/// <c>src/game/renderer-scene/gComputeEmitterColorRates.c:45-85</c>) from
/// <c>tests/host/leaf_extra_harness.c:983-1006</c> (<c>@leaf 80043250</c>) to
/// <see cref="PeriodicParticleEmitter.ComputeColorRates"/> and <see cref="PeriodicParticleEmitter.Setup"/>.
/// </summary>
public sealed class EmitterColorRateTests
{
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

    private static PeriodicEmitterDefinition LeafDefinition(
        byte unk51,
        byte unk52,
        byte unk53,
        byte unk54,
        byte unk55,
        byte unk56,
        short unk58,
        byte unk5A,
        short unk34 = 20,
        short unk36 = 10) => new()
    {
        Unk34 = unk34,
        Unk36 = unk36,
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
        Unk51 = unk51,
        Unk52 = unk52,
        Unk53 = unk53,
        Unk54 = unk54,
        Unk55 = unk55,
        Unk56 = unk56,
        Unk58 = unk58,
        Unk5A = unk5A,
        Unk5B = 6,
        Unk5C = unchecked((short)0x9999),
        Unk5E = 0x3F,
        Unk5F = 0x2C,
    };

    [Fact]
    public void ComputeColorRates_DeltaMode_ComputesSignedQ12StepsAndSwapsOnlyGreen()
    {
        var emitter = new PeriodicParticleEmitter
        {
            Flags8C = 0,
            Rgb0R = 10,
            Rgb0G = 40,
            Rgb0B = 20,
            Rgb1R = 26,
            Rgb1G = 24,
            Rgb1B = 20,
            UnkA6 = 64,
        };

        emitter.ComputeColorRates();

        Assert.Equal((short)1024, emitter.Unk96);
        Assert.Equal((short)-1024, emitter.Unk98);
        Assert.Equal((short)0, emitter.Unk9A);

        Assert.Equal((byte)10, emitter.Rgb0R);
        Assert.Equal((byte)26, emitter.Rgb1R);
        Assert.Equal((byte)24, emitter.Rgb0G);
        Assert.Equal((byte)40, emitter.Rgb1G);
        Assert.Equal((byte)20, emitter.Rgb0B);
        Assert.Equal((byte)20, emitter.Rgb1B);
    }

    [Fact]
    public void ComputeColorRates_SumModeSmallDivisor_ZeroesAllStepsWithoutSwapping()
    {
        var emitter = new PeriodicParticleEmitter
        {
            Flags8C = 1,
            Rgb0R = 10,
            Rgb0G = 24,
            Rgb0B = 20,
            Rgb1R = 26,
            Rgb1G = 40,
            Rgb1B = 20,
            Unk96 = 1024,
            Unk98 = -1024,
            Unk9A = 5,
            UnkA6 = 15,
        };

        emitter.ComputeColorRates();

        Assert.Equal((short)0, emitter.Unk96);
        Assert.Equal((short)0, emitter.Unk98);
        Assert.Equal((short)0, emitter.Unk9A);

        Assert.Equal((byte)10, emitter.Rgb0R);
        Assert.Equal((byte)24, emitter.Rgb0G);
        Assert.Equal((byte)20, emitter.Rgb0B);
        Assert.Equal((byte)26, emitter.Rgb1R);
        Assert.Equal((byte)40, emitter.Rgb1G);
        Assert.Equal((byte)20, emitter.Rgb1B);
    }

    [Fact]
    public void ComputeColorRates_SumModePostSwapColours_Yields4096OnAllSteps()
    {
        var emitter = new PeriodicParticleEmitter
        {
            Flags8C = 1,
            Rgb0R = 10,
            Rgb0G = 24,
            Rgb0B = 20,
            Rgb1R = 26,
            Rgb1G = 40,
            Rgb1B = 20,
            UnkA6 = 54,
        };

        emitter.ComputeColorRates();

        Assert.Equal((short)4096, emitter.Unk96);
        Assert.Equal((short)4096, emitter.Unk98);
        Assert.Equal((short)4096, emitter.Unk9A);

        Assert.Equal((byte)10, emitter.Rgb0R);
        Assert.Equal((byte)24, emitter.Rgb0G);
        Assert.Equal((byte)20, emitter.Rgb0B);
        Assert.Equal((byte)26, emitter.Rgb1R);
        Assert.Equal((byte)40, emitter.Rgb1G);
        Assert.Equal((byte)20, emitter.Rgb1B);
    }

    [Fact]
    public void ComputeColorRates_SequentialLeaf80043250Vector_MatchesCStateCarryover()
    {
        var emitter = new PeriodicParticleEmitter
        {
            Flags8C = 0,
            Rgb0R = 10,
            Rgb0G = 40,
            Rgb0B = 20,
            Rgb1R = 26,
            Rgb1G = 24,
            Rgb1B = 20,
            UnkA6 = 64,
        };

        // Case 1: delta mode -> +1024, -1024, 0 and swaps only channel 1 (green).
        emitter.ComputeColorRates();
        Assert.Equal((short)1024, emitter.Unk96);
        Assert.Equal((short)-1024, emitter.Unk98);
        Assert.Equal((short)0, emitter.Unk9A);
        Assert.Equal((byte)10, emitter.Rgb0R);
        Assert.Equal((byte)24, emitter.Rgb0G);
        Assert.Equal((byte)40, emitter.Rgb1G);

        // Case 2: sum mode with UnkA6 < 0x10 -> zeroes all steps and leaves endpoints untouched.
        emitter.Flags8C = 1;
        emitter.UnkA6 = 15;
        emitter.ComputeColorRates();
        Assert.Equal((short)0, emitter.Unk96);
        Assert.Equal((short)0, emitter.Unk98);
        Assert.Equal((short)0, emitter.Unk9A);
        Assert.Equal((byte)24, emitter.Rgb0G);
        Assert.Equal((byte)40, emitter.Rgb1G);

        // Case 3: sum mode with UnkA6 = 54 on post-swap (10, 24, 20) -> 4096 on all three steps.
        emitter.UnkA6 = 54;
        emitter.ComputeColorRates();
        Assert.Equal((short)4096, emitter.Unk96);
        Assert.Equal((short)4096, emitter.Unk98);
        Assert.Equal((short)4096, emitter.Unk9A);
    }

    [Fact]
    public void Setup_SumModeDefinitionWithPostSwapColours_Yields4096OnAllSteps()
    {
        var emitter = new PeriodicParticleEmitter();
        var definition = LeafDefinition(
            unk51: 10,
            unk52: 24,
            unk53: 20,
            unk54: 26,
            unk55: 40,
            unk56: 20,
            unk58: 54,
            unk5A: 1);

        Assert.True(PeriodicParticleEmitter.Setup(emitter, definition, new RecordingMemory()));

        Assert.Equal((byte)1, emitter.Flags8C);
        Assert.Equal((short)54, emitter.UnkA6);
        Assert.Equal((short)4096, emitter.Unk96);
        Assert.Equal((short)4096, emitter.Unk98);
        Assert.Equal((short)4096, emitter.Unk9A);

        Assert.Equal((byte)10, emitter.Rgb0R);
        Assert.Equal((byte)24, emitter.Rgb0G);
        Assert.Equal((byte)20, emitter.Rgb0B);
        Assert.Equal((byte)26, emitter.Rgb1R);
        Assert.Equal((byte)40, emitter.Rgb1G);
        Assert.Equal((byte)20, emitter.Rgb1B);
    }
}
