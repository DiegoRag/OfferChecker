namespace Ofertas.Domain.Deals;

public enum InflationPolicy
{
    /// <summary>Aceita se o desconto real (contra a referência sem os dias recentes) passar do mínimo; só sinaliza a inflação.</summary>
    FlagOnly = 0,
    /// <summary>Rejeita qualquer produto cujo preço subiu acima do limiar nos dias recentes.</summary>
    Reject = 1,
}

/// <summary>Parâmetros configuráveis da detecção. Persistida em <c>deal_rule</c>; snapshot gravado em cada candidato.</summary>
public sealed record DealRuleParameters
{
    public decimal MinDiscountPct { get; init; } = 15m;
    public int ReferenceWindowDays { get; init; } = 90;
    public int ExcludeRecentDays { get; init; } = 14;
    public int MinHistoryDays { get; init; } = 21;
    public decimal InflationThresholdPct { get; init; } = 20m;
    public InflationPolicy InflationPolicy { get; init; } = InflationPolicy.FlagOnly;

    public IEnumerable<string> Validate()
    {
        if (MinDiscountPct is <= 0 or >= 100) yield return "MinDiscountPct deve estar entre 0 e 100 (exclusivo).";
        if (ReferenceWindowDays < 7) yield return "ReferenceWindowDays deve ser >= 7.";
        if (ExcludeRecentDays < 0) yield return "ExcludeRecentDays não pode ser negativo.";
        if (ExcludeRecentDays >= ReferenceWindowDays) yield return "ExcludeRecentDays deve ser menor que ReferenceWindowDays.";
        if (MinHistoryDays < 1 || MinHistoryDays > ReferenceWindowDays - ExcludeRecentDays)
            yield return "MinHistoryDays deve caber na janela de referência (ReferenceWindowDays - ExcludeRecentDays).";
        if (InflationThresholdPct <= 0) yield return "InflationThresholdPct deve ser positivo.";
    }
}
