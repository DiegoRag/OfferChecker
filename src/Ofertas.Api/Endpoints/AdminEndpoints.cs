using Microsoft.EntityFrameworkCore;
using Ofertas.Application.Abstractions;
using Ofertas.Application.Deals;
using Ofertas.Application.Metrics;
using Ofertas.Application.Posts;
using Ofertas.Application.Pricing;
using Ofertas.Domain.Catalog;
using Ofertas.Domain.Deals;
using Ofertas.Domain.Links;
using Ofertas.Domain.Publishing;
using Ofertas.Infrastructure.Persistence;

namespace Ofertas.Api.Endpoints;

public static class AdminEndpoints
{
    public static void MapAdmin(this WebApplication app)
    {
        var api = app.MapGroup("/api").AddEndpointFilter<AdminKeyFilter>();

        // ---------- Nichos ----------
        api.MapGet("/niches", (AppDbContext db, CancellationToken ct) => db.Niches.AsNoTracking().OrderBy(n => n.Slug).ToListAsync(ct)).WithTags("Catálogo");
        api.MapPost("/niches", async (NicheInput input, AppDbContext db, CancellationToken ct) =>
        {
            var niche = new Niche { Slug = input.Slug.Trim().ToLowerInvariant(), Name = input.Name.Trim() };
            db.Niches.Add(niche);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/niches/{niche.Id}", niche);
        }).WithTags("Catálogo");

        // ---------- Produtos ----------
        api.MapGet("/products", (AppDbContext db, CancellationToken ct) =>
            db.Products.AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct)).WithTags("Catálogo");

        api.MapPost("/products", async (ProductInput input, AppDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var errors = PriceIngestionService.ValidateNewProduct(input.Marketplace, input.Source, input.ManualAffiliateUrl, input.CanonicalUrl).ToList();
            if (errors.Count > 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["product"] = errors.ToArray() });

            var product = new Product
            {
                Marketplace = input.Marketplace, ExternalId = input.ExternalId, VariantId = input.VariantId,
                Title = input.Title, CanonicalUrl = input.CanonicalUrl, ManualAffiliateUrl = input.ManualAffiliateUrl,
                ImageUrl = input.ImageUrl, NicheId = input.NicheId, Source = input.Source, CreatedAt = clock.GetUtcNow(),
            };
            db.Products.Add(product);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/products/{product.Id}", product);
        }).WithTags("Catálogo");

        api.MapPost("/products/{id:long}/prices", async (long id, PriceInput input, AppDbContext db, PriceIngestionService ingestion, CancellationToken ct) =>
        {
            if (input.PriceCents <= 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["priceCents"] = ["Deve ser positivo."] });
            if (!await db.Products.AnyAsync(p => p.Id == id, ct)) return Results.NotFound();
            await ingestion.RecordManualAsync(id, input.PriceCents, input.ListPriceCents, input.InStock ?? true, ct);
            return Results.Accepted();
        }).WithTags("Preços").WithSummary("Registra um preço observado manualmente.");

        api.MapGet("/products/{id:long}/history", async (long id, int? days, AppDbContext db, CancellationToken ct) =>
        {
            var since = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-(days ?? 90));
            return await db.PriceDaily.AsNoTracking().Where(d => d.ProductId == id && d.Day >= since).OrderBy(d => d.Day).ToListAsync(ct);
        }).WithTags("Preços");

        // ---------- Regras ----------
        api.MapGet("/deal-rules", (AppDbContext db, CancellationToken ct) => db.DealRules.AsNoTracking().ToListAsync(ct)).WithTags("Detecção");
        api.MapPut("/deal-rules/{id:int}", async (int id, DealRuleParameters input, AppDbContext db, CancellationToken ct) =>
        {
            var errors = input.Validate().ToArray();
            if (errors.Length > 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["rule"] = errors });
            var rule = await db.DealRules.FindAsync([id], ct);
            if (rule is null) return Results.NotFound();
            rule.MinDiscountPct = input.MinDiscountPct;
            rule.ReferenceWindowDays = input.ReferenceWindowDays;
            rule.ExcludeRecentDays = input.ExcludeRecentDays;
            rule.MinHistoryDays = input.MinHistoryDays;
            rule.InflationThresholdPct = input.InflationThresholdPct;
            rule.InflationPolicy = input.InflationPolicy;
            await db.SaveChangesAsync(ct);
            return Results.Ok(rule);
        }).WithTags("Detecção");

        api.MapGet("/deals", (string? status, AppDbContext db, CancellationToken ct) =>
        {
            var q = db.DealCandidates.AsNoTracking().OrderByDescending(c => c.Id).AsQueryable();
            if (Enum.TryParse<DealCandidateStatus>(status, true, out var s)) q = q.Where(c => c.Status == s);
            return q.Take(200).ToListAsync(ct);
        }).WithTags("Detecção").WithSummary("Candidatos, inclusive rejeitados com o motivo.");

        // ---------- Jobs sob demanda (demo / operação) ----------
        api.MapPost("/jobs/detect", (DealDetectionService s, CancellationToken ct) => s.RunAsync(ct)).WithTags("Jobs");
        api.MapPost("/jobs/draft", async (DraftService s, CancellationToken ct) => new { created = await s.RunAsync(ct) }).WithTags("Jobs");
        api.MapPost("/jobs/collect", async (PriceIngestionService s, CancellationToken ct) => new { observations = await s.CollectAllAsync(ct) }).WithTags("Jobs");

        // ---------- Canais ----------
        api.MapGet("/channels", (AppDbContext db, CancellationToken ct) => db.Channels.AsNoTracking().ToListAsync(ct)).WithTags("Canais");
        api.MapPost("/channels", async (ChannelInput input, AppDbContext db, CancellationToken ct) =>
        {
            if (input.Platform is not (Platforms.Telegram or Platforms.WhatsAppManual))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["platform"] = ["Use 'telegram' ou 'whatsapp_manual'."] });
            if (input.Platform == Platforms.Telegram && string.IsNullOrWhiteSpace(input.ExternalChatId))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["externalChatId"] = ["Obrigatório para Telegram."] });
            var channel = new Channel
            {
                Platform = input.Platform, Name = input.Name, ExternalChatId = input.ExternalChatId,
                SubIdCode = SubIds.Sanitize(input.SubIdCode), MaxPostsPerHour = input.MaxPostsPerHour ?? 4,
            };
            db.Channels.Add(channel);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/channels/{channel.Id}", channel);
        }).WithTags("Canais");

        // ---------- Posts e aprovação ----------
        api.MapGet("/posts", (string? status, AppDbContext db, CancellationToken ct) =>
        {
            var q = db.Posts.AsNoTracking().Include(p => p.AffiliateLink).OrderByDescending(p => p.Id).AsQueryable();
            if (Enum.TryParse<PostStatus>(status?.Replace("_", ""), true, out var s)) q = q.Where(p => p.Status == s);
            return q.Take(200).Select(p => PostView.From(p)).ToListAsync(ct);
        }).WithTags("Posts");

        api.MapGet("/posts/{id:long}", async (long id, AppDbContext db, CancellationToken ct) =>
            await db.Posts.AsNoTracking().Include(p => p.AffiliateLink).SingleOrDefaultAsync(p => p.Id == id, ct) is { } p
                ? Results.Ok(PostView.From(p)) : Results.NotFound()).WithTags("Posts");

        api.MapPost("/posts/{id:long}/approve", async (long id, ApprovalService s, CancellationToken ct) =>
            ToHttp(await s.ApproveAsync(id, "api:admin", ct))).WithTags("Posts");
        api.MapPost("/posts/{id:long}/reject", async (long id, RejectInput? input, ApprovalService s, CancellationToken ct) =>
            ToHttp(await s.RejectAsync(id, "api:admin", input?.Reason, ct))).WithTags("Posts");
        api.MapPut("/posts/{id:long}/hook", async (long id, HookInput input, ApprovalService s, CancellationToken ct) =>
            ToHttp(await s.EditHookAsync(id, input.Hook, ct))).WithTags("Posts").WithSummary("Edita só o gancho; preço/link/aviso vêm do template.");
        api.MapPost("/posts/{id:long}/mark-published", async (long id, ApprovalService s, CancellationToken ct) =>
            ToHttp(await s.MarkPublishedManuallyAsync(id, ct))).WithTags("Posts").WithSummary("Para canais manuais (WhatsApp).");

        // ---------- Métricas ----------
        api.MapGet("/metrics/posts", (DateTimeOffset? from, DateTimeOffset? to, IMetricsQueries m, CancellationToken ct) =>
            m.PostsAsync(from ?? DateTimeOffset.UtcNow.AddDays(-30), to ?? DateTimeOffset.UtcNow.AddMinutes(1), ct)).WithTags("Métricas");
        api.MapGet("/metrics/niche-hour", (DateTimeOffset? from, DateTimeOffset? to, IMetricsQueries m, CancellationToken ct) =>
            m.ByNicheAndHourAsync(from ?? DateTimeOffset.UtcNow.AddDays(-30), to ?? DateTimeOffset.UtcNow.AddMinutes(1), ct))
            .WithTags("Métricas").WithSummary("Cliques por nicho e hora local. Sem impressões não há CTR: usamos cliques por 1.000 membros.");
    }

    private static IResult ToHttp(ApprovalResult r) => r.Outcome switch
    {
        ApprovalOutcome.Ok => Results.Ok(r),
        ApprovalOutcome.NotFound => Results.NotFound(r),
        ApprovalOutcome.ValidationFailed => Results.UnprocessableEntity(r),
        _ => Results.Conflict(r),
    };
}

public sealed record NicheInput(string Slug, string Name);
public sealed record ProductInput(string Marketplace, string ExternalId, string Title, string CanonicalUrl, string Source,
    string? ManualAffiliateUrl, string? VariantId, string? ImageUrl, int? NicheId);
public sealed record PriceInput(long PriceCents, long? ListPriceCents, bool? InStock);
public sealed record ChannelInput(string Platform, string Name, string SubIdCode, string? ExternalChatId, int? MaxPostsPerHour);
public sealed record RejectInput(string? Reason);
public sealed record HookInput(string Hook);

public sealed record PostView(long Id, long DealCandidateId, int ChannelId, string Status, string HookText, string BodyText,
    string? ShortCode, string? TargetUrl, string[]? SubIds, string? ApprovedBy, DateTimeOffset? ApprovedAt,
    DateTimeOffset? PublishedAt, string? ExternalMessageId, string? LastError)
{
    public static PostView From(Post p) => new(p.Id, p.DealCandidateId, p.ChannelId, p.Status.ToString(), p.HookText, p.BodyText,
        p.AffiliateLink?.ShortCode, p.AffiliateLink?.TargetUrl, p.AffiliateLink?.SubIds, p.ApprovedBy, p.ApprovedAt,
        p.PublishedAt, p.ExternalMessageId, p.LastError);
}
