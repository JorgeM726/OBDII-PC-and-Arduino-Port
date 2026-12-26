namespace ObdReader.Core.Calc;

/// <summary>Los totales de un viaje, para guardarlo y seguirlo después.</summary>
public sealed record TripTotals(double Kilometers = 0, double Liters = 0, double Seconds = 0, double IdleSeconds = 0, double MaxSpeed = 0, double MaxRpm = 0);

/// <summary>Acumulado de un viaje a partir de lecturas sueltas (spec §10.3).</summary>
public sealed class Trip(TripTotals? start = null)
{
    /// <summary>Más tiempo sin lecturas que esto no se cuenta: no se sabe qué pasó en medio.</summary>
    public const double MaxGapSeconds = 5;

    private (double Time, double Rpm, double Speed, double LitersPerHour)? _last;

    public double Kilometers { get; private set; } = start?.Kilometers ?? 0;

    public double Liters { get; private set; } = start?.Liters ?? 0;

    /// <summary>Tiempo con el motor encendido.</summary>
    public double Seconds { get; private set; } = start?.Seconds ?? 0;

    /// <summary>Tiempo con el motor encendido y el vehículo detenido.</summary>
    public double IdleSeconds { get; private set; } = start?.IdleSeconds ?? 0;

    public double MaxSpeed { get; private set; } = start?.MaxSpeed ?? 0;

    public double MaxRpm { get; private set; } = start?.MaxRpm ?? 0;

    public TripTotals Totals => new(Kilometers, Liters, Seconds, IdleSeconds, MaxSpeed, MaxRpm);

    public double AverageSpeed => Seconds > 0 ? Kilometers / (Seconds / 3600) : 0;

    /// <summary>Promedio del viaje: todos los km entre todo el combustible. null mientras el combustible sea casi nada.</summary>
    public double? KmPerGallon => Liters >= 0.02 ? Kilometers / (Liters / DieselFuel.LitersPerGallon) : null;

    /// <param name="time">Segundos, de cualquier reloj que no retroceda.</param>
    public void Add(double time, double rpm, double speedKmh, double litersPerHour)
    {
        MaxSpeed = Math.Max(MaxSpeed, speedKmh);
        MaxRpm = Math.Max(MaxRpm, rpm);
        if (_last is { } last && time > last.Time && time - last.Time <= MaxGapSeconds && last.Rpm > 0)
        {
            double hours = (time - last.Time) / 3600;
            Kilometers += (last.Speed + speedKmh) / 2 * hours;
            Liters += (last.LitersPerHour + litersPerHour) / 2 * hours;
            Seconds += time - last.Time;
            if (last.Speed <= 0 && speedKmh <= 0)
            {
                IdleSeconds += time - last.Time;
            }
        }
        _last = (time, rpm, speedKmh, litersPerHour);
    }
}
