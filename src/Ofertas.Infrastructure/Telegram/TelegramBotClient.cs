using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Publishing;

namespace Ofertas.Infrastructure.Telegram;

/// <summary>
/// Cliente mínimo da Bot API oficial. O token vai na URL, então o HttpClient é registrado
/// sem os loggers padrão (que registrariam a URL completa).
/// </summary>
public sealed class TelegramBotClient(HttpClient http, IOptions<TelegramOptions> options) : IChannelPublisher
{
    public sealed record ApiResponse(bool Ok, JsonNode? Result, int? ErrorCode, string? Description, int? RetryAfter, HttpStatusCode Status);

    public async Task<SendResult> SendAsync(Channel channel, string text, CancellationToken ct)
    {
        if (channel.Platform != Platforms.Telegram || channel.ExternalChatId is null)
            return new SendResult.Permanent("Canal não é Telegram.");

        ApiResponse r;
        try
        {
            r = await CallAsync("sendMessage", new { chat_id = channel.ExternalChatId, text }, ct);
        }
        catch (HttpRequestException ex) { return new SendResult.Transient(ex.Message); }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { return new SendResult.Transient("timeout: " + ex.Message); }

        if (r.Ok) return new SendResult.Ok(r.Result?["message_id"]?.ToString() ?? "?");
        return Classify(r);
    }

    public static SendResult Classify(ApiResponse r) => r.ErrorCode switch
    {
        429 => new SendResult.RetryAfter(TimeSpan.FromSeconds(r.RetryAfter ?? 30)),
        400 or 401 or 403 or 404 => new SendResult.Permanent($"{r.ErrorCode}: {r.Description}"),
        _ => new SendResult.Transient($"{r.ErrorCode ?? (int)r.Status}: {r.Description}"),
    };

    public async Task<int?> GetMemberCountAsync(Channel channel, CancellationToken ct)
    {
        var r = await CallAsync("getChatMemberCount", new { chat_id = channel.ExternalChatId }, ct);
        return r.Ok ? r.Result?.GetValue<int>() : null;
    }

    public async Task<ApiResponse> CallAsync(string method, object payload, CancellationToken ct)
    {
        var token = options.Value.BotToken;
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Telegram:BotToken não configurado.");

        using var resp = await http.PostAsJsonAsync($"{options.Value.BaseUrl.TrimEnd('/')}/bot{token}/{method}", payload, ct);
        JsonNode? body = null;
        try { body = await resp.Content.ReadFromJsonAsync<JsonNode>(ct); }
        catch (JsonException) { /* corpo não-JSON (proxy, 502): trata como erro transitório */ }

        return new ApiResponse(
            Ok: body?["ok"]?.GetValue<bool>() ?? false,
            Result: body?["result"],
            ErrorCode: body?["error_code"]?.GetValue<int>() ?? (resp.IsSuccessStatusCode ? null : (int)resp.StatusCode),
            Description: body?["description"]?.GetValue<string>(),
            RetryAfter: body?["parameters"]?["retry_after"]?.GetValue<int>(),
            Status: resp.StatusCode);
    }
}
