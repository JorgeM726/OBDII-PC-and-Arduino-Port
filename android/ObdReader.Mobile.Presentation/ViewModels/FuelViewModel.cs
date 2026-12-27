using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Presentation.ViewModels;

public sealed partial class FuelOption(FuelKind kind, string name) : ObservableObject
{
    public FuelKind Kind { get; } = kind;

    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Un llenado en el historial.</summary>
/// <param name="Detail">"64,320 km · tanque lleno".</param>
/// <param name="Cost">"Q472.07". Vacío si no se escribió.</param>
/// <param name="Note">"36 km/gal desde el lleno anterior", o qué le falta.</param>
public sealed record FillRow(TankFill Fill, string Title, string Detail, string Gallons, string Cost, string Note);

/// <summary>Pantalla Combustible: el precio por galón, los llenados y lo que queda en el tanque.</summary>
public sealed partial class FuelViewModel : ObservableObject
{
    private const int GoodTanks = 5;
    private const int RecentFills = 5;

    // Se publican una vez por semana: basta con buscarlos una vez al día.
    private static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);

    private readonly AppSettings _settings;
    private readonly DrivingComputer _driving;
    private readonly IFuelPriceSource _source;
    private readonly IDialogService _dialogs;
    private readonly IReceiptReader _receipts;
    private readonly TimeProvider _clock;
    private DateTimeOffset _nextTry;
    private bool _wasApart, _showsAllFills;
    private double _margin;  // el que se mostraba antes de guardar un llenado

    public FuelViewModel(AppSettings settings, DrivingComputer driving, IFuelPriceSource source, IDialogService dialogs, IReceiptReader receipts, TimeProvider clock)
    {
        (_settings, _driving, _source, _dialogs, _receipts, _clock) = (settings, driving, source, dialogs, receipts, clock);
        foreach (var option in Kinds)
        {
            option.IsSelected = option.Kind == settings.FuelKind;
        }
        UpdatesPrice = settings.UpdatesPrice;
        IsThreeLiters = settings.IsThreeLiters;
        // Una fecha futura (cambió el reloj del teléfono) no debe dejarlo sin precio.
        _nextTry = settings.PricesChecked is { } last && last <= clock.GetUtcNow() ? last + CheckEvery : DateTimeOffset.MinValue;
        Refresh();
    }

    /// <summary>Cambió el precio o la calibración.</summary>
    public event Action? Changed;

    public IReadOnlyList<FuelOption> Kinds { get; } = [new(FuelKind.Diesel, "Diésel"), new(FuelKind.Regular, "Regular"), new(FuelKind.Super, "Súper")];

    public double? PricePerGallon => _settings.GetPrice(_settings.FuelKind);

    /// <summary>"Q33.00", o una raya.</summary>
    [ObservableProperty]
    public partial string PriceShown { get; private set; } = string.Empty;

    /// <summary>De dónde salió el precio y de cuándo es.</summary>
    [ObservableProperty]
    public partial string PriceSource { get; private set; } = string.Empty;

    /// <summary>Para la tarjeta del viaje: "Diésel a Q33.00 por galón".</summary>
    [ObservableProperty]
    public partial string PriceNote { get; private set; } = string.Empty;

    /// <summary>"Estimado, sin calibrar".</summary>
    [ObservableProperty]
    public partial string CalibrationNote { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string CalibrationState { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string FillsNote { get; private set; } = string.Empty;

    /// <summary>De 0 a 1.</summary>
    [ObservableProperty]
    public partial double FillsProgress { get; private set; }

    /// <summary>Los llenados, del más nuevo al más viejo: los últimos, o todos.</summary>
    public ObservableCollection<FillRow> Fills { get; } = [];

    /// <summary>"Ver los 12 llenados". Vacío si ya se ven todos.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMoreFills))]
    public partial string MoreFills { get; private set; } = string.Empty;

    public bool HasMoreFills => MoreFills.Length > 0;

    /// <summary>El llenado que se está escribiendo o corrigiendo.</summary>
    public FillFormViewModel? Form { get; private set; }

    /// <summary>Para el tablero del auto. null si no se sabe cuánto queda.</summary>
    public TankGauge? Gauge { get; private set; }

    /// <summary>Qué pasó con el último llenado.</summary>
    [ObservableProperty]
    public partial string FillMessage { get; private set; } = string.Empty;

    /// <summary>"11.5 a 13", en galones. Vacío si todavía no se puede estimar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTank))]
    [NotifyCanExecuteChangedFor(nameof(CorrectTankCommand))]
    public partial string TankLeft { get; private set; } = string.Empty;

    public bool HasTank => TankLeft.Length > 0;

    /// <summary>"Alcanza para unos 380 a 450 km", o qué falta para poder estimarlo.</summary>
    [ObservableProperty]
    public partial string TankNote { get; private set; } = string.Empty;

    /// <summary>"Capacidad: 20.1 gal".</summary>
    [ObservableProperty]
    public partial string TankCapacity { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string TankMessage { get; private set; } = string.Empty;

    /// <summary>Aviso si lo que se registre no se va a guardar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasApartNote))]
    public partial string ApartNote { get; private set; } = string.Empty;

    public bool HasApartNote => ApartNote.Length > 0;

    [ObservableProperty]
    public partial bool UpdatesPrice { get; set; }

    [ObservableProperty]
    public partial bool IsThreeLiters { get; private set; }

    partial void OnUpdatesPriceChanged(bool value)
    {
        if (value != _settings.UpdatesPrice)
        {
            _settings.UpdatesPrice = value;
            Refresh();
            if (value)
            {
                _nextTry = DateTimeOffset.MinValue;
                _settings.PricesChecked = null;  // si ahora no hay internet, que lo busque también la próxima vez que se abra la app
                _ = UpdatePricesAsync();
            }
        }
    }

    /// <summary>Se abrió la pantalla: lo que se dijo de un llenado anterior ya no viene al caso.</summary>
    public Task OnPageShownAsync()
    {
        FillMessage = TankMessage = string.Empty;
        _showsAllFills = false;
        RefreshFills();
        RefreshTank();  // cambia al manejar
        return UpdatePricesAsync();
    }

    /// <summary>Descarga los precios si toca.</summary>
    public async Task UpdatePricesAsync()
    {
        var now = _clock.GetUtcNow();
        if (!UpdatesPrice || now < _nextTry)
        {
            return;
        }
        _nextTry = now + RetryAfter;  // si no hay internet, otra vez en un rato
        var list = await _source.GetAsync();
        if (list is null || !UpdatesPrice)
        {
            return;  // sin internet, o escribió el suyo mientras se descargaba
        }
        _nextTry = now + CheckEvery;
        _settings.PricesChecked = now;
        foreach (var (kind, price) in list.Prices)
        {
            _settings.SetPrice(kind, price, list.Date);
        }
        Refresh();
    }

    [RelayCommand]
    private void SelectKind(FuelOption option)
    {
        foreach (var other in Kinds)
        {
            other.IsSelected = other == option;
        }
        _settings.FuelKind = option.Kind;
        Refresh();
    }

    [RelayCommand]
    private void SelectEngine(string liters)
    {
        IsThreeLiters = _settings.IsThreeLiters = liters == "3.0";
        _driving.RefreshFuel();
        Refresh();
    }

    [RelayCommand]
    private async Task WritePriceAsync()
    {
        double? price = await _dialogs.AskNumberAsync(
            "Precio por galón", $"¿A cuánto está el galón de {SelectedName.ToLowerInvariant()}, en quetzales?", "Guardar", "Cancelar", "33.00");
        if (price is > 0 and < 1000)
        {
            UpdatesPrice = _settings.UpdatesPrice = false;  // si no, la próxima descarga lo cambiaría
            _settings.SetPrice(_settings.FuelKind, price.Value, published: null);
            Refresh();
        }
    }

    // ------------------------------------------------------------------ llenados

    /// <summary>Deja listo <see cref="Form"/> para un llenado nuevo, o para corregir ese.</summary>
    public void OpenForm(FillRow? row = null) =>
        Form = new FillFormViewModel(_driving, _dialogs, _receipts, _clock, row?.Fill, PricePerGallon, saved => OnFillSaved(saved, row?.Fill));

    /// <param name="fill">null si se borró.</param>
    /// <param name="old">El que se corrigió. null si es nuevo.</param>
    private void OnFillSaved(TankFill? fill, TankFill? old)
    {
        var book = _driving.Fills;
        FillMessage = fill is null ? "Llenado borrado." : Outcome(fill, book);
        bool isPriceNew = fill?.Cost != old?.Cost || fill?.Gallons != old?.Gallons;
        if (!_driving.IsApart && isPriceNew && fill is { Gallons: { } gallons, Cost: { } cost } && fill == book.Fills[^1])
        {
            // Lo que se pagó es mejor precio que el publicado para lo que se maneje con este tanque.
            double paid = Math.Round(cost / gallons, 2);
            if (paid != PricePerGallon || UpdatesPrice)
            {
                FillMessage += $" El precio quedó en Q{paid.ToString("0.00", CultureInfo.InvariantCulture)} por galón, lo que pagaste{(UpdatesPrice ? ", y ya no se descarga solo" : string.Empty)}.";
                UpdatesPrice = _settings.UpdatesPrice = false;
                _settings.SetPrice(_settings.FuelKind, paid, published: null);
            }
        }
        Refresh();
    }

    private string Outcome(TankFill fill, FillBook book)
    {
        var (fulls, error) = (book.Fills.Where(f => f.IsFull && f != fill).ToList(), book.State.Error);
        string margin = error < _margin - 0.004 ? $" El margen bajó de {Percent(_margin)} a {Percent(error)}." : string.Empty;
        if (fulls.LastOrDefault(f => f.Date > fill.Date) is { } later)
        {
            // Uno olvidado: corrige el historial, no lo que queda ahora.
            var next = fulls.First(f => f.Date > fill.Date);
            string economyOfNext = book.KmPerLiter(next) is { } rate ? $" El tanque que terminó el {LongDay(next)} rindió {KmPerGallon(rate)}." : string.Empty;
            return $"Guardado con su fecha. Lo que queda se cuenta desde el lleno del {LongDay(later)}.{economyOfNext}{margin}";
        }
        bool isFirst = fulls.Count == 0;
        return !fill.IsFull ? isFirst ? "Guardado. Para saber cuánto queda hace falta un llenado completo." : "Guardado. Ya cuenta en lo que queda en el tanque."
            : isFirst ? "Guardado. Desde aquí se cuenta lo que queda; con el próximo llenado completo la app corrige su cálculo."
            : book.KmPerLiter(fill) is { } economy ? $"Guardado. Con el tanque anterior rindió {KmPerGallon(economy)}.{margin}"
            : fill.Gallons is null ? "Guardado."
            : "Guardado, pero el rendimiento con el tanque anterior no es creíble. ¿Faltó anotar un llenado? Agrégalo con su fecha.";
    }

    private string LongDay(TankFill fill) => TripPeriods.LongDay(DateOnly.FromDateTime(Local(fill.Date)), DateOnly.FromDateTime(Local(_clock.GetUtcNow())));

    private static string Percent(double share) => $"{share * 100:0} %";

    [RelayCommand]
    private void ShowAllFills()
    {
        _showsAllFills = true;
        RefreshFills();
    }

    private void RefreshFills()
    {
        var book = _driving.Fills;
        var today = DateOnly.FromDateTime(Local(_clock.GetUtcNow()));
        int shown = _showsAllFills ? book.Fills.Count : Math.Min(book.Fills.Count, RecentFills);
        Fills.Clear();
        foreach (var fill in book.Fills.Reverse().Take(shown))
        {
            var time = Local(fill.Date);
            Fills.Add(new FillRow(
                fill, $"{TripPeriods.Day(DateOnly.FromDateTime(time), today)}, {time:HH:mm}", $"{Kilometers(fill.Odometer)} · {(fill.IsFull ? "tanque lleno" : "parcial")}",
                fill.Gallons is { } gallons ? $"{gallons.ToString("0.###", CultureInfo.InvariantCulture)} gal" : "Faltan los galones",
                fill.Cost?.ToString("'Q'#,0.00", CultureInfo.InvariantCulture) ?? string.Empty,
                fill.Gallons is null ? "Toca para escribirlos." : book.KmPerLiter(fill) is { } economy ? $"{KmPerGallon(economy)} desde el lleno anterior" : string.Empty));
        }
        MoreFills = shown < book.Fills.Count ? $"Ver los {book.Fills.Count} llenados" : string.Empty;
    }

    private DateTime Local(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, _clock.LocalTimeZone).DateTime;

    private static string KmPerGallon(double kmPerLiter) => $"{kmPerLiter * DieselFuel.LitersPerGallon:0} km/gal";

    private static string Text(double number) => number.ToString("0.#", CultureInfo.InvariantCulture);

    internal static string Kilometers(double number) => number.ToString("#,0.#", CultureInfo.InvariantCulture) + " km";

    // ------------------------------------------------------------------ tanque

    [RelayCommand(CanExecute = nameof(HasTank))]
    private async Task CorrectTankAsync()
    {
        var book = _driving.Fills;
        var last = book.Fills[^1];
        double? odometer = await _dialogs.AskNumberAsync(
            "Corregir con el tablero", $"¿Cuántos kilómetros marca el tablero ahora? El total, no el parcial. En el último llenado marcaba {Kilometers(last.Odometer)}. Lo que manejaste sin la app también gastó.",
            "Guardar", "Cancelar", "120,350", odometer: true);
        if (odometer is not { } typed)
        {
            return;
        }
        double driven = typed - last.Odometer, measured = book.Measured.Kilometers - last.MeasuredKilometers;
        if (driven < 0 || FillFormViewModel.IsShort(driven, measured) || driven > FillBook.FarKilometers)
        {
            TankMessage = $"No se cambió: en el último llenado el tablero marcaba {Kilometers(last.Odometer)}" + (driven < 0 ? ", y no puede marcar menos."
                : driven > FillBook.FarKilometers ? $". Serían {Kilometers(driven)} con un solo tanque." : $" y la app ya midió {Kilometers(measured)} desde entonces.");
            return;
        }
        book.Check(typed, _clock.GetUtcNow());
        TankMessage = "Corregido.";
        RefreshTank();
        Changed?.Invoke();
    }

    [RelayCommand]
    private async Task WriteCapacityAsync()
    {
        double? gallons = await _dialogs.AskNumberAsync(
            "Capacidad del tanque", "¿Cuántos galones le caben? Está en el manual de tu camioneta. La 2.5 trae 20.1 o 18.2, según la versión.", "Guardar", "Cancelar", "20.1");
        if (gallons is null)
        {
            return;
        }
        bool credible = gallons is >= 10 and <= 40;
        if (credible)
        {
            _driving.Fills.Capacity = gallons.Value * DieselFuel.LitersPerGallon;
        }
        TankMessage = credible ? string.Empty : "Esa capacidad no parece de una camioneta. No se cambió.";
        RefreshTank();
        Changed?.Invoke();
    }

    /// <summary>También lo llama la lectura: baja mientras se maneja.</summary>
    internal void RefreshTank()
    {
        var (capacity, state) = (_driving.Fills.Capacity, _driving.Fills.State);
        TankCapacity = $"Capacidad: {Text(capacity / DieselFuel.LitersPerGallon)} gal";
        if (state.Tank is not { } tank)
        {
            TankLeft = string.Empty;
            TankNote = _driving.Fills.MissesFills ? "Van demasiados kilómetros desde el último llenado: falta anotar alguno. Agrégalo con su fecha, o anota el próximo completo."
                : "Tu camioneta no reporta el nivel. La app lo estima desde que anotas un llenado completo.";
            Gauge = null;
            return;
        }
        // Medio galón y diez km: más detalle sería fingir que se sabe. Lo mínimo se redondea hacia abajo.
        double Half(double liters, Func<double, double> round) => round(liters / DieselFuel.LitersPerGallon * 2) / 2;
        var (low, high) = (Half(tank.LitersLow, Math.Floor), Half(tank.LitersHigh, Math.Round));
        TankLeft = high > low ? $"{Text(low)} a {Text(high)}" : Text(low);
        double near = Math.Floor(tank.KilometersLow / 10) * 10, far = Math.Round(tank.KilometersHigh / 10) * 10;
        bool isUnknown = tank.KilometersHigh <= 0 && tank.LitersHigh > capacity * FuelLog.Reserve;
        string range = far <= 0 ? string.Empty : far > near ? $"{near:0} a {far:0}" : $"{near:0}";
        TankNote = (isUnknown ? "Falta manejar un poco con la app para saber para cuánto alcanza."
            : far <= 0 ? "Debería estar en la reserva. Guíate por la aguja del tablero."
            : $"Alcanza para unos {range} km antes de la reserva. Es un cálculo: manda la aguja del tablero.")
            + $" Puede fallar un {Percent(state.Error)}; cada llenado completo que anotes lo baja.";
        Gauge = new TankGauge(tank.LitersLow / capacity, tank.LitersHigh / capacity, TankLeft, range, IsLow: tank.LitersLow <= capacity * FuelLog.Reserve);
    }

    private string SelectedName => Kinds.First(k => k.IsSelected).Name;

    /// <summary>Vuelve a leer todo: cambió algo de aquí, o se pasó del simulador a la camioneta.</summary>
    public void Refresh()
    {
        if (_wasApart != _driving.IsApart)
        {
            _wasApart = _driving.IsApart;
            FillMessage = string.Empty;  // era del simulador, o de la camioneta
        }
        ApartNote = _wasApart ? "Ahora mismo no es la D-Max: lo que registres aquí se olvida al desconectar." : string.Empty;
        string shown = PricePerGallon?.ToString("'Q'0.00", CultureInfo.InvariantCulture) ?? "—";
        PriceShown = shown;
        PriceNote = PricePerGallon is null ? "Falta el precio del galón" : $"{SelectedName} a {shown} por galón";
        PriceSource = PricePerGallon is null
            ? UpdatesPrice ? "Todavía no hay precio. Se descarga cuando haya internet, o escríbelo tú." : "Todavía no hay precio. Escríbelo tú, o enciende la descarga."
            : _settings.GetPriceDate(_settings.FuelKind) is { } date
                ? $"Autoservicio en la capital. Ministerio de Energía y Minas, {TripPeriods.LongDay(date)}. Datos de livinginguatemala.com."
                : _driving.Fills.Fills.LastOrDefault() is { Cost: { } cost, Gallons: { } gallons } last && Math.Round(cost / gallons, 2) == PricePerGallon
                    ? $"Lo que pagaste el {LongDay(last)}." : "Precio escrito por ti.";

        // De lleno a lleno se compara un tanque: con el primer llenado solo se empieza a contar.
        var state = _driving.Fills.State;
        int tanks = state.Calibrations, fulls = _driving.Fills.Fills.Count(f => f.IsFull);
        _margin = state.Error;
        CalibrationNote = tanks == 0 ? "Estimado, sin calibrar" : $"Estimado, calibrado con {(tanks == 1 ? "1 tanque" : $"{tanks} tanques")}";
        CalibrationState = tanks == 0 ? "Sin calibrar" : tanks < GoodTanks ? "Mejorando" : "Calibrado";
        // La barra sigue al margen: vacía sin ningún lleno, completa cuando ya no puede bajar más.
        FillsProgress = fulls == 0 ? 0 : 0.1 + 0.9 * (FuelLog.UncalibratedError - state.Error) / (FuelLog.UncalibratedError - FuelLog.MinError);
        FillsNote = tanks > 0 ? $"{(tanks == 1 ? "1 tanque comparado" : $"{tanks} tanques comparados")} con lo que entró en la bomba. El cálculo puede fallar un {Percent(state.Error)}: mientras más tanques coincidan, menos."
            : fulls == 0 ? "Falta anotar el primer llenado completo."
            : fulls == 1 ? "El primer llenado ya cuenta. Con el próximo completo la app corrige su cálculo."
            : $"Hay {fulls} llenados completos, pero entre ellos la app leyó muy poco, o falta anotar alguno, para corregir su cálculo. Úsala durante un tanque entero.";
        RefreshFills();
        RefreshTank();
        Changed?.Invoke();
    }
}
