using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Deals;

namespace Ofertas.Application.Deals;

public sealed record DetectionSummary(int Evaluated, int Accepted, int Rejected, int Skipped);

public sealed class DealDetectionService(
    IAppDbContext db,
    IPriceHistoryStore history,
    IOptions<AppOptions> app,
    TimeProvider clock,
    ILogger<DealDetectionService> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Avalia todo produto ativo que teve preço coletado hoje (dia local).</summary>
    public async Task<DetectionSummary> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = app.Value.LocalDate(now);
        var startOfToday = app.Value.StartOfLocalDay(today);

        var rules = await db.DealRules.Where(r => r.IsActive).ToListAsync(ct);
        var defaultRule = rules.SingleOrDefault(r => r.NicheId == null)
            ?? throw new InvalidOperationException("Nenhuma deal_rule padrão ativa.");

        var latest = await history.GetLatestSinceAsync(startOfToday, ct);
        var productIds = latest.Select(l => l.ProductId).ToList();
        var products = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        // Idempotência: mesmo produto, mesmo preço, mesmo dia = já avaliado.
        var evaluatedToday = (await db.DealCandidates
                .Where(c => c.DetectedAt >= startOfToday && productIds.Contains(c.ProductId))
                .Select(c => new { c.ProductId, c.CurrentPriceCents })
                .ToListAsync(ct))
            .Select(c => (c.ProductId, c.CurrentPriceCents))
            .ToHashSet();

        int accepted = 0, rejected = 0, skipped = 0;
        foreach (var obs in latest)
        {
            if (!products.TryGetValue(obs.ProductId, out var product) || evaluatedToday.Contains((obs.ProductId, obs.PriceCents)))
            {
                skipped++;
                continue;
            }

            var rule = rules.FirstOrDefault(r => r.NicheId != null && r.NicheId == product.NicheId) ?? defaultRule;
            var parameters = rule.ToParameters();
            var lookback = Math.Max(parameters.ReferenceWindowDays, 90);
            var series = await history.GetDailySeriesAsync(product.Id, today.AddDays(-lookback), today, ct);

            var evaluation = DealDetector.Evaluate(obs.PriceCents, obs.ListPriceCents, obs.InStock, series, today, parameters);
            db.DealCandidates.Add(DealCandidate.From(product.Id, rule, JsonSerializer.Serialize(parameters, Json), evaluation, now));

            if (evaluation.Accepted) accepted++; else rejected++;
        }

        await db.SaveChangesAsync(ct);
        log.LogInformation("Detecção: {Accepted} aceitas, {Rejected} rejeitadas, {Skipped} ignoradas", accepted, rejected, skipped);
        return new DetectionSummary(latest.Count, accepted, rejected, skipped);
    }

    public static int ReferenceWindowFromSnapshot(string ruleSnapshotJson) =>
        JsonSerializer.Deserialize<DealRuleParameters>(ruleSnapshotJson, Json)?.ReferenceWindowDays ?? 90;
}
