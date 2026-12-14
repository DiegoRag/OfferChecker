using Ofertas.Domain.Catalog;

namespace Ofertas.Domain.Deals;

public sealed class DealRule
{
    public int Id { get; set; }
    /// <summary>Null = regra padrão, usada quando o nicho não tem regra própria.</summary>
    public int? NicheId { get; set; }
    public decimal MinDiscountPct { get; set; }
    public int ReferenceWindowDays { get; set; }
    public int ExcludeRecentDays { get; set; }
    public int MinHistoryDays { get; set; }
    public decimal InflationThresholdPct { get; set; }
    public InflationPolicy InflationPolicy { get; set; }
    public bool IsActive { get; set; } = true;

    public DealRuleParameters ToParameters() => new()
    {
        MinDiscountPct = MinDiscountPct,
        ReferenceWindowDays = ReferenceWindowDays,
        ExcludeRecentDays = ExcludeRecentDays,
        MinHistoryDays = MinHistoryDays,
        InflationThresholdPct = InflationThresholdPct,
        InflationPolicy = InflationPolicy,
    };
}

public enum DealCandidateStatus { Accepted, Rejected, Drafted, Expired }

public sealed class DealCandidate
{
    public long Id { get; set; }
    public long ProductId { get; set; }
    public Product? Product { get; set; }
    public int RuleId { get; set; }
    /// <summary>JSON dos parâmetros usados: a regra pode mudar depois, a auditoria não.</summary>
    public required string RuleSnapshot { get; set; }
    public DateTimeOffset DetectedAt { get; set; }
    public long CurrentPriceCents { get; set; }
    public long? ReferencePriceCents { get; set; }
    public long? Median30Cents { get; set; }
    public long? Median90Cents { get; set; }
    public long? Min90Cents { get; set; }
    public decimal? RealDiscountPct { get; set; }
    public decimal? ClaimedDiscountPct { get; set; }
    public bool InflationDetected { get; set; }
    public bool LowestIn90Days { get; set; }
    public DealCandidateStatus Status { get; set; }
    public RejectionReason? RejectionReason { get; set; }

    public static DealCandidate From(long productId, DealRule rule, string ruleSnapshotJson, DealEvaluation e, DateTimeOffset now) => new()
    {
        ProductId = productId,
        RuleId = rule.Id,
        RuleSnapshot = ruleSnapshotJson,
        DetectedAt = now,
        CurrentPriceCents = e.CurrentPriceCents,
        ReferencePriceCents = e.ReferencePriceCents,
        Median30Cents = e.Median30Cents,
        Median90Cents = e.Median90Cents,
        Min90Cents = e.Min90Cents,
        RealDiscountPct = e.RealDiscountPct,
        ClaimedDiscountPct = e.ClaimedDiscountPct,
        InflationDetected = e.InflationDetected,
        LowestIn90Days = e.LowestIn90Days,
        Status = e.Accepted ? DealCandidateStatus.Accepted : DealCandidateStatus.Rejected,
        RejectionReason = e.RejectionReason,
    };
}
