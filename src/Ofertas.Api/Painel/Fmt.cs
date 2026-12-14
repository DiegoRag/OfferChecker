using System.Globalization;
using Ofertas.Domain.Content;
using Ofertas.Domain.Deals;
using Ofertas.Domain.Publishing;

namespace Ofertas.Api.Painel;

/// <summary>Formatação de exibição do painel (pt-BR, fuso da aplicação).</summary>
public static class Fmt
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Money(long? cents) => cents is { } c ? Brl.FromCents(c) : "—";

    public static string Pct(decimal? pct) => pct is { } p ? p.ToString("0.#", PtBr) + "%" : "—";

    public static string Date(DateTimeOffset? at, TimeZoneInfo tz) =>
        at is { } a ? TimeZoneInfo.ConvertTime(a, tz).ToString("dd/MM HH:mm", PtBr) : "—";

    public static string Status(PostStatus s) => s switch
    {
        PostStatus.Draft => "Rascunho",
        PostStatus.PendingApproval => "Aguardando aprovação",
        PostStatus.Approved => "Aprovado",
        PostStatus.Rejected => "Rejeitado",
        PostStatus.Published => "Publicado",
        PostStatus.Failed => "Falhou",
        PostStatus.Expired => "Expirado",
        _ => s.ToString(),
    };

    public static string Status(DealCandidateStatus s) => s switch
    {
        DealCandidateStatus.Accepted => "Aceita",
        DealCandidateStatus.Rejected => "Rejeitada",
        DealCandidateStatus.Drafted => "Virou post",
        DealCandidateStatus.Expired => "Expirada",
        _ => s.ToString(),
    };

    public static string Reason(RejectionReason? r) => r switch
    {
        null => "",
        RejectionReason.OutOfStock => "Sem estoque",
        RejectionReason.InsufficientHistory => "Histórico insuficiente",
        RejectionReason.Inflated => "Preço inflado antes do desconto",
        RejectionReason.BelowThreshold => "Desconto real abaixo do mínimo",
        _ => r.ToString()!,
    };

    public static string Platform(string platform) => platform switch
    {
        Platforms.Telegram => "Telegram",
        Platforms.WhatsAppManual => "WhatsApp (manual)",
        _ => platform,
    };

    /// <summary>Classe CSS do selo de status (s-pendingapproval, s-published...).</summary>
    public static string Css(Enum status) => "s-" + status.ToString().ToLowerInvariant();
}
