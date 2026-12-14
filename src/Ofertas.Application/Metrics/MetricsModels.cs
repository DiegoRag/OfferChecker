namespace Ofertas.Application.Metrics;

public sealed record PostMetrics(
    long PostId, string Channel, string? Niche, DateTimeOffset PublishedAt,
    long HumanClicks, long BotClicks, long UniqueVisitors, int? MembersAtPublish,
    /// <summary>Cliques humanos por 1.000 membros: proxy de alcance, NÃO é CTR (não temos impressões).</summary>
    decimal? ClicksPer1000Members);

public sealed record NicheHourMetrics(string Niche, int HourLocal, int Posts, long HumanClicks, decimal? AvgClicksPer1000Members);

public interface IMetricsQueries
{
    Task<IReadOnlyList<PostMetrics>> PostsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct);
    Task<IReadOnlyList<NicheHourMetrics>> ByNicheAndHourAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct);
}
