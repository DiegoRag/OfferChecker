using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Pricing;

namespace Ofertas.Infrastructure.Persistence;

public sealed class PriceHistoryStore(SqlConnectionFactory sql, AppDbContext db, IOptions<AppOptions> app) : IPriceHistoryStore
{
    public async Task<int> InsertObservationsAsync(IEnumerable<PriceQuote> quotes, string source, CancellationToken ct)
    {
        var list = quotes.ToList();
        if (list.Count == 0) return 0;

        // Lote via OPENJSON (um parâmetro só, sem tipo de tabela no banco).
        // UPDLOCK+HOLDLOCK no NOT EXISTS evita a corrida "dois coletores inserem a mesma chave".
        var json = JsonSerializer.Serialize(list.Select(q => new
        {
            product_id = q.ProductId, observed_at = q.ObservedAt.ToUniversalTime(),
            price_cents = q.PriceCents, list_price_cents = q.ListPriceCents, in_stock = q.InStock,
        }));
        await using var conn = await sql.OpenAsync(ct);
        await using var cmd = new SqlCommand("""
            insert into price_observation (product_id, observed_at, price_cents, list_price_cents, in_stock, source)
            select j.product_id, j.observed_at, max(j.price_cents), max(j.list_price_cents), cast(max(cast(j.in_stock as int)) as bit), @src
            from openjson(@json) with (
                product_id bigint, observed_at datetimeoffset, price_cents bigint, list_price_cents bigint, in_stock bit) j
            where not exists (select 1 from price_observation o with (updlock, holdlock)
                              where o.product_id = j.product_id and o.observed_at = j.observed_at)
            group by j.product_id, j.observed_at
            """, conn);
        cmd.Parameters.AddWithValue("@json", json);
        cmd.Parameters.AddWithValue("@src", source);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> RollupDayAsync(DateOnly localDay, CancellationToken ct)
    {
        // Só observações em estoque: preço de item indisponível não é preço que alguém pagou.
        await using var conn = await sql.OpenAsync(ct);
        await using var cmd = new SqlCommand("""
            with o as (
              select product_id, price_cents,
                     row_number() over (partition by product_id order by observed_at desc) as rn,
                     min(price_cents) over (partition by product_id) as min_price,
                     count(*) over (partition by product_id) as samples
              from price_observation
              where observed_at >= @start and observed_at < @end and in_stock = 1
            )
            merge price_daily with (holdlock) as t
            using (select product_id, min_price, price_cents as close_price, samples from o where rn = 1) as s
              on t.product_id = s.product_id and t.day = @day
            when matched then update set min_price_cents = s.min_price, close_price_cents = s.close_price, samples = s.samples
            when not matched then insert (product_id, day, min_price_cents, close_price_cents, samples)
                                  values (s.product_id, @day, s.min_price, s.close_price, s.samples);
            """, conn);
        cmd.Parameters.AddWithValue("@day", localDay.ToDateTime(TimeOnly.MinValue)).SqlDbType = System.Data.SqlDbType.Date;
        cmd.Parameters.AddWithValue("@start", app.Value.StartOfLocalDay(localDay));
        cmd.Parameters.AddWithValue("@end", app.Value.StartOfLocalDay(localDay.AddDays(1)));
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<DailyPrice>> GetDailySeriesAsync(long productId, DateOnly from, DateOnly toExclusive, CancellationToken ct) =>
        (await db.PriceDaily.AsNoTracking()
            .Where(d => d.ProductId == productId && d.Day >= from && d.Day < toExclusive)
            .OrderBy(d => d.Day)
            .Select(d => new { d.Day, d.ClosePriceCents })
            .ToListAsync(ct))
        .Select(d => new DailyPrice(d.Day, d.ClosePriceCents))
        .ToList();

    public async Task<IReadOnlyList<LatestObservation>> GetLatestSinceAsync(DateTimeOffset since, CancellationToken ct)
    {
        await using var conn = await sql.OpenAsync(ct);
        await using var cmd = new SqlCommand("""
            select product_id, price_cents, list_price_cents, in_stock, observed_at
            from (
              select o.*, row_number() over (partition by o.product_id order by o.observed_at desc) as rn
              from price_observation o
              join product p on p.id = o.product_id and p.is_active = 1
              where o.observed_at >= @since
            ) x
            where rn = 1
            order by product_id
            """, conn);
        cmd.Parameters.AddWithValue("@since", since.ToUniversalTime());
        return await ReadAll(cmd, ct);
    }

    public async Task<LatestObservation?> GetLatestAsync(long productId, CancellationToken ct)
    {
        await using var conn = await sql.OpenAsync(ct);
        await using var cmd = new SqlCommand("""
            select top (1) product_id, price_cents, list_price_cents, in_stock, observed_at
            from price_observation where product_id = @id order by observed_at desc
            """, conn);
        cmd.Parameters.AddWithValue("@id", productId);
        return (await ReadAll(cmd, ct)).SingleOrDefault();
    }

    public async Task EnsurePartitionsAsync(int monthsAhead, CancellationToken ct)
    {
        await using var conn = await sql.OpenAsync(ct);
        await using var cmd = new SqlCommand("exec ensure_price_partitions @m", conn);
        cmd.Parameters.AddWithValue("@m", monthsAhead);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<List<LatestObservation>> ReadAll(SqlCommand cmd, CancellationToken ct)
    {
        var result = new List<LatestObservation>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            result.Add(new LatestObservation(
                r.GetInt64(0), r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt64(2), r.GetBoolean(3), r.GetDateTimeOffset(4)));
        return result;
    }
}
