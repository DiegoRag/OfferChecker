using System.Globalization;

namespace Ofertas.Domain.Content;

/// <summary>Formata centavos como "R$ 1.234,56" sem depender de cultura instalada no SO.</summary>
public static class Brl
{
    private static readonly NumberFormatInfo Format = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NumberGroupSizes = [3],
    };

    public static string FromCents(long cents) =>
        "R$ " + (cents / 100m).ToString("#,##0.00", Format);

    public static string Pct(decimal pct) =>
        Math.Round(pct, 0, MidpointRounding.ToZero).ToString("0", CultureInfo.InvariantCulture) + "%";
}
