using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Ofertas.Infrastructure.Persistence;

/// <summary>
/// Cria o banco se faltar e aplica os .sql embutidos em ordem, cada arquivo numa transação.
/// Api e Worker sobem juntos, então sp_getapplock garante que só um aplica.
/// Arquivos podem ter vários lotes separados por "GO" (exigido por CREATE PROCEDURE).
/// </summary>
public sealed partial class MigrationRunner(SqlConnectionFactory factory, ILogger<MigrationRunner> log)
{
    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex GoSeparator();

    public async Task RunAsync(CancellationToken ct = default)
    {
        await EnsureDatabaseAsync(ct);

        await using var conn = await factory.OpenAsync(ct);
        await Exec(conn, null, """
            declare @r int;
            exec @r = sp_getapplock @Resource = 'ofertas-migrations', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 60000;
            if @r < 0 throw 50000, 'Não obteve o lock de migrations.', 1;
            """, ct);
        try
        {
            await Exec(conn, null, """
                if object_id('schema_migrations') is null
                  create table schema_migrations (version nvarchar(100) primary key, applied_at datetimeoffset not null default sysdatetimeoffset());
                """, ct);

            var applied = new HashSet<string>();
            await using (var cmd = new SqlCommand("select version from schema_migrations", conn))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) applied.Add(r.GetString(0));

            var asm = typeof(MigrationRunner).Assembly;
            foreach (var name in asm.GetManifestResourceNames().Where(n => n.EndsWith(".sql")).Order())
            {
                var version = name.Split('.')[^2];
                if (applied.Contains(version)) continue;

                var sql = await ReadAsync(asm, name);
                await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
                foreach (var batch in GoSeparator().Split(sql).Where(b => !string.IsNullOrWhiteSpace(b)))
                    await Exec(conn, tx, batch, ct);
                await using (var cmd = new SqlCommand("insert into schema_migrations (version) values (@v)", conn, tx))
                {
                    cmd.Parameters.AddWithValue("@v", version);
                    await cmd.ExecuteNonQueryAsync(ct);
                }
                await tx.CommitAsync(ct);
                log.LogInformation("Migration aplicada: {Version}", version);
            }
        }
        finally
        {
            await Exec(conn, null, "exec sp_releaseapplock @Resource = 'ofertas-migrations', @LockOwner = 'Session';", CancellationToken.None);
        }
    }

    /// <summary>Conveniência de dev/teste: o container do SQL Server sobe só com o master.</summary>
    private async Task EnsureDatabaseAsync(CancellationToken ct)
    {
        var csb = new SqlConnectionStringBuilder(factory.ConnectionString);
        var db = csb.InitialCatalog;
        if (string.IsNullOrEmpty(db) || db.Equals("master", StringComparison.OrdinalIgnoreCase)) return;

        csb.InitialCatalog = "master";
        await using var conn = new SqlConnection(csb.ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("if db_id(@db) is null exec('create database ' + @quoted)", conn);
        cmd.Parameters.AddWithValue("@db", db);
        cmd.Parameters.AddWithValue("@quoted", "[" + db.Replace("]", "]]") + "]");
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task Exec(SqlConnection conn, SqlTransaction? tx, string sql, CancellationToken ct)
    {
        await using var cmd = new SqlCommand(sql, conn, tx) { CommandTimeout = 120 };
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<string> ReadAsync(Assembly asm, string name)
    {
        await using var s = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(s);
        return await reader.ReadToEndAsync();
    }
}
