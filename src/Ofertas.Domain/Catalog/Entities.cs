namespace Ofertas.Domain.Catalog;

public static class Marketplaces
{
    public const string Manual = "manual";
    public const string Shopee = "shopee";
    public const string Amazon = "amazon";
    public static readonly IReadOnlySet<string> All = new HashSet<string> { Manual, Shopee, Amazon };
}

public sealed class Niche
{
    public int Id { get; set; }
    public required string Slug { get; set; }
    public required string Name { get; set; }
}

public sealed class Product
{
    public long Id { get; set; }
    public required string Marketplace { get; set; }
    public required string ExternalId { get; set; }
    /// <summary>Variação rastreada. Null = preço mínimo do anúncio (registrado explicitamente).</summary>
    public string? VariantId { get; set; }
    public required string Title { get; set; }
    public required string CanonicalUrl { get; set; }
    /// <summary>Para produtos manuais: link de afiliado colado pelo admin. Nas APIs o link é gerado por post.</summary>
    public string? ManualAffiliateUrl { get; set; }
    public string? ImageUrl { get; set; }
    public int? NicheId { get; set; }
    public Niche? Niche { get; set; }
    public required string Source { get; set; } // "api" | "manual"
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class PriceObservation
{
    public long ProductId { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public long PriceCents { get; set; }
    /// <summary>Preço "de" exibido pelo marketplace. Não confiável; só informativo.</summary>
    public long? ListPriceCents { get; set; }
    public bool InStock { get; set; }
    public required string Source { get; set; }
}

public sealed class PriceDaily
{
    public long ProductId { get; set; }
    public DateOnly Day { get; set; }
    public long MinPriceCents { get; set; }
    public long ClosePriceCents { get; set; }
    public int Samples { get; set; }
}
