using System.Globalization;

namespace ObdReader.Mobile.Presentation.Services;

/// <summary>Lo que se escribe con el teclado numérico, que pone punto o coma según el idioma del teléfono.</summary>
public static class TypedNumber
{
    /// <param name="odometer">Un kilometraje: "120,350" son ciento veinte mil. Si no, la coma es decimal: "12,345" galones son doce y fracción.</param>
    /// <returns>null si no se entiende.</returns>
    public static double? Parse(string? text, bool odometer = false)
    {
        string typed = (text ?? string.Empty).Replace(" ", string.Empty);
        if (odometer)
        {
            string[] parts = typed.Split(',', '.');
            // Grupos de tres después del primero: son separadores de miles.
            if (parts.Length > 1 && parts[0].Length is > 0 and <= 3 && parts.Skip(1).All(p => p.Length == 3))
            {
                typed = string.Concat(parts);
            }
        }
        if (typed.Contains(',') && typed.Contains('.'))
        {
            // "1,200.50" o "1.200,50": el último es el decimal.
            int last = typed.LastIndexOfAny([',', '.']);
            typed = typed[..last].Replace(",", string.Empty).Replace(".", string.Empty) + "." + typed[(last + 1)..];
        }
        return double.TryParse(typed.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number) ? number : null;
    }
}
