using Ofertas.Domain.Pricing;

namespace Ofertas.UnitTests.Domain;

/// <summary>Monta séries de preço diárias legíveis nos testes.</summary>
internal static class Series
{
    public static readonly DateOnly Today = new(2026, 12, 12);

    /// <summary>Preço constante de <paramref name="fromDaysAgo"/> até <paramref name="toDaysAgo"/> (inclusive).</summary>
    public static IEnumerable<DailyPrice> Flat(long cents, int fromDaysAgo, int toDaysAgo = 1) =>
        Enumerable.Range(toDaysAgo, fromDaysAgo - toDaysAgo + 1)
            .Select(d => new DailyPrice(Today.AddDays(-d), cents));
}
