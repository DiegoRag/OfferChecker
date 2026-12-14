using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace Ofertas.Integration.Tests;

/// <summary>Atalhos para montar cenários pela própria API (o caminho que o usuário usa).</summary>
public sealed class Scenario(AppFixture app)
{
    public HttpClient Api { get; } = app.AdminClient();

    public async Task<int> NicheAsync(string slug = "tecnologia", string name = "Tecnologia") =>
        (await Post("/api/niches", new { slug, name })).GetProperty("id").GetInt32();

    public async Task<long> ManualProductAsync(int? nicheId, string title = "Fone Bluetooth XYZ 5.3") =>
        (await Post("/api/products", new
        {
            marketplace = "manual", externalId = Guid.NewGuid().ToString("N"), title,
            canonicalUrl = "https://loja.test/fone", source = "manual",
            manualAffiliateUrl = "https://loja.test/fone?aff=123", nicheId,
        })).GetProperty("id").GetInt64();

    public async Task<int> TelegramChannelAsync(string chatId = "-100111", string code = "tgtech", int maxPerHour = 4) =>
        (await Post("/api/channels", new { platform = "telegram", name = "Tech " + code, subIdCode = code, externalChatId = chatId, maxPostsPerHour = maxPerHour }))
        .GetProperty("id").GetInt32();

    public async Task<int> WhatsAppChannelAsync() =>
        (await Post("/api/channels", new { platform = "whatsapp_manual", name = "Zap", subIdCode = "wa1" })).GetProperty("id").GetInt32();

    /// <summary>Insere histórico diário direto no banco: simula N dias de coleta passada.</summary>
    public async Task HistoryAsync(long productId, DateOnly today, long cents, int fromDaysAgo, int toDaysAgo = 1)
    {
        await using var conn = new SqlConnection(app.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("""
            delete from price_daily where product_id = @p and day between dateadd(day, -@from, @today) and dateadd(day, -@to, @today);
            insert into price_daily (product_id, day, min_price_cents, close_price_cents, samples)
            select @p, dateadd(day, -s.value, @today), @c, @c, 1 from generate_series(@to, @from) s;
            """, conn);
        cmd.Parameters.AddWithValue("@p", productId);
        cmd.Parameters.Add("@today", System.Data.SqlDbType.Date).Value = today.ToDateTime(TimeOnly.MinValue);
        cmd.Parameters.AddWithValue("@c", cents);
        cmd.Parameters.AddWithValue("@from", fromDaysAgo);
        cmd.Parameters.AddWithValue("@to", toDaysAgo);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task PriceAsync(long productId, long cents, long? listCents = null, bool inStock = true)
    {
        var r = await Api.PostAsJsonAsync($"/api/products/{productId}/prices", new { priceCents = cents, listPriceCents = listCents, inStock });
        r.EnsureSuccessStatusCode();
    }

    public Task<JsonElement> DetectAsync() => Post("/api/jobs/detect", new { });
    public async Task<int> DraftAsync() => (await Post("/api/jobs/draft", new { })).GetProperty("created").GetInt32();

    public async Task<JsonElement[]> PostsAsync(string? status = null) =>
        (await Api.GetFromJsonAsync<JsonElement[]>("/api/posts" + (status is null ? "" : $"?status={status}")))!;

    public async Task<JsonElement> Post(string url, object body)
    {
        var r = await Api.PostAsJsonAsync(url, body);
        var text = await r.Content.ReadAsStringAsync();
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"{url} → {(int)r.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }
}
