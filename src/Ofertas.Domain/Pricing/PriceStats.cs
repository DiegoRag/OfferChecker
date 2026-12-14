namespace Ofertas.Domain.Pricing;

public static class PriceStats
{
    /// <summary>
    /// Mediana com a mesma semântica de <c>PERCENTILE_CONT(0.5)</c> do SQL (Postgres e SQL Server):
    /// com quantidade par de pontos, média dos dois centrais (arredondada ao centavo).
    /// </summary>
    public static long? Median(IEnumerable<long> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0) return null;

        var mid = sorted.Length / 2;
        if (sorted.Length % 2 == 1) return sorted[mid];

        var avg = (sorted[mid - 1] + (decimal)sorted[mid]) / 2m;
        return (long)Math.Round(avg, MidpointRounding.AwayFromZero);
    }

    /// <summary>Pontos com Day em [from, toExclusive).</summary>
    public static IEnumerable<DailyPrice> Between(this IEnumerable<DailyPrice> series, DateOnly from, DateOnly toExclusive) =>
        series.Where(p => p.Day >= from && p.Day < toExclusive);

    /// <summary>Desconto percentual de <paramref name="price"/> em relação a <paramref name="reference"/>, 2 casas.</summary>
    public static decimal DiscountPct(long price, long reference)
    {
        if (reference <= 0) throw new ArgumentOutOfRangeException(nameof(reference));
        return Math.Round((1m - (decimal)price / reference) * 100m, 2, MidpointRounding.AwayFromZero);
    }
}
