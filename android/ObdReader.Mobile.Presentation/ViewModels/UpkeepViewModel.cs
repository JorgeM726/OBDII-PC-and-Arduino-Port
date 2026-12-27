using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.Upkeep;
using ObdReader.Mobile.Presentation.Vehicles;

namespace ObdReader.Mobile.Presentation.ViewModels;

/// <summary>Una revisión, como se ve en la lista y en su pantalla.</summary>
/// <param name="Action">"Revisar" o "Cambiar".</param>
/// <param name="Every">"Cada 5,000 km o 6 meses".</param>
/// <param name="Left">"Faltan 3,200 km o 4 meses", o que no hay registro.</param>
/// <param name="Last">"La última vez: 12 de agosto, 61,200 km".</param>
/// <param name="Progress">De 0 a 1, para la barra.</param>
/// <param name="HasBar">false si depende de una luz del tablero.</param>
public sealed record UpkeepRow(UpkeepStatus Status, string Name, string Action, string Every, string Left, string Last, double Progress, bool HasBar, bool IsDue)
{
    public string Done => UpkeepText.Done(Status.Task.Kind);

    /// <summary>Hay algo que contar. Si no, en su pantalla basta con decir que no hay registro.</summary>
    public bool HasLeft => HasBar && Status.Last is not null;

    /// <summary>Lo que lee TalkBack en vez de la barra.</summary>
    public string Spoken => $"{Name}, {UpkeepText.Lower(Action)}. {Left}";
}

/// <param name="Title">"Vencidas", "Pronto", o la parte de la camioneta.</param>
public sealed class UpkeepGroup(string title, IEnumerable<UpkeepRow> rows) : ObservableCollection<UpkeepRow>(rows)
{
    public string Title { get; } = title;

    public bool IsLike(UpkeepGroup other) => Title == other.Title && this.Select(r => r.Status.Item).SequenceEqual(other.Select(r => r.Status.Item));

    /// <summary>Las mismas partes, con otros números: solo cambia lo que cambió, y la lista se queda donde estaba.</summary>
    public void Update(UpkeepGroup fresh)
    {
        for (int i = 0; i < Count; i++)
        {
            if (this[i] != fresh[i])
            {
                this[i] = fresh[i];
            }
        }
    }
}

/// <param name="Title">"Cambio".</param>
/// <param name="Detail">"12 de agosto, 61,200 km".</param>
public sealed record ServiceRow(ServiceRecord Record, string Title, string Detail);

/// <param name="Number">"1".</param>
public sealed record UpkeepStep(string Number, string Text);

/// <summary>Una parte abierta: cómo va, cómo se revisa y qué se le ha hecho.</summary>
/// <param name="Pages">"En tu manual: página 6-20". Vacío si no lo explica.</param>
public sealed record UpkeepDetail(
    UpkeepItem Item, IReadOnlyList<UpkeepRow> Tasks, IReadOnlyList<UpkeepStep> Steps, string Pages, IReadOnlyList<ServiceRow> History)
{
    public bool HasHelp => HasSteps || HasCare || HasPages;

    public bool HasSteps => Steps.Count > 0;

    public bool HasCare => Item.Care.Length > 0;

    public bool HasPages => Pages.Length > 0;

    public bool HasHistory => History.Count > 0;
}

/// <summary>Cómo se maneja la camioneta: acorta algunos intervalos.</summary>
public sealed partial class RoadOption(UpkeepBook book, Roads road, string name) : ObservableObject
{
    public string Name { get; } = name;

    public bool IsOn
    {
        get => book.Roads.HasFlag(road);
        set
        {
            if (value != IsOn)
            {
                book.Roads = value ? book.Roads | road : book.Roads & ~road;
                OnPropertyChanged();
            }
        }
    }
}

/// <summary>Mantenimiento: qué toca, qué está vencido, cómo se hace y qué se ha hecho.</summary>
public sealed partial class UpkeepViewModel : ObservableObject
{
    private readonly UpkeepBook _book;
    private readonly DrivingComputer _driving;
    private readonly UpkeepReminder _reminder;
    private readonly IUpkeepNotifier _notifier;
    private readonly IDialogService _dialogs;
    private int _pages;

    public UpkeepViewModel(UpkeepBook book, DrivingComputer driving, TripRecorder recorder, UpkeepReminder reminder, IUpkeepNotifier notifier, IDialogService dialogs)
    {
        (_book, _driving, _reminder, _notifier, _dialogs) = (book, driving, reminder, notifier, dialogs);
        Roads =
        [
            new(book, Upkeep.Roads.Dust, "Caminos con polvo"), new(book, Upkeep.Roads.Rough, "Caminos malos o de piedra"),
            new(book, Upkeep.Roads.ShortTrips, "Muchos viajes cortos"), new(book, Upkeep.Roads.Cold, "Mucho frío, o sal en la carretera"),
        ];
        book.Changed += OnReturned;
        recorder.Changed += OnReturned;  // mientras se maneja
        Refresh();
    }

    public IReadOnlyList<RoadOption> Roads { get; }

    public bool Is4x4
    {
        get => _book.Is4x4;
        set
        {
            if (value != _book.Is4x4)
            {
                _book.Is4x4 = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>"2 vencidas · 3 pronto".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasDue { get; private set; }

    /// <summary>"4x4 · Caminos con polvo".</summary>
    [ObservableProperty]
    public partial string TruckNote { get; private set; } = string.Empty;

    /// <summary>"64,820 km", o una raya.</summary>
    [ObservableProperty]
    public partial string Odometer { get; private set; } = string.Empty;

    /// <summary>"Corregir", o "Escribir" si nunca se ha escrito.</summary>
    [ObservableProperty]
    public partial string OdometerAction { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string OdometerNote { get; private set; } = string.Empty;

    /// <summary>Lo vencido, lo que toca pronto, y lo demás por parte de la camioneta.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<UpkeepGroup> Groups { get; private set; } = [];

    [ObservableProperty]
    public partial UpkeepDetail? Selected { get; private set; }

    /// <summary>Android no deja avisar.</summary>
    [ObservableProperty]
    public partial bool IsMuted { get; private set; }

    /// <summary>El formulario de lo que se hizo.</summary>
    public ServiceFormViewModel? Form { get; private set; }

    /// <summary>La lista, una parte o el formulario están a la vista. Se cuentan: al pasar de una a otra, la que llega avisa antes que la que se va.</summary>
    public void OnPageShown()
    {
        _pages++;
        Refresh();
    }

    public void OnPageHidden() => _pages--;

    /// <summary>Se volvió a la app, o cambió algo: puede ser otro día, haber más kilómetros, o haberse encendido los avisos.</summary>
    public void OnReturned()
    {
        if (_pages > 0)
        {
            Refresh();
        }
    }

    public void Refresh()
    {
        var all = _book.Read();
        var rows = all.GroupBy(s => s.Item).Select(g => Describe(MostUrgent(g))).ToList();
        int due = rows.Count(r => r.IsDue), soon = rows.Count(IsSoon), unknown = _book.Unknown, known = rows.Count(r => r.Status.Check is not null);
        HasDue = due > 0;
        Summary = known == 0 ? "Sin registro todavía"
            : due + soon == 0 ? unknown > 0 ? $"Nada vencido · {unknown} sin registro" : "Al día"
            : string.Join(" · ", new[] { due > 0 ? due == 1 ? "1 vencida" : $"{due} vencidas" : null, soon > 0 ? $"{soon} pronto" : null }.OfType<string>());
        UpkeepGroup[] groups =
        [
            .. new UpkeepGroup[]
            {
                new("Vencidas", rows.Where(r => r.IsDue).OrderByDescending(r => r.Status.Check!.Progress)),
                new("Pronto", rows.Where(IsSoon).OrderByDescending(r => r.Progress)),
            }.Where(g => g.Count > 0),
            .. rows.Where(r => !r.IsDue && !IsSoon(r)).GroupBy(r => r.Status.Item.Group).Select(g => new UpkeepGroup(g.Key, g)),
        ];
        if (groups.Length == Groups.Count && groups.Zip(Groups).All(pair => pair.First.IsLike(pair.Second)))
        {
            foreach (var (old, fresh) in Groups.Zip(groups))
            {
                old.Update(fresh);
            }
        }
        else
        {
            Groups = groups;
        }
        Odometer = _book.Odometer is { } km ? UpkeepText.Kilometers(km) : "—";
        OdometerAction = _book.Odometer is null ? "Escribir" : "Corregir";
        OdometerNote = _book.Odometer is null ? "Escribe lo que marca el tablero para contar los kilómetros. Sin eso, solo se cuenta el tiempo."
            : "Calculado con tu último llenado y lo que la app ha medido. Si manejaste sin ella, corrígelo.";
        TruckNote = string.Join(" · ", Roads.Where(r => r.IsOn).Select(r => r.Name).DefaultIfEmpty("Uso normal").Prepend(Is4x4 ? "4x4" : "4x2"));
        IsMuted = !_notifier.IsAllowed;
        if (Selected is { } open)
        {
            Open(open.Item);
        }
    }

    /// <summary>De una parte con varias revisiones, la que toca primero. Si ya toca más de una, la misma que dice el aviso.</summary>
    private static UpkeepStatus MostUrgent(IGrouping<UpkeepItem, UpkeepStatus> statuses) =>
        UpkeepBook.DueOf(statuses).MaxBy(s => s.Check!.Progress) ?? statuses.OrderByDescending(s => s.Check?.State ?? (MaintenanceState)(-1)).ThenByDescending(s => s.Check?.Progress ?? -1).ThenByDescending(s => s.Last?.Date).First();

    private static bool IsSoon(UpkeepRow row) => row.Status.Check?.State == MaintenanceState.Soon;

    private UpkeepRow Describe(UpkeepStatus status) => new(
        status, status.Item.Name, UpkeepText.Verb(status.Task.Kind), UpkeepText.Every(status),
        status.Check is { } check ? UpkeepText.Left(check)
            : status.Task.Cue.Length > 0 ? status.Task.Cue
            : status.Last is null ? $"Sin registro · {UpkeepText.Lower(UpkeepText.Every(status))}"
            : status.Last.Odometer is null ? "Esto va solo por kilómetros, y ese registro no los tiene"
            : "Falta saber qué marca el tablero para contar",
        status.Last is { } last ? $"La última vez: {UpkeepText.When(last, _book.Today)}" : "Sin registro",
        Math.Min(1, status.Check?.Progress ?? 0), HasBar: status.Task.Cue.Length == 0, status.IsDue);

    public void Select(UpkeepRow row) => Open(row.Status.Item);

    private void Open(UpkeepItem item)
    {
        var keys = item.Tasks.ToDictionary(item.KeyOf);
        Selected = new UpkeepDetail(
            item, [.. _book.Read().Where(s => s.Item == item).Select(Describe)], [.. item.Steps.Select((s, i) => new UpkeepStep($"{i + 1}", s))],
            item.Pages.Length == 0 ? string.Empty : $"En tu manual: {(item.Pages.Contains(' ') ? "páginas" : "página")} {item.Pages}",
            [.. _book.Records.Where(r => keys.ContainsKey(r.Task)).Reverse().Select(r => new ServiceRow(r, UpkeepText.Noun(keys[r.Task].Kind), UpkeepText.When(r, _book.Today)))]);
    }

    /// <summary>Deja listo <see cref="Form"/>.</summary>
    /// <param name="row">Lo que se hizo. null para marcar varias cosas juntas.</param>
    public void OpenForm(UpkeepRow? row = null) => Form = new ServiceFormViewModel(_book, _driving, _dialogs, row?.Status);

    [RelayCommand]
    private async Task DeleteAsync(ServiceRow row)
    {
        if (await _dialogs.ConfirmAsync("Borrar del historial", $"{row.Title} del {row.Detail}. Se vuelve a contar desde la vez anterior.", accept: "Borrar", cancel: "Cancelar"))
        {
            _book.Remove(row.Record);
        }
    }

    [RelayCommand]
    private async Task CorrectOdometerAsync()
    {
        double? typed = await _dialogs.AskNumberAsync(
            "Kilómetros del tablero", $"¿Cuántos kilómetros marca el tablero ahora? El total, no el parcial.{(_book.Odometer is { } km ? $" La app calcula {UpkeepText.Kilometers(km)}." : string.Empty)}",
            "Guardar", "Cancelar", "120,350", odometer: true);
        if (typed is not > 0)
        {
            return;
        }
        if (ServiceFormViewModel.WhyNot(_driving.TruckFills, typed.Value) is { } problem)
        {
            OdometerNote = $"No se cambió. {problem}";
        }
        else if (await ServiceFormViewModel.IsSureAsync(_book, _dialogs, typed.Value))
        {
            _book.SeeOdometer(typed.Value, _book.Today);
        }
    }

    [RelayCommand]
    private async Task AllowNoticesAsync()
    {
        await _notifier.RequestAsync();
        IsMuted = !_notifier.IsAllowed;
        if (!IsMuted)
        {
            _reminder.Check();  // lo que ya tocaba
        }
    }
}
