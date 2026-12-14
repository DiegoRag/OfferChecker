using Ofertas.Application.Abstractions;
using Ofertas.Application.Deals;
using Ofertas.Domain.Catalog;
using Ofertas.Domain.Content;
using Ofertas.Domain.Deals;
using Ofertas.Domain.Publishing;

namespace Ofertas.Application.Posts;

public static class PostFactsBuilder
{
    public static string LinkUrl(AppOptions app, AffiliateLink link) =>
        $"{app.PublicBaseUrl.TrimEnd('/')}/r/{link.ShortCode}";

    public static PostFacts Build(AppOptions app, DealCandidate c, Product p, AffiliateLink link) => new(
        ProductTitle: p.Title,
        CurrentPriceCents: c.CurrentPriceCents,
        ReferencePriceCents: c.ReferencePriceCents ?? throw new InvalidOperationException("Candidato aceito sem preço de referência."),
        RealDiscountPct: c.RealDiscountPct ?? 0m,
        ReferenceWindowDays: DealDetectionService.ReferenceWindowFromSnapshot(c.RuleSnapshot),
        LowestIn90Days: c.LowestIn90Days,
        LinkUrl: LinkUrl(app, link));
}
