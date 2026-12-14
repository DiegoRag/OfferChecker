using Microsoft.Data.SqlClient;

namespace Ofertas.Infrastructure.Persistence;

/// <summary>Conexões para as consultas em SQL puro (o EF usa a mesma connection string).</summary>
public sealed class SqlConnectionFactory(string connectionString)
{
    public string ConnectionString { get; } = connectionString;

    public async Task<SqlConnection> OpenAsync(CancellationToken ct)
    {
        var conn = new SqlConnection(ConnectionString);
        await conn.OpenAsync(ct);
        return conn;
    }
}
