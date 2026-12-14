namespace Ofertas.Domain.Deals;

public enum RejectionReason
{
    OutOfStock,
    InsufficientHistory,
    Inflated,
    BelowThreshold,
}

public sealed record DealEvaluation
{
    public required bool Accepted { get; init; }
    public RejectionReason? RejectionReason { get; init; }

    public required long CurrentPriceCents { get; init; }
    /// <summary>Mediana da janela de referência (sem os dias recentes). Null se não houve dado.</summary>
    public long? ReferencePriceCents { get; init; }
    public long? Median30Cents { get; init; }
    public long? Median90Cents { get; init; }
    public long? Min90Cents { get; init; }
    public int HistoryDaysInWindow { get; init; }

    /// <summary>Desconto calculado contra o nosso histórico. É o único que vai para o post.</summary>
    public decimal? RealDiscountPct { get; init; }
    /// <summary>Desconto alegado pelo marketplace ("de/por"). Só informativo.</summary>
    public decimal? ClaimedDiscountPct { get; init; }

    public bool InflationDetected { get; init; }
    public bool LowestIn90Days { get; init; }
}
