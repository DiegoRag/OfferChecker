using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Metrics;
using Ofertas.Domain.Publishing;

namespace Ofertas.Application.Publishing;

/// <summary>
/// Consome o outbox. Cada mensagem passa por: post ainda aprovado? → não envelheceu? → preço não mudou?
/// → limite editorial do canal → rate limit técnico → envio.
/// </summary>
public sealed class PublisherService(
    IAppDbContext db,
    IOutboxStore outbox,
    IPriceHistoryStore history,
    IChannelPublisher publisher,
    PublishRateLimiter limiter,
    IOptions<ApprovalOptions> approval,
    IOptions<PublishingOptions> publishing,
    TimeProvider clock,
    ILogger<PublisherService> log)
{
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ids = await outbox.ClaimAsync(now, TimeSpan.FromMinutes(2), batchSize: 20, ct);
        if (ids.Count == 0) return 0;

        var messages = await db.OutboxMessages.Where(m => ids.Contains(m.Id)).ToListAsync(ct);
        var published = 0;
        foreach (var msg in messages)
        {
            if (await ProcessAsync(msg, ct)) published++;
            msg.LockedUntil = null;
            await db.SaveChangesAsync(ct);
        }
        return published;
    }

    private async Task<bool> ProcessAsync(OutboxMessage msg, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var post = await db.Posts.Include(p => p.Channel).Include(p => p.DealCandidate)
            .SingleAsync(p => p.Id == msg.PostId, ct);

        if (post.Status != PostStatus.Approved) { msg.DoneAt = now; return false; }

        if (now - post.ApprovedAt!.Value > TimeSpan.FromHours(approval.Value.MaxApprovedAgeHours))
        {
            post.Expire("Aprovado há tempo demais; preço pode ter mudado.");
            msg.DoneAt = now;
            return false;
        }

        var latest = await history.GetLatestAsync(post.DealCandidate!.ProductId, ct);
        if (latest is not null &&
            (!latest.InStock || PriceDrift.Pct(post.PriceAtApprovalCents ?? latest.PriceCents, latest.PriceCents) > approval.Value.MaxPriceDriftPct))
        {
            post.Expire($"Preço/estoque mudou após aprovação (atual: {latest.PriceCents} centavos, em estoque: {latest.InStock}).");
            msg.DoneAt = now;
            return false;
        }

        var channel = post.Channel!;
        var hourAgo = now.AddHours(-1);
        var lastHour = await db.Posts.CountAsync(p => p.ChannelId == channel.Id && p.Status == PostStatus.Published && p.PublishedAt >= hourAgo, ct);
        if (lastHour >= channel.MaxPostsPerHour)
        {
            msg.NotBefore = now.AddMinutes(publishing.Value.EditorialDelayMinutes);
            return false;
        }

        if (!limiter.TryAcquire(channel.ExternalChatId!, out var wait))
        {
            msg.NotBefore = now + wait;
            return false;
        }

        var result = await publisher.SendAsync(channel, post.BodyText, ct);
        switch (result)
        {
            case SendResult.Ok ok:
                post.MarkPublished(ok.MessageId, clock.GetUtcNow());
                msg.DoneAt = clock.GetUtcNow();
                log.LogInformation("Post {Id} publicado em {Channel} (msg {MessageId})", post.Id, channel.Name, ok.MessageId);
                return true;

            case SendResult.RetryAfter r:
                limiter.Penalize(channel.ExternalChatId!, r.Delay);
                msg.NotBefore = now + r.Delay;
                msg.LastError = $"429 retry_after {r.Delay.TotalSeconds}s";
                log.LogWarning("Telegram pediu espera de {Delay} no canal {Channel}", r.Delay, channel.Name);
                return false;

            case SendResult.Permanent p:
                post.MarkFailed(p.Error);
                msg.DoneAt = now;
                msg.LastError = p.Error;
                log.LogError("Falha permanente no post {Id}: {Error}", post.Id, p.Error);
                return false;

            case SendResult.Transient t:
                msg.Attempts++;
                msg.LastError = t.Error;
                if (msg.Attempts >= publishing.Value.MaxAttempts)
                {
                    post.MarkFailed(t.Error);
                    msg.DoneAt = now;
                }
                else
                {
                    msg.NotBefore = now.AddSeconds(Math.Pow(2, msg.Attempts) * 15); // 30s, 60s, 120s...
                }
                return false;

            default:
                throw new InvalidOperationException($"Resultado desconhecido: {result}");
        }
    }
}
