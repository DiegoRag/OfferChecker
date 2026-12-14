using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Catalog;

namespace Ofertas.Application.Pricing;

public sealed class PriceIngestionService(
    IAppDbContext db,
    IPriceHistoryStore history,
    IEnumerable<IPriceSource> sources,
    IOptions<AppOptions> app,
    TimeProvider clock,
    ILogger<PriceIngestionService> log)
{
    private const int BatchSize = 50;

    /// <summary>Registro manual (admin). Atualiza o resumo diário na hora para a detecção enxergar.</summary>
    public async Task RecordManualAsync(long productId, long priceCents, long? listPriceCents, bool inStock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await history.InsertObservationsAsync([new PriceQuote(productId, priceCents, listPriceCents, inStock, now)], "manual", ct);
        await history.RollupDayAsync(app.Value.LocalDate(now), ct);
    }

    /// <summary>Coleta periódica: cada fonte busca os produtos ativos do seu marketplace.</summary>
    public async Task<int> CollectAllAsync(CancellationToken ct)
    {
        var total = 0;
        foreach (var source in sources)
        {
            var products = await db.Products
                .Where(p => p.IsActive && p.Source == "api" && p.Marketplace == source.Marketplace)
                .OrderBy(p => p.Id)
                .ToListAsync(ct);

            foreach (var batch in products.Chunk(BatchSize))
            {
                try
                {
                    var quotes = await source.FetchAsync(batch, ct);
                    total += await history.InsertObservationsAsync(quotes, source.Marketplace, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Uma fonte fora do ar não pode derrubar as outras.
                    log.LogError(ex, "Falha coletando {Count} produtos de {Source}", batch.Length, source.Marketplace);
                }
            }
        }
        await history.RollupDayAsync(app.Value.LocalDate(clock.GetUtcNow()), ct);
        log.LogInformation("Coleta concluída: {Total} observações novas", total);
        return total;
    }

    public static IEnumerable<string> ValidateNewProduct(string marketplace, string source, string? manualAffiliateUrl, string canonicalUrl)
    {
        if (!Marketplaces.All.Contains(marketplace)) yield return $"Marketplace desconhecido: {marketplace}.";
        if (source is not ("api" or "manual")) yield return "Source deve ser 'api' ou 'manual'.";
        if (source == "manual" && string.IsNullOrWhiteSpace(manualAffiliateUrl)) yield return "Produto manual precisa de manualAffiliateUrl.";
        if (!Uri.TryCreate(canonicalUrl, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) yield return "canonicalUrl deve ser https.";
        if (manualAffiliateUrl is not null && (!Uri.TryCreate(manualAffiliateUrl, UriKind.Absolute, out var a) || a.Scheme != Uri.UriSchemeHttps))
            yield return "manualAffiliateUrl deve ser https.";
    }
}
