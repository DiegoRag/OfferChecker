using Ofertas.Domain.Catalog;
using Ofertas.Domain.Pricing;
using Ofertas.Domain.Publishing;

namespace Ofertas.Application.Abstractions;

// ---------- Preço ----------

public sealed record PriceQuote(long ProductId, long PriceCents, long? ListPriceCents, bool InStock, DateTimeOffset ObservedAt);

/// <summary>Fonte oficial de preço (API de afiliado). Uma implementação por marketplace.</summary>
public interface IPriceSource
{
    string Marketplace { get; }
    Task<IReadOnlyList<PriceQuote>> FetchAsync(IReadOnlyList<Product> products, CancellationToken ct);
}

public sealed record LatestObservation(long ProductId, long PriceCents, long? ListPriceCents, bool InStock, DateTimeOffset ObservedAt);

/// <summary>Consultas de histórico que pedem SQL específico do banco (T-SQL).</summary>
public interface IPriceHistoryStore
{
    /// <summary>Insere observações ignorando duplicatas (product_id, observed_at). Retorna quantas entraram.</summary>
    Task<int> InsertObservationsAsync(IEnumerable<PriceQuote> quotes, string source, CancellationToken ct);
    /// <summary>Recalcula price_daily do dia local informado a partir das observações.</summary>
    Task<int> RollupDayAsync(DateOnly localDay, CancellationToken ct);
    Task<IReadOnlyList<DailyPrice>> GetDailySeriesAsync(long productId, DateOnly from, DateOnly toExclusive, CancellationToken ct);
    /// <summary>Última observação de cada produto ativo desde <paramref name="since"/>.</summary>
    Task<IReadOnlyList<LatestObservation>> GetLatestSinceAsync(DateTimeOffset since, CancellationToken ct);
    Task<LatestObservation?> GetLatestAsync(long productId, CancellationToken ct);
    Task EnsurePartitionsAsync(int monthsAhead, CancellationToken ct);
}

// ---------- Links ----------

/// <summary>Gera o link de afiliado da rede, com sub-IDs quando a rede suporta.</summary>
public interface IAffiliateLinkGenerator
{
    string Marketplace { get; }
    Task<string> CreateAsync(Product product, IReadOnlyList<string> subIds, CancellationToken ct);
}

// ---------- LLM ----------

public sealed record HookRequest(string ProductTitle, string? Niche, bool LowestIn90Days, IReadOnlyList<string>? PreviousErrors);
public sealed record HookResult(string Text, string Model);

public interface ILlmClient
{
    Task<HookResult> GenerateHookAsync(HookRequest request, CancellationToken ct);
}

// ---------- Publicação ----------

public abstract record SendResult
{
    public sealed record Ok(string MessageId) : SendResult;
    /// <summary>HTTP 429: o Telegram mandou esperar.</summary>
    public sealed record RetryAfter(TimeSpan Delay) : SendResult;
    /// <summary>Erro que não melhora com nova tentativa (chat inexistente, bot removido...).</summary>
    public sealed record Permanent(string Error) : SendResult;
    public sealed record Transient(string Error) : SendResult;
}

public interface IChannelPublisher
{
    Task<SendResult> SendAsync(Channel channel, string text, CancellationToken ct);
    Task<int?> GetMemberCountAsync(Channel channel, CancellationToken ct);
}

/// <summary>Avisa o admin que há post para aprovar (ex.: DM do bot com botões).</summary>
public interface IApprovalNotifier
{
    Task NotifyPendingAsync(Post post, CancellationToken ct);
}

public interface IOutboxStore
{
    /// <summary>Reserva mensagens vencidas com FOR UPDATE SKIP LOCKED e marca um lease.</summary>
    Task<IReadOnlyList<long>> ClaimAsync(DateTimeOffset now, TimeSpan lease, int batchSize, CancellationToken ct);
}
