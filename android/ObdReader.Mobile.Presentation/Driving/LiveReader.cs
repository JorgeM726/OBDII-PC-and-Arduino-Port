using System.Globalization;
using ObdReader.Core.Calc;
using ObdReader.Core.Elm;
using ObdReader.Core.Obd;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.Vehicles;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Driving;

/// <summary>Un dato como se muestra: "1 850", "rpm". <paramref name="Number"/> es null si no hubo número.</summary>
public sealed record LiveValue(string Shown, string Unit, double? Number = null);

/// <param name="Text">Lo que cabe en la lista: el valor, o por qué no lo hay.</param>
public sealed record LiveReading(int Pid, LiveValue Value, string Text, string Ecu);

/// <summary>Lo que necesita una pantalla: los relojes en cada vuelta y, de lo demás, un dato por vuelta.</summary>
/// <param name="Trip">Muestra algo del viaje: hacen falta RPM, velocidad, carga y refrigerante aunque no se vean.</param>
public sealed record LiveDemand(IEnumerable<int> Always, IEnumerable<int> InTurns, bool Trip);

/// <summary>
/// La única lectura en vivo. El adaptador atiende un comando a la vez, así que el teléfono y el auto comparten este bucle: cada pantalla
/// dice qué necesita y recibe lo mismo. Todo ocurre en el hilo de la interfaz.
/// </summary>
public sealed class LiveReader
{
    public const string NoValue = "—";
    private const int Coolant = 0x05;

    /// <summary>Con el motor apagado y sin nadie mirando, cuánto se sigue preguntando. No hay que gastar la batería del auto.</summary>
    private const double GiveUpSeconds = 180;

    /// <summary>Cada cuánto se pregunta uno de los que solo se guardan: van uno por vez, para no atrasar los relojes.</summary>
    private const double ExtraSeconds = 5;

    // Espacio fino que no se parte: "1 850".
    internal static readonly NumberFormatInfo Numbers = new() { NumberGroupSeparator = "\u202F", NumberDecimalSeparator = "." };

    private readonly DrivingComputer _driving;
    private readonly FuelViewModel _fuel;
    private readonly TimeProvider _clock;
    private readonly long _start;
    private readonly List<Func<LiveDemand?>> _viewers = [];
    private readonly Dictionary<int, LiveValue> _values = [];

    public LiveReader(ObdSession session, DrivingComputer driving, FuelViewModel fuel, RouteRecorder route, IBackgroundReading background, TimeProvider clock)
    {
        (Session, _driving, _fuel, _clock, _start) = (session, driving, fuel, clock, clock.GetTimestamp());
        session.Connected += () =>
        {
            Forget();
            KeepTruckDataApart();
        };
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ObdSession.IsLiveRunning))
            {
                route.SetReading(session.IsLiveRunning && IsDMax && !_driving.IsApart);  // antes: el servicio de abajo necesita saber si usa el GPS
                background.SetRunning(session.IsLiveRunning);
                if (!session.IsLiveRunning)
                {
                    _driving.Stop();
                    Computed?.Invoke();
                }
            }
            else if (e.PropertyName == nameof(ObdSession.IsConnected))
            {
                KeepTruckDataApart();
            }
        };
        fuel.Changed += () => Computed?.Invoke();  // otro precio, u otra calibración
        KeepTruckDataApart();  // se crea la primera vez que hace falta, y ya puede haber conexión
    }

    public ObdSession Session { get; }

    /// <summary>Lo que da el vehículo, en orden. Vacío mientras no se le ha preguntado.</summary>
    public IReadOnlyList<int> Supported { get; private set; } = [];

    public bool IsDMax { get; private set; }

    public LiveHistory History { get; } = new();

    /// <summary>false con el teléfono bloqueado o con otra app al frente: lo que solo se vería en él no hace falta leerlo.</summary>
    public bool IsPhoneInUse { get; set; } = true;

    /// <summary>Lo que se ve en Todos mientras el usuario no diga otra cosa: depende del vehículo.</summary>
    public bool IsMarkedAtFirst(int pid) => IsDMax ? DMax2015.IsUseful(pid) : IsNumber(pid);

    /// <summary>Su nombre en Todos: con otro vehículo no valen los cortos, que son los de un diésel con turbo.</summary>
    public string NameInList(int pid) => IsDMax ? NameOf(pid) : PidDefinitions.GetName(pid);

    /// <summary>Contesta un número, no un texto.</summary>
    public static bool IsNumber(int pid) => PidDefinitions.All.Any(p => p.Pid == pid && p.Decimals >= 0);

    /// <summary>Segundos del reloj con que se anota el historial.</summary>
    public double Now => _clock.GetElapsedTime(_start).TotalSeconds;

    /// <summary>Se sabe qué da el vehículo, o hay otra conexión y se olvidó.</summary>
    public event Action? SupportedChanged;

    public event Action<LiveReading>? Read;

    /// <summary>Lo que se mostraba de ese PID ya no vale: es de hace rato, o de otro vehículo.</summary>
    public event Action<int>? Blanked;

    /// <summary>Cambió algo de lo calculado: consumo, marcha, viaje o costo.</summary>
    public event Action? Computed;

    /// <param name="demand">Se pregunta en cada vuelta. null mientras esa pantalla no está a la vista.</param>
    public void AddViewer(Func<LiveDemand?> demand) => _viewers.Add(demand);

    public void RemoveViewer(Func<LiveDemand?> demand) => _viewers.Remove(demand);

    /// <summary>Lo último de ese dato, o una raya.</summary>
    public LiveValue Get(LiveKey key) => key.Computed is { } computed ? Describe(computed) : _values.GetValueOrDefault(key.Pid, new LiveValue(NoValue, string.Empty));

    // ------------------------------------------------------------------ qué da el vehículo

    public Task<bool> LoadSupportedAsync() => Session.RunAsync("Consultando qué datos da el vehículo…", async () =>
    {
        var supported = (await Session.UseAsync(c => c.GetSupportedPidsAsync())).Where(p => p % 0x20 != 0).ToHashSet();
        if (supported.Count == 0)
        {
            throw new ObdException("El vehículo no contestó qué datos da. Revisa que la llave esté en ON.");
        }
        Supported = [.. supported.Order()];
        IsDMax = DMax2015.Matches(supported);
        KeepTruckDataApart();
        SupportedChanged?.Invoke();
        return $"El vehículo da {Supported.Count} datos.";
    });

    /// <summary>Otra conexión puede ser otro vehículo: se descarta todo lo leído.</summary>
    private void Forget()
    {
        Supported = [];
        IsDMax = false;  // todavía no se sabe qué vehículo es
        _values.Clear();
        History.Clear();
        _driving.Pause();
        SupportedChanged?.Invoke();
        Computed?.Invoke();
    }

    /// <summary>Con el simulador, o con otro vehículo, el viaje y la calibración de la camioneta no se tocan.</summary>
    private void KeepTruckDataApart()
    {
        _driving.KeepApart(Session.IsConnected && (!Session.IsReadOnly || (Supported.Count > 0 && !IsDMax)));
        _fuel.Refresh();
    }

    // ------------------------------------------------------------------ lectura

    /// <summary>Empieza a leer, preguntando antes qué da el vehículo si hace falta. Termina con Detener, una falla o al desconectar.</summary>
    public async Task StartAsync()
    {
        if (!Session.CanUseAdapter || (Supported.Count == 0 && !await LoadSupportedAsync()))
        {
            return;
        }
        await Session.RunLiveAsync(LoopAsync);
    }

    /// <summary>
    /// Lee solo lo que se está viendo. Los relojes se leen en cada vuelta y, de lo demás, un dato por vuelta: así la aguja se mueve seguido
    /// aunque haya muchas tarjetas, que cambian despacio.
    /// </summary>
    private async Task LoopAsync(CancellationToken ct)
    {
        int turn = 0, extra = 0;
        double engineSeen = Now, extraAt = Now;
        HashSet<int> reading = [];
        _driving.Pause();  // el consumo y la marcha de la lectura anterior no son de ahora
        Computed?.Invoke();
        while (true)
        {
            var (always, inTurns, watched) = WhatToRead();
            if (watched || Get(0x0C).Number > 0)
            {
                engineSeen = Now;
            }
            else if (Now - engineSeen > GiveUpSeconds)
            {
                return;
            }
            var before = reading;
            reading = [.. always, .. inTurns];
            foreach (int pid in _values.Keys.Except(reading).ToList())
            {
                _values.Remove(pid);  // ya no se lee: unas RPM viejas harían creer que el motor sigue encendido
            }
            foreach (int pid in reading.Except(before))
            {
                _values.Remove(pid);  // su último número puede ser de hace rato: no se muestra como si fuera de ahora
                Blanked?.Invoke(pid);
            }
            if (reading.Count == 0)
            {
                Session.ThrowIfLost();
                await Task.Delay(200, ct);  // nada que leer: a esperar que se abra otra vista o se marque algo
                continue;
            }
            if (inTurns.Count > 0)
            {
                always.Add(inTurns[turn++ % inTurns.Count]);
            }
            var now = new Dictionary<int, double>();
            double speedAt = 0;
            foreach (int pid in always)
            {
                ct.ThrowIfCancellationRequested();
                if (await ReadAsync(pid) is { } value)
                {
                    now[pid] = value;
                    if (pid == 0x0D)
                    {
                        speedAt = _driving.Seconds;  // y no al final de la vuelta: si otra respuesta tarda, parecería un frenazo
                    }
                    else if (DrivingComputer.Extras.Contains(pid))
                    {
                        _driving.OnExtra(pid, value);
                    }
                }
                else if (DrivingComputer.Pids.Contains(pid))
                {
                    // Si el adaptador se queda mudo, terminar la vuelta puede tardar 20 s: el consejo de marcha no debe seguir encendido.
                    _driving.Pause();
                    Computed?.Invoke();
                }
            }
            if (IsDMax && !_driving.IsApart && Now - extraAt >= ExtraSeconds)
            {
                // Lo que ya se está viendo no hace falta preguntarlo aparte.
                int[] unseen = [.. DrivingComputer.Extras.Where(p => Supported.Contains(p) && !reading.Contains(p))];
                if (unseen.Length > 0)
                {
                    await ReadExtraAsync(unseen[extra++ % unseen.Length]);
                }
                extraAt = Now;
            }
            Compute(now, speedAt);
            await Task.Delay(10, ct);
        }
    }

    /// <returns>También, si hay alguna pantalla mirando.</returns>
    private (List<int> Always, List<int> InTurns, bool Watched) WhatToRead()
    {
        var demands = _viewers.Select(v => v()).OfType<LiveDemand>().ToList();
        // Con la D-Max el viaje se suma siempre, aunque la pantalla no lo muestre o el teléfono esté bloqueado.
        bool trip = IsDMax || demands.Any(d => d.Trip);
        var supported = Supported.ToHashSet();
        var always = demands.SelectMany(d => d.Always).Union(trip ? DrivingComputer.Pids : []).Where(supported.Contains).ToList();
        // El refrigerante, aunque no se vea: su máximo es del viaje completo.
        return (always, [.. demands.SelectMany(d => d.InTurns).Union(trip ? [Coolant] : []).Where(supported.Contains).Except(always)], demands.Count > 0);
    }

    private void Compute(Dictionary<int, double> now, double speedAt)
    {
        if (now.TryGetValue(0x0C, out double rpm) && now.TryGetValue(0x0D, out double speed) && now.TryGetValue(0x04, out double load))
        {
            _driving.Step(rpm, speed, load, IsDMax, speedAt);
        }
        else
        {
            _driving.Pause();
        }
        if (now.TryGetValue(Coolant, out double coolant))
        {
            _driving.OnCoolant(coolant);  // después: si empezó otro viaje, este dato es del nuevo
        }
        _fuel.RefreshTank();
        if (_driving.KmPerGallon is { } economy)
        {
            History.Add(Vehicles.Computed.Consumption, Now, economy);
        }
        else
        {
            History.Break(Vehicles.Computed.Consumption);  // detenido se muestra en gal/h: no es la misma escala
        }
        Computed?.Invoke();
    }

    // Sin cancelación a propósito: al detener se termina la consulta en curso. Si se cortara a medias, el adaptador
    // seguiría contestando y su respuesta se confundiría con la del siguiente comando (spec §2, half-duplex).
    /// <returns>El valor, o null si no hubo.</returns>
    private async Task<double?> ReadAsync(int pid)
    {
        try
        {
            var reading = (await Session.UseAsync(c => c.ReadPidAsync(pid))).FirstOrDefault();
            if (reading is not null)
            {
                Publish(reading);
                return reading.Value;
            }
            Fail(pid, "sin respuesta");
        }
        catch (ElmTimeoutException)
        {
            Fail(pid, "timeout");
        }
        catch (ObdException ex)
        {
            Fail(pid, ex.Message);
        }
        return null;
    }

    /// <summary>Uno que solo se guarda: ninguna pantalla lo muestra, y si no contesta no hay nada que decir.</summary>
    private async Task ReadExtraAsync(int pid)
    {
        try
        {
            if ((await Session.UseAsync(c => c.ReadPidAsync(pid))).FirstOrDefault()?.Value is { } value)
            {
                _driving.OnExtra(pid, value);
            }
        }
        catch (Exception ex) when (ex is ObdException or ElmTimeoutException)
        {
        }
    }

    private void Publish(PidReading reading)
    {
        if (reading.Value is not { } number)
        {
            Fail(reading.Pid, reading.Display, reading.Unit, reading.Ecu);  // texto (estado), o respuesta incompleta
            return;
        }
        var value = Format(reading, number);
        if (DMax2015.Labels.TryGetValue(reading.Pid, out var label))
        {
            History.Add(reading.Pid, Now, number * label.Factor);
        }
        _values[reading.Pid] = value;
        Read?.Invoke(new LiveReading(reading.Pid, value, value.Shown, reading.Ecu));
    }

    /// <summary>Con la unidad y los decimales con que se muestra en la app.</summary>
    internal static LiveValue Format(PidReading reading, double number) => DMax2015.Labels.TryGetValue(reading.Pid, out var label)
        ? new((number * label.Factor).ToString("N" + label.Decimals, Numbers), label.Unit, number) : new(reading.Display, reading.Unit, number);

    /// <summary>En la lista cabe la explicación; en un reloj o una tarjeta, una raya. Nunca el número anterior.</summary>
    private void Fail(int pid, string why, string unit = "", string ecu = "")
    {
        _values.Remove(pid);
        History.Break(pid);
        Read?.Invoke(new LiveReading(pid, new LiveValue(NoValue, unit), why, ecu));
    }

    // ------------------------------------------------------------------ lo calculado

    /// <summary>Conviene subir o bajar una marcha.</summary>
    public ShiftAdvice Shift => _driving.Shift;

    /// <summary>El medidor de combustible. null si no se sabe cuánto queda.</summary>
    public TankGauge? Tank => _fuel.Gauge;

    /// <summary>Promedio del viaje, "42". Una raya si todavía no hay con qué calcularlo.</summary>
    public string TripAverage => _driving.AverageKmPerGallon is { } average ? average.ToString("N0", Numbers) : NoValue;

    public string TripCost => _driving.Trip.Liters > 0 && _fuel.PricePerGallon is { } price
        ? (_driving.Trip.Liters / DieselFuel.LitersPerGallon * price).ToString("'Q'0.00", Numbers) : NoValue;

    public void StartNewTrip()
    {
        _driving.StartNewTrip();
        Computed?.Invoke();
    }

    private LiveValue Describe(Computed computed)
    {
        var trip = _driving.Trip;
        double gallons = trip.Liters / DieselFuel.LitersPerGallon;
        return computed switch
        {
            Vehicles.Computed.Consumption => _driving.KmPerGallon is { } km ? new(km.ToString("N0", Numbers), "km/gal", km)
                : _driving.LitersPerHour is { } liters ? new((liters / DieselFuel.LitersPerGallon).ToString("N2", Numbers), "gal/h") : None,
            Vehicles.Computed.Gear => _driving.Gear > 0 ? new($"{_driving.Gear}.ª", Shift switch
                {
                    ShiftAdvice.Up => $"sube a {_driving.Gear + 1}.ª",
                    ShiftAdvice.Down => $"baja a {_driving.Gear - 1}.ª",
                    _ => "estimada",
                })
                : new(NoValue, _driving.KnowsGearbox || (Supported.Count > 0 && !IsDMax) ? string.Empty : "midiendo"),
            Vehicles.Computed.OutputShaft => _driving.OutputRpm is { } rpm ? new(rpm.ToString("N0", Numbers), "rpm", rpm) : None,
            Vehicles.Computed.Distance => new(trip.Kilometers.ToString("N1", Numbers), "km"),
            Vehicles.Computed.TripTime => Duration(trip.Seconds),
            Vehicles.Computed.IdleTime => Duration(trip.IdleSeconds),
            Vehicles.Computed.AverageSpeed => new(_driving.AverageSpeed.ToString("N0", Numbers), "km/h"),
            Vehicles.Computed.MaxSpeed => new(trip.MaxSpeed.ToString("N0", Numbers), "km/h"),
            Vehicles.Computed.MaxRpm => new(trip.MaxRpm.ToString("N0", Numbers), "rpm"),
            Vehicles.Computed.FuelUsed => trip.Liters > 0 ? new(gallons.ToString("N2", Numbers), "gal") : None,
            Vehicles.Computed.MaxCoolant => _driving.MaxCoolant is { } celsius ? new(celsius.ToString("N0", Numbers), "°C") : None,
            Vehicles.Computed.TripAverage => new(TripAverage, TripAverage == NoValue ? string.Empty : "km/gal"),
            Vehicles.Computed.TripCost => new(TripCost, string.Empty),
            _ => None,
        };
    }

    private static LiveValue None => new(NoValue, string.Empty);

    internal static LiveValue Duration(double seconds)
    {
        int minutes = (int)(seconds / 60);
        return minutes < 60 ? new(minutes.ToString(CultureInfo.InvariantCulture), "min") : new($"{minutes / 60}:{minutes % 60:00}", "h");
    }

    /// <summary>El nombre corto de un dato.</summary>
    public static string NameOf(LiveKey key) => key.Computed switch
    {
        null => DMax2015.Labels.TryGetValue(key.Pid, out var label) ? label.Name : PidDefinitions.GetName(key.Pid),
        Vehicles.Computed.Consumption => "Consumo",
        Vehicles.Computed.Gear => "Marcha",
        Vehicles.Computed.OutputShaft => "Salida de la caja",
        Vehicles.Computed.Distance => "Distancia",
        Vehicles.Computed.TripTime => "Tiempo de viaje",
        Vehicles.Computed.AverageSpeed => "Velocidad promedio",
        Vehicles.Computed.MaxSpeed => "Velocidad máxima",
        Vehicles.Computed.FuelUsed => "Combustible usado",
        Vehicles.Computed.IdleTime => "En ralentí",
        Vehicles.Computed.MaxRpm => "RPM máximas",
        Vehicles.Computed.MaxCoolant => "Refrigerante máximo",
        Vehicles.Computed.TripAverage => "Promedio del viaje",
        Vehicles.Computed.TripCost => "Gasto estimado",
        _ => key.ToString(),
    };
}
