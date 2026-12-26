using Microsoft.Data.Sqlite;
using ObdReader.Core.Calc;

namespace ObdReader.Mobile.Presentation.Trips;

/// <summary>
/// Va guardando el viaje de la camioneta mientras se maneja. Si la base falla (sin espacio, archivo dañado), se anota en el registro y la lectura
/// sigue: guardar viajes nunca debe estorbar.
/// </summary>
public sealed class TripRecorder(AppSettings settings, TripStore store, TrafficLog log)
{
    /// <summary>Menos que esto es mover la camioneta en el garaje.</summary>
    public const double MinKilometers = 0.1;

    private readonly List<TripSample> _pending = [];
    private readonly List<TripEvent> _events = [];
    private DateTimeOffset? _start;
    private int _lastSecond = -1;
    private bool _failed;

    /// <summary>Se guardó algo nuevo del viaje en curso, o se terminó.</summary>
    public event Action? Changed;

    /// <summary>El viaje en curso, si ya está en la base.</summary>
    public long? Current => settings.TripId;

    /// <summary>Cuándo empezó el viaje en curso. null si no hay.</summary>
    public DateTimeOffset? Start => _start ?? settings.TripStart;

    /// <summary>Un frenazo o un acelerón que empezó en ese momento.</summary>
    public void AddEvent(DateTimeOffset when, HarshEvent harsh)
    {
        if (Start is { } start && when >= start)
        {
            _events.Add(new TripEvent((int)(when - start).TotalSeconds, harsh.Peak, harsh.SpeedBefore, harsh.SpeedAfter));
        }
    }

    /// <param name="extras">Lo que se haya leído de <see cref="DrivingComputer.Extras"/> desde la muestra anterior.</param>
    /// <returns>false si no agregó nada: ya había una en ese segundo.</returns>
    public bool Add(DateTimeOffset now, double speed, double rpm, double load, double litersPerHour, double? coolant, IReadOnlyDictionary<int, double> extras)
    {
        _start ??= settings.TripStart ??= now;
        int second = (int)(now - _start.Value).TotalSeconds;
        if (second <= _lastSecond)
        {
            return false;
        }
        double? Extra(int pid) => extras.TryGetValue(pid, out double value) ? value : null;
        _pending.Add(new TripSample(second, speed, rpm, load, litersPerHour, coolant, Extra(0x42), Extra(0x23), Extra(0x10), Extra(0x0F)));
        _lastSecond = second;
        return true;
    }

    /// <summary>Lo que sumaron los viajes guardados desde ese momento: km, y litros sin calibrar.</summary>
    public (double Kilometers, double Liters) MeasuredSince(DateTimeOffset when)
    {
        try
        {
            return store.MeasuredSince(when);
        }
        catch (SqliteException ex)
        {
            log.Append("INFO", $"No se pudieron sumar los viajes: {ex.Message}");
            return default;
        }
    }

    public void Save(TripTotals totals, double? maxCoolant, DateTimeOffset? lastReading, bool knowsEvents = true)
    {
        if (lastReading is not { } end || totals.Kilometers < MinKilometers)
        {
            return;  // las muestras esperan: puede ser el principio de un viaje
        }
        // Un viaje de antes de que se guardaran solo trae sus totales.
        var start = _start ??= settings.TripStart ??= end - TimeSpan.FromSeconds(totals.Seconds);
        // El precio es el de cuando se manejó: al cerrar el viaje, días después, ya puede ser otro.
        double? price = settings.TripId is null || _pending.Count > 0 ? settings.GetPrice(settings.FuelKind) : null;
        try
        {
            settings.TripId = store.Save(new SavedTrip(settings.TripId ?? 0, start, end, totals, maxCoolant, price) { KnowsEvents = knowsEvents }, _pending, _events);
            _failed = false;
        }
        catch (SqliteException ex)
        {
            if (!_failed)
            {
                log.Append("INFO", $"No se pudo guardar el viaje: {ex.Message}");
            }
            _failed = true;
            if (_pending.Count < 3600)
            {
                return;  // se vuelve a intentar con las siguientes; más de una hora ya no se acumula
            }
        }
        _pending.Clear();
        _events.Clear();
        Changed?.Invoke();
    }

    /// <summary>El que sigue es otro viaje.</summary>
    public void Close()
    {
        _pending.Clear();
        _events.Clear();
        _start = null;
        _lastSecond = -1;
        settings.TripStart = null;
        settings.TripId = null;
        Changed?.Invoke();
    }
}
