namespace Ofertas.Domain.Metrics;

/// <summary>
/// Telegram e WhatsApp buscam a URL para montar a pré-visualização do link.
/// Essas requisições não são cliques de pessoas e inflariam a métrica.
/// </summary>
public static class UserAgentClassifier
{
    private static readonly string[] BotMarkers =
    [
        "telegrambot", "whatsapp", "facebookexternalhit", "twitterbot", "slackbot", "discordbot",
        "bot", "crawler", "spider", "preview", "curl/", "python-requests", "headless",
    ];

    public static bool IsProbableBot(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return true;
        var ua = userAgent.ToLowerInvariant();
        return BotMarkers.Any(ua.Contains);
    }
}

public static class PriceDrift
{
    /// <summary>Variação absoluta percentual entre o preço da detecção e o atual.</summary>
    public static decimal Pct(long original, long current) =>
        original <= 0 ? 100m : Math.Abs(current - original) * 100m / original;
}
