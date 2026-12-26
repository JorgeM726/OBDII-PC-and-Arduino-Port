using Microsoft.Data.Sqlite;
using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Presentation.Trips;

/// <summary>
/// Si el usuario lo encendió, guarda por dónde va cada viaje de la camioneta y compara su velocidad con la del GPS. El GPS solo se usa mientras se lee
/// la camioneta. Las posiciones nunca van al registro.
/// </summary>
public sealed class RouteRecorder
{
    /// <summary>Con más margen que esto, el punto cae en otra calle.</summary>
    private const double MaxAccuracy = 35;

    private const double MinMeters = 8;

    private readonly AppSettings _settings;
    private readonly RouteStore _store;
    private readonly TripRecorder _trips;
    private readonly DrivingComputer _driving;
    private readonly ILocationSource _source;
    private readonly TrafficLog _log;
    private readonly TimeProvider _clock;
    private readonly List<RoutePoint> _pending = [];
    private readonly SpeedCheck _check;
    private RoutePoint? _last;
    private bool _reading;
    private bool _failed;

    public RouteRecorder(AppSettings settings, RouteStore store, TripRecorder trips, DrivingComputer driving, ILocationSource source, TrafficLog log, TimeProvider clock)
    {
        (_settings, _store, _trips, _driving, _source, _log, _clock) = (settings, store, trips, driving, source, log, clock);
        _check = new SpeedCheck(settings.SpeedCheck);
        source.Moved += OnMoved;
        trips.Changed += Save;
    }

    public bool IsOn => _settings.SavesRoute;

    /// <summary>El permiso puede perderse después: "solo esta vez", o quitado en Ajustes.</summary>
    public bool IsAllowed => _source.IsAllowed;

    /// <summary>GPS ÷ velocidad de la camioneta. null si todavía faltan comparaciones.</summary>
    public double? SpeedRatio => _check.Ratio;

    /// <summary>Se está leyendo la camioneta de verdad, o se dejó de leer.</summary>
    public void SetReading(bool reading)
    {
        _reading = reading;
        Update();
    }

    /// <returns>false si el usuario no dio el permiso.</returns>
    public async Task<bool> TurnOnAsync()
    {
        if (!_source.IsAllowed && !await _source.RequestAsync())
        {
            return false;
        }
        _settings.SavesRoute = true;
        Update();
        return true;
    }

    public void TurnOff()
    {
        _settings.SavesRoute = false;
        _pending.Clear();
        Update();
    }

    private void Update() => _source.SetRunning(_reading && IsOn);

    private void OnMoved(GeoFix fix)
    {
        if (!_reading || !IsOn || fix.Accuracy > MaxAccuracy)
        {
            return;
        }
        // Sin una lectura reciente no se sabe de qué viaje es: el de ayer sigue abierto hasta la primera de hoy.
        if (_driving.LastSpeed is not { } vehicle || _driving.Seconds - vehicle.Time > 5)
        {
            return;
        }
        if (fix.Speed is { } gps && _driving.Seconds - vehicle.Time < 1.5 && _check.Add(vehicle.Time, vehicle.Speed, gps))
        {
            _settings.SpeedCheck = _check.Totals;
        }
        if (_trips.Start is not { } start)
        {
            return;  // todavía no hay viaje
        }
        var point = new RoutePoint((int)(_clock.GetUtcNow() - start).TotalSeconds, fix.Latitude, fix.Longitude, fix.Speed);
        if (_last is { } last && (point.Second <= last.Second || TripRoute.Meters(last, point) < MinMeters))
        {
            return;  // detenido: el GPS baila unos metros
        }
        _last = point;
        _pending.Add(point);
    }

    private void Save()
    {
        if (_trips.Start is not { } start)
        {
            _pending.Clear();  // empezó otro viaje
            _last = null;
            return;
        }
        if (_trips.Current is not { } trip || _pending.Count == 0)
        {
            return;
        }
        try
        {
            _store.Save(trip, start, _pending);
            _pending.Clear();
            _failed = false;
        }
        catch (SqliteException ex)
        {
            if (!_failed)
            {
                _log.Append("INFO", $"No se pudo guardar la ruta: {ex.Message}");
            }
            _failed = true;
            if (_pending.Count > 3600)
            {
                _pending.Clear();
            }
        }
    }
}
