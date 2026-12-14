using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Catalog;

namespace Ofertas.Infrastructure.Shopee;

/// <summary>ExternalId da Shopee no formato "{shopId}:{itemId}" (o par que aparece na URL i.{shop}.{item}).</summary>
public static class ShopeeIds
{
    public static (long ShopId, long ItemId) Parse(string externalId)
    {
        var parts = externalId.Split(':');
        if (parts.Length != 2 || !long.TryParse(parts[0], out var shop) || !long.TryParse(parts[1], out var item))
            throw new FormatException($"ExternalId Shopee inválido: '{externalId}'. Esperado 'shopId:itemId'.");
        return (shop, item);
    }

    /// <summary>"149.9" → 14990. Preço vem como string decimal com ponto.</summary>
    public static long ToCents(string price) =>
        (long)Math.Round(decimal.Parse(price, NumberStyles.Number, CultureInfo.InvariantCulture) * 100m, MidpointRounding.AwayFromZero);
}

public sealed class ShopeePriceSource(ShopeeAffiliateClient client, TimeProvider clock, ILogger<ShopeePriceSource> log) : IPriceSource
{
    public string Marketplace => Marketplaces.Shopee;

    public async Task<IReadOnlyList<PriceQuote>> FetchAsync(IReadOnlyList<Product> products, CancellationToken ct)
    {
        if (products.Count == 0) return [];

        // Um request com aliases (p0, p1...) em vez de N requests: economiza cota de API.
        var query = new StringBuilder("query {");
        for (var i = 0; i < products.Count; i++)
        {
            var (shop, item) = ShopeeIds.Parse(products[i].ExternalId);
            query.Append($" p{i}: productOfferV2(shopId: {shop}, itemId: {item}, limit: 1) {{ nodes {{ itemId shopId priceMin priceMax }} }}");
        }
        query.Append(" }");

        var data = await client.QueryAsync(query.ToString(), null, ct);
        var now = clock.GetUtcNow();
        var quotes = new List<PriceQuote>();

        for (var i = 0; i < products.Count; i++)
        {
            var node = data[$"p{i}"]?["nodes"]?.AsArray().FirstOrDefault();
            if (node?["priceMin"]?.ToString() is not { } priceMin)
            {
                // Sem nó: item saiu do programa ou foi removido. Não inventamos "sem estoque".
                log.LogWarning("Shopee não retornou oferta para produto {Id} ({External})", products[i].Id, products[i].ExternalId);
                continue;
            }
            if (products[i].VariantId is not null)
                log.LogDebug("Produto {Id} rastreia variação, mas a API dá só priceMin; usando priceMin.", products[i].Id);

            // [VERIFICAR] A API de afiliado não expõe estoque nos campos usados aqui:
            // assumimos "em estoque" se a oferta existe. O preço "de" também não vem, então ListPrice = null.
            quotes.Add(new PriceQuote(products[i].Id, ShopeeIds.ToCents(priceMin), null, InStock: true, now));
        }
        return quotes;
    }
}

public sealed class ShopeeLinkGenerator(ShopeeAffiliateClient client) : IAffiliateLinkGenerator
{
    public string Marketplace => Marketplaces.Shopee;

    public async Task<string> CreateAsync(Product product, IReadOnlyList<string> subIds, CancellationToken ct)
    {
        // Variáveis GraphQL, nunca concatenação: a URL vem de cadastro e não deve virar injeção na query.
        const string mutation = "mutation($url: String!, $subIds: [String]) { generateShortLink(input: { originUrl: $url, subIds: $subIds }) { shortLink } }";
        var data = await client.QueryAsync(mutation, new { url = product.CanonicalUrl, subIds }, ct);
        return data["generateShortLink"]?["shortLink"]?.ToString()
               ?? throw new ShopeeApiException("generateShortLink sem shortLink.");
    }
}
