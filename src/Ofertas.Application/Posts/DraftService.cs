using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Catalog;
using Ofertas.Domain.Content;
using Ofertas.Domain.Deals;
using Ofertas.Domain.Links;
using Ofertas.Domain.Publishing;

namespace Ofertas.Application.Posts;

/// <summary>
/// Transforma candidatos aceitos em posts pendentes de aprovação: um post por canal,
/// cada um com link próprio (sub-ID por canal e por post).
/// </summary>
public sealed class DraftService(
    IAppDbContext db,
    IEnumerable<IAffiliateLinkGenerator> linkGenerators,
    ILlmClient llm,
    IApprovalNotifier notifier,
    IOptions<AppOptions> app,
    IOptions<LlmOptions> llmOptions,
    TimeProvider clock,
    ILogger<DraftService> log)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var candidates = await db.DealCandidates
            .Include(c => c.Product).ThenInclude(p => p!.Niche)
            .Where(c => c.Status == DealCandidateStatus.Accepted)
            .OrderBy(c => c.Id)
            .ToListAsync(ct);
        if (candidates.Count == 0) return 0;

        var channels = await db.Channels.Where(ch => ch.IsActive).ToListAsync(ct);
        if (channels.Count == 0)
        {
            log.LogWarning("{Count} ofertas aceitas, mas nenhum canal ativo.", candidates.Count);
            return 0;
        }

        var created = new List<Post>();
        foreach (var candidate in candidates)
        {
            var product = candidate.Product!;
            // Produto cadastrado à mão usa o link colado pelo admin, mesmo que seja da Shopee/Amazon.
            var generatorKey = product.Source == "manual" ? Marketplaces.Manual : product.Marketplace;
            var generator = linkGenerators.SingleOrDefault(g => g.Marketplace == generatorKey);
            if (generator is null)
            {
                log.LogWarning("Sem gerador de link para {Marketplace}; candidato {Id} ignorado.", product.Marketplace, candidate.Id);
                continue;
            }

            var (hook, model) = await GenerateHookAsync(product.Title, product.Niche?.Name, candidate.LowestIn90Days, ct);

            // Retomada segura: se uma execução anterior caiu no meio, não duplica (unique candidate+canal).
            var existing = await db.Posts.Where(p => p.DealCandidateId == candidate.Id).Select(p => p.ChannelId).ToListAsync(ct);

            foreach (var channel in channels.Where(ch => !existing.Contains(ch.Id)))
            {
                var post = new Post
                {
                    DealCandidateId = candidate.Id,
                    ChannelId = channel.Id,
                    Channel = channel,
                    LlmModel = model,
                    PromptVersion = model is null ? null : llmOptions.Value.PromptVersion,
                    CreatedAt = clock.GetUtcNow(),
                };
                db.Posts.Add(post);
                await db.SaveChangesAsync(ct); // precisa do Id para o sub-ID do post

                var subIds = SubIds.For(channel.SubIdCode, post.Id);
                var link = new AffiliateLink
                {
                    PostId = post.Id,
                    ShortCode = ShortCode.New(),
                    TargetUrl = await generator.CreateAsync(product, subIds, ct),
                    SubIds = subIds,
                    CreatedAt = clock.GetUtcNow(),
                };
                db.AffiliateLinks.Add(link);

                post.SetContent(hook, PostComposer.Compose(hook, PostFactsBuilder.Build(app.Value, candidate, product, link)));
                post.SubmitForApproval();
                created.Add(post);
            }

            candidate.Status = DealCandidateStatus.Drafted;
            await db.SaveChangesAsync(ct);
        }

        foreach (var post in created)
        {
            try { await notifier.NotifyPendingAsync(post, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Notificação é conveniência; o post continua disponível na API.
                log.LogWarning(ex, "Falha ao notificar aprovação do post {Id}", post.Id);
            }
        }
        return created.Count;
    }

    /// <summary>Até 2 tentativas; se o LLM falhar ou insistir em afirmações inválidas, o post sai sem gancho.</summary>
    private async Task<(string Hook, string? Model)> GenerateHookAsync(string title, string? niche, bool lowest, CancellationToken ct)
    {
        IReadOnlyList<string>? errors = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                var result = await llm.GenerateHookAsync(new HookRequest(title, niche, lowest, errors), ct);
                var hook = result.Text.Trim();
                if (hook.Length == 0) return ("", null); // LLM desligado
                errors = HookValidator.Validate(hook, title);
                if (errors.Count == 0) return (hook, result.Model);
                log.LogInformation("Gancho rejeitado (tentativa {Attempt}): {Errors}", attempt, string.Join("; ", errors));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "LLM indisponível; seguindo sem gancho.");
                break;
            }
        }
        return ("", null);
    }
}
