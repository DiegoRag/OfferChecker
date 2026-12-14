using System.Text.RegularExpressions;

namespace Ofertas.Domain.Content;

/// <summary>
/// Valida o "gancho" gerado pelo LLM (ou editado por humano) antes de ir para aprovação.
/// O objetivo é barrar afirmações que o sistema não consegue sustentar.
/// </summary>
public static partial class HookValidator
{
    public const int MaxLength = 280;

    // Promessas que nenhum dado do sistema comprova.
    private static readonly string[] UnverifiableClaims =
    [
        "frete grátis", "frete gratis", "últimas unidades", "ultimas unidades", "só hoje", "so hoje",
        "estoque limitado", "menor preço do brasil", "menor preço da internet", "garantido",
    ];

    [GeneratedRegex(@"\d+(?:[.,]\d+)?")]
    private static partial Regex NumberRegex();

    [GeneratedRegex(@"https?://|www\.", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    public static IReadOnlyList<string> Validate(string hook, string productTitle)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(hook)) { errors.Add("Gancho vazio."); return errors; }
        if (hook.Length > MaxLength) errors.Add($"Gancho com mais de {MaxLength} caracteres.");
        if (hook.Contains("R$", StringComparison.OrdinalIgnoreCase)) errors.Add("Gancho não pode citar preço (R$).");
        if (hook.Contains('%')) errors.Add("Gancho não pode citar percentual.");
        if (UrlRegex().IsMatch(hook)) errors.Add("Gancho não pode conter link.");

        // Números só são aceitos se vierem do título (ex.: "iPhone 15", "SSD 1TB").
        var titleNumbers = NumberRegex().Matches(productTitle).Select(m => m.Value).ToHashSet();
        foreach (Match m in NumberRegex().Matches(hook))
            if (!titleNumbers.Contains(m.Value))
                errors.Add($"Número '{m.Value}' não consta no título do produto.");

        var lower = hook.ToLowerInvariant();
        foreach (var claim in UnverifiableClaims)
            if (lower.Contains(claim)) errors.Add($"Afirmação não verificável: '{claim}'.");

        return errors;
    }
}
