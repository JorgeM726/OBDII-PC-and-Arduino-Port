using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.Upkeep;

namespace ObdReader.Mobile.Presentation.ViewModels;

/// <summary>Una cosa que se puede marcar como hecha.</summary>
public sealed partial class ServiceChoice(UpkeepStatus status) : ObservableObject
{
    public UpkeepStatus Status { get; } = status;

    public string Name { get; } = $"{status.Item.Name}: {UpkeepText.Lower(UpkeepText.Verb(status.Task.Kind))}";

    public string Every { get; } = UpkeepText.Every(status);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    public partial bool IsSelected { get; set; }

    /// <summary>Lo que lee TalkBack.</summary>
    public string Spoken => $"{Name}. {Every}. {(IsSelected ? "Marcada" : "Sin marcar")}";
}

public sealed class ServiceChoiceGroup(string title, IEnumerable<ServiceChoice> choices) : List<ServiceChoice>(choices)
{
    public string Title { get; } = title;
}

/// <summary>Anotar un mantenimiento: uno solo, o todo lo que se hizo en un servicio.</summary>
public sealed partial class ServiceFormViewModel : ObservableObject
{
    private readonly UpkeepBook _book;
    private readonly DrivingComputer _driving;
    private readonly IDialogService _dialogs;
    private readonly UpkeepStatus? _single;
    private readonly string _calculated;

    /// <param name="single">null para marcar varias.</param>
    internal ServiceFormViewModel(UpkeepBook book, DrivingComputer driving, IDialogService dialogs, UpkeepStatus? single)
    {
        (_book, _driving, _dialogs, _single) = (book, driving, dialogs, single);
        Today = book.Today.ToDateTime(TimeOnly.MinValue);
        Odometer = _calculated = book.Odometer?.ToString("0", CultureInfo.InvariantCulture) ?? string.Empty;
        Day = Today;
        Groups = single is not null ? [] : [.. book.Read().GroupBy(s => s.Item.Group).Select(g => new ServiceChoiceGroup(g.Key, g.Select(s => new ServiceChoice(s)
        {
            // Lo que ya toca, o casi, es lo más probable que se haya hecho.
            IsSelected = s.Check?.State is MaintenanceState.Due or MaintenanceState.Soon,
        })))];
        foreach (var choice in Choices)
        {
            choice.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ServiceChoice.IsSelected))
                {
                    Count();
                }
            };
        }
        Count();
    }

    public string Title => _single is null ? "Registrar un servicio" : UpkeepText.Noun(_single.Task.Kind);

    /// <summary>Qué se está anotando, si es una sola cosa.</summary>
    public string What => _single?.Item.Name ?? string.Empty;

    public bool IsMany => _single is null;

    public bool IsSingle => !IsMany;

    public IReadOnlyList<ServiceChoiceGroup> Groups { get; }

    private IEnumerable<ServiceChoice> Choices => Groups.SelectMany(g => g);

    public DateTime Today { get; }

    [ObservableProperty]
    public partial DateTime? Day { get; set; }

    [ObservableProperty]
    public partial string Odometer { get; set; }

    /// <summary>"Guardar 14".</summary>
    [ObservableProperty]
    public partial string SaveText { get; private set; } = "Guardar";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    /// <summary>Ya se guardó: la pantalla se cierra.</summary>
    public bool IsDone { get; private set; }

    partial void OnDayChanged(DateTime? value)
    {
        // Lo calculado es de hoy: en otra fecha el tablero marcaba menos.
        if (value != Today && Odometer == _calculated)
        {
            Odometer = string.Empty;
        }
        else if (value == Today && Odometer.Length == 0)
        {
            Odometer = _calculated;
        }
    }

    private void Count()
    {
        int count = Choices.Count(c => c.IsSelected);
        SaveText = _single is not null || count == 0 ? "Guardar" : $"Guardar {count}";
    }

    /// <summary>Marca lo que el manual pide en un servicio de esos km. "0" quita todas.</summary>
    [RelayCommand]
    private void SelectService(string kilometers)
    {
        double size = double.Parse(kilometers, CultureInfo.InvariantCulture);
        foreach (var choice in Choices)
        {
            choice.IsSelected = size > 0 && IntervalOf(choice.Status) is { } every && every <= size && size % every == 0;
        }
    }

    /// <summary>En el manual, 10,000 km van con 12 meses: lo que solo va por tiempo se acomoda así.</summary>
    private static double? IntervalOf(UpkeepStatus status) => status.Kilometers ?? status.Task.Months * 10_000 / 12.0;

    [RelayCommand]
    private async Task SaveAsync()
    {
        double? typed = TypedNumber.Parse(Odometer, odometer: true);
        var date = DateOnly.FromDateTime(Day ?? Today);
        List<UpkeepStatus> done = _single is not null ? [_single] : [.. Choices.Where(c => c.IsSelected).Select(c => c.Status)];
        Problem = done.Count == 0 ? "Marca al menos una cosa de la lista."
            : date > _book.Today ? "Esa fecha todavía no llega."
            : Odometer.Trim().Length > 0 && typed is not > 0 ? "No se entienden los kilómetros. Escribe solo el número, o déjalo vacío si no los sabes."
            : typed is { } km ? Contradiction(date, km) ?? string.Empty
            : string.Empty;
        // El tablero ya marcó eso: si la app calculaba menos para ese día, es que se manejó sin ella. No cuenta si después se volvió a ver el tablero.
        bool isLatest = _driving.TruckFills.LastSeen is not { Date: { } last } || date >= _book.DayOf(last);
        double? seen = typed is { } marked && Odometer != _calculated && isLatest && (_book.OdometerOn(date) is { } then ? marked > then : date == _book.Today) ? marked : null;
        if (HasProblem || (seen is { } far && !await IsSureAsync(_book, _dialogs, far)) || !await IsSureOfAgeAsync(done, date, typed, seen ?? _book.Odometer))
        {
            return;
        }
        // Primero lo que se hizo: si no, al subir los kilómetros se avisaría que toca justo esto.
        _book.Add(done.Select(s => new ServiceRecord(s.Key, date, typed)));
        if (seen is { } odometer)
        {
            _book.SeeOdometer(odometer, date);
        }
        IsDone = true;
    }

    /// <summary>De los llenados y las correcciones se sabe lo que marcaba el tablero otros días. null si no hay contradicción.</summary>
    private string? Contradiction(DateOnly date, double kilometers)
    {
        const double Margin = 1;  // el tablero solo marca enteros
        foreach (var (when, odometer) in _driving.TruckFills.Sightings)
        {
            var day = _book.DayOf(when);
            if ((day < date && odometer > kilometers + Margin) || (day > date && odometer < kilometers - Margin))
            {
                return $"No cuadra: el {TripPeriods.LongDay(day, _book.Today)} el tablero marcaba {FuelViewModel.Kilometers(odometer)}.";
            }
        }
        return null;
    }

    /// <summary>Algo recién anotado que ya sale vencido por kilómetros puede ser un número mal escrito: "6120" en vez de "61200".</summary>
    private async Task<bool> IsSureOfAgeAsync(IReadOnlyList<UpkeepStatus> done, DateOnly date, double? odometer, double? now)
    {
        double? driven = now - odometer;
        return done.Where(s => driven >= s.Kilometers && !(s.Last?.Date > date)).MaxBy(s => driven / s.Kilometers) is not { } worst || await _dialogs.ConfirmAsync(
            "Revisa los kilómetros", $"Con ese número, desde entonces van {UpkeepText.Kilometers(driven!.Value)}. {worst.Item.Name} quedaría como vencida.", accept: "Está bien", cancel: "Corregir");
    }

    /// <summary>Por qué el tablero no puede marcar eso ahora. null si sí.</summary>
    internal static string? WhyNot(FillBook fills, double odometer)
    {
        if (fills.Fills.LastOrDefault() is not { } last)
        {
            return null;
        }
        double driven = odometer - last.Odometer, measured = fills.Measured.Kilometers - last.MeasuredKilometers;
        return driven < 0 ? $"En el último llenado el tablero marcaba {FuelViewModel.Kilometers(last.Odometer)}, y no puede marcar menos."
            : FillFormViewModel.IsShort(driven, measured) ? $"En el último llenado marcaba {FuelViewModel.Kilometers(last.Odometer)} y la app ya midió {FuelViewModel.Kilometers(measured)} desde entonces." : null;
    }

    /// <summary>Un salto grande puede ser un número mal escrito.</summary>
    internal static async Task<bool> IsSureAsync(UpkeepBook book, IDialogService dialogs, double odometer) =>
        book.Odometer is not { } now || Math.Abs(odometer - now) <= FillBook.FarKilometers || await dialogs.ConfirmAsync(
            "Revisa los kilómetros", $"Son {UpkeepText.Kilometers(Math.Abs(odometer - now))} de diferencia con lo que calcula la app, {UpkeepText.Kilometers(now)}.", accept: "Está bien", cancel: "Corregir");
}
