using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The terrain packet pool must hand out arrays exactly like <c>new uint[PacketWords]</c>: zeroed,
/// distinct within one round, and the same arrays again only after <see cref="TerrainRender.PacketPool.Reset"/>.
/// </summary>
public class TerrainPacketPoolTests
{
    [Fact]
    public void RentedPacketsAreZeroedDistinctAndReusedOnlyAfterReset()
    {
        var pool = new TerrainRender.PacketPool();
        var first = pool.Rent();
        var second = pool.Rent();
        Assert.Equal(TerrainRender.PacketWords, first.Length);
        Assert.NotSame(first, second);
        Array.Fill(first, 0xDEADBEEFu);
        Array.Fill(second, 0x12345678u);

        pool.Reset();
        var again = pool.Rent();
        Assert.Same(first, again);
        Assert.All(again, word => Assert.Equal(0u, word));
        var againSecond = pool.Rent();
        Assert.Same(second, againSecond);
        Assert.All(againSecond, word => Assert.Equal(0u, word));
        Assert.NotSame(second, pool.Rent());
    }
}
