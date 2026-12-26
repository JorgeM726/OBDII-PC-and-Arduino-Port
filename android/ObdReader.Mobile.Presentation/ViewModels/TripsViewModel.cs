using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Presentation.ViewModels;

/// <param name="Title">"Hoy, 12:28".</param>
/// <param name="Detail">"2.4 km · 11 min".</param>
/// <param name="IsCurrent">Es el viaje que se está sumando.</param>
public sealed record TripRow(SavedTrip Trip, string Title, string Detail, string Economy, string Cost, bool IsCurrent);

/// <summary>Una semana o un mes, con sus totales.</summary>
public sealed class TripGroup(string title, string summary, IEnumerable<TripRow> rows) : ObservableCollection<TripRow>(rows)
{
    public string Title { get; } = title;

    public string Summary { get; private set; } = summary;

    /// <summary>Mismos viajes, con otros números: solo cambia lo que cambió, y la lista se queda donde estaba.</summary>
    public void Update(TripGroup fresh)
    {
        for (int i = 0; i < Count; i++)
        {
            if (this[i] != fresh[i])
            {
                this[i] = fresh[i];
            }
        }
        if (Summary != fresh.Summary)
        {
            Summary = fresh.Summary;
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Summary)));
        }
    }
}

public sealed record TripFact(string Name, string Value, string Unit, int Row = 0, int Column = 0);

/// <param name="Text">"Frenazo, de 60 a 20 km/h".</param>
public sealed record TripEventRow(string Time, string Text, bool IsBraking);

/// <summary>Un viaje abierto.</summary>
/// <param name="Map">La ruta. null si no se guardó.</param>
/// <param name="EventsTitle">"2 frenazos y 1 acelerón". Vacío si no se pueden conocer: el viaje es de antes de que se buscaran.</param>
public sealed record TripDetail(
    TripRow Row, string Subtitle, IReadOnlyList<TripFact> Facts, IReadOnlyList<TripChart> Charts, string Note, TripMap? Map, string EventsTitle, IReadOnlyList<TripEventRow> Events)
{
    public bool HasMap => Map is not null;

    public bool HasEvents => EventsTitle.Length > 0;
}

/// <summary>Los viajes guardados: la lista por semana o por mes, y el detalle de uno.</summary>
public sealed partial class TripsViewModel : ObservableObject
{
    private readonly TripStore _store;
    private readonly RouteStore _routes;
    private readonly RouteRecorder _route;
    private readonly TripRecorder _recorder;
    private readonly DrivingComputer _driving;
    private readonly IDialogService _dialogs;
    private readonly IShareService _share;
    private readonly TrafficLog _log;
    private readonly TimeProvider _clock;
    private const string MissingPermission = "Falta el permiso de ubicación precisa. Apaga y enciende esto para pedirlo otra vez, o dalo en los ajustes de Android, en los permisos de esta app.";

    private int _pages;
    private double _calibration = 1;  // la de la última vez que se leyó la lista
    private double _openedWith;

    public TripsViewModel(
        TripStore store, RouteStore routes, TripRecorder recorder, RouteRecorder route, DrivingComputer driving, IDialogService dialogs, IShareService share, TrafficLog log, TimeProvider clock)
    {
        (_store, _routes, _recorder, _route, _driving, _dialogs, _share, _log, _clock) = (store, routes, recorder, route, driving, dialogs, share, log, clock);
        SavesRoute = route.IsOn;
        RefreshRoute();
        recorder.Changed += () =>
        {
            if (_pages > 0)
            {
                Refresh();
            }
        };
    }

    [ObservableProperty]
    public partial bool IsMonthly { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<TripGroup> Groups { get; private set; } = [];

    /// <summary>Por qué no hay lista. Vacío si la hay.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial string EmptyText { get; private set; } = string.Empty;

    public bool IsEmpty => EmptyText.Length > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand), nameof(ShareCommand))]
    public partial TripDetail? Selected { get; private set; }

    /// <summary>Guardar la ruta con el GPS.</summary>
    [ObservableProperty]
    public partial bool SavesRoute { get; set; }

    [ObservableProperty]
    public partial string RouteNote { get; private set; } = string.Empty;

    /// <summary>"La camioneta reporta 4 % más que el GPS". Vacío si todavía no se sabe.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSpeedNote))]
    public partial string SpeedNote { get; private set; } = string.Empty;

    public bool HasSpeedNote => SpeedNote.Length > 0;

    [ObservableProperty]
    public partial bool HasRoutes { get; private set; }

    partial void OnSavesRouteChanged(bool value)
    {
        if (value != _route.IsOn)
        {
            _ = SwitchRouteAsync(value);
        }
    }

    private async Task SwitchRouteAsync(bool on)
    {
        if (!on)
        {
            _route.TurnOff();
        }
        else if (!await _route.TurnOnAsync())
        {
            SavesRoute = false;
            RouteNote = MissingPermission;
            return;
        }
        RefreshRoute();
    }

    private void RefreshRoute()
    {
        RouteNote = _route.IsOn && !_route.IsAllowed ? MissingPermission
            : _route.IsOn ? "Se guarda mientras se lee la camioneta, solo en este teléfono: no se sube ni va en el respaldo de Google."
            : "Usa el GPS para guardar por dónde fuiste. Se queda solo en este teléfono: no se sube ni va en el respaldo de Google.";
        SpeedNote = _route.SpeedRatio is not { } ratio ? string.Empty
            : Math.Abs(ratio - 1) < 0.005 ? "La velocidad que reporta la camioneta coincide con la del GPS."
            : $"La camioneta reporta {Math.Abs(1 / ratio - 1) * 100:0} % {(ratio < 1 ? "más" : "menos")} velocidad que el GPS.";
        try
        {
            HasRoutes = _routes.Any();
        }
        catch (SqliteException ex)
        {
            _log.Append("ERROR", $"No se pudieron leer las rutas: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task DeleteRoutesAsync()
    {
        if (!await _dialogs.ConfirmAsync("Borrar las rutas", "Se borra por dónde fue cada viaje. Los viajes, sus números y sus gráficas se quedan. No se puede deshacer.", accept: "Borrar", cancel: "Cancelar"))
        {
            return;
        }
        try
        {
            _routes.DeleteAll();
        }
        catch (SqliteException ex)
        {
            _log.Append("ERROR", $"No se pudieron borrar las rutas: {ex.Message}");
        }
        Selected = null;
        RefreshRoute();
    }

    partial void OnIsMonthlyChanged(bool value) => Refresh();

    /// <summary>La lista o un viaje está a la vista: se actualiza mientras se maneja. Se cuentan, porque al pasar de una a otra Android puede avisar
    /// de la que llega antes que de la que se va.</summary>
    public void OnPageShown()
    {
        _pages++;
        Refresh();
        RefreshRoute();
    }

    public void OnPageHidden() => _pages--;

    public void Refresh()
    {
        try
        {
            var now = _clock.GetUtcNow();
            var today = Local(now).Day;
            long? current = _recorder.Current;
            _calibration = _driving.TruckCalibration;
            Show([.. _store.List()
                .Where(t => t.Totals.Kilometers >= TripRecorder.MinKilometers)
                .GroupBy(t => TripPeriods.StartOf(Local(t.Start).Day, IsMonthly))
                .Select(g => new TripGroup(
                    TripPeriods.Title(g.Key, IsMonthly, today), Summarize([.. g]),
                    // El último sigue abierto hasta la próxima lectura, pero pasada media hora ya terminó.
                    g.Select(t => Describe(t, today, t.Id == current && now - t.End <= DrivingComputer.NewTripAfter))))]);
            EmptyText = Groups.Count > 0 ? string.Empty : "Todavía no hay viajes. Se guardan solos al leer En vivo con la D-Max, desde los primeros 100 metros.";
            if (Selected is { } open)
            {
                Selected = Groups.SelectMany(g => g).FirstOrDefault(r => r.Trip.Id == open.Row.Trip.Id) is not { } row ? null
                    : row == open.Row && _calibration == _openedWith ? open  // leer un viaje largo cuesta: solo si cambió
                    : Open(row);
            }
        }
        catch (SqliteException ex)
        {
            _log.Append("ERROR", $"No se pudieron leer los viajes: {ex.Message}");
            (Groups, Selected) = ([], null);
            EmptyText = "No se pudieron leer los viajes guardados. El detalle está en Más → Registro.";
        }
    }

    private void Show(IReadOnlyList<TripGroup> fresh)
    {
        bool same = Groups.Count == fresh.Count && Groups.Zip(fresh).All(
            pair => pair.First.Title == pair.Second.Title && pair.First.Select(r => r.Trip.Id).SequenceEqual(pair.Second.Select(r => r.Trip.Id)));
        if (!same)
        {
            Groups = fresh;
            return;
        }
        foreach (var (old, updated) in Groups.Zip(fresh))
        {
            old.Update(updated);
        }
    }

    public void Select(TripRow row)
    {
        try
        {
            Selected = Open(row);
        }
        catch (SqliteException ex)
        {
            _log.Append("ERROR", $"No se pudo leer el viaje: {ex.Message}");
        }
    }

    private bool HasSelection => Selected is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteAsync()
    {
        if (Selected is not { Row: var row } ||
            !await _dialogs.ConfirmAsync("Borrar viaje", $"{row.Title}: {row.Detail}. Se borra del teléfono y no se puede recuperar. Solo se conservan sus kilómetros y su consumo, para la cuenta del combustible.", accept: "Borrar", cancel: "Cancelar"))
        {
            return;
        }
        try
        {
            if (row.Trip.Id == _recorder.Current)
            {
                _driving.ForgetSavedTrip();  // si no, volvería a guardarse solo
            }
            _store.Delete(row.Trip.Id);
            _routes.Delete(row.Trip.Id);
            Selected = null;
        }
        catch (SqliteException ex)
        {
            _log.Append("ERROR", $"No se pudo borrar el viaje: {ex.Message}");
        }
        Refresh();
    }

    /// <summary>Un archivo CSV, para abrirlo en una hoja de cálculo.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task ShareAsync()
    {
        if (Selected is not { Row.Trip: var trip })
        {
            return;
        }
        try
        {
            await _share.ShareTextFileAsync("Viaje del lector OBD2", $"viaje-{Local(trip.Start).Time:yyyyMMdd-HHmm}.csv", ToCsv(trip, _store.Samples(trip.Id), _driving.TruckCalibration));
        }
        catch (Exception ex)
        {
            _log.Append("ERROR", $"No se pudo compartir el viaje: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------ textos

    private (DateOnly Day, DateTime Time) Local(DateTimeOffset moment)
    {
        var local = TimeZoneInfo.ConvertTime(moment, _clock.LocalTimeZone).DateTime;
        return (DateOnly.FromDateTime(local), local);
    }

    private double Gallons(SavedTrip trip) => trip.Totals.Liters * _calibration / DieselFuel.LitersPerGallon;

    private string Summarize(IReadOnlyList<SavedTrip> trips)
    {
        double km = trips.Sum(t => t.Totals.Kilometers), gallons = trips.Sum(Gallons);
        double cost = trips.Sum(t => Gallons(t) * (t.PricePerGallon ?? 0));
        string economy = Economy(km, gallons);
        return string.Join(" · ", new[] { $"{km.ToString("N1", LiveReader.Numbers)} km", economy, trips.All(t => t.PricePerGallon is not null) ? Money(cost) : string.Empty }.Where(t => t.Length > 0));
    }

    private TripRow Describe(SavedTrip trip, DateOnly today, bool isCurrent)
    {
        var start = Local(trip.Start);
        var time = LiveReader.Duration(trip.Totals.Seconds);
        return new TripRow(
            trip, $"{TripPeriods.Day(start.Day, today)}, {start.Time:HH:mm}", $"{trip.Totals.Kilometers.ToString("N1", LiveReader.Numbers)} km · {time.Shown} {time.Unit}",
            Economy(trip.Totals.Kilometers, Gallons(trip)), trip.PricePerGallon is { } price ? Money(Gallons(trip) * price) : string.Empty, isCurrent);
    }

    private static string Economy(double km, double gallons) =>
        gallons * DieselFuel.LitersPerGallon >= 0.02 ? $"{(km / gallons).ToString("N0", LiveReader.Numbers)} km/gal" : string.Empty;

    private static string Money(double amount) => amount.ToString("'Q'#,0.00", CultureInfo.InvariantCulture);

    private TripDetail Open(TripRow row)
    {
        var (trip, totals) = (row.Trip, row.Trip.Totals);
        _openedWith = _calibration;
        var (samples, events) = (_store.Samples(trip.Id), _store.Events(trip.Id));
        double gallons = Gallons(trip), hours = totals.Seconds / 3600;
        var (time, idle) = (LiveReader.Duration(totals.Seconds), LiveReader.Duration(totals.IdleSeconds));
        string Number(double value, int decimals) => value.ToString("N" + decimals, LiveReader.Numbers);
        TripFact[] facts =
        [
            new("Distancia", Number(totals.Kilometers, 1), "km"),
            new("Tiempo", time.Shown, time.Unit),
            new("Consumo promedio", row.Economy.Length > 0 ? Number(totals.Kilometers / gallons, 0) : LiveReader.NoValue, "km/gal"),
            new("Costo", row.Cost.Length > 0 ? row.Cost : LiveReader.NoValue, string.Empty),
            new("Combustible", Number(gallons, 2), "gal"),
            new("En ralentí", idle.Shown, idle.Unit),
            new("Velocidad promedio", Number(hours > 0 ? totals.Kilometers / hours : 0, 0), "km/h"),
            new("Velocidad máxima", Number(totals.MaxSpeed, 0), "km/h"),
            new("RPM máximas", Number(totals.MaxRpm, 0), "rpm"),
            new("Refrigerante máximo", trip.MaxCoolant is { } celsius ? Number(celsius, 0) : LiveReader.NoValue, "°C"),
        ];
        var (from, to) = ($"{Local(trip.Start).Time:HH:mm}", $"{Local(trip.End).Time:HH:mm}");
        return new TripDetail(
            row, $"{from} a {to}", [.. facts.Select((f, i) => f with { Row = i / 2, Column = i % 2 })], samples.Count < 2 ? [] : [.. Charts(samples, events, from, to)],
            samples.Count < 2 ? "Este viaje es de antes de que la app guardara sus gráficas." : !_driving.IsTruckCalibrated ? "Consumo y costo estimados, sin calibrar." : string.Empty,
            TripRoute.Build(Points(trip), samples, events), trip.KnowsEvents ? Count(events) : string.Empty,
            [.. events.Select(e => new TripEventRow(
                $"{Local(trip.Start.AddSeconds(e.Second)).Time:HH:mm}", $"{(e.IsBraking ? "Frenazo" : "Acelerón")}, de {e.SpeedBefore:0} a {e.SpeedAfter:0} km/h", e.IsBraking))]);
    }

    // La ruta es un extra: si su archivo falla, el viaje se abre igual.
    private IReadOnlyList<RoutePoint> Points(SavedTrip trip)
    {
        try
        {
            return _routes.Points(trip.Id, trip.Start);
        }
        catch (SqliteException ex)
        {
            _log.Append("ERROR", $"No se pudo leer la ruta: {ex.Message}");
            return [];
        }
    }

    private static string Count(IReadOnlyList<TripEvent> events)
    {
        int brakes = events.Count(e => e.IsBraking), starts = events.Count - brakes;
        string braking = brakes == 0 ? string.Empty : brakes == 1 ? "1 frenazo" : $"{brakes} frenazos";
        string accelerating = starts == 0 ? string.Empty : starts == 1 ? "1 acelerón" : $"{starts} acelerones";
        return events.Count == 0 ? "Sin frenazos ni acelerones" : string.Join(" y ", new[] { braking, accelerating }.Where(t => t.Length > 0));
    }

    private IEnumerable<TripChart> Charts(IReadOnlyList<TripSample> samples, IReadOnlyList<TripEvent> events, string from, string to)
    {
        var (bars, step) = TripCharts.Economy(samples, _calibration);
        if (bars.Count > 0)
        {
            // Una bajada larga da cientos de km/gal: que no aplaste al resto.
            double[] usual = [.. bars.Where(b => b < DieselFuel.MaxKmPerGallon).DefaultIfEmpty(DieselFuel.MaxKmPerGallon).Order()];
            double typical = usual[usual.Length / 2];
            string size = step < 1 ? $"{step * 1000:0} m" : $"{step:0} km";
            yield return new TripChart(
                $"Consumo cada {size}", "km/gal", [], bars, 0, TripCharts.RoundUp(Math.Min(bars.Max(), typical * 2.5)), "inicio", "fin");
        }
        foreach (var (title, unit, value, bottom) in new (string, string, Func<TripSample, double?>, double)[]
                 {
                     ("Velocidad", "km/h", s => s.Speed, 0), ("RPM", "rpm", s => s.Rpm, 0), ("Refrigerante", "°C", s => s.Coolant, double.NaN),
                 })
        {
            var points = TripCharts.Line(samples, value);
            if (points.Count > 1)
            {
                double low = double.IsNaN(bottom) ? Math.Floor(points.Min(p => p.Value) / 10) * 10 : bottom;
                double length = Math.Max(1, samples[^1].Second);
                yield return new TripChart(title, unit, points, [], low, Math.Max(low + 10, TripCharts.RoundUp(points.Max(p => p.Value))), from, to)
                {
                    Marks = title == "Velocidad" ? [.. events.Select(e => new ChartMark(Math.Min(1, e.Second / length), e.SpeedBefore, e.IsBraking))] : [],
                };
            }
        }
    }

    internal static string ToCsv(SavedTrip trip, IReadOnlyList<TripSample> samples, double calibration)
    {
        var text = new StringBuilder("hora_utc,segundo,velocidad_kmh,rpm,carga_pct,consumo_l_h_estimado,refrigerante_c,voltaje_v,riel_kpa,aire_g_s,aire_admision_c\r\n");
        foreach (var s in samples)
        {
            text.Append(CultureInfo.InvariantCulture, $"{trip.Start.AddSeconds(s.Second).UtcDateTime:yyyy-MM-ddTHH:mm:ssZ},{s.Second},{s.Speed:0},{s.Rpm:0},{s.Load:0.0},{s.LitersPerHour * calibration:0.000},{s.Coolant:0},{s.Volts:0.00},{s.Rail:0},{s.Air:0.00},{s.Intake:0}\r\n");
        }
        return text.ToString();
    }
}
