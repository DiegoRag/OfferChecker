using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Content;
using Ofertas.Domain.Metrics;
using Ofertas.Domain.Publishing;

namespace Ofertas.Application.Posts;

public enum ApprovalOutcome { Ok, NotFound, InvalidState, PriceChanged, ValidationFailed }

public sealed record ApprovalResult(ApprovalOutcome Outcome, string Message, PostStatus? Status = null)
{
    public bool Succeeded => Outcome == ApprovalOutcome.Ok;
}

/// <summary>
/// Única porta de aprovação: REST e botões do Telegram chamam este serviço.
/// Aprovar e enfileirar no outbox acontecem no mesmo SaveChanges (mesma transação).
/// </summary>
public sealed class ApprovalService(
    IAppDbContext db,
    IPriceHistoryStore history,
    IOptions<AppOptions> app,
    IOptions<ApprovalOptions> options,
    TimeProvider clock)
{
    public async Task<ApprovalResult> ApproveAsync(long postId, string approver, CancellationToken ct)
    {
        var post = await LoadAsync(postId, ct);
        if (post is null) return new(ApprovalOutcome.NotFound, $"Post {postId} não existe.");
        if (post.Status != PostStatus.PendingApproval)
            return new(ApprovalOutcome.InvalidState, $"Post está em '{post.Status}', não pode ser aprovado.", post.Status);

        var candidate = post.DealCandidate!;
        var latest = await history.GetLatestAsync(candidate.ProductId, ct);
        var current = latest?.PriceCents ?? candidate.CurrentPriceCents;
        var drift = PriceDrift.Pct(candidate.CurrentPriceCents, current);
        if (drift > options.Value.MaxPriceDriftPct)
            return new(ApprovalOutcome.PriceChanged,
                $"Preço mudou {drift:0.#}% desde a detecção ({Brl.FromCents(candidate.CurrentPriceCents)} → {Brl.FromCents(current)}). Rejeite; a próxima detecção gera um post novo.",
                post.Status);
        if (latest is { InStock: false })
            return new(ApprovalOutcome.PriceChanged, "Produto ficou sem estoque.", post.Status);

        var now = clock.GetUtcNow();
        post.Approve(approver, current, now);
        if (post.Channel!.Platform == Platforms.Telegram)
            db.OutboxMessages.Add(new OutboxMessage { PostId = post.Id, NotBefore = now });

        await db.SaveChangesAsync(ct);
        var msg = post.Channel.Platform == Platforms.Telegram
            ? "Aprovado e enfileirado para o Telegram."
            : "Aprovado. Canal manual: copie o texto e depois marque como publicado.";
        return new(ApprovalOutcome.Ok, msg, post.Status);
    }

    public async Task<ApprovalResult> RejectAsync(long postId, string by, string? reason, CancellationToken ct)
    {
        var post = await db.Posts.FindAsync([postId], ct);
        if (post is null) return new(ApprovalOutcome.NotFound, $"Post {postId} não existe.");
        if (post.Status is not (PostStatus.PendingApproval or PostStatus.Draft))
            return new(ApprovalOutcome.InvalidState, $"Post está em '{post.Status}'.", post.Status);

        post.Reject(by, reason);
        await db.SaveChangesAsync(ct);
        return new(ApprovalOutcome.Ok, "Rejeitado.", post.Status);
    }

    /// <summary>Humano edita só o gancho; preço, link e aviso continuam vindo do template.</summary>
    public async Task<ApprovalResult> EditHookAsync(long postId, string hook, CancellationToken ct)
    {
        var post = await LoadAsync(postId, ct);
        if (post is null) return new(ApprovalOutcome.NotFound, $"Post {postId} não existe.");
        if (post.Status != PostStatus.PendingApproval)
            return new(ApprovalOutcome.InvalidState, $"Post está em '{post.Status}'.", post.Status);

        var product = post.DealCandidate!.Product!;
        var errors = string.IsNullOrWhiteSpace(hook) ? [] : HookValidator.Validate(hook, product.Title);
        if (errors.Count > 0) return new(ApprovalOutcome.ValidationFailed, string.Join(" ", errors), post.Status);

        var facts = PostFactsBuilder.Build(app.Value, post.DealCandidate, product, post.AffiliateLink!);
        post.SetContent(hook.Trim(), PostComposer.Compose(hook, facts));
        await db.SaveChangesAsync(ct);
        return new(ApprovalOutcome.Ok, "Gancho atualizado.", post.Status);
    }

    /// <summary>WhatsApp é manual: a pessoa cola o texto e registra aqui.</summary>
    public async Task<ApprovalResult> MarkPublishedManuallyAsync(long postId, CancellationToken ct)
    {
        var post = await db.Posts.Include(p => p.Channel).SingleOrDefaultAsync(p => p.Id == postId, ct);
        if (post is null) return new(ApprovalOutcome.NotFound, $"Post {postId} não existe.");
        if (post.Channel!.Platform != Platforms.WhatsAppManual)
            return new(ApprovalOutcome.InvalidState, "Só canais manuais são marcados à mão.", post.Status);
        if (post.Status != PostStatus.Approved)
            return new(ApprovalOutcome.InvalidState, $"Post está em '{post.Status}'.", post.Status);

        post.MarkPublished("manual", clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return new(ApprovalOutcome.Ok, "Marcado como publicado.", post.Status);
    }

    private Task<Post?> LoadAsync(long postId, CancellationToken ct) =>
        db.Posts
            .Include(p => p.Channel)
            .Include(p => p.AffiliateLink)
            .Include(p => p.DealCandidate).ThenInclude(c => c!.Product)
            .SingleOrDefaultAsync(p => p.Id == postId, ct);
}
