using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace Ofertas.Infrastructure.Shopee;

public sealed class ShopeeOptions
{
    public const string Section = "Shopee";
    public bool Enabled { get; set; }
    public string Endpoint { get; set; } = "https://open-api.affiliate.shopee.com.br/graphql";
    public string AppId { get; set; } = "";
    /// <summary>Segredo: variável de ambiente Shopee__Secret.</summary>
    public string Secret { get; set; } = "";
}

public sealed class ShopeeApiException(string message) : Exception(message);

/// <summary>
/// Cliente GraphQL da Shopee Affiliate Open API.
/// [VERIFICAR] Formato de assinatura, nomes de campos e limites foram escritos a partir da documentação
/// pública e testados só contra fixtures (sem conta aprovada). Conferir na doc da conta antes de ligar.
/// </summary>
public sealed class ShopeeAffiliateClient(HttpClient http, IOptions<ShopeeOptions> options, TimeProvider clock)
{
    public async Task<JsonNode> QueryAsync(string query, object? variables, CancellationToken ct)
    {
        var o = options.Value;
        var payload = JsonSerializer.Serialize(new { query, variables });
        var ts = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        using var req = new HttpRequestMessage(HttpMethod.Post, o.Endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("Authorization",
            $"SHA256 Credential={o.AppId}, Timestamp={ts}, Signature={Sign(o.AppId, ts, payload, o.Secret)}");

        using var resp = await http.SendAsync(req, ct);
        var body = await resp.Content.ReadFromJsonAsync<JsonNode>(ct)
                   ?? throw new ShopeeApiException($"Resposta vazia (HTTP {(int)resp.StatusCode}).");

        if (body["errors"] is JsonArray { Count: > 0 } errors)
            throw new ShopeeApiException("Shopee: " + string.Join("; ", errors.Select(e => e?["message"]?.ToString())));
        if (!resp.IsSuccessStatusCode) throw new ShopeeApiException($"HTTP {(int)resp.StatusCode}");

        return body["data"] ?? throw new ShopeeApiException("Resposta sem 'data'.");
    }

    /// <summary>Assinatura = SHA256(AppId + Timestamp + Payload + Secret), hex minúsculo.</summary>
    public static string Sign(string appId, string timestamp, string payload, string secret) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(appId + timestamp + payload + secret)));
}
