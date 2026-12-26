namespace ObdReader.Core.Calc;

/// <summary>Lo que hay que saber de una caja manual para estimar la marcha (spec §10.4).</summary>
/// <param name="Ratios">Relación de cada marcha, de la 1ª en adelante. La directa es 1.</param>
/// <param name="MinDirect">Lo mínimo creíble de RPM por km/h en la marcha directa.</param>
/// <param name="MaxDirect">Lo máximo creíble. Entre los dos no debe caber un cambio de marcha.</param>
public sealed record GearboxSpec(IReadOnlyList<double> Ratios, double MinDirect, double MaxDirect);

/// <summary>
/// Marcha puesta y giro de la salida de la caja, a partir de las RPM y la velocidad. Aprende sola el único dato que cambia de un
/// vehículo a otro con la misma caja: las RPM por km/h en la marcha directa (diferencial, llanta y velocímetro).
/// </summary>
public sealed class Gearbox(GearboxSpec spec, double? direct = null)
{
    private const double MinSpeed = 15;
    private const double MinRpm = 900;  // en neutral o con el embrague pisado, el ralentí imitaría una marcha
    private const double Tolerance = 0.10;
    private const double MaxGapSeconds = 5;

    private const double LearnMinSpeed = 40;  // más despacio, el km/h entero que da el auto es demasiado grueso
    private const double LearnTolerance = 0.03;
    private const double LearnSeconds = 4;
    private const int LearnSamples = 5;
    private const double LearnWeight = 0.2;

    private double _lastTime = double.NegativeInfinity;
    private double _speed;
    private int _match;
    private double _windowStart, _windowSum;
    private int _windowCount;

    /// <summary>RPM por km/h en la marcha directa. null mientras no se ha aprendido.</summary>
    public double? Direct { get; private set; } = direct;

    /// <summary>1 en adelante. 0 si no se sabe: despacio, en neutral, cambiando o sin haber aprendido.</summary>
    public int Gear { get; private set; }

    /// <summary>Giro de la salida de la caja (el árbol de transmisión), en RPM.</summary>
    public double? OutputRpm => Direct * _speed;

    /// <param name="time">Segundos, de cualquier reloj que no retroceda.</param>
    public void Add(double time, double rpm, double speedKmh)
    {
        if (time == _lastTime)
        {
            return;  // la misma lectura dos veces
        }
        if (time - _lastTime > MaxGapSeconds || time < _lastTime)
        {
            _match = _windowCount = 0;
        }
        _lastTime = time;
        _speed = speedKmh;
        Learn(time, rpm, speedKmh);

        int match = Match(rpm, speedKmh);
        Gear = match == _match ? match : 0;  // dos lecturas seguidas: al cambiar, las RPM pasan por las de otras marchas
        _match = match;
    }

    private int Match(double rpm, double speed)
    {
        if (Direct is not { } direct || speed < MinSpeed || rpm < MinRpm)
        {
            return 0;
        }
        int best = 0;
        double bestError = Tolerance;
        for (int i = 0; i < spec.Ratios.Count; i++)
        {
            double error = Math.Abs(rpm / speed / (direct * spec.Ratios[i]) - 1);
            if (error <= bestError)
            {
                (best, bestError) = (i + 1, error);
            }
        }
        return best;
    }

    /// <summary>
    /// A velocidad estable, en cualquier marcha, solo una de ellas da un valor creíble para la directa. Se aprende cuando ese valor
    /// se repite varios segundos.
    /// </summary>
    private void Learn(double time, double rpm, double speed)
    {
        double candidate = 0;
        if (speed >= LearnMinSpeed && rpm >= MinRpm)
        {
            foreach (double ratio in spec.Ratios)
            {
                double value = rpm / speed / ratio;
                if (value >= spec.MinDirect && value <= spec.MaxDirect)
                {
                    candidate = value;
                    break;
                }
            }
        }
        if (candidate == 0)
        {
            _windowCount = 0;
            return;
        }
        if (_windowCount == 0 || Math.Abs(candidate / (_windowSum / _windowCount) - 1) > LearnTolerance)
        {
            (_windowStart, _windowSum, _windowCount) = (time, candidate, 1);
            return;
        }
        _windowSum += candidate;
        _windowCount++;
        if (time - _windowStart >= LearnSeconds && _windowCount >= LearnSamples)
        {
            double learned = _windowSum / _windowCount;
            Direct = Direct is { } known ? known + (learned - known) * LearnWeight : learned;
            _windowCount = 0;
        }
    }
}
