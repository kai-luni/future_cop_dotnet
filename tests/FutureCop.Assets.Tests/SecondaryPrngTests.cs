using FutureCop.Game;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Parity tests for <see cref="SecondaryPrng"/> (<c>func_800196C4</c>, <c>gAdvanceSecondaryPrng.c</c>;
/// seeded by <c>func_800197A8</c>, <c>gSeedPrng.c</c> via <c>func_80019720</c>, <c>gNextLcgRand.c</c>).
/// </summary>
public sealed class SecondaryPrngTests
{
    /// <summary>
    /// Vectors transferred directly from <c>tests/host/leaf_hundred_c_harness.c:138-147</c>
    /// (<c>@leaf 800196C4</c> in <c>future-cop-lapd-ps1</c>).
    /// </summary>
    [Fact]
    public void LeafHundredC_VectorsMatchFunc800196C4()
    {
        var prng = new SecondaryPrng();
        for (int i = 0; i < 20; i++)
            prng.State[i] = 0x1000 + i * 0x10;

        prng.Cursor = 0;
        Assert.Equal(0x2150, prng.Next()); // wrap sums entries 19 and 2
        Assert.Equal(19, prng.Cursor);
        Assert.Equal(0x2150, prng.State[19]);

        Assert.Equal(0x2130, prng.Next()); // next sums entries 18 and 1
        Assert.Equal(18, prng.Cursor);

        prng.Cursor = 5;
        prng.State[4] = 100;
        prng.State[7] = 23;
        Assert.Equal(123, prng.Next()); // middle pair
        Assert.Equal(23, prng.State[7]); // source unchanged

        prng.Cursor = 1;
        prng.State[0] = 51;
        prng.State[3] = 7;
        prng.State[19] = 99;
        Assert.Equal(58, prng.Next()); // cursor one uses entry zero
        Assert.Equal(0, prng.Cursor);
        Assert.Equal(99, prng.State[19]); // wrap slot unchanged
    }

    /// <summary>
    /// Sequence of 25 draws from the retail boot/mission seed <c>0x457</c> (<c>gInitReciprocalTable</c>
    /// <c>func_80019828</c> -&gt; <c>gSeedPrng(0x457)</c>), verified across a full 20-entry ring wrap
    /// against <c>gSeedPrng.c</c> + <c>gAdvanceSecondaryPrng.c</c> and checked for reset determinism and
    /// independence from the primary stream <see cref="RetailRandom"/> (<c>func_80019668</c>).
    /// </summary>
    [Fact]
    public void RetailSeed0x457_SequenceMatchesCReferenceAndResetsCleanly()
    {
        int[] expected =
        {
            unchecked((int)0x9F45A941),
            0x0604B5F4,
            unchecked((int)0x9977C47B),
            0x0D899E94,
            0x5B8D1D77,
            unchecked((int)0xFE3352FA),
            0x6B5F031D,
            unchecked((int)0xA6777012),
            0x64DBFBE6,
            unchecked((int)0x9A469B0F),
            unchecked((int)0xA960EC7E),
            0x7B4BBCEC,
            unchecked((int)0xDAC8999F),
            unchecked((int)0xBF859441),
            unchecked((int)0xB0C89078),
            unchecked((int)0xE67C1933),
            0x1B08EAFD,
            unchecked((int)0xDDF95051),
            unchecked((int)0xE70F02F5),
            unchecked((int)0x84E15AC5),
            0x7D3EF992,
            unchecked((int)0xED13B8E9),
            0x1E591F40,
            unchecked((int)0x8AC89826),
            0x48A0D660,
        };

        var secondary = new SecondaryPrng();
        Assert.Equal(0x14, secondary.Cursor);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], secondary.Next());

        secondary.Seed(SecondaryPrng.DefaultSeed);
        Assert.Equal(0x14, secondary.Cursor);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], secondary.Next());

        var primary = new RetailRandom(SecondaryPrng.DefaultSeed);
        secondary.Seed(SecondaryPrng.DefaultSeed);
        Assert.NotEqual(primary.Next(), secondary.Next());
    }
}
