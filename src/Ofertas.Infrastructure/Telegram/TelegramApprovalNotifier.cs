using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;
using Ofertas.Domain.Publishing;

namespace Ofertas.Infrastructure.Telegram;

/// <summary>Manda o rascunho para o privado do admin com botões Aprovar/Rejeitar.</summary>
public sealed class TelegramApprovalNotifier(TelegramBotClient bot, IOptions<TelegramOptions> options, ILogger<TelegramApprovalNotifier> log) : IApprovalNotifier
{
    public const string ApprovePrefix = "approve:";
    public const string RejectPrefix = "reject:";

    public async Task NotifyPendingAsync(Post post, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.Enabled || o.AdminChatId is null) return;

        var r = await bot.CallAsync("sendMessage", new
        {
            chat_id = o.AdminChatId,
            text = $"📝 Post #{post.Id} para \"{post.Channel?.Name}\" aguardando aprovação:\n\n{post.BodyText}",
            link_preview_options = new { is_disabled = true }, // não gerar clique de preview no link rastreado
            reply_markup = new
            {
                inline_keyboard = new[]
                {
                    new object[]
                    {
                        new { text = "✅ Aprovar", callback_data = $"{ApprovePrefix}{post.Id}" },
                        new { text = "❌ Rejeitar", callback_data = $"{RejectPrefix}{post.Id}" },
                    },
                },
            },
        }, ct);
        if (!r.Ok) log.LogWarning("Telegram recusou notificação do post {Id}: {Error}", post.Id, r.Description);
    }
}

public sealed class NullApprovalNotifier : IApprovalNotifier
{
    public Task NotifyPendingAsync(Post post, CancellationToken ct) => Task.CompletedTask;
}
