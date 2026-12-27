using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.Vehicles;

namespace ObdReader.Mobile.Presentation.Driving;

/// <summary>
/// Consumo, marcha y viaje a partir de tres datos: RPM, velocidad y carga. Las fórmulas son del núcleo (spec §10); aquí se decide cuándo
/// empieza un viaje, qué se guarda y se aplica la calibración.
/// </summary>
public sealed class DrivingComputer
{
    /// <summary>Lo que necesita en cada vuelta: carga, RPM y velocidad.</summary>
    public static readonly int[] Pids = [0x04, 0x0C, 0x0D];

    /// <summary>Se guardan en el viaje aunque nadie los mire, para el historial de la camioneta: voltaje, riel, flujo y temperatura del aire.</summary>
    public static readonly int[] Extras = [0x42, 0x23, 0x10, 0x0F];

    /// <summary>Después de tanto tiempo sin leer es otro viaje. Una parada corta sigue siendo el mismo.</summary>
    public static readonly TimeSpan NewTripAfter = TimeSpan.FromMinutes(30);

    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(15);

    private readonly AppSettings _real;
    private readonly TripRecorder _recorder;
    private readonly TimeProvider _clock;
    private readonly long _start;
    private AppSettings _settings;
    private Trip _trip = new();
    private Gearbox _gearbox = new(DMax2015.Gearbox);
    private readonly ShiftAdvisor _shift = new(DMax2015.Gearbox);
    private readonly Dictionary<int, double> _extras = [];
    private readonly FillBook _truckBook;
    private DateTimeOffset? _lastReading;
    private DateTimeOffset _lastSaved;

    private double? _coolant;
    private readonly HarshDriving _harsh = new();

    public DrivingComputer(AppSettings settings, TripRecorder recorder, TimeProvider clock)
    {
        _real = _settings = settings;
        _recorder = recorder;
        _clock = clock;
        _start = clock.GetTimestamp();
        Fills = _truckBook = new FillBook(settings, settings);
        Load();
        if (_real.TripId is null && _lastReading is { } last && _trip.Seconds > 0)
        {
            // El viaje que dejó una versión que todavía no los guardaba.
            _real.TripStart ??= last - TimeSpan.FromSeconds(_trip.Seconds);
            _recorder.Save(_trip.Totals, MaxCoolant, last, knowsEvents: false);
        }
        if (_real.Measured is null)
        {
            // Una versión que todavía no llevaba la cuenta de todo ni un historial: sale de los viajes guardados y del último tanque.
            var all = _recorder.MeasuredSince(DateTimeOffset.MinValue);
            _real.Measured = all;
            Fills = _truckBook = new FillBook(settings, settings);
            if (_real.TakeOldTank() is { } tank)
            {
                Fills.Put(new TankFill(_real.TripStart ?? clock.GetUtcNow(), tank.Odometer, null, null, IsFull: true, all.Kilometers - tank.Kilometers, all.Liters - tank.Liters));
            }
        }
    }

    /// <summary>Se está usando el simulador, u otro vehículo: nada de esto es de la camioneta.</summary>
    public bool IsApart => _settings != _real;

    /// <summary>
    /// El simulador, y un vehículo que no se reconoció como la D-Max, llevan su propio viaje y su propia calibración, que se olvidan al
    /// desconectar: no deben mezclarse con lo de la camioneta.
    /// </summary>
    public void KeepApart(bool apart)
    {
        if (apart == IsApart)
        {
            return;
        }
        _harsh.Finish();  // lo que iba en curso es del otro vehículo
        if (!IsApart)
        {
            Save();
        }
        _settings = apart ? new AppSettings(new MemoryStore()) : _real;
        Fills = apart ? new FillBook(_settings, _real) : _truckBook;
        Load();
    }

    private void Load()
    {
        _trip = new Trip(_settings.Trip);
        _gearbox = new Gearbox(DMax2015.Gearbox, _settings.GearDirect);
        _lastReading = _settings.TripLastReading;
        MaxCoolant = _settings.TripMaxCoolant;
        _extras.Clear();  // los del simulador no son de la camioneta
        Pause();
    }

    /// <summary>Los totales del viaje. Los litros ya llevan la calibración.</summary>
    public TripTotals Trip => _trip.Totals with { Liters = _trip.Liters * Calibration };

    public double AverageSpeed => _trip.AverageSpeed;

    public double? AverageKmPerGallon => _trip.KmPerGallon / Calibration;

    public double? MaxCoolant { get; private set; }

    /// <summary>L/h de este momento, con la calibración. null si no se está leyendo o el vehículo no es de los que se saben calcular.</summary>
    public double? LitersPerHour { get; private set; }

    /// <summary>null si no aplica: detenido, o sin consumo que calcular.</summary>
    public double? KmPerGallon { get; private set; }

    /// <summary>0 = no se sabe.</summary>
    public int Gear { get; private set; }

    public double? OutputRpm { get; private set; }

    /// <summary>Conviene subir o bajar una marcha.</summary>
    public ShiftAdvice Shift { get; private set; }

    /// <summary>Ya se aprendió la relación de este vehículo entre RPM y velocidad.</summary>
    public bool KnowsGearbox => _gearbox.Direct is not null;

    /// <summary>Los llenados del vehículo conectado: los de la camioneta, o los del simulador, que se olvidan.</summary>
    public FillBook Fills { get; private set; }

    /// <summary>Los de la camioneta, aunque ahora esté conectado el simulador.</summary>
    public FillBook TruckFills => _truckBook;

    /// <summary>Por cuánto se multiplica lo estimado. Con dos llenos ya no importa el motor elegido: la bomba midió lo que realmente gastó.</summary>
    public double Calibration => Fills.State.Calibration;

    /// <summary>La de la camioneta, aunque ahora esté conectado el simulador: los viajes guardados son siempre suyos.</summary>
    public double TruckCalibration => _truckBook.State.Calibration;

    public bool IsTruckCalibrated => _truckBook.State.Calibrations > 0;

    /// <summary>Cambió el motor elegido.</summary>
    public void RefreshFuel()
    {
        Fills.Refresh();
        _truckBook.Refresh();
    }

    /// <summary>Lo que la app llevaba medido en ese momento: lo de ahora menos lo que sumaron los viajes desde entonces.</summary>
    public (double Kilometers, double Liters) MeasuredAt(DateTimeOffset when)
    {
        Save();
        var since = IsApart ? default : _recorder.MeasuredSince(when);
        return (Math.Max(0, Fills.Measured.Kilometers - since.Kilometers), Math.Max(0, Fills.Measured.Liters - since.Liters));
    }

    /// <summary>Lo mismo, pero siempre de la camioneta, aunque ahora esté conectado el simulador.</summary>
    public (double Kilometers, double Liters) TruckMeasuredAt(DateTimeOffset when)
    {
        if (!IsApart)
        {
            Save();
        }
        var (now, since) = (_truckBook.Measured, _recorder.MeasuredSince(when));
        return (Math.Max(0, now.Kilometers - since.Kilometers), Math.Max(0, now.Liters - since.Liters));
    }

    /// <summary>Una vuelta de lectura completa.</summary>
    /// <param name="isDMax">Con otro vehículo solo se suman distancia y tiempo: el consumo y la marcha son de esta camioneta.</param>
    /// <param name="speedAt">A qué segundo de <see cref="Seconds"/> contestó la velocidad.</param>
    public void Step(double rpm, double speed, double load, bool isDMax, double speedAt)
    {
        var now = _clock.GetUtcNow();
        if (_lastReading is { } last && now - last > NewTripAfter)
        {
            StartNewTrip();
        }
        _lastReading = now;
        double seconds = _clock.GetElapsedTime(_start).TotalSeconds;
        // El viaje se guarda sin calibrar: así, un llenado corrige también lo ya recorrido.
        double raw = isDMax ? DieselFuel.LitersPerHour(rpm, load, DMax2015.FullLoadMm3) : 0;
        var (km, liters) = (_trip.Kilometers, _trip.Liters);
        _trip.Add(seconds, rpm, speed, raw);
        LastSpeed = (speedAt, speed);
        Report(_harsh.Add(speedAt, speed), seconds, now);
        bool isRunning = rpm > 0 || speed > 0;
        if (!isRunning || (isDMax && !IsApart && _recorder.Add(now, speed, rpm, load, raw, _coolant, _extras)))
        {
            _extras.Clear();  // con el motor apagado no son del viaje: el voltaje en reposo parecería una falla del alternador al arrancar
        }

        if (isDMax)
        {
            Fills.Add(_trip.Kilometers - km, _trip.Liters - liters);
            _gearbox.Add(seconds, rpm, speed);
            _shift.Add(seconds, rpm, load, _gearbox.Gear, _coolant);
            Shift = _shift.Advice;
            LitersPerHour = raw * Calibration;
            KmPerGallon = DieselFuel.KmPerGallon(speed, LitersPerHour.Value);
            (Gear, OutputRpm) = (_gearbox.Gear, _gearbox.OutputRpm);
        }
        else
        {
            Pause();
        }
        if (now - _lastSaved >= SaveEvery)
        {
            Save();
        }
    }

    /// <summary>La última velocidad y a qué segundo de <see cref="Seconds"/> se leyó.</summary>
    public (double Time, double Speed)? LastSpeed { get; private set; }

    /// <summary>Segundos del reloj con que se anotan las lecturas.</summary>
    public double Seconds => _clock.GetElapsedTime(_start).TotalSeconds;

    /// <summary>Se dejó de leer.</summary>
    public void Stop()
    {
        Report(_harsh.Finish(), Seconds, _clock.GetUtcNow());
        LastSpeed = null;
        Shift = ShiftAdvice.None;  // un consejo de hace rato no sirve
        _extras.Clear();
        Save();
    }

    private void Report(HarshEvent? harsh, double seconds, DateTimeOffset now)
    {
        if (harsh is not null && !IsApart)
        {
            _recorder.AddEvent(now - TimeSpan.FromSeconds(seconds - harsh.Time), harsh);
        }
    }

    /// <summary>No hay datos frescos: el consumo y la marcha dejan de ser de ahora. El viaje se queda como está.</summary>
    public void Pause()
    {
        LitersPerHour = KmPerGallon = OutputRpm = _coolant = null;
        Gear = 0;
        Shift = ShiftAdvice.None;
    }

    public void OnCoolant(double celsius)
    {
        _coolant = celsius;
        MaxCoolant = Math.Max(MaxCoolant ?? celsius, celsius);
    }

    /// <summary>Uno de <see cref="Extras"/>: va con la próxima muestra del viaje.</summary>
    public void OnExtra(int pid, double value) => _extras[pid] = value;

    public void StartNewTrip()
    {
        Save();  // el que termina queda completo entre los guardados
        ForgetTrip();
    }

    /// <summary>Empieza de cero sin guardar el que había.</summary>
    private void ForgetTrip()
    {
        if (!IsApart)
        {
            _recorder.Close();
        }
        _trip = new Trip();
        MaxCoolant = null;
        _lastReading = null;
        Save();
    }

    /// <summary>El usuario borró de la lista el viaje en curso de la camioneta. Con el simulador conectado, el suyo sigue.</summary>
    public void ForgetSavedTrip()
    {
        if (!IsApart)
        {
            Save();  // sus km se siguen contando para el combustible: que estén todos
            ForgetTrip();
            return;
        }
        _recorder.Close();
        (_real.Trip, _real.TripMaxCoolant, _real.TripLastReading) = (new TripTotals(), null, null);
    }

    public void Save()
    {
        _lastSaved = _clock.GetUtcNow();
        _settings.Trip = _trip.Totals;
        _settings.TripMaxCoolant = MaxCoolant;
        _settings.TripLastReading = _lastReading;
        _settings.GearDirect = _gearbox.Direct;
        Fills.Save();
        if (!IsApart)
        {
            _recorder.Save(_trip.Totals, MaxCoolant, _lastReading);
        }
    }

    private sealed class MemoryStore : ISettingsStore
    {
        private readonly Dictionary<string, string> _values = [];

        public string? Get(string key) => _values.GetValueOrDefault(key);

        public void Set(string key, string? value)
        {
            if (value is null)
            {
                _values.Remove(key);
            }
            else
            {
                _values[key] = value;
            }
        }
    }
}
