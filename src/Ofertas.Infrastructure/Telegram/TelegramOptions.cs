namespace Ofertas.Infrastructure.Telegram;

public sealed class TelegramOptions
{
    public const string Section = "Telegram";
    public bool Enabled { get; set; }
    /// <summary>Segredo. Nunca em appsettings versionado: use variável de ambiente Telegram__BotToken.</summary>
    public string BotToken { get; set; } = "";
    public string BaseUrl { get; set; } = "https://api.telegram.org";
    /// <summary>Chat privado do admin com o bot (para os botões de aprovação).</summary>
    public long? AdminChatId { get; set; }
    /// <summary>Só este user_id pode aprovar pelos botões. Sem isso, qualquer um que achar o bot aprovaria.</summary>
    public long? AdminUserId { get; set; }
    public bool ApprovalPollingEnabled { get; set; } = true;
}
