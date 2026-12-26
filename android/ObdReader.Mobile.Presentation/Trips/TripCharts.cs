using ObdReader.Core.Calc;

namespace ObdReader.Mobile.Presentation.Trips;

/// <param name="X">De 0 (inicio) a 1 (fin).</param>
/// <param name="StartsLine">Hubo un hueco antes: no se une con el anterior.</param>
public sealed record ChartPoint(double X, double Value, bool StartsLine);

public sealed record ChartMark(double X, double Value, bool IsBraking);

/// <summary>Lo que se dibuja en una gráfica del viaje.</summary>
/// <param name="Points">Una línea. Vacío si son barras.</param>
/// <param name="Bars">Una barra por tramo.</param>
/// <param name="Top">El valor de arriba. Abajo es <paramref name="Bottom"/>.</param>
public sealed record TripChart(string Title, string Unit, IReadOnlyList<ChartPoint> Points, IReadOnlyList<double> Bars, double Bottom, double Top, string From, string To)
{
    /// <summary>Frenazos y acelerones, sobre la línea.</summary>
    public IReadOnlyList<ChartMark> Marks { get; init; } = [];

    public bool HasBars => Bars.Count > 0;
}

/// <summary>De las muestras de un viaje a sus gráficas.</summary>
public static class TripCharts
{
    /// <summary>Más segundos sin muestras que esto se ven como un hueco.</summary>
    private const int MaxGap = 15;

    private const int MaxPoints = 240;
    private const int MaxBars = 24;

    private static readonly double[] Steps = [0.1, 0.2, 0.5, 1, 2, 5, 10, 20, 50];

    /// <summary>Una línea a lo largo del viaje. Con muchas muestras, cada punto es el promedio de su tramo.</summary>
    public static IReadOnlyList<ChartPoint> Line(IReadOnlyList<TripSample> samples, Func<TripSample, double?> value)
    {
        if (samples.Count == 0)
        {
            return [];
        }
        double length = Math.Max(1, samples[^1].Second), width = Math.Max(1, length / MaxPoints);
        var points = new List<ChartPoint>();
        TripSample? previous = null;
        foreach (var bin in samples.Where(s => value(s) is not null).GroupBy(s => (int)(s.Second / width)))
        {
            var inside = bin.ToList();
            points.Add(new ChartPoint(
                inside.Average(s => s.Second) / length, inside.Average(s => value(s)!.Value), previous is null || inside[0].Second - previous.Second > MaxGap + width));
            previous = inside[^1];
        }
        return points;
    }

    /// <summary>km/gal de cada tramo recorrido: 100 m en un viaje corto, varios km en uno largo.</summary>
    /// <returns>Los tramos y cuántos km mide cada uno.</returns>
    public static (IReadOnlyList<double> Bars, double StepKilometers) Economy(IReadOnlyList<TripSample> samples, double calibration)
    {
        var parts = new List<(double Km, double Liters)>();
        double total = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            var (a, b) = (samples[i - 1], samples[i]);
            double hours = (b.Second - a.Second) / 3600.0;
            if (b.Second - a.Second <= Trip.MaxGapSeconds && a.Rpm > 0)
            {
                parts.Add(((a.Speed + b.Speed) / 2 * hours, (a.LitersPerHour + b.LitersPerHour) / 2 * hours * calibration));
                total += parts[^1].Km;
            }
        }
        double step = Steps.FirstOrDefault(s => total / s <= MaxBars, Steps[^1]);
        var bars = new List<double>();
        double km = 0, liters = 0;
        void Close()
        {
            // Sin gastar nada, en bajada: el tope, como en la tarjeta en vivo (spec §10.2).
            bars.Add(liters > 0 ? Math.Min(km / (liters / DieselFuel.LitersPerGallon), DieselFuel.MaxKmPerGallon) : DieselFuel.MaxKmPerGallon);
            (km, liters) = (0, 0);
        }
        foreach (var part in parts)
        {
            (km, liters) = (km + part.Km, liters + part.Liters);
            if (km >= step - 1e-6)  // diez veces 0.01 no llega exactamente a 0.1
            {
                Close();
            }
        }
        if (km >= step / 3)
        {
            Close();  // el último tramo, si no es casi nada
        }
        return (bars, step);
    }

    /// <summary>El valor redondo de arriba, para que la escala se lea: 55 → 60, 2990 → 3000.</summary>
    public static double RoundUp(double value)
    {
        if (value <= 0)
        {
            return 1;
        }
        double unit = Math.Pow(10, Math.Floor(Math.Log10(value)));
        foreach (double step in new[] { 1, 1.5, 2, 3, 4, 5, 6, 8 })
        {
            if (value <= step * unit * 1.0000001)
            {
                return step * unit;
            }
        }
        return 10 * unit;
    }
}
