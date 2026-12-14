using System.Security.Cryptography;
using System.Text;

namespace Ofertas.Api.Painel;

/// <summary>Comparação da chave de admin em tempo constante. Usada pela API (header) e pelo login do painel.</summary>
public static class AdminKey
{
    public static bool Matches(string expected, string? provided) =>
        !string.IsNullOrEmpty(expected) &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided ?? ""), Encoding.UTF8.GetBytes(expected));
}
