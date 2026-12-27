using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Vehicles;

namespace ObdReader.Mobile.Presentation.Upkeep;

/// <summary>Un mantenimiento hecho.</summary>
/// <param name="Task">Qué: <see cref="UpkeepItem.KeyOf"/>.</param>
/// <param name="Odometer">Lo que marcaba el tablero. null si no se sabe: entonces solo se cuenta el tiempo.</param>
public sealed record ServiceRecord(string Task, DateOnly Date, double? Odometer);

/// <summary>Cómo va una revisión.</summary>
/// <param name="Kilometers">Cada cuántos toca, ya con las condiciones en que se maneja.</param>
/// <param name="Last">La última vez que se hizo. null si no hay registro.</param>
/// <param name="Check">null si no hay con qué contar: no hay registro, o depende de una luz del tablero.</param>
public sealed record UpkeepStatus(UpkeepItem Item, UpkeepTask Task, double? Kilometers, ServiceRecord? Last, MaintenanceCheck? Check)
{
    public string Key => Item.KeyOf(Task);

    public bool IsDue => Check?.State == MaintenanceState.Due;
}

/// <summary>Los mantenimientos de la camioneta: lo que ya se hizo y lo que toca. Lo que toca se calcula, no se guarda.</summary>
public sealed class UpkeepBook
{
    private readonly AppSettings _settings;
    private readonly DrivingComputer _driving;
    private readonly TimeProvider _clock;

    public UpkeepBook(AppSettings settings, DrivingComputer driving, TimeProvider clock)
    {
        (_settings, _driving, _clock) = (settings, driving, clock);
        Records = settings.Services;
        driving.TruckFills.Changed += () => Changed?.Invoke();
    }

    /// <summary>Se hizo o se borró algo, se corrigió el kilometraje, o cambió lo que toca.</summary>
    public event Action? Changed;

    /// <summary>Del más viejo al más nuevo.</summary>
    public IReadOnlyList<ServiceRecord> Records { get; private set; }

    /// <summary>Lo que debe marcar el tablero ahora. null si nunca se ha escrito.</summary>
    public double? Odometer => _driving.TruckFills.Odometer;

    /// <summary>Lo que el tablero marcaba al terminar ese día, según la app.</summary>
    public double? OdometerOn(DateOnly day) => Odometer - (_driving.TruckFills.Measured.Kilometers - _driving.TruckMeasuredAt(EndOf(day)).Kilometers);

    /// <summary>El usuario lo vio en el tablero ese día. Lo que la app midió después se le suma.</summary>
    public void SeeOdometer(double kilometers, DateOnly day)
    {
        var when = EndOf(day);
        _driving.TruckFills.Check(kilometers, when, _driving.TruckMeasuredAt(when));
    }

    /// <summary>Ahora, si es hoy.</summary>
    private DateTimeOffset EndOf(DateOnly day)
    {
        var end = day.ToDateTime(new TimeOnly(23, 59, 59));
        return day >= Today ? _clock.GetUtcNow() : new DateTimeOffset(end, _clock.LocalTimeZone.GetUtcOffset(end));
    }

    public DateOnly Today => DayOf(_clock.GetUtcNow());

    /// <summary>Qué día era, con la hora del teléfono.</summary>
    public DateOnly DayOf(DateTimeOffset moment) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, _clock.LocalTimeZone).DateTime);

    public bool Is4x4
    {
        get => _settings.Is4x4;
        set
        {
            _settings.Is4x4 = value;
            Changed?.Invoke();
        }
    }

    public Roads Roads
    {
        get => _settings.Roads;
        set
        {
            _settings.Roads = value;
            Changed?.Invoke();
        }
    }

    public void Add(IEnumerable<ServiceRecord> done) => Set(Records.Concat(done));

    public void Remove(ServiceRecord record)
    {
        var left = Records.ToList();
        left.Remove(record);
        Set(left);
    }

    private void Set(IEnumerable<ServiceRecord> records)
    {
        _settings.Services = Records = [.. records.Distinct().OrderBy(r => r.Date)];
        Changed?.Invoke();
    }

    /// <summary>Todo lo que lleva esta camioneta, en el orden del manual.</summary>
    public IReadOnlyList<UpkeepStatus> Read()
    {
        var (today, odometer, roads, is4x4) = (Today, Odometer, Roads, Is4x4);
        return [.. DMaxUpkeep.Items.SelectMany(item => item.Tasks.Where(t => t.IsNeeded(is4x4, roads)).Select(task =>
        {
            var last = LastOf(item, task);
            double? every = task.KilometersOn(roads);
            int? days = task.Months is { } months && last is not null ? last.Date.AddMonths(months).DayNumber - last.Date.DayNumber : null;
            return new UpkeepStatus(item, task, every, last, last is null ? null : Maintenance.Check(every, odometer - last.Odometer, days, today.DayNumber - last.Date.DayNumber));
        }))];
    }

    /// <summary>Lo que ya toca, lo más atrasado primero.</summary>
    public IReadOnlyList<UpkeepStatus> Due() => [.. Read().GroupBy(s => s.Item).SelectMany(DueOf).OrderByDescending(s => s.Check!.Progress)];

    /// <summary>Lo que ya le toca a una parte. Si es cambiarla, no hace falta decir también que hay que revisarla.</summary>
    public static IEnumerable<UpkeepStatus> DueOf(IEnumerable<UpkeepStatus> item)
    {
        var due = item.Where(s => s.IsDue).ToList();
        return due.Any(s => s.Task.Kind == UpkeepKind.Replace) ? due.Where(s => s.Task.Kind != UpkeepKind.Inspect) : due;
    }

    /// <summary>De cuántas partes no se sabe nada. No cuentan las que dependen de una luz del tablero.</summary>
    public int Unknown => Read().GroupBy(s => s.Item).Count(g => g.All(s => s.Last is null) && g.Any(s => s.Task.Cue.Length == 0));

    /// <summary>La última vez que se hizo. Una pieza nueva también cuenta como revisada.</summary>
    private ServiceRecord? LastOf(UpkeepItem item, UpkeepTask task)
    {
        string key = item.KeyOf(task);
        string? replaced = task.Kind == UpkeepKind.Inspect ? $"{item.Key}.{UpkeepKind.Replace}" : null;
        return Records.LastOrDefault(r => r.Task == key || r.Task == replaced);
    }
}
