using Microsoft.Data.SqlClient;
using Ofertas.Application.Abstractions;

namespace Ofertas.Infrastructure.Persistence;

public sealed class OutboxStore(SqlConnectionFactory sql) : IOutboxStore
{
    /// <summary>
    /// UPDLOCK + READPAST é o "SKIP LOCKED" do SQL Server: linhas travadas por outro
    /// publicador são puladas, então a mesma mensagem não sai duas vezes.
    /// </summary>
    public async Task<IReadOnlyList<long>> ClaimAsync(DateTimeOffset now, TimeSpan lease, int batchSize, CancellationToken ct)
    {
        await using var conn = await sql.OpenAsync(ct);
        await using var cmd = new SqlCommand("""
            with c as (
              select top (@n) id, locked_until
              from outbox_message with (updlock, readpast, rowlock)
              where done_at is null and not_before <= @now and (locked_until is null or locked_until < @now)
              order by not_before
            )
            update c set locked_until = @lease
            output inserted.id;
            """, conn);
        cmd.Parameters.AddWithValue("@now", now.ToUniversalTime());
        cmd.Parameters.AddWithValue("@lease", (now + lease).ToUniversalTime());
        cmd.Parameters.AddWithValue("@n", batchSize);
        var ids = new List<long>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) ids.Add(r.GetInt64(0));
        return ids;
    }
}
