using Ofertas.Application.Abstractions;
using Ofertas.Domain.Catalog;

namespace Ofertas.Infrastructure.Manual;

/// <summary>
/// Produto manual: o admin cola o link de afiliado já pronto. Não há como injetar sub-ID nele,
/// então a medição por post vem só do redirecionador próprio.
/// </summary>
public sealed class ManualLinkGenerator : IAffiliateLinkGenerator
{
    public string Marketplace => Marketplaces.Manual;

    public Task<string> CreateAsync(Product product, IReadOnlyList<string> subIds, CancellationToken ct) =>
        Task.FromResult(product.ManualAffiliateUrl
                        ?? throw new InvalidOperationException($"Produto manual {product.Id} sem manual_affiliate_url."));
}
