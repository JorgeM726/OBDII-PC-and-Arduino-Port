using System.Globalization;
using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Upkeep;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation;

/// <summary>La última conexión que funcionó.</summary>
public sealed record RememberedConnection(ConnectionKind Kind, string? DeviceAddress, BluetoothMethod Method, ProtocolOption Protocol);

/// <summary>
/// Lo que la app recuerda entre una vez y otra. Lo que no se entiende (de otra versión, o dañado) cuenta como no guardado.
/// </summary>
public sealed class AppSettings(ISettingsStore store)
{
    private const string Kind = "connection.kind";
    private const string Device = "connection.device";
    private const string Method = "connection.method";
    private const string Protocol = "connection.protocol";
    private const string OnOpen = "connection.on-open";
    private const string Marks = "live.choices";
    private const string View = "live.view";
    private const string Tiles = "car.tiles";
    private const string Look = "car.theme";
    private const string TripKey = "truck.trip";
    private const string TripCoolant = "truck.trip-max-coolant";
    private const string TripLast = "truck.trip-last";
    private const string TripBegan = "truck.trip-start";
    private const string TripNumber = "truck.trip-id";
    private const string Direct = "truck.gear";
    private const string Fuel = "fuel.kind";
    private const string Price = "fuel.price";
    private const string PriceDate = "fuel.price-date";
    private const string PriceChecked = "fuel.price-checked";
    private const string AutoPrice = "fuel.auto-price";
    private const string Engine = "fuel.three-liters";
    private const string FillLog = "truck.fill-log";
    private const string Ever = "truck.measured";
    private const string Dashboard = "truck.odometer-check";
    private const string Capacity = "truck.tank-capacity";
    private const string OldTank = "truck.tank";
    private const string OldOdometer = "truck.tank-odometer";
    private const string Route = "trips.route";
    private const string Speed = "truck.speed-check";
    private const string ServiceLog = "truck.service-log";
    private const string FourByFour = "truck.4x4";
    private const string Driven = "truck.roads";
    private const string Told = "truck.service-told";
    private const string ToldInCar = "truck.service-told-in-car";

    /// <summary>Todo lo que la app guarda aquí: lo nuevo se agrega también a esta lista, o se perdería al recuperar un respaldo.</summary>
    private static readonly string[] All =
    [
        Kind, Device, Method, Protocol, OnOpen, Marks, View, Tiles, Look, TripKey, TripCoolant, TripLast, TripBegan, TripNumber, Direct, Fuel, PriceChecked, AutoPrice,
        Engine, FillLog, Ever, Dashboard, Capacity, Route, Speed, ServiceLog, FourByFour, Driven, Told, ToldInCar,
        .. Enum.GetValues<FuelKind>().SelectMany(k => new[] { $"{Price}.{k}", $"{PriceDate}.{k}" }),
    ];

    /// <summary>Lo guardado, para un respaldo.</summary>
    public Dictionary<string, string> Export()
    {
        var saved = new Dictionary<string, string>();
        foreach (string key in All)
        {
            if (store.Get(key) is { } value)
            {
                saved[key] = value;
            }
        }
        return saved;
    }

    /// <summary>Reemplaza todo por lo de un respaldo. Lo que no se conoce se ignora.</summary>
    public void Import(IReadOnlyDictionary<string, string> saved)
    {
        foreach (string key in All)
        {
            store.Set(key, saved.GetValueOrDefault(key));
        }
    }

    /// <summary>Cuántos llenados trae un respaldo.</summary>
    internal static int CountFills(IReadOnlyDictionary<string, string> saved) =>
        (saved.GetValueOrDefault(FillLog) ?? string.Empty).Split('|').Count(f => ParseFill(f) is not null);

    /// <summary>Cuántos mantenimientos trae un respaldo.</summary>
    internal static int CountServices(IReadOnlyDictionary<string, string> saved) =>
        (saved.GetValueOrDefault(ServiceLog) ?? string.Empty).Split('|').Count(s => ParseService(s) is not null);

    public RememberedConnection? LastConnection
    {
        get => Enum.TryParse(store.Get(Kind), out ConnectionKind kind) && Enum.IsDefined(kind)
            ? new RememberedConnection(
                kind,
                store.Get(Device),
                Enum.TryParse(store.Get(Method), out BluetoothMethod method) && Enum.IsDefined(method) ? method : BluetoothMethod.Automatic,
                ProtocolOptions.FromKey(store.Get(Protocol)))
            : null;
        set
        {
            store.Set(Kind, value?.Kind.ToString());
            store.Set(Device, value?.DeviceAddress);
            store.Set(Method, value?.Method.ToString());
            store.Set(Protocol, value?.Protocol.ToKey());
        }
    }

    /// <summary>Conectar al abrir la app con el último adaptador.</summary>
    public bool ConnectOnOpen
    {
        get => store.Get(OnOpen) != "no";
        set => store.Set(OnOpen, value ? "yes" : "no");
    }

    /// <summary>
    /// Lo que el usuario marcó (true) o desmarcó (false) en la vista Todos. Solo sus decisiones: de lo demás decide cada vehículo,
    /// así que cambiar algo con uno no altera lo que otro muestra.
    /// </summary>
    public IReadOnlyDictionary<int, bool> LiveMarks
    {
        get
        {
            var marks = new Dictionary<int, bool>();
            foreach (string text in (store.Get(Marks) ?? string.Empty).Split(','))  // "0C+,11-"
            {
                if (text.Length > 1 && text[^1] is '+' or '-' && int.TryParse(text[..^1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int pid))
                {
                    marks[pid] = text[^1] == '+';
                }
            }
            return marks;
        }
        set
        {
            store.Set(Marks, string.Join(',', value.OrderBy(m => m.Key).Select(m => m.Key.ToString("X2", CultureInfo.InvariantCulture) + (m.Value ? '+' : '-'))));
            LiveMarksChanged?.Invoke();
        }
    }

    public event Action? LiveMarksChanged;

    /// <summary>Las tarjetas del tablero del auto, en orden. null si el usuario nunca las ha elegido.</summary>
    public IReadOnlyList<LiveKey>? CarTiles
    {
        get => store.Get(Tiles) is { } text ? [.. text.Split(',').Select(LiveKey.Parse).OfType<LiveKey>().Distinct()] : null;
        set => store.Set(Tiles, value is null ? null : string.Join(',', value));
    }

    public CarTheme CarTheme
    {
        get => Enum.TryParse(store.Get(Look), out CarTheme theme) && Enum.IsDefined(theme) ? theme : CarTheme.Radio;
        set => store.Set(Look, value.ToString());
    }

    // ------------------------------------------------------------------ viaje y combustible

    /// <summary>El viaje en curso, para seguirlo si Android cierra la app.</summary>
    public TripTotals Trip
    {
        get => Numbers(TripKey, 6) is [var km, var liters, var seconds, var idle, var speed, var rpm] ? new(km, liters, seconds, idle, speed, rpm) : new();
        set => SetNumbers(TripKey, value.Kilometers, value.Liters, value.Seconds, value.IdleSeconds, value.MaxSpeed, value.MaxRpm);
    }

    public double? TripMaxCoolant
    {
        get => Number(TripCoolant);
        set => SetNumber(TripCoolant, value);
    }

    /// <summary>Cuándo fue la última lectura del viaje.</summary>
    public DateTimeOffset? TripLastReading
    {
        get => Number(TripLast) is { } seconds ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null;
        set => SetNumber(TripLast, value?.ToUnixTimeSeconds());
    }

    public DateTimeOffset? TripStart
    {
        get => Number(TripBegan) is { } seconds ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null;
        set => SetNumber(TripBegan, value?.ToUnixTimeSeconds());
    }

    /// <summary>El número del viaje en curso entre los guardados. null si todavía no se ha guardado.</summary>
    public long? TripId
    {
        get => (long?)Number(TripNumber);
        set => SetNumber(TripNumber, value);
    }

    /// <summary>RPM por km/h aprendidas en la marcha directa.</summary>
    public double? GearDirect
    {
        get => Number(Direct);
        set => SetNumber(Direct, value);
    }

    public FuelKind FuelKind
    {
        get => Enum.TryParse(store.Get(Fuel), out FuelKind kind) && Enum.IsDefined(kind) ? kind : FuelKind.Diesel;
        set => store.Set(Fuel, value.ToString());
    }

    /// <summary>Precio por galón que escribió el usuario, o el último descargado de ese combustible. null si no hay.</summary>
    public double? GetPrice(FuelKind kind) => Number($"{Price}.{kind}");

    /// <summary>De cuándo es ese precio, si se descargó. null si lo escribió el usuario.</summary>
    public DateOnly? GetPriceDate(FuelKind kind) =>
        DateOnly.TryParseExact(store.Get($"{PriceDate}.{kind}"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <param name="published">null = lo escribió el usuario.</param>
    public void SetPrice(FuelKind kind, double price, DateOnly? published)
    {
        SetNumber($"{Price}.{kind}", price);
        store.Set($"{PriceDate}.{kind}", published?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <summary>Cuándo se descargaron los precios por última vez.</summary>
    public DateTimeOffset? PricesChecked
    {
        get => Number(PriceChecked) is { } seconds ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null;
        set => SetNumber(PriceChecked, value?.ToUnixTimeSeconds());
    }

    /// <summary>Descargar el precio de internet. Se apaga al escribir uno propio.</summary>
    public bool UpdatesPrice
    {
        get => store.Get(AutoPrice) != "no";
        set => store.Set(AutoPrice, value ? "yes" : "no");
    }

    /// <summary>El motor es el 3.0; si no, el 2.5.</summary>
    public bool IsThreeLiters
    {
        get => store.Get(Engine) == "yes";
        set => store.Set(Engine, value ? "yes" : "no");
    }

    /// <summary>Los llenados, del más viejo al más nuevo.</summary>
    public IReadOnlyList<TankFill> Fills
    {
        get => [.. (store.Get(FillLog) ?? string.Empty).Split('|').Select(ParseFill).OfType<TankFill>().OrderBy(f => f.Date).ThenBy(f => f.Odometer)];
        set => store.Set(FillLog, string.Join('|', value.Select(f => string.Join(';',
            f.Date.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), Text(f.Odometer), Text(f.Gallons), Text(f.Cost), f.IsFull ? "T" : "P",
            Text(f.MeasuredKilometers), Text(f.MeasuredLiters)))));
    }

    private static string Text(double? number) => number?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty;

    private static TankFill? ParseFill(string text)
    {
        static double? Value(string part) => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) && value >= 0 ? value : null;
        return text.Split(';') is [var date, var odometer, var gallons, var cost, var kind, var km, var liters]
            && long.TryParse(date, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds) && Value(odometer) is { } marked && Value(km) is { } moved && Value(liters) is { } used
            ? new TankFill(DateTimeOffset.FromUnixTimeSeconds(seconds), marked, Value(gallons), Value(cost), kind == "T", moved, used) : null;
    }

    /// <summary>Todo lo que la app ha medido con la camioneta: km, y litros sin calibrar. null si nunca se ha contado.</summary>
    public (double Kilometers, double Liters)? Measured
    {
        get => Numbers(Ever, 2) is [var km, var liters] ? (km, liters) : null;
        set => SetNumbers(Ever, value?.Kilometers ?? 0, value?.Liters ?? 0);
    }

    /// <summary>La última vez que el usuario corrigió con el tablero: lo que marcaba y lo que la app llevaba medido entonces.</summary>
    public OdometerCheck? OdometerCheck
    {
        get => (Numbers(Dashboard, 4) ?? Numbers(Dashboard, 3)) is [var odometer, var km, var liters, .. var date]
            ? new(odometer, km, liters, date is [var seconds] ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null) : null;
        set
        {
            if (value is { Date: { } date } dated)
            {
                SetNumbers(Dashboard, dated.Odometer, dated.Kilometers, dated.Liters, date.ToUnixTimeSeconds());
            }
            else
            {
                SetNumbers(Dashboard, value?.Odometer ?? 0, value?.Kilometers ?? 0, value?.Liters ?? 0);
            }
        }
    }

    /// <summary>
    /// El tanque lleno que contaba la versión 0.9 y anteriores: lo medido desde entonces y lo que marcaba el tablero. Se olvida al leerlo.
    /// </summary>
    public (double Liters, double Kilometers, double Odometer)? TakeOldTank()
    {
        (double, double, double)? tank = Numbers(OldTank, 2) is [var liters, var km] && Number(OldOdometer) is { } odometer ? (liters, km, odometer) : null;
        foreach (string key in new[] { OldTank, OldOdometer, "truck.fills", "truck.tank-missing", "truck.economy" })
        {
            store.Set(key, null);
        }
        return tank;
    }

    /// <summary>Guardar por dónde va cada viaje. Apagado mientras el usuario no lo encienda.</summary>
    public bool SavesRoute
    {
        get => store.Get(Route) == "yes";
        set => store.Set(Route, value ? "yes" : "no");
    }

    /// <summary>La velocidad de la camioneta contra la del GPS, lo comparado hasta ahora.</summary>
    public SpeedCheckTotals SpeedCheck
    {
        get => Numbers(Speed, 3) is [var vehicle, var gps, var count] ? new(vehicle, gps, (int)count) : new();
        set => SetNumbers(Speed, value.Vehicle, value.Gps, value.Count);
    }

    // ------------------------------------------------------------------ mantenimiento

    /// <summary>Los mantenimientos hechos, del más viejo al más nuevo.</summary>
    public IReadOnlyList<ServiceRecord> Services
    {
        get => [.. (store.Get(ServiceLog) ?? string.Empty).Split('|').Select(ParseService).OfType<ServiceRecord>().OrderBy(s => s.Date)];
        set => store.Set(ServiceLog, string.Join('|', value.Select(s => string.Join(';', s.Task, s.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Text(s.Odometer)))));
    }

    private static ServiceRecord? ParseService(string text) =>
        text.Split(';') is [{ Length: > 0 } task, var date, var odometer] && DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? new ServiceRecord(task, day, double.TryParse(odometer, NumberStyles.Float, CultureInfo.InvariantCulture, out double km) && double.IsFinite(km) && km >= 0 ? km : null) : null;

    /// <summary>Tiene doble tracción. Mientras no se diga, sí: es mejor ver una revisión de más que perderse una.</summary>
    public bool Is4x4
    {
        get => store.Get(FourByFour) != "no";
        set => store.Set(FourByFour, value ? "yes" : "no");
    }

    public Roads Roads
    {
        get => Enum.TryParse(store.Get(Driven), out Roads roads) ? roads & (Roads.ShortTrips | Roads.Rough | Roads.Dust | Roads.Cold) : Roads.None;
        set => store.Set(Driven, value.ToString());
    }

    /// <summary>Las revisiones vencidas que ya se avisaron, en el teléfono o en el auto.</summary>
    public IReadOnlySet<string> GetTold(bool inCar) => (store.Get(inCar ? ToldInCar : Told) ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries).ToHashSet();

    public void SetTold(bool inCar, IEnumerable<string> keys) => store.Set(inCar ? ToldInCar : Told, string.Join('|', keys));

    /// <summary>Litros que le caben. null si el usuario no lo ha cambiado.</summary>
    public double? TankCapacity
    {
        get => Number(Capacity);
        set => SetNumber(Capacity, value);
    }

    private double? Number(string key) => Numbers(key, 1) is [var value] ? value : null;

    private void SetNumber(string key, double? value) => store.Set(key, value?.ToString("R", CultureInfo.InvariantCulture));

    private double[]? Numbers(string key, int count)
    {
        var values = new List<double>();
        foreach (string text in (store.Get(key) ?? string.Empty).Split(';'))
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value) || value < 0)
            {
                return null;
            }
            values.Add(value);
        }
        return values.Count == count ? [.. values] : null;
    }

    private void SetNumbers(string key, params double[] values) => store.Set(key, string.Join(';', values.Select(v => v.ToString("R", CultureInfo.InvariantCulture))));

    /// <summary>Nombre de la última vista de En vivo.</summary>
    public string? LiveView
    {
        get => store.Get(View);
        set => store.Set(View, value);
    }
}
