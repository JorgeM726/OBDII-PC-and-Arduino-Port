namespace ObdReader.Core.Calc;

/// <summary>Un frenazo o un acelerón.</summary>
/// <param name="Time">Cuándo empezó, en segundos del mismo reloj de las lecturas.</param>
/// <param name="Peak">Lo más fuerte que llegó, en m/s². Negativo al frenar.</param>
public sealed record HarshEvent(double Time, double Peak, double SpeedBefore, double SpeedAfter)
{
    public bool IsBraking => Peak < 0;
}

/// <summary>Encuentra frenazos y acelerones con la velocidad que reporta el vehículo (spec §10.6).</summary>
public sealed class HarshDriving
{
    /// <summary>m/s². En un recorrido normal de la D-Max lo más fuerte fue 2.8 al frenar y 1.9 al acelerar.</summary>
    public const double Braking = 3.0;

    public const double Accelerating = 2.0;

    /// <summary>La velocidad viene en km/h enteros: en menos tiempo, el redondeo parecería un tirón.</summary>
    private const double Window = 1.0;

    private const double MaxGap = 2.0;
    private const double MinStep = 0.1;
    private const double Tolerance = 1e-9;

    private readonly Queue<(double Time, double Speed)> _recent = new();
    private double? _last;
    private HarshEvent? _current;

    /// <param name="time">Segundos, de cualquier reloj que no retroceda.</param>
    /// <returns>El que acaba de terminar, o null.</returns>
    public HarshEvent? Add(double time, double speedKmh)
    {
        if (_last is { } last && time - last < MinStep - Tolerance)
        {
            return null;
        }
        HarshEvent? finished = null;
        if (time - _last > MaxGap)
        {
            finished = Finish();
        }
        _last = time;
        _recent.Enqueue((time, speedKmh));
        while (_recent.Count > 1 && time - _recent.ElementAt(1).Time >= Window - Tolerance)
        {
            _recent.Dequeue();
        }
        var from = _recent.Peek();
        if (time - from.Time < Window - Tolerance)
        {
            return finished;
        }
        double rate = (speedKmh - from.Speed) / 3.6 / (time - from.Time);
        if (_current is { } current)
        {
            // Sigue mientras no baje de la mitad: un frenazo no se parte en dos por un instante más suave.
            double half = (current.IsBraking ? Braking : Accelerating) / 2;
            if (rate < 0 == current.IsBraking && Math.Abs(rate) >= half)
            {
                _current = current with { SpeedAfter = speedKmh, Peak = Math.Abs(rate) > Math.Abs(current.Peak) ? rate : current.Peak };
                return finished;
            }
            finished = current;
            _current = null;
        }
        if (rate is <= -Braking or >= Accelerating)
        {
            _current = new HarshEvent(from.Time, rate, from.Speed, speedKmh);
        }
        return finished;
    }

    /// <summary>No hay más lecturas por ahora.</summary>
    /// <returns>El que iba en curso, o null.</returns>
    public HarshEvent? Finish()
    {
        var finished = _current;
        _current = null;
        _last = null;
        _recent.Clear();
        return finished;
    }
}
