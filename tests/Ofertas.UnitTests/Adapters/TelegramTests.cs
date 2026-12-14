using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Publishing;
using Ofertas.Infrastructure.Telegram;

namespace Ofertas.UnitTests.Adapters;

public class TelegramTests
{
    private static readonly Channel Group = new() { Platform = Platforms.Telegram, Name = "Tech", ExternalChatId = "-100123", SubIdCode = "tgtech" };

    private static (TelegramBotClient Client, StubHandler Http) Create(TelegramOptions? o = null)
    {
        var http = new StubHandler();
        var options = Options.Create(o ?? new TelegramOptions { Enabled = true, BotToken = "123:ABC", BaseUrl = "https://tg.test" });
        return (new TelegramBotClient(new HttpClient(http), options), http);
    }

    [Fact]
    public async Task Envio_ok_devolve_message_id_e_manda_chat_e_texto()
    {
        var (client, http) = Create();
        http.Respond(HttpStatusCode.OK, """{"ok":true,"result":{"message_id":777}}""");

        var r = await client.SendAsync(Group, "olá", default);

        Assert.Equal(new SendResult.Ok("777"), r);
        var (req, body) = http.Requests.Single();
        Assert.Equal("https://tg.test/bot123:ABC/sendMessage", req.RequestUri!.ToString());
        Assert.Equal("-100123", JsonNode.Parse(body)!["chat_id"]!.GetValue<string>());
    }

    [Fact]
    public async Task Http_429_vira_RetryAfter_com_o_tempo_pedido()
    {
        var (client, http) = Create();
        http.Respond(HttpStatusCode.TooManyRequests,
            """{"ok":false,"error_code":429,"description":"Too Many Requests: retry after 17","parameters":{"retry_after":17}}""");

        Assert.Equal(new SendResult.RetryAfter(TimeSpan.FromSeconds(17)), await client.SendAsync(Group, "x", default));
    }

    [Fact]
    public async Task Bot_removido_do_grupo_e_falha_permanente()
    {
        var (client, http) = Create();
        http.Respond(HttpStatusCode.Forbidden, """{"ok":false,"error_code":403,"description":"Forbidden: bot was kicked from the supergroup chat"}""");

        Assert.IsType<SendResult.Permanent>(await client.SendAsync(Group, "x", default));
    }

    [Fact]
    public async Task Resposta_nao_json_de_proxy_e_transitoria()
    {
        var (client, http) = Create();
        http.Respond(HttpStatusCode.BadGateway, "<html>502</html>");

        Assert.IsType<SendResult.Transient>(await client.SendAsync(Group, "x", default));
    }

    [Fact]
    public async Task Callback_de_usuario_nao_autorizado_nao_chega_na_aprovacao()
    {
        var (client, http) = Create(new TelegramOptions { Enabled = true, BotToken = "t", BaseUrl = "https://tg.test", AdminUserId = 42 });
        // Provider vazio: se o poller tentasse resolver ApprovalService, o teste quebraria.
        var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var poller = new TelegramApprovalPoller(client, scopes,
            Options.Create(new TelegramOptions { Enabled = true, AdminUserId = 42 }), NullLogger<TelegramApprovalPoller>.Instance);

        await poller.HandleAsync(JsonNode.Parse("""{"id":"cb1","from":{"id":999},"data":"approve:5"}""")!, default);

        var (req, body) = http.Requests.Single();
        Assert.EndsWith("/answerCallbackQuery", req.RequestUri!.AbsolutePath);
        Assert.Equal("Não autorizado.", JsonNode.Parse(body)!["text"]!.GetValue<string>());
    }
}
