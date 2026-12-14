using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Ofertas.Domain.Catalog;
using Ofertas.Infrastructure.Shopee;

namespace Ofertas.UnitTests.Adapters;

/// <summary>Contra fixtures: sem conta aprovada, isto valida o nosso lado do contrato, não o da Shopee.</summary>
public class ShopeeTests
{
    private static readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero));

    private static (ShopeeAffiliateClient, StubHandler) Create()
    {
        var http = new StubHandler();
        var client = new ShopeeAffiliateClient(new HttpClient(http),
            Options.Create(new ShopeeOptions { Enabled = true, AppId = "app1", Secret = "s3cr3t", Endpoint = "https://shopee.test/graphql" }), Clock);
        return (client, http);
    }

    private static Product P(long id, string external) => new()
    {
        Id = id, Marketplace = Marketplaces.Shopee, ExternalId = external, Title = "x", CanonicalUrl = "https://shopee.com.br/x", Source = "api",
    };

    [Fact]
    public async Task Coleta_le_priceMin_em_centavos_e_ignora_item_sem_oferta()
    {
        var (client, http) = Create();
        http.Respond(HttpStatusCode.OK, Fixture.Read("shopee_product_offer.json"));
        var source = new ShopeePriceSource(client, Clock, NullLogger<ShopeePriceSource>.Instance);

        var quotes = await source.FetchAsync([P(1, "1001:2001"), P(2, "1001:2002")], default);

        var q = Assert.Single(quotes);
        Assert.Equal(1, q.ProductId);
        Assert.Equal(14_990, q.PriceCents);
        Assert.Equal(Clock.GetUtcNow(), q.ObservedAt);

        var query = JsonNode.Parse(http.Requests.Single().Body)!["query"]!.GetValue<string>();
        Assert.Contains("p0: productOfferV2(shopId: 1001, itemId: 2001", query);
        Assert.Contains("p1: productOfferV2(shopId: 1001, itemId: 2002", query);
    }

    [Fact]
    public async Task Requisicao_e_assinada_com_appId_timestamp_payload_e_secret()
    {
        var (client, http) = Create();
        http.Respond(HttpStatusCode.OK, Fixture.Read("shopee_short_link.json"));

        await client.QueryAsync("query { x }", null, default);

        var (req, body) = http.Requests.Single();
        var ts = Clock.GetUtcNow().ToUnixTimeSeconds().ToString();
        var expected = $"SHA256 Credential=app1, Timestamp={ts}, Signature={ShopeeAffiliateClient.Sign("app1", ts, body, "s3cr3t")}";
        Assert.Equal(expected, req.Headers.GetValues("Authorization").Single());
        Assert.Matches("^[0-9a-f]{64}$", ShopeeAffiliateClient.Sign("a", "1", "{}", "s"));
    }

    [Fact]
    public async Task Short_link_usa_variaveis_graphql_com_sub_ids()
    {
        var (client, http) = Create();
        http.Respond(HttpStatusCode.OK, Fixture.Read("shopee_short_link.json"));
        var gen = new ShopeeLinkGenerator(client);

        var url = await gen.CreateAsync(P(1, "1001:2001"), ["tgtech", "p42"], default);

        Assert.Equal("https://s.shopee.com.br/abc123", url);
        var body = JsonNode.Parse(http.Requests.Single().Body)!;
        Assert.Equal("https://shopee.com.br/x", body["variables"]!["url"]!.GetValue<string>());
        Assert.Equal(["tgtech", "p42"], body["variables"]!["subIds"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.DoesNotContain("shopee.com.br/x", body["query"]!.GetValue<string>());
    }

    [Fact]
    public async Task Erro_graphql_vira_excecao_com_a_mensagem()
    {
        var (client, http) = Create();
        http.Respond(HttpStatusCode.OK, Fixture.Read("shopee_error.json"));

        var ex = await Assert.ThrowsAsync<ShopeeApiException>(() => client.QueryAsync("query { x }", null, default));
        Assert.Contains("Invalid Signature", ex.Message);
    }

    [Theory]
    [InlineData("1001:2001", 1001, 2001)]
    public void Parse_external_id(string raw, long shop, long item) => Assert.Equal((shop, item), ShopeeIds.Parse(raw));

    [Theory]
    [InlineData("2001")]
    [InlineData("a:b")]
    public void External_id_invalido_falha(string raw) => Assert.Throws<FormatException>(() => ShopeeIds.Parse(raw));

    [Theory]
    [InlineData("149.9", 14_990)]
    [InlineData("0.995", 100)]
    [InlineData("1234", 123_400)]
    public void Preco_em_centavos(string raw, long cents) => Assert.Equal(cents, ShopeeIds.ToCents(raw));
}
