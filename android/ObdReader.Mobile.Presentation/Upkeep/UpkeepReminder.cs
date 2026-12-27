using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Presentation.Upkeep;

/// <summary>
/// Avisa cuando toca un mantenimiento. Cada cosa se avisa una vez en el teléfono y una en el auto, y el aviso se queda ahí hasta que se quita o se hace. No repite:
/// lo vencido se ve siempre en Vehículo.
/// </summary>
public sealed class UpkeepReminder
{
    // Lo que toca por fecha se revisa aunque no se abra la app, pero nadie quiere que suene de madrugada.
    private const int FirstHour = 8, LastHour = 20;
    private const int MaxLines = 8;

    private readonly UpkeepBook _book;
    private readonly AppSettings _settings;
    private readonly IUpkeepNotifier _notifier;
    private readonly TimeProvider _clock;
    private bool _isInCar;
    private string? _shown;

    public UpkeepReminder(UpkeepBook book, AppSettings settings, TripRecorder recorder, IUpkeepNotifier notifier, TimeProvider clock)
    {
        (_book, _settings, _notifier, _clock) = (book, settings, notifier, clock);
        book.Changed += Check;
        recorder.Changed += Check;  // mientras se maneja, cada vez que se guarda el viaje
    }

    /// <summary>El tablero está a la vista en Android Auto: lo que ya se avisó en el teléfono se avisa también ahí.</summary>
    public bool IsInCar
    {
        get => _isInCar;
        set
        {
            _isInCar = value;
            if (value)
            {
                Check();
            }
        }
    }

    /// <summary>Varias veces al día, aunque la app esté cerrada.</summary>
    public void CheckInBackground()
    {
        if (TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), _clock.LocalTimeZone).Hour is >= FirstHour and < LastHour)
        {
            Check();
        }
    }

    public void Check()
    {
        var due = _book.Due();
        var keys = due.Select(s => s.Key).ToHashSet();
        var (told, toldInCar) = (_settings.GetTold(inCar: false), _settings.GetTold(inCar: true));
        // Lo que ya se hizo se olvida: la próxima vez que toque se vuelve a avisar.
        Remember(inCar: false, told, told.Where(keys.Contains));
        Remember(inCar: true, toldInCar, toldInCar.Where(keys.Contains));
        if (due.Count == 0)
        {
            _notifier.Clear();
            _shown = null;
            return;
        }
        if (!_notifier.IsAllowed)
        {
            return;  // sin permiso no se vio: queda pendiente
        }
        var notice = Describe(due);
        string text = string.Join('\n', notice.Lines);
        if (keys.Any(k => !told.Contains(k) || (_isInCar && !toldInCar.Contains(k))))
        {
            _notifier.Show(notice, alert: true);
            Remember(inCar: false, told, keys);
            if (_isInCar)
            {
                Remember(inCar: true, toldInCar, keys);
            }
        }
        else if (text != _shown)
        {
            _notifier.Show(notice, alert: false);
        }
        _shown = text;
    }

    private void Remember(bool inCar, IReadOnlySet<string> before, IEnumerable<string> keys)
    {
        var now = keys.ToList();
        if (!before.SetEquals(now))
        {
            _settings.SetTold(inCar, now);
        }
    }

    private static UpkeepNotice Describe(IReadOnlyList<UpkeepStatus> due)
    {
        // Se cuentan partes, como en la lista: "Crucetas y manguito del cardán: revisar y engrasar" es una.
        string[] lines = [.. due.GroupBy(s => s.Item).Select(g => $"{g.Key.Name}: {string.Join(" y ", g.Select(s => UpkeepText.Lower(UpkeepText.Verb(s.Task.Kind))))}")];
        return lines.Length == 1 ? new("Toca mantenimiento", lines[0], lines)
            : new($"Tocan {lines.Length} mantenimientos", lines.Length == 2 ? $"{lines[0]} · {lines[1]}" : $"{lines[0]} · {lines[1]} y {lines.Length - 2} más",
                lines.Length <= MaxLines ? lines : [.. lines.Take(MaxLines - 1), $"y {lines.Length - MaxLines + 1} más"]);
    }
}
