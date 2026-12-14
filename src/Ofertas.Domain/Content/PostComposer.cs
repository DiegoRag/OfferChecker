using System.Text;

namespace Ofertas.Domain.Content;

public sealed record PostFacts(
    string ProductTitle,
    long CurrentPriceCents,
    long ReferencePriceCents,
    decimal RealDiscountPct,
    int ReferenceWindowDays,
    bool LowestIn90Days,
    string LinkUrl);

/// <summary>
/// Monta o texto final. Números, link e aviso vêm SEMPRE daqui, nunca do LLM:
/// assim o modelo não tem como inventar preço, e o aviso de afiliado não pode ser removido na edição.
/// </summary>
public static class PostComposer
{
    public const string AffiliateDisclaimer =
        "Link de afiliado: posso receber comissão se você comprar por ele, sem custo extra para você.";

    public static string Compose(string hook, PostFacts f)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(hook)) sb.Append(hook.Trim()).Append("\n\n");
        sb.Append(f.ProductTitle.Trim()).Append('\n');
        sb.Append($"💰 {Brl.FromCents(f.CurrentPriceCents)} ")
          .Append($"({Brl.Pct(f.RealDiscountPct)} abaixo do preço mediano de {Brl.FromCents(f.ReferencePriceCents)} ")
          .Append($"nos últimos {f.ReferenceWindowDays} dias)\n");
        if (f.LowestIn90Days) sb.Append("📉 Menor preço que registramos em 90 dias\n");
        sb.Append($"👉 {f.LinkUrl}\n\n");
        sb.Append(AffiliateDisclaimer);
        return sb.ToString();
    }
}
