using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Pins the per-point placement shortcuts against the full func_8001006C compose: the translation a
/// compose returns does not depend on the local rotation, so <see cref="ScriptRender.ComposeTranslation"/>
/// and <see cref="LevelScene.PlacedPointMatrix"/> must give the same words as composing the whole
/// matrix, including saturation and the s16 wrap of out-of-range parent words.
/// </summary>
public class ComposeTranslationTests
{
    private static readonly int[] Identity = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };

    // The compose as it stood before the shortcuts (one loop over the three rows and the translation).
    private static Gte.Mat ReferenceCompose(Gte.Mat local, Gte.Mat parent)
    {
        Span<short> r = stackalloc short[9];
        int[] pw = parent.W;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                int w = pw[j * 3 + i];
                r[i * 3 + j] = i == 1 ? (short)((-w) >> 4) : (short)(w >> 4);
            }
        int[] lw = local.W;
        Span<int> input = stackalloc int[12]
        {
            lw[0], lw[1], lw[2], lw[3], lw[4], lw[5], lw[6], lw[7], lw[8], local.Tx, local.Ty, local.Tz,
        };
        var outW = new int[9];
        int tx = 0, ty = 0, tz = 0;
        for (int i = 0; i < 4; i++)
        {
            short x = (short)(input[i * 3] >> 4), y = (short)(input[i * 3 + 1] >> 4), z = (short)(input[i * 3 + 2] >> 4);
            int c0 = (int)Math.Clamp(((long)r[0] * x + (long)r[1] * y + (long)r[2] * z) >> 12, -32768, 32767) << 4;
            int c1 = (-(int)Math.Clamp(((long)r[3] * x + (long)r[4] * y + (long)r[5] * z) >> 12, -32768, 32767)) << 4;
            int c2 = (int)Math.Clamp(((long)r[6] * x + (long)r[7] * y + (long)r[8] * z) >> 12, -32768, 32767) << 4;
            if (i < 3)
            {
                outW[i * 3] = c0;
                outW[i * 3 + 1] = c1;
                outW[i * 3 + 2] = c2;
            }
            else
            {
                tx = c0; ty = c1; tz = c2;
            }
        }
        return new Gte.Mat(outW, tx + parent.Tx, ty + parent.Ty, tz + parent.Tz);
    }

    private static Gte.Mat RandomMatrix(Random rng, int range) => new(
        Enumerable.Range(0, 9).Select(_ => rng.Next(-range, range)).ToArray(),
        rng.Next(-0x400000, 0x400000), rng.Next(-0x400000, 0x400000), rng.Next(-0x400000, 0x400000));

    [Fact]
    public void ComposeAndItsTranslationMatchTheFullCompose()
    {
        var rng = new Random(0x1006C);
        for (int n = 0; n < 20000; n++)
        {
            // Both in-range unit rotations and words far outside s16 after >> 4 (wrap + saturation).
            int range = n % 2 == 0 ? 0x10001 : 0x7FFFFFFF;
            var parent = RandomMatrix(rng, range);
            var local = RandomMatrix(rng, range);
            var expected = ReferenceCompose(local, parent);
            var actual = ScriptRender.Compose(local, parent);
            Assert.Equal(expected.W, actual.W);
            Assert.Equal((expected.Tx, expected.Ty, expected.Tz), (actual.Tx, actual.Ty, actual.Tz));
            Assert.Equal((expected.Tx, expected.Ty, expected.Tz),
                ScriptRender.ComposeTranslation(local.Tx, local.Ty, local.Tz, parent));
        }
    }

    [RetailFact]
    public void PlacedPointMatrixMatchesTheComposedIdentityPlacement()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        var rng = new Random(0x40734);
        var views = Enumerable.Range(0, 8).Select(_ => RandomMatrix(rng, 0x10001)).ToArray();
        for (int n = 0; n < 4000; n++)
        {
            // Runs of the same view (the cached rotation) broken by view changes (its refresh).
            var view = views[(n / 7) % views.Length];
            int lx = rng.Next(-0x100000, 0x100000) << 4, ly = rng.Next(-0x100000, 0x100000) << 4,
                lz = rng.Next(-0x100000, 0x100000) << 4;
            var expected = Gte.Load(ReferenceCompose(new Gte.Mat(Identity, lx, ly, lz), view));
            var actual = scene.PlacedPointMatrix(lx, ly, lz, view);
            Assert.Equal(expected.R, actual.R);
            Assert.Equal((expected.Trx, expected.Try, expected.Trz), (actual.Trx, actual.Try, actual.Trz));
        }
    }
}
