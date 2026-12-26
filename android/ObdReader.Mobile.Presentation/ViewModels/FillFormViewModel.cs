using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Receipts;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Presentation.ViewModels;

/// <summary>El formulario de un llenado: uno de ahora, uno de otro día que se olvidó anotar, o la corrección de uno guardado.</summary>
public sealed partial class FillFormViewModel : ObservableObject
{
    /// <summary>
    /// El tablero avanzó menos de lo que la app midió. No coinciden al metro, así que hasta un 10 % se acepta; y 1 km más, porque el tablero solo
    /// marca enteros.
    /// </summary>
    internal static bool IsShort(double driven, double measured) => driven + 1 < measured * 0.9;

    /// <summary>Nadie anda más con un solo tanque.</summary>
    internal const double FarKilometers = 3000;

    /// <summary>Al tanque le puede caber algo más de lo que dice el manual.</summary>
    private const double Overfill = 1.2;

    private readonly DrivingComputer _driving;
    private readonly IDialogService _dialogs;
    private readonly IReceiptReader _receipts;
    private readonly TimeProvider _clock;
    private readonly TankFill? _editing;
    private readonly DateTimeOffset _opened;
    private readonly double? _usualPrice;
    private readonly Action<TankFill?> _done;

    // Lo que había antes de leer una factura y lo que ella puso: si se lee otra, lo de la primera se va.
    private (string Gallons, string Cost, DateTime? Day, TimeSpan? Time) _typed, _filled;

    /// <param name="editing">null para uno nuevo.</param>
    /// <param name="done">Recibe el que quedó guardado, o null si se borró.</param>
    internal FillFormViewModel(DrivingComputer driving, IDialogService dialogs, IReceiptReader receipts, TimeProvider clock, TankFill? editing, double? usualPrice, Action<TankFill?> done)
    {
        (_driving, _dialogs, _receipts, _clock, _editing, _usualPrice, _done) = (driving, dialogs, receipts, clock, editing, usualPrice, done);
        Today = Local(clock.GetUtcNow()).Date;
        _opened = editing?.Date ?? clock.GetUtcNow();
        var when = Local(_opened);
        (Day, Time) = (when.Date, new TimeSpan(when.Hour, when.Minute, 0));
        IsFull = editing?.IsFull ?? true;
        Odometer = Text(editing?.Odometer, "0.#");
        Gallons = Text(editing?.Gallons, "0.###");
        Cost = Text(editing?.Cost, "0.00");
        RefreshHints();
    }

    public string Title => IsEditing ? "Corregir llenado" : "Registrar llenado";

    public bool IsEditing => _editing is not null;

    public DateTime Today { get; }

    // Los controles de fecha y hora los entregan así.
    [ObservableProperty]
    public partial DateTime? Day { get; set; }

    [ObservableProperty]
    public partial TimeSpan? Time { get; set; }

    [ObservableProperty]
    public partial string Odometer { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Gallons { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Cost { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KindNote))]
    public partial bool IsFull { get; set; }

    public string KindNote => IsFull ? "Hasta que cortó la pistola. Desde aquí se cuenta lo que queda." : "Se suma a lo que queda. Para corregir el consumo cuenta junto con el próximo completo.";

    /// <summary>Lo que marcaba el tablero en los llenados vecinos.</summary>
    [ObservableProperty]
    public partial string OdometerHint { get; private set; } = string.Empty;

    /// <summary>"Sale a Q33.00 por galón".</summary>
    [ObservableProperty]
    public partial string PriceHint { get; private set; } = string.Empty;

    /// <summary>Qué se leyó en la factura y qué hay que revisar.</summary>
    [ObservableProperty]
    public partial string ReceiptNote { get; private set; } = "Se lee en tu teléfono. La foto no se guarda ni se envía.";

    [ObservableProperty]
    public partial bool IsReadingReceipt { get; private set; }

    /// <summary>Por qué no se guardó. Vacío si no hay problema.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    /// <summary>Ya se guardó o se borró: la pantalla se cierra.</summary>
    public bool IsDone { get; private set; }

    partial void OnDayChanged(DateTime? value) => RefreshHints();

    partial void OnTimeChanged(TimeSpan? value) => RefreshHints();

    partial void OnGallonsChanged(string value) => RefreshHints();

    partial void OnCostChanged(string value) => RefreshHints();

    private DateTimeOffset When
    {
        get
        {
            var local = DateTime.SpecifyKind((Day ?? Today) + (Time ?? TimeSpan.Zero), DateTimeKind.Unspecified);
            // Sin tocar la fecha es el momento exacto, con sus segundos: lo que la app midió en ese minuto también cuenta.
            var shown = Local(_opened);
            return local == shown.Date + new TimeSpan(shown.Hour, shown.Minute, 0) ? _opened : new DateTimeOffset(local, _clock.LocalTimeZone.GetUtcOffset(local));
        }
    }

    private void RefreshHints()
    {
        var (before, after) = _driving.Fills.Around(When, _editing);
        OdometerHint = string.Join(" ", new[]
        {
            before is null ? "El total que marca el tablero, no el parcial." : $"El {Date(before)} marcaba {FuelViewModel.Kilometers(before.Odometer)}.",
            after is null ? string.Empty : $"El {Date(after)}, {FuelViewModel.Kilometers(after.Odometer)}.",
        }.Where(t => t.Length > 0));
        var (gallons, cost) = (TypedNumber.Parse(Gallons), TypedNumber.Parse(Cost));
        PriceHint = gallons is not > 0 ? "Opcional. Con él se calcula lo que cuesta cada viaje."
            : cost is > 0 ? $"Sale a {Money(cost.Value / gallons.Value)} por galón."
            : _usualPrice is { } price ? $"Opcional. A {Money(price)} por galón serían {Money(price * gallons.Value)}." : "Opcional. Con él se calcula lo que cuesta cada viaje.";
    }

    // ------------------------------------------------------------------ factura

    /// <summary>Llena galones, costo y fecha con la foto de la factura. Los kilómetros no vienen en ella.</summary>
    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ReadReceiptAsync(string source, CancellationToken cancel)
    {
        string? photo = null;
        try
        {
            photo = await _receipts.GetPhotoAsync(camera: source == "camera");
            if (photo is null || cancel.IsCancellationRequested)
            {
                return;
            }
            (IsReadingReceipt, ReceiptNote) = (true, "Leyendo la factura…");
            var receipt = await ReceiptScanner.ScanAsync(_receipts, photo, DateOnly.FromDateTime(Today), _usualPrice, cancel);
            if (!IsDone)
            {
                ReceiptNote = receipt is null ? "No encontré texto en la foto. Acércate a la factura y busca buena luz." : Fill(receipt);
            }
        }
        catch (OperationCanceledException)
        {
            ReceiptNote = string.Empty;  // se salió de la pantalla
        }
        catch (Exception ex)
        {
            ReceiptNote = $"No se pudo leer la foto: {ex.Message}";
        }
        finally
        {
            IsReadingReceipt = false;
            if (photo is not null)
            {
                _receipts.Discard(photo);
            }
        }
    }

    /// <returns>Qué se llenó y qué falta. Lo que no se leyó con seguridad se queda como estaba.</returns>
    private string Fill(Receipt receipt)
    {
        _typed = (Gallons == _filled.Gallons ? _typed.Gallons : Gallons, Cost == _filled.Cost ? _typed.Cost : Cost, Day == _filled.Day ? _typed.Day : Day, Time == _filled.Time ? _typed.Time : Time);
        Gallons = receipt.Gallons is null ? _typed.Gallons : Text(receipt.Gallons, "0.###");
        Cost = receipt.Total is null ? _typed.Cost : Text(receipt.Total, "0.00");
        bool isToday = receipt.Date == DateOnly.FromDateTime(Today);
        Day = receipt.Date?.ToDateTime(TimeOnly.MinValue) ?? _typed.Day;
        // El reloj de la bomba puede ir adelantado: una hora que no ha llegado no se podría guardar.
        Time = receipt.Time?.ToTimeSpan() is { } time && !(isToday && time > Local(_clock.GetUtcNow()).TimeOfDay) ? time : _typed.Time;
        _filled = (Gallons, Cost, Day, Time);

        bool hasDiscount = receipt.Total < receipt.Gallons * receipt.Price - 1;
        string read = receipt.Gallons is not null ? $"Leí {Gallons} galones a {Money(receipt.Price!.Value)}, {Money(receipt.Total!.Value)} en total{(hasDiscount ? " con el descuento" : string.Empty)}."
            : receipt.Total is not null ? $"Leí el costo, {Money(receipt.Total.Value)}, pero no los galones con seguridad. Escríbelos, o toma la foto más de cerca."
            : "No pude leer los galones y el costo con seguridad. Escríbelos, o toma la foto más de cerca, derecha y con buena luz.";
        string when = receipt.Date is not { } date ? " La fecha no se leyó: revísala."
            : receipt.HasOtherDates ? $" La factura trae más de una fecha y puse {Numeric(date)}: revísala."
            : isToday ? string.Empty
            : $" Es del {Numeric(date)}{(receipt.Time is null ? ": revisa la hora" : string.Empty)}.";
        return $"{read}{when}{(receipt.Gallons is null ? string.Empty : " Compara con la factura y escribe los kilómetros.")}";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Problem = string.Empty;
        var (odometer, gallons, cost) = (TypedNumber.Parse(Odometer, odometer: true), TypedNumber.Parse(Gallons), TypedNumber.Parse(Cost));
        double capacity = _driving.Fills.Capacity / DieselFuel.LitersPerGallon;
        Problem = When > _clock.GetUtcNow() ? "Esa fecha todavía no llega."
            : odometer is not > 0 ? "Escribe los kilómetros que marcaba el tablero."
            : gallons is not > 0 ? "Escribe cuántos galones cargaste."
            : gallons > capacity * Overfill ? $"Al tanque le caben {capacity:0.#} galones. Si le caben más, cambia la capacidad en Combustible."
            : Cost.Trim().Length > 0 && cost is not > 0 ? "No se entiende el costo. Escribe solo el número, como 472.07, o déjalo vacío."
            : string.Empty;
        if (HasProblem)
        {
            return;
        }
        // La fecha manda: lo que la app llevaba medido entonces sale de los viajes guardados.
        var measured = _editing is { } same && same.Date == When ? (same.MeasuredKilometers, same.MeasuredLiters) : _driving.MeasuredAt(When);
        var fill = _driving.Fills.Fit(new TankFill(When, odometer!.Value, gallons, cost, IsFull, measured.Item1, measured.Item2), _editing);
        var (before, after) = _driving.Fills.Around(When, _editing);
        Problem = Gap(before, fill) ?? Gap(fill, after) ?? string.Empty;
        if (HasProblem || (Doubt(fill, before) is { } doubt && !await _dialogs.ConfirmAsync("Revisa los números", doubt, accept: "Está bien", cancel: "Corregir")))
        {
            return;
        }
        _driving.Fills.Put(fill, _editing);
        Finish(fill);
    }

    /// <summary>Por qué esos dos no pueden ir seguidos. null si está bien.</summary>
    private string? Gap(TankFill? first, TankFill? second)
    {
        if (first is null || second is null)
        {
            return null;
        }
        double driven = second.Odometer - first.Odometer, measured = second.MeasuredKilometers - first.MeasuredKilometers;
        return driven < 0 ? $"No cuadra con los kilómetros: el {Date(first)} marcaba {FuelViewModel.Kilometers(first.Odometer)} y el {Date(second)}, {FuelViewModel.Kilometers(second.Odometer)}."
            : IsShort(driven, measured) ? $"Entre el {Date(first)} y el {Date(second)} la app midió {FuelViewModel.Kilometers(measured)}, y con estos números serían {FuelViewModel.Kilometers(driven)}."
            : null;
    }

    /// <summary>Algo que puede estar bien, pero parece un número mal escrito. null si no hay nada.</summary>
    private string? Doubt(TankFill fill, TankFill? before)
    {
        double? price = fill.Cost / fill.Gallons;
        return before is not null && fill.Odometer - before.Odometer > FarKilometers ? $"Son {FuelViewModel.Kilometers(fill.Odometer - before.Odometer)} desde el llenado anterior."
            : _driving.Fills.Fills.Any(f => f != _editing && f.Odometer == fill.Odometer) ? $"Ya hay un llenado con {FuelViewModel.Kilometers(fill.Odometer)}. Si es el mismo, tócalo en la lista para corregirlo."
            : price is < 10 or > 100 ? $"El galón sale a {Money(price.Value)}."
            : null;
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_editing is { } fill && await _dialogs.ConfirmAsync(
            "Borrar llenado", $"El del {Date(fill)}, con {FuelViewModel.Kilometers(fill.Odometer)}. Se vuelve a calcular lo que queda y la calibración sin él.", accept: "Borrar", cancel: "Cancelar"))
        {
            _driving.Fills.Remove(fill);
            Finish(null);
        }
    }

    private void Finish(TankFill? fill)
    {
        IsDone = true;
        _done(fill);
    }

    private DateTime Local(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, _clock.LocalTimeZone).DateTime;

    private string Date(TankFill fill) => TripPeriods.LongDay(DateOnly.FromDateTime(Local(fill.Date)), DateOnly.FromDateTime(Today));

    private static string Numeric(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Text(double? number, string format) => number?.ToString(format, CultureInfo.InvariantCulture) ?? string.Empty;

    private static string Money(double amount) => amount.ToString("'Q'#,0.00", CultureInfo.InvariantCulture);
}
