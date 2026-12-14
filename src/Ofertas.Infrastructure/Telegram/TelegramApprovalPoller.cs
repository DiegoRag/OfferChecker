using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertas.Application.Posts;

namespace Ofertas.Infrastructure.Telegram;

/// <summary>
/// Long polling de callback_query (cliques nos botões). Chama o MESMO ApprovalService da API REST.
/// Polling em vez de webhook: não exige URL pública só para isso.
/// </summary>
public sealed class TelegramApprovalPoller(
    TelegramBotClient bot,
    IServiceScopeFactory scopes,
    IOptions<TelegramOptions> options,
    ILogger<TelegramApprovalPoller> log) : BackgroundService
{
    private long _offset;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var o = options.Value;
        if (!o.Enabled || !o.ApprovalPollingEnabled || o.AdminUserId is null)
        {
            log.LogInformation("Aprovação pelo Telegram desligada (Enabled/ApprovalPollingEnabled/AdminUserId).");
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var r = await bot.CallAsync("getUpdates", new { offset = _offset, timeout = 30, allowed_updates = new[] { "callback_query" } }, ct);
                if (!r.Ok) { log.LogWarning("getUpdates falhou: {Error}", r.Description); await Task.Delay(TimeSpan.FromSeconds(10), ct); continue; }
                foreach (var update in r.Result?.AsArray() ?? [])
                {
                    _offset = update!["update_id"]!.GetValue<long>() + 1;
                    if (update["callback_query"] is { } cq) await HandleAsync(cq, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogError(ex, "Erro no polling do Telegram");
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
            }
        }
    }

    public async Task HandleAsync(JsonNode cq, CancellationToken ct)
    {
        var callbackId = cq["id"]!.GetValue<string>();
        var fromId = cq["from"]?["id"]?.GetValue<long>();
        var data = cq["data"]?.GetValue<string>() ?? "";

        if (fromId != options.Value.AdminUserId)
        {
            await Answer(callbackId, "Não autorizado.", ct);
            log.LogWarning("Tentativa de aprovação por usuário {UserId} não autorizado", fromId);
            return;
        }

        var approve = data.StartsWith(TelegramApprovalNotifier.ApprovePrefix);
        var reject = data.StartsWith(TelegramApprovalNotifier.RejectPrefix);
        if (!(approve || reject) || !long.TryParse(data[(data.IndexOf(':') + 1)..], out var postId))
        {
            await Answer(callbackId, "Ação desconhecida.", ct);
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ApprovalService>();
        var approver = $"telegram:{fromId}";
        var result = approve
            ? await service.ApproveAsync(postId, approver, ct)
            : await service.RejectAsync(postId, approver, "rejeitado pelo Telegram", ct);

        await Answer(callbackId, result.Message, ct);

        // Remove os botões quando a ação foi concluída, para não clicar duas vezes.
        if (result.Succeeded && cq["message"] is { } msg)
            await bot.CallAsync("editMessageReplyMarkup", new
            {
                chat_id = msg["chat"]!["id"]!.GetValue<long>(),
                message_id = msg["message_id"]!.GetValue<long>(),
                reply_markup = new { inline_keyboard = Array.Empty<object>() },
            }, ct);
    }

    private Task Answer(string callbackId, string text, CancellationToken ct) =>
        bot.CallAsync("answerCallbackQuery", new { callback_query_id = callbackId, text = text.Length > 190 ? text[..190] : text, show_alert = true }, ct);
}
