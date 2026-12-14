namespace Ofertas.Domain.Pricing;

/// <summary>Um ponto por produto por dia: a base de toda estatística de preço.</summary>
public readonly record struct DailyPrice(DateOnly Day, long ClosePriceCents);
