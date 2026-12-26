using System.Text.Json;

namespace ObdReader.Mobile.Presentation.Driving;

public enum FuelKind
{
    Diesel,
    Regular,
    Super,
}

/// <summary>Precios por galón en quetzales, autoservicio en la capital.</summary>
public sealed record FuelPriceList(DateOnly Date, IReadOnlyDictionary<FuelKind, double> Prices);

public interface IFuelPriceSource
{
    /// <summary>null si no hay internet o la respuesta no se entiende: el precio es una ayuda, no un error que mostrar.</summary>
    Task<FuelPriceList?> GetAsync(CancellationToken ct = default);
}

/// <summary>
/// Precios que publica el Ministerio de Energía y Minas de Guatemala, en el JSON de Living in Guatemala (docs/ROADMAP.md C3). La petición
/// no lleva ningún dato del usuario ni del vehículo.
/// </summary>
public sealed class LivingInGuatemalaPrices(HttpClient http) : IFuelPriceSource
{
    public const string Url = "https://livinginguatemala.com/data/gas-prices/latest.json";

    // Fuera de esto no es un precio por galón: cambió la unidad o el formato.
    private const double Lowest = 5, Highest = 200;

    public async Task<FuelPriceList?> GetAsync(CancellationToken ct = default)
    {
        try
        {
            return Parse(await http.GetStringAsync(Url, ct).ConfigureAwait(false));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;  // en Android, según cómo se corte la red, llegan excepciones de Java que HttpClient no convierte
        }
    }

    public static FuelPriceList? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.GetProperty("currency").GetString() != "GTQ" || root.GetProperty("unit").GetString() != "gallon")
            {
                return null;
            }
            var city = root.GetProperty("guatemalaCity");
            var prices = new Dictionary<FuelKind, double>
            {
                [FuelKind.Diesel] = city.GetProperty("diesel").GetDouble(),
                [FuelKind.Regular] = city.GetProperty("regular").GetDouble(),
                [FuelKind.Super] = city.GetProperty("premium").GetDouble(),
            };
            var date = DateOnly.ParseExact(root.GetProperty("monitoredDate").GetString() ?? string.Empty, "yyyy-MM-dd");
            return prices.Values.All(p => p is > Lowest and < Highest) ? new FuelPriceList(date, prices) : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
