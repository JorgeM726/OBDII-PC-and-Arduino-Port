namespace ObdReader.Core.Calc;

/// <summary>Lo comparado hasta ahora, para guardarlo y seguirlo después.</summary>
public sealed record SpeedCheckTotals(double Vehicle = 0, double Gps = 0, int Count = 0);

/// <summary>Cuánto se aparta la velocidad que reporta el vehículo de la del GPS (spec §10.7).</summary>
public sealed class SpeedCheck(SpeedCheckTotals? start = null)
{
    /// <summary>Con menos comparaciones que estas no se dice nada.</summary>
    public const int MinCount = 60;

    private const double MinSpeed = 40;
    private const double SteadySeconds = 3;
    private const double SteadyKmh = 2;
    private const double MaxGap = 2;
    private const double Tolerance = 1e-9;

    private readonly List<(double Time, double Speed)> _recent = [];

    public SpeedCheckTotals Totals { get; private set; } = start ?? new();

    /// <summary>GPS ÷ vehículo: 0.96 = el vehículo dice 4 % de más. null si todavía faltan comparaciones.</summary>
    public double? Ratio => Totals.Count >= MinCount ? Totals.Gps / Totals.Vehicle : null;

    /// <param name="time">Segundos, de cualquier reloj que no retroceda.</param>
    /// <returns>true si la lectura sirvió para comparar.</returns>
    public bool Add(double time, double vehicleKmh, double gpsKmh)
    {
        if (_recent.Count > 0 && time - _recent[^1].Time > MaxGap)
        {
            _recent.Clear();
        }
        _recent.Add((time, vehicleKmh));
        while (_recent.Count > 1 && time - _recent[1].Time >= SteadySeconds - Tolerance)
        {
            _recent.RemoveAt(0);
        }
        // El GPS llega con retraso: solo se compara cuando la velocidad lleva un rato igual.
        bool steady = time - _recent[0].Time >= SteadySeconds - Tolerance && _recent.Max(r => r.Speed) - _recent.Min(r => r.Speed) <= SteadyKmh;
        if (!steady || vehicleKmh < MinSpeed || gpsKmh / vehicleKmh is < 0.8 or > 1.2)
        {
            return false;
        }
        Totals = new(Totals.Vehicle + vehicleKmh, Totals.Gps + gpsKmh, Totals.Count + 1);
        return true;
    }
}
