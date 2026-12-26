namespace ObdReader.Core.Calc;

public enum ShiftAdvice
{
    None,
    Up,
    Down,
}

/// <summary>
/// Cuándo conviene subir o bajar una marcha en un diésel de caja manual (spec §10.8): subir si en la siguiente el motor va descansado; bajar si va
/// ahogado. Es para gastar menos: no sabe si viene una cuesta o un rebase.
/// </summary>
public sealed class ShiftAdvisor(GearboxSpec spec)
{
    private const double UpMinRpm = 1250;   // a las que quedaría en la marcha siguiente
    private const double UpMaxLoad = 70;    // la que tendría ahí
    private const double UpMinLoad = 10;    // con menos va frenando con el motor: subir le quitaría ese freno
    private const double DownMaxRpm = 1350;
    private const double DownMinLoad = 80;  // más que UpMaxLoad: al hacerle caso a una flecha no debe salir la contraria
    private const double WarmCelsius = 60;
    private const double ColdRpm = 250;
    private const double HoldSeconds = 2;
    private const double KeepSeconds = 2;
    private const double MaxGapSeconds = 5;

    private double _lastTime = double.NegativeInfinity;
    private int _gear;
    private ShiftAdvice _wanted;
    private double _wantedSince, _shownSince;

    public ShiftAdvice Advice { get; private set; }

    /// <param name="time">Segundos, de cualquier reloj que no retroceda.</param>
    /// <param name="gear">La marcha puesta, 0 si no se sabe.</param>
    /// <param name="coolant">°C del refrigerante. null si no se sabe: cuenta como caliente.</param>
    public void Add(double time, double rpm, double loadPercent, int gear, double? coolant)
    {
        if (gear != _gear || time < _lastTime || time - _lastTime > MaxGapSeconds)
        {
            // Lo que se dijo era de otra marcha, o de hace rato.
            (Advice, _wanted, _gear) = (ShiftAdvice.None, ShiftAdvice.None, gear);
        }
        _lastTime = time;
        var wanted = Judge(rpm, loadPercent, coolant);
        if (wanted != _wanted)
        {
            (_wanted, _wantedSince) = (wanted, time);
        }
        if (_wanted == Advice)
        {
            return;
        }
        if (_wanted != ShiftAdvice.None && time - _wantedSince >= HoldSeconds)
        {
            (Advice, _shownSince) = (_wanted, time);
        }
        else if (Advice != ShiftAdvice.None && time - _shownSince >= KeepSeconds)
        {
            Advice = ShiftAdvice.None;
        }
    }

    private ShiftAdvice Judge(double rpm, double load, double? coolant)
    {
        if (_gear < 1 || _gear > spec.Ratios.Count)
        {
            return ShiftAdvice.None;
        }
        if (_gear > 1 && rpm < DownMaxRpm && load >= DownMinLoad)
        {
            return ShiftAdvice.Down;
        }
        if (_gear == spec.Ratios.Count || load < UpMinLoad)
        {
            return ShiftAdvice.None;
        }
        // Con la misma potencia a menos vueltas, cada inyección lleva más: la carga sube. Y a pocas RPM el máximo también es menor.
        double after = rpm * spec.Ratios[_gear] / spec.Ratios[_gear - 1];
        double loadAfter = load * rpm * DieselFuel.FullLoadShare(rpm) / (after * DieselFuel.FullLoadShare(after));
        return after >= UpMinRpm + (coolant < WarmCelsius ? ColdRpm : 0) && loadAfter <= UpMaxLoad ? ShiftAdvice.Up : ShiftAdvice.None;
    }
}
