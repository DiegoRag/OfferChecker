using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Ofertas.Domain.Links;

public static partial class SubIds
{
    // Conservador: só alfanumérico, até 32 chars. Limite exato da Shopee: [VERIFICAR] na doc da conta.
    public const int MaxLength = 32;

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NonAlnum();

    public static string Sanitize(string raw)
    {
        var s = NonAlnum().Replace(raw, "");
        if (s.Length == 0) throw new ArgumentException("Sub-ID vazio após sanitização.", nameof(raw));
        return s.Length > MaxLength ? s[..MaxLength] : s;
    }

    /// <summary>[canal, post]: canal mede conversão por grupo; post mede por publicação.</summary>
    public static string[] For(string channelSubIdCode, long postId) =>
        [Sanitize(channelSubIdCode), $"p{postId}"];
}

public static class ShortCode
{
    private const string Alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // sem 0/O/1/l/I

    public static string New(int length = 8) =>
        string.Create(length, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        });
}
