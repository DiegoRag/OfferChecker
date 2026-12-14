using Ofertas.Domain.Pricing;

namespace Ofertas.UnitTests.Domain;

public class PriceStatsTests
{
    [Theory]
    [InlineData(new long[] { }, null)]
    [InlineData(new long[] { 5 }, 5L)]
    [InlineData(new long[] { 3, 1, 2 }, 2L)]
    [InlineData(new long[] { 1, 2, 3, 4 }, 3L)]      // (2+3)/2 = 2,5 → 3 (igual ao percentile_cont arredondado)
    [InlineData(new long[] { 100, 200 }, 150L)]
    public void Median_segue_percentile_cont(long[] values, long? expected) =>
        Assert.Equal(expected, PriceStats.Median(values));

    [Theory]
    [InlineData(8_000, 10_000, 20.00)]
    [InlineData(10_000, 10_000, 0.00)]
    [InlineData(12_000, 10_000, -20.00)]
    [InlineData(6_667, 10_000, 33.33)]
    public void DiscountPct(long price, long reference, double expected) =>
        Assert.Equal((decimal)expected, PriceStats.DiscountPct(price, reference));
}
