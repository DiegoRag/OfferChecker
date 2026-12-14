using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Application.Metrics;

namespace Ofertas.Infrastructure.Persistence;

public sealed class MetricsQueries(SqlConnectionFactory sql, IOptions<AppOptions> app) : IMetricsQueries
{
    public async Task<IReadOnlyList<PostMetrics>> PostsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        // Membros: snapshot mais próximo do horário de publicação (antes ou depois).
        await using var conn = await sql.OpenAsync(ct);
        await using var cmd = new SqlCommand("""
            select p.id, ch.name, n.name, p.published_at,
                   sum(case when c.id is not null and c.is_probable_bot = 0 then 1 else 0 end) as human_clicks,
                   sum(case when c.is_probable_bot = 1 then 1 else 0 end) as bot_clicks,
                   count(distinct case when c.is_probable_bot = 0 then c.visitor_hash end) as unique_visitors,
                   snap.member_count
            from post p
            join channel ch on ch.id = p.channel_id
            join deal_candidate dc on dc.id = p.deal_candidate_id
            join product pr on pr.id = dc.product_id
            left join niche n on n.id = pr.niche_id
            join affiliate_link al on al.post_id = p.id
            left join click c on c.affiliate_link_id = al.id
            outer apply (
              select top (1) s.member_count from channel_snapshot s
              where s.channel_id = p.channel_id
              order by abs(datediff_big(second, s.captured_at, p.published_at))
            ) snap
            where p.status = 'published' and p.published_at >= @from and p.published_at < @to
            group by p.id, ch.name, n.name, p.published_at, snap.member_count
            order by p.published_at desc
            """, conn);
        cmd.Parameters.AddWithValue("@from", from.ToUniversalTime());
        cmd.Parameters.AddWithValue("@to", to.ToUniversalTime());

        var list = new List<PostMetrics>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            long human = r.GetInt32(4);
            int? members = r.IsDBNull(7) ? null : r.GetInt32(7);
            list.Add(new PostMetrics(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.GetDateTimeOffset(3), human, r.GetInt32(5), r.GetInt32(6), members, Per1000(human, members)));
        }
        return list;
    }

    /// <summary>
    /// Agrupado em C#: a hora local sai do TimeZoneInfo da aplicação (IANA), sem depender
    /// do nome de fuso do Windows que o AT TIME ZONE do SQL Server exige.
    /// </summary>
    public async Task<IReadOnlyList<NicheHourMetrics>> ByNicheAndHourAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var tz = app.Value.TimeZoneInfo;
        return (await PostsAsync(from, to, ct))
            .GroupBy(p => (Niche: p.Niche ?? "(sem nicho)", Hour: TimeZoneInfo.ConvertTime(p.PublishedAt, tz).Hour))
            .OrderBy(g => g.Key.Niche).ThenBy(g => g.Key.Hour)
            .Select(g =>
            {
                var rates = g.Where(p => p.ClicksPer1000Members is not null).Select(p => p.ClicksPer1000Members!.Value).ToList();
                return new NicheHourMetrics(g.Key.Niche, g.Key.Hour, g.Count(), g.Sum(p => p.HumanClicks),
                    rates.Count == 0 ? null : Math.Round(rates.Average(), 2));
            })
            .ToList();
    }

    private static decimal? Per1000(long clicks, int? members) =>
        members is > 0 ? Math.Round(clicks * 1000m / members.Value, 2) : null;
}
