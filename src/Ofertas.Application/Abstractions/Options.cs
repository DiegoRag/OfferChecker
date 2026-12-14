namespace Ofertas.Application.Abstractions;

public sealed class AppOptions
{
    public const string Section = "App";
    /// <summary>Base pública do redirecionador, ex.: https://ofertas.exemplo.com. Links postados dependem dela para sempre.</summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:8080";
    /// <summary>Fuso que define "o dia" do histórico. Mediana diária em UTC cortaria o dia brasileiro às 21h.</summary>
    public string TimeZone { get; set; } = "America/Sao_Paulo";
    public string VisitorHashSalt { get; set; } = "";
    public string AdminApiKey { get; set; } = "";

    public TimeZoneInfo TimeZoneInfo => TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
    public DateOnly LocalDate(DateTimeOffset now) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo).DateTime);

    /// <summary>Instante (UTC) em que começa o dia local.</summary>
    public DateTimeOffset StartOfLocalDay(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, TimeZoneInfo.GetUtcOffset(local)).ToUniversalTime();
    }
}

public sealed class ApprovalOptions
{
    public const string Section = "Approval";
    /// <summary>Se o preço mudou mais que isso desde a detecção, não aprova (o post mentiria).</summary>
    public decimal MaxPriceDriftPct { get; set; } = 5m;
    /// <summary>Post aprovado e não publicado depois disso expira.</summary>
    public int MaxApprovedAgeHours { get; set; } = 6;
}

public sealed class PublishingOptions
{
    public const string Section = "Publishing";
    /// <summary>Telegram: ~20 msgs/min por grupo. Usamos 1 msg a cada 3 s por chat como teto.</summary>
    public double PerChatMessagesPerMinute { get; set; } = 20;
    /// <summary>Telegram: ~30 msgs/s no total por bot. Margem de segurança.</summary>
    public double GlobalMessagesPerSecond { get; set; } = 25;
    public int MaxAttempts { get; set; } = 5;
    public int EditorialDelayMinutes { get; set; } = 10;
}

public sealed class LlmOptions
{
    public const string Section = "Llm";
    public bool Enabled { get; set; }
    public string Model { get; set; } = "claude-opus-5-5";
    public string PromptVersion { get; set; } = "hook-v1";
}
