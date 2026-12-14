using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using Ofertas.Application.Abstractions;
using Ofertas.Infrastructure.Persistence;

namespace Ofertas.Integration.Tests;

[Collection(AppCollection.Name)]
public sealed class InfrastructureTests(AppFixture app) : IAsyncLifetime
{
    private readonly Scenario s = new(app);
    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Api_admin_exige_chave()
    {
        var anon = app.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/products")).StatusCode);

        anon.DefaultRequestHeaders.Add("X-Admin-Key", "errada");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/products")).StatusCode);
    }

    [Fact]
    public async Task Redirecionador_e_publico_e_codigo_inexistente_da_404()
    {
        var anon = app.Factory.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/r/naoexiste")).StatusCode);
    }

    [Fact]
    public async Task Migrations_sao_idempotentes()
    {
        await app.Factory.Services.GetRequiredService<MigrationRunner>().RunAsync();
        await app.Factory.Services.GetRequiredService<MigrationRunner>().RunAsync();
    }

    [Fact]
    public async Task Produto_manual_sem_link_e_rejeitado_pela_api()
    {
        var r = await s.Api.PostAsJsonAsync("/api/products", new
        {
            marketplace = "manual", externalId = "x", title = "x", canonicalUrl = "https://loja.test/x", source = "manual",
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Rollup_usa_dia_local_e_ignora_sem_estoque()
    {
        var product = await s.ManualProductAsync(null);
        await app.InScope(async sp =>
        {
            var h = sp.GetRequiredService<IPriceHistoryStore>();
            // 01:30 UTC do dia 13 = 22:30 do dia 12 em São Paulo
            await h.InsertObservationsAsync(
            [
                new PriceQuote(product, 10_000, null, true, new DateTimeOffset(2026, 12, 12, 14, 0, 0, TimeSpan.Zero)),
                new PriceQuote(product, 9_000, null, true, new DateTimeOffset(2026, 12, 13, 1, 30, 0, TimeSpan.Zero)),
                new PriceQuote(product, 1_000, null, false, new DateTimeOffset(2026, 12, 13, 2, 0, 0, TimeSpan.Zero)),
            ], "test", default);
            return await h.RollupDayAsync(new DateOnly(2026, 12, 12), default);
        });

        await using var conn = new SqlConnection(app.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("select min_price_cents, close_price_cents, samples from price_daily where product_id = @p and day = '2026-12-12'", conn);
        cmd.Parameters.AddWithValue("@p", product);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        Assert.Equal(9_000, r.GetInt64(0));
        Assert.Equal(9_000, r.GetInt64(1)); // fechamento = última em estoque do dia local
        Assert.Equal(2, r.GetInt32(2));
    }

    [Fact]
    public async Task Observacao_duplicada_e_ignorada()
    {
        var product = await s.ManualProductAsync(null);
        var q = new PriceQuote(product, 10_000, null, true, app.Clock.GetUtcNow());
        var inserted = await app.InScope(async sp =>
        {
            var h = sp.GetRequiredService<IPriceHistoryStore>();
            return await h.InsertObservationsAsync([q], "t", default) + await h.InsertObservationsAsync([q], "t", default);
        });
        Assert.Equal(1, inserted);
    }

    [Fact]
    public async Task Particoes_futuras_sao_criadas()
    {
        await app.InScope(async sp => { await sp.GetRequiredService<IPriceHistoryStore>().EnsurePartitionsAsync(3, default); return 0; });

        await using var conn = new SqlConnection(app.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("select count(*) from sys.partitions where object_id = object_id('price_observation') and index_id in (0, 1)", conn);
        Assert.True((int)(await cmd.ExecuteScalarAsync())! >= 5); // RANGE RIGHT: fronteiras do mês atual + 3 → 5 partições
    }

    [Fact]
    public async Task Outbox_skip_locked_nao_entrega_a_mesma_mensagem_duas_vezes()
    {
        await using (var conn = new SqlConnection(app.ConnectionString))
        {
            await conn.OpenAsync();
            // Cenário mínimo direto no banco: 1 post aprovado com mensagem no outbox.
            await using var cmd = new SqlCommand("""
                declare @prod bigint, @cand bigint, @ch int, @post bigint;
                insert into product (marketplace, external_id, title, canonical_url, source, manual_affiliate_url) values ('manual','o','o','https://x','manual','https://x');
                set @prod = scope_identity();
                insert into deal_candidate (product_id, rule_id, rule_snapshot, current_price_cents, inflation_detected, lowest_in90_days, status)
                  values (@prod, (select id from deal_rule where niche_id is null), '{}', 100, 0, 0, 'drafted');
                set @cand = scope_identity();
                insert into channel (platform, name, external_chat_id, sub_id_code) values ('telegram','c','-1','c');
                set @ch = scope_identity();
                insert into post (deal_candidate_id, channel_id, status, hook_text, body_text) values (@cand, @ch, 'approved', '', 'x');
                set @post = scope_identity();
                insert into outbox_message (post_id, not_before) values (@post, dateadd(minute, -1, sysdatetimeoffset()));
                """, conn);
            await cmd.ExecuteNonQueryAsync();
        }

        var now = DateTimeOffset.UtcNow;
        var claims = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            app.InScope(sp => sp.GetRequiredService<IOutboxStore>().ClaimAsync(now, TimeSpan.FromMinutes(1), 10, default))));

        Assert.Equal(1, claims.Sum(c => c.Count));
    }
}
