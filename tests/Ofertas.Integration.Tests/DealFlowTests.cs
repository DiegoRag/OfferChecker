using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ofertas.Application.Abstractions;
using Ofertas.Application.Metrics;
using Ofertas.Application.Publishing;
using Ofertas.Domain.Content;

namespace Ofertas.Integration.Tests;

[Collection(AppCollection.Name)]
public sealed class DealFlowTests(AppFixture app) : IAsyncLifetime
{
    private readonly Scenario s = new(app);
    private static readonly DateOnly Today = new(2026, 12, 12);

    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private Task<int> PublishAsync() => app.InScope(sp => sp.GetRequiredService<PublisherService>().RunOnceAsync(default));

    private async Task<long> PendingPostAsync(int? channels = 1)
    {
        var niche = await s.NicheAsync();
        var product = await s.ManualProductAsync(niche);
        for (var i = 0; i < channels; i++) await s.TelegramChannelAsync($"-10{i}", $"tg{i}");
        await s.HistoryAsync(product, Today, 19_990, 90);
        await s.PriceAsync(product, 14_990);
        await s.DetectAsync();
        await s.DraftAsync();
        return (await s.PostsAsync("pending_approval"))[0].GetProperty("id").GetInt64();
    }

    [Fact]
    public async Task Fluxo_completo_da_deteccao_ao_clique()
    {
        var niche = await s.NicheAsync();
        var product = await s.ManualProductAsync(niche);
        var channel = await s.TelegramChannelAsync();
        await s.HistoryAsync(product, Today, 19_990, 90);
        await s.PriceAsync(product, 14_990, listCents: 29_990);

        // 1. Detecção
        var detection = await s.DetectAsync();
        Assert.Equal(1, detection.GetProperty("accepted").GetInt32());
        var deal = (await s.Api.GetFromJsonAsync<JsonElement[]>("/api/deals"))!.Single();
        Assert.Equal(19_990, deal.GetProperty("referencePriceCents").GetInt64());
        Assert.Equal(25.01m, deal.GetProperty("realDiscountPct").GetDecimal());
        Assert.Equal(50.02m, deal.GetProperty("claimedDiscountPct").GetDecimal()); // o "de/por" alegado, só informativo

        // 2. Rascunho: texto composto pelo template, com aviso e link rastreado
        Assert.Equal(1, await s.DraftAsync());
        var post = (await s.PostsAsync("pending_approval")).Single();
        var body = post.GetProperty("bodyText").GetString()!;
        Assert.Contains("R$ 149,90", body);
        Assert.Contains("25% abaixo do preço mediano de R$ 199,90", body);
        Assert.Contains(PostComposer.AffiliateDisclaimer, body);
        Assert.DoesNotContain("50%", body); // desconto alegado nunca vai para o post
        var code = post.GetProperty("shortCode").GetString()!;
        Assert.Contains($"https://ofertas.test/r/{code}", body);
        Assert.Equal(["tgtech", $"p{post.GetProperty("id").GetInt64()}"], post.GetProperty("subIds").EnumerateArray().Select(e => e.GetString()));

        // 3. Aprovação (mesma regra que os botões do Telegram usam)
        var postId = post.GetProperty("id").GetInt64();
        var approve = await s.Api.PostAsync($"/api/posts/{postId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        // 4. Publicação via outbox
        await app.InScope(sp => sp.GetRequiredService<ChannelSnapshotService>().RunAsync(default));
        Assert.Equal(1, await PublishAsync());
        Assert.Equal(body, app.Publisher.Sent.Single().Text);
        Assert.Equal("Published", (await s.PostsAsync()).Single().GetProperty("status").GetString());
        Assert.Equal(0, await PublishAsync()); // não publica de novo

        // 5. Cliques: preview do Telegram (bot) e duas pessoas
        var web = app.Factory.CreateClient(new() { AllowAutoRedirect = false });
        async Task<HttpResponseMessage> Click(string ua)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, $"/r/{code}");
            req.Headers.TryAddWithoutValidation("User-Agent", ua);
            return await web.SendAsync(req);
        }
        await Click("TelegramBot (like TwitterBot)");
        var human = await Click("Mozilla/5.0 (Linux; Android 14) Chrome/131 Mobile");
        await Click("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0) Safari/604.1");

        Assert.Equal(HttpStatusCode.Redirect, human.StatusCode);
        Assert.Equal("https://loja.test/fone?aff=123", human.Headers.Location!.ToString());
        Assert.Contains("no-store", human.Headers.CacheControl!.ToString());

        // 6. Métricas: bot excluído, cliques por 1.000 membros
        var metrics = (await s.Api.GetFromJsonAsync<PostMetrics[]>("/api/metrics/posts"))!.Single();
        Assert.Equal(2, metrics.HumanClicks);
        Assert.Equal(1, metrics.BotClicks);
        Assert.Equal(2000, metrics.MembersAtPublish);
        Assert.Equal(1.00m, metrics.ClicksPer1000Members);

        var byHour = (await s.Api.GetFromJsonAsync<NicheHourMetrics[]>("/api/metrics/niche-hour"))!.Single();
        Assert.Equal("Tecnologia", byHour.Niche);
        Assert.Equal(12, byHour.HourLocal); // 15h UTC = 12h em São Paulo
    }

    [Fact]
    public async Task Metade_do_dobro_nao_vira_post()
    {
        var product = await s.ManualProductAsync(null);
        await s.TelegramChannelAsync();
        await s.HistoryAsync(product, Today, 10_000, 90, 15);
        await s.HistoryAsync(product, Today, 20_000, 14, 1); // inflou nas duas últimas semanas
        await s.PriceAsync(product, 10_000, listCents: 20_000); // "50% OFF"

        await s.DetectAsync();

        var deal = (await s.Api.GetFromJsonAsync<JsonElement[]>("/api/deals"))!.Single();
        Assert.Equal("Rejected", deal.GetProperty("status").GetString());
        Assert.Equal("BelowThreshold", deal.GetProperty("rejectionReason").GetString());
        Assert.True(deal.GetProperty("inflationDetected").GetBoolean());
        Assert.Equal(0, await s.DraftAsync());
    }

    [Fact]
    public async Task Produto_novo_sem_historico_nao_vira_post()
    {
        var product = await s.ManualProductAsync(null);
        await s.TelegramChannelAsync();
        await s.HistoryAsync(product, Today, 10_000, 20, 15);
        await s.PriceAsync(product, 5_000);

        await s.DetectAsync();

        Assert.Equal("InsufficientHistory", (await s.Api.GetFromJsonAsync<JsonElement[]>("/api/deals"))!.Single().GetProperty("rejectionReason").GetString());
    }

    [Fact]
    public async Task Deteccao_e_idempotente_no_mesmo_dia_e_preco()
    {
        var product = await s.ManualProductAsync(null);
        await s.HistoryAsync(product, Today, 19_990, 90);
        await s.PriceAsync(product, 14_990);

        await s.DetectAsync();
        var second = await s.DetectAsync();

        Assert.Equal(1, second.GetProperty("skipped").GetInt32());
        Assert.Single((await s.Api.GetFromJsonAsync<JsonElement[]>("/api/deals"))!);
    }

    [Fact]
    public async Task Regra_por_nicho_sobrepoe_a_padrao()
    {
        var niche = await s.NicheAsync();
        var product = await s.ManualProductAsync(niche);
        await s.HistoryAsync(product, Today, 10_000, 90);
        await s.PriceAsync(product, 9_000); // 10%: abaixo do padrão (15%)
        await app.InScope(async sp =>
        {
            var db = sp.GetRequiredService<IAppDbContext>();
            db.DealRules.Add(new() { NicheId = niche, MinDiscountPct = 8, ReferenceWindowDays = 90, ExcludeRecentDays = 14, MinHistoryDays = 21, InflationThresholdPct = 20 });
            return await db.SaveChangesAsync();
        });

        Assert.Equal(1, (await s.DetectAsync()).GetProperty("accepted").GetInt32());
    }

    [Fact]
    public async Task Aprovar_com_preco_mudado_e_recusado()
    {
        var postId = await PendingPostAsync();
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await s.PriceAsync((await s.Api.GetFromJsonAsync<JsonElement[]>("/api/products"))![0].GetProperty("id").GetInt64(), 17_990);

        var r = await s.Api.PostAsync($"/api/posts/{postId}/approve", null);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("Preço mudou", await r.Content.ReadAsStringAsync());
        Assert.Equal("PendingApproval", (await s.PostsAsync()).Single().GetProperty("status").GetString());
    }

    [Fact]
    public async Task Aprovar_duas_vezes_da_conflito_e_nao_duplica_outbox()
    {
        var postId = await PendingPostAsync();

        Assert.Equal(HttpStatusCode.OK, (await s.Api.PostAsync($"/api/posts/{postId}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await s.Api.PostAsync($"/api/posts/{postId}/approve", null)).StatusCode);
        Assert.Equal(1, await PublishAsync());
        Assert.Single(app.Publisher.Sent);
    }

    [Fact]
    public async Task Editar_gancho_valida_e_mantem_aviso()
    {
        var postId = await PendingPostAsync();

        var bad = await s.Api.PutAsJsonAsync($"/api/posts/{postId}/hook", new { hook = "Só hoje, frete grátis!" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);

        var ok = await s.Api.PutAsJsonAsync($"/api/posts/{postId}/hook", new { hook = "Bom pra treino." });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = (await s.PostsAsync()).Single().GetProperty("bodyText").GetString()!;
        Assert.StartsWith("Bom pra treino.", body);
        Assert.EndsWith(PostComposer.AffiliateDisclaimer, body);
    }

    [Fact]
    public async Task Telegram_429_reagenda_sem_falhar_o_post()
    {
        var postId = await PendingPostAsync();
        await s.Api.PostAsync($"/api/posts/{postId}/approve", null);
        app.Publisher.Enqueue(new SendResult.RetryAfter(TimeSpan.FromSeconds(30)));

        Assert.Equal(0, await PublishAsync());
        Assert.Equal("Approved", (await s.PostsAsync()).Single().GetProperty("status").GetString());

        app.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(0, await PublishAsync()); // ainda dentro do retry_after

        app.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(1, await PublishAsync());
    }

    [Fact]
    public async Task Erro_permanente_marca_post_como_falho()
    {
        var postId = await PendingPostAsync();
        await s.Api.PostAsync($"/api/posts/{postId}/approve", null);
        app.Publisher.Enqueue(new SendResult.Permanent("403: bot was kicked"));

        await PublishAsync();

        var post = (await s.PostsAsync()).Single();
        Assert.Equal("Failed", post.GetProperty("status").GetString());
        Assert.Contains("kicked", post.GetProperty("lastError").GetString());
    }

    [Fact]
    public async Task Rate_limit_por_chat_segura_o_segundo_post()
    {
        var niche = await s.NicheAsync();
        await s.TelegramChannelAsync("-100999", "tgone", maxPerHour: 10);
        foreach (var title in new[] { "Produto A", "Produto B" })
        {
            var p = await s.ManualProductAsync(niche, title);
            await s.HistoryAsync(p, Today, 10_000, 90);
            await s.PriceAsync(p, 8_000);
        }
        await s.DetectAsync();
        await s.DraftAsync();
        foreach (var p in await s.PostsAsync("pending_approval"))
            await s.Api.PostAsync($"/api/posts/{p.GetProperty("id").GetInt64()}/approve", null);

        Assert.Equal(1, await PublishAsync()); // 20/min por chat = 1 a cada 3 s
        app.Clock.Advance(TimeSpan.FromSeconds(3.1));
        Assert.Equal(1, await PublishAsync());
    }

    [Fact]
    public async Task Limite_editorial_por_hora_adia_publicacao()
    {
        var niche = await s.NicheAsync();
        await s.TelegramChannelAsync("-100777", "tgcap", maxPerHour: 1);
        foreach (var title in new[] { "Produto A", "Produto B" })
        {
            var p = await s.ManualProductAsync(niche, title);
            await s.HistoryAsync(p, Today, 10_000, 90);
            await s.PriceAsync(p, 8_000);
        }
        await s.DetectAsync();
        await s.DraftAsync();
        foreach (var p in await s.PostsAsync("pending_approval"))
            await s.Api.PostAsync($"/api/posts/{p.GetProperty("id").GetInt64()}/approve", null);

        Assert.Equal(1, await PublishAsync());
        app.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(0, await PublishAsync()); // limite de 1/h

        app.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(1, await PublishAsync());
    }

    [Fact]
    public async Task Aprovado_ha_muito_tempo_expira_em_vez_de_publicar()
    {
        var postId = await PendingPostAsync();
        await s.Api.PostAsync($"/api/posts/{postId}/approve", null);
        app.Clock.Advance(TimeSpan.FromHours(7));

        Assert.Equal(0, await PublishAsync());
        Assert.Equal("Expired", (await s.PostsAsync()).Single().GetProperty("status").GetString());
    }

    [Fact]
    public async Task WhatsApp_e_aprovado_e_marcado_manualmente_sem_outbox()
    {
        var product = await s.ManualProductAsync(null);
        await s.WhatsAppChannelAsync();
        await s.HistoryAsync(product, Today, 19_990, 90);
        await s.PriceAsync(product, 14_990);
        await s.DetectAsync();
        await s.DraftAsync();
        var postId = (await s.PostsAsync()).Single().GetProperty("id").GetInt64();

        await s.Api.PostAsync($"/api/posts/{postId}/approve", null);
        Assert.Equal(0, await PublishAsync());
        Assert.Empty(app.Publisher.Sent);

        Assert.Equal(HttpStatusCode.OK, (await s.Api.PostAsync($"/api/posts/{postId}/mark-published", null)).StatusCode);
        Assert.Equal("Published", (await s.PostsAsync()).Single().GetProperty("status").GetString());
    }

    [Fact]
    public async Task Um_post_por_canal_com_sub_ids_distintos()
    {
        await PendingPostAsync(channels: 2);

        var posts = await s.PostsAsync("pending_approval");
        Assert.Equal(2, posts.Length);
        Assert.Equal(2, posts.Select(p => p.GetProperty("shortCode").GetString()).Distinct().Count());
        Assert.Equal(2, posts.Select(p => p.GetProperty("subIds")[0].GetString()).Distinct().Count());
    }
}
