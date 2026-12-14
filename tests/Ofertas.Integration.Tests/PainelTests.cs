using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ofertas.Application.Publishing;

namespace Ofertas.Integration.Tests;

/// <summary>Painel Razor Pages: login por cookie, antiforgery e ações que reaproveitam o ApprovalService.</summary>
[Collection(AppCollection.Name)]
public sealed partial class PainelTests(AppFixture app) : IAsyncLifetime
{
    private readonly Scenario s = new(app);
    private static readonly DateOnly Today = new(2026, 12, 12);

    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    private HttpClient Browser() =>
        app.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task<string> TokenFrom(HttpClient browser, string url)
    {
        var html = await browser.GetStringAsync(url);
        return TokenRegex().Match(html).Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> PostForm(HttpClient browser, string url, string token, Dictionary<string, string>? fields = null)
    {
        var form = new Dictionary<string, string>(fields ?? []) { ["__RequestVerificationToken"] = token };
        return await browser.PostAsync(url, new FormUrlEncodedContent(form));
    }

    private static async Task<HttpResponseMessage> Login(HttpClient browser, string key) =>
        await PostForm(browser, "/painel/login", await TokenFrom(browser, "/painel/login"), new() { ["Key"] = key });

    private async Task<HttpClient> LoggedIn()
    {
        var browser = Browser();
        var r = await Login(browser, AppFixture.AdminKey);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return browser;
    }

    private async Task<long> PendingPostAsync(bool whatsapp = false)
    {
        var niche = await s.NicheAsync();
        var product = await s.ManualProductAsync(niche);
        if (whatsapp) await s.WhatsAppChannelAsync(); else await s.TelegramChannelAsync();
        await s.HistoryAsync(product, Today, 19_990, 90);
        await s.PriceAsync(product, 14_990);
        await s.DetectAsync();
        await s.DraftAsync();
        return (await s.PostsAsync("pending_approval")).Single().GetProperty("id").GetInt64();
    }

    private async Task<string> StatusOf(long postId) =>
        (await s.PostsAsync()).Single(p => p.GetProperty("id").GetInt64() == postId).GetProperty("status").GetString()!;

    [Fact]
    public async Task Sem_login_redireciona_para_a_tela_de_login()
    {
        var r = await Browser().GetAsync("/painel");

        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.StartsWith("/painel/login", r.Headers.Location!.PathAndQuery);
    }

    [Fact]
    public async Task Raiz_do_site_leva_ao_painel()
    {
        var r = await Browser().GetAsync("/");
        Assert.Equal("/painel", r.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Chave_errada_nao_entra_e_cinco_erros_bloqueiam_ate_a_chave_certa()
    {
        var browser = Browser();
        var wrong = await Login(browser, "errada");
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("Chave inválida", await wrong.Content.ReadAsStringAsync());

        for (var i = 0; i < 4; i++) await Login(browser, "errada");
        var locked = await Login(browser, AppFixture.AdminKey);
        Assert.Equal(HttpStatusCode.OK, locked.StatusCode); // nem a chave certa passa durante o bloqueio
        Assert.Contains("Muitas tentativas", await locked.Content.ReadAsStringAsync());

        app.Clock.Advance(TimeSpan.FromMinutes(5.1));
        Assert.Equal(HttpStatusCode.Redirect, (await Login(browser, AppFixture.AdminKey)).StatusCode);
    }

    [Fact]
    public async Task ReturnUrl_externo_nao_vira_open_redirect()
    {
        var browser = Browser();
        var token = await TokenFrom(browser, "/painel/login");
        var r = await PostForm(browser, "/painel/login", token, new() { ["Key"] = AppFixture.AdminKey, ["ReturnUrl"] = "https://evil.example/" });

        Assert.Equal("/painel", r.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Fila_mostra_o_post_com_fatos_e_cabecalhos_de_seguranca()
    {
        var postId = await PendingPostAsync();
        var browser = await LoggedIn();

        var r = await browser.GetAsync("/painel");
        var html = await r.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains($"#{postId} · Fone Bluetooth XYZ 5.3", html);
        Assert.Contains("R$ 149,90", html);
        Assert.Contains("25% abaixo do preço mediano", html); // acentos legíveis no HTML
        Assert.Contains("Link de afiliado:", html);
        Assert.Equal("DENY", r.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("no-store", r.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task Aprovar_pelo_painel_enfileira_e_publica()
    {
        var postId = await PendingPostAsync();
        var browser = await LoggedIn();
        var token = await TokenFrom(browser, "/painel");

        var r = await PostForm(browser, $"/painel?handler=Approve&id={postId}", token);

        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("Aprovado e enfileirado", await browser.GetStringAsync("/painel"));
        Assert.Equal("Approved", await StatusOf(postId));
        Assert.Equal(1, await app.InScope(sp => sp.GetRequiredService<PublisherService>().RunOnceAsync(default)));
        Assert.Equal("Published", await StatusOf(postId));

        var history = await browser.GetStringAsync("/painel/historico?status=Published");
        Assert.Contains("painel:admin", history);
    }

    [Fact]
    public async Task Post_sem_token_antiforgery_e_recusado()
    {
        var postId = await PendingPostAsync();
        var browser = await LoggedIn();

        var r = await browser.PostAsync($"/painel?handler=Approve&id={postId}", new FormUrlEncodedContent([]));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("PendingApproval", await StatusOf(postId));
    }

    [Fact]
    public async Task Rejeitar_com_motivo()
    {
        var postId = await PendingPostAsync();
        var browser = await LoggedIn();
        var token = await TokenFrom(browser, "/painel");

        await PostForm(browser, $"/painel?handler=Reject&id={postId}", token, new() { ["reason"] = "produto repetido" });

        Assert.Equal("Rejected", await StatusOf(postId));
        Assert.Contains("produto repetido", await browser.GetStringAsync("/painel/historico"));
    }

    [Fact]
    public async Task Gancho_invalido_mostra_erro_e_valido_atualiza_o_texto()
    {
        var postId = await PendingPostAsync();
        var browser = await LoggedIn();
        var token = await TokenFrom(browser, "/painel");

        await PostForm(browser, $"/painel?handler=Hook&id={postId}", token, new() { ["hook"] = "Corre que é só hoje!" });
        var afterBad = await browser.GetStringAsync("/painel");
        Assert.Contains("flash error", afterBad);
        Assert.Contains("só hoje", afterBad);

        await PostForm(browser, $"/painel?handler=Hook&id={postId}", token, new() { ["hook"] = "Bom pra treino." });
        var body = (await s.PostsAsync()).Single().GetProperty("bodyText").GetString()!;
        Assert.StartsWith("Bom pra treino.", body);
    }

    [Fact]
    public async Task WhatsApp_aprovado_aparece_para_copiar_e_marcar_publicado()
    {
        var postId = await PendingPostAsync(whatsapp: true);
        var browser = await LoggedIn();
        var token = await TokenFrom(browser, "/painel");
        await PostForm(browser, $"/painel?handler=Approve&id={postId}", token);

        var html = await browser.GetStringAsync("/painel");
        Assert.Contains($"data-copy=\"#manual-body-{postId}\"", html);

        await PostForm(browser, $"/painel?handler=Published&id={postId}", token);
        Assert.Equal("Published", await StatusOf(postId));
    }

    [Fact]
    public async Task Botoes_de_deteccao_e_rascunho_funcionam_pelo_painel()
    {
        var product = await s.ManualProductAsync(null);
        await s.TelegramChannelAsync();
        await s.HistoryAsync(product, Today, 10_000, 90);
        await s.PriceAsync(product, 8_000);
        var browser = await LoggedIn();
        var token = await TokenFrom(browser, "/painel");

        await PostForm(browser, "/painel?handler=Detect", token);
        Assert.Contains("1 aceita(s)", await browser.GetStringAsync("/painel"));

        await PostForm(browser, "/painel?handler=Draft", token);
        Assert.Contains("1 rascunho(s) criado(s)", await browser.GetStringAsync("/painel"));
        Assert.Single(await s.PostsAsync("pending_approval"));
    }

    [Fact]
    public async Task Paginas_de_deteccao_e_metricas_renderizam()
    {
        var product = await s.ManualProductAsync(null);
        await s.HistoryAsync(product, Today, 10_000, 90, 15);
        await s.HistoryAsync(product, Today, 20_000, 14, 1);
        await s.PriceAsync(product, 10_000, listCents: 20_000);
        await s.DetectAsync();
        var browser = await LoggedIn();

        var deals = await browser.GetStringAsync("/painel/ofertas");
        Assert.Contains("Desconto real abaixo do mínimo", deals);
        Assert.Contains("inflação recente", deals);

        var metrics = await browser.GetAsync("/painel/metricas?days=7");
        Assert.Equal(HttpStatusCode.OK, metrics.StatusCode);
        Assert.Contains("cliques por 1.000 membros", await metrics.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Logout_encerra_a_sessao()
    {
        var browser = await LoggedIn();
        var token = await TokenFrom(browser, "/painel");

        await PostForm(browser, "/painel/logout", token);

        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/painel")).StatusCode);
    }

    [Fact]
    public async Task Api_rest_continua_exigindo_a_chave_no_header_mesmo_com_cookie()
    {
        var browser = await LoggedIn();
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/posts")).StatusCode);
    }
}
