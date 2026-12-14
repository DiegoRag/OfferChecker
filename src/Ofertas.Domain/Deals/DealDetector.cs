using Ofertas.Domain.Pricing;

namespace Ofertas.Domain.Deals;

/// <summary>
/// Decide se um preço atual é oferta real. Função pura: sem relógio, sem banco.
/// <para>
/// Defesa principal contra o "metade do dobro": o preço de referência é a mediana de
/// [hoje - janela, hoje - excluir), ou seja, ignora os dias recentes em que o vendedor
/// pode ter inflado o preço antes do "desconto".
/// </para>
/// </summary>
public static class DealDetector
{
    public static DealEvaluation Evaluate(
        long currentPriceCents,
        long? listPriceCents,
        bool inStock,
        IReadOnlyCollection<DailyPrice> history,
        DateOnly today,
        DealRuleParameters rule)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(currentPriceCents);
        var errors = rule.Validate().ToList();
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(rule));

        var windowStart = today.AddDays(-rule.ReferenceWindowDays);
        var recentStart = today.AddDays(-rule.ExcludeRecentDays);

        var referenceSeries = history.Between(windowStart, recentStart).ToList();
        var recentSeries = history.Between(recentStart, today).ToList();
        var last90 = history.Between(today.AddDays(-90), today).ToList();

        var reference = PriceStats.Median(referenceSeries.Select(p => p.ClosePriceCents));
        var min90 = last90.Count > 0 ? last90.Min(p => p.ClosePriceCents) : (long?)null;

        var result = new DealEvaluation
        {
            Accepted = false,
            CurrentPriceCents = currentPriceCents,
            ReferencePriceCents = reference,
            Median30Cents = PriceStats.Median(history.Between(today.AddDays(-30), today).Select(p => p.ClosePriceCents)),
            Median90Cents = PriceStats.Median(last90.Select(p => p.ClosePriceCents)),
            Min90Cents = min90,
            HistoryDaysInWindow = referenceSeries.Select(p => p.Day).Distinct().Count(),
            ClaimedDiscountPct = listPriceCents is { } list && list > currentPriceCents
                ? PriceStats.DiscountPct(currentPriceCents, list)
                : null,
            LowestIn90Days = min90 is { } m && currentPriceCents <= m,
        };

        if (!inStock)
            return result with { RejectionReason = RejectionReason.OutOfStock };

        if (reference is null || result.HistoryDaysInWindow < rule.MinHistoryDays)
            return result with { RejectionReason = RejectionReason.InsufficientHistory };

        var real = PriceStats.DiscountPct(currentPriceCents, reference.Value);
        var inflationCeiling = reference.Value * (1m + rule.InflationThresholdPct / 100m);
        var inflated = recentSeries.Count > 0 && recentSeries.Max(p => p.ClosePriceCents) > inflationCeiling;

        result = result with { RealDiscountPct = real, InflationDetected = inflated };

        if (inflated && rule.InflationPolicy == InflationPolicy.Reject)
            return result with { RejectionReason = RejectionReason.Inflated };

        if (real < rule.MinDiscountPct)
            return result with { RejectionReason = RejectionReason.BelowThreshold };

        return result with { Accepted = true };
    }
}
