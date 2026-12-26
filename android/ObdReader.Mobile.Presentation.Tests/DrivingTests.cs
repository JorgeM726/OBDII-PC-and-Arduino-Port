using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.Vehicles;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>Consumo, marcha, viaje y combustible, con una D-Max simulada y un reloj que la prueba adelanta.</summary>
public class DrivingTests
{
    private static async Task<(TestApp App, FakeClock Clock)> ConnectAsync(UiThread ui, Dictionary<string, string>? saved = null, ConnectionKind kind = ConnectionKind.BluetoothClassic)
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, saved: saved, clock: clock) { RealVehicleIsTruck = true };
        await app.ConnectAsync(kind);
        return (app, clock);
    }

    private static LiveCard Card(TestApp app, Computed computed) =>
        app.Live.Views.SelectMany(v => v.Cards).First(c => c.Computed == computed);

    private static string Text(TestApp app, Computed computed) => $"{Card(app, computed).Shown} {Card(app, computed).Unit}".Trim().Replace('\u202F', ' ');

    /// <summary>Maneja ese tiempo leyendo una vuelta por segundo.</summary>
    internal static async Task DriveAsync(TestApp app, FakeClock clock, int seconds, Action<int>? each = null)
    {
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        for (int i = 0; i < seconds; i++)
        {
            long before = app.Session.Log.ReadFrom(0).NextPosition;
            await TestApp.WaitUntilAsync(() => Turns(app, before) >= 2, "una vuelta");  // la que iba a medias y una completa
            each?.Invoke(i);
            if (i < seconds - 1)
            {
                clock.Advance(TimeSpan.FromSeconds(1));  // después de la última no: según en qué vaya la lectura, contaría o no
            }
        }
        app.Live.StopCommand.Execute(null);
        await reading;
    }

    private static int Turns(TestApp app, long since) => app.Session.Log.ReadFrom(since).Lines.Count(l => l.EndsWith(">> 0104"));

    [Fact]
    public Task A_full_lap_learns_the_gearbox_and_adds_up_the_trip() => UiThread.RunAsync(async ui =>
    {
        var (app, clock) = await ConnectAsync(ui);
        app.Show("Manejo");
        Assert.Equal("— midiendo", Text(app, Computed.Gear));
        Assert.Equal("0.0 km", Text(app, Computed.Distance));
        var gears = new List<string>();
        var consumption = new List<string>();
        await DriveAsync(app, clock, 120, _ =>
        {
            gears.Add(Text(app, Computed.Gear));
            consumption.Add(Text(app, Computed.Consumption));
        });

        Assert.Equal(28, app.Live.Pids.Count);  // se reconoce como D-Max
        Assert.EndsWith("gal/h", consumption[5]);                 // en ralentí
        Assert.Equal("5.ª estimada", gears[80]);                  // en crucero
        Assert.Matches("^4[0-9] km/gal$", consumption[80]);       // 90 km/h con 41 % de carga
        Assert.Equal("200 km/gal", consumption[98]);              // en bajada, sin inyectar
        Assert.InRange(app.Driving.Trip.Kilometers, 1.97, 2.01);  // el recorrido simulado mide 1.997 km
        Assert.Equal("1 min", Text(app, Computed.TripTime));      // 119 s
        Assert.Equal("90 km/h", Text(app, Computed.MaxSpeed));
        Assert.Contains("°C", Text(app, Computed.MaxCoolant));
        Assert.InRange(app.Driving.AverageKmPerGallon!.Value, 25, 60);
        Assert.Equal(app.Driving.AverageKmPerGallon!.Value.ToString("0"), app.Live.TripAverage);
        Assert.Equal("Estimado, sin calibrar. Falta el precio del galón", app.Live.FuelNote);
        Assert.Equal("—", app.Live.TripCost);

        // Al detener, lo del momento se queda en pantalla, en gris; y todo queda guardado para la próxima vez.
        var again = new TestApp(ui, saved: app.Saved, clock: clock);
        Assert.Equal(Text(app, Computed.Distance), Text(again, Computed.Distance));
        Assert.Equal(app.Live.TripAverage, again.Live.TripAverage);
        Assert.True(again.Driving.KnowsGearbox);
        Assert.Equal("—", Text(again, Computed.Gear));
    });

    [Fact]
    public Task A_long_stop_starts_another_trip_and_a_short_one_does_not() => UiThread.RunAsync(async ui =>
    {
        var (app, clock) = await ConnectAsync(ui);
        app.Show("Viaje");
        Assert.True(app.Live.SelectedView.IsTrip);
        clock.Advance(TimeSpan.FromSeconds(60));  // a mitad del crucero
        await DriveAsync(app, clock, 10);
        double first = app.Driving.Trip.Kilometers;
        Assert.InRange(first, 0.2, 0.25);
        clock.Advance(TimeSpan.FromSeconds(720));  // seis recorridos: vuelve al crucero, 12 minutos después
        await DriveAsync(app, clock, 10);
        Assert.InRange(app.Driving.Trip.Kilometers, first + 0.2, first + 0.25);  // el hueco no se suma
        clock.Advance(TimeSpan.FromSeconds(3600));
        await DriveAsync(app, clock, 10);
        Assert.InRange(app.Driving.Trip.Kilometers, 0.2, 0.25);

        app.Live.NewTripCommand.Execute(null);
        Assert.Equal("0.0 km", Text(app, Computed.Distance));
        Assert.Equal("0.0 km", Text(new TestApp(ui, saved: app.Saved, clock: clock), Computed.Distance));
    });

    [Fact]
    public Task The_simulator_does_not_touch_what_was_learned_from_the_truck() => UiThread.RunAsync(async ui =>
    {
        var (app, clock) = await ConnectAsync(ui);
        app.Show("Viaje");
        await FillAsync(app, 100_000, 12);
        await DriveAsync(app, clock, 70);
        double km = app.Driving.Trip.Kilometers;
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        var before = new Dictionary<string, string>(app.Saved);

        await app.ConnectAsync(ConnectionKind.SimulatorTruck);
        Assert.True(app.Driving.IsApart);
        Assert.True(app.Fuel.HasApartNote);
        Assert.Equal("0.0 km", Text(app, Computed.Distance));
        Assert.Empty(app.Fuel.Fills);
        await DriveAsync(app, clock, 70);
        app.Live.NewTripCommand.Execute(null);
        await FillAsync(app, 5, 10, cost: 300);
        Assert.Equal("—", app.Fuel.PriceShown);  // ni el precio
        await app.Connection.DisconnectCommand.ExecuteAsync(null);

        Assert.False(app.Driving.IsApart);
        Assert.False(app.Fuel.HasApartNote);
        Assert.Empty(app.Fuel.FillMessage);  // lo del simulador no se dice de la camioneta
        Assert.Equal(km, app.Driving.Trip.Kilometers, 6);
        Assert.Equal(km.ToString("0.0") + " km", Text(app, Computed.Distance));
        Assert.Equal("100,000 km · tanque lleno", Assert.Single(app.Fuel.Fills).Detail);
        Assert.All(before.Where(b => b.Key.StartsWith("truck.")), b => Assert.Equal(b.Value, app.Saved[b.Key]));
    });

    [Fact]
    public Task Opening_the_page_after_connecting_the_simulator_keeps_it_apart_too() => UiThread.RunAsync(async ui =>
    {
        var (app, _) = await ConnectAsync(ui, kind: ConnectionKind.SimulatorTruck);
        app.Driving.KeepApart(false);  // como si En vivo nunca se hubiera abierto
        app.CreateReader();
        Assert.True(app.Driving.IsApart);
    });

    [Fact]
    public Task Another_real_vehicle_does_not_touch_the_trip_of_the_truck() => UiThread.RunAsync(async ui =>
    {
        var (truck, clock) = await ConnectAsync(ui);
        truck.Show("Manejo");
        await DriveAsync(truck, clock, 60);
        string trip = truck.Saved["truck.trip"];

        var app = new TestApp(ui, saved: truck.Saved, clock: clock);  // el vehículo "real" es ahora otro
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        Assert.False(app.Driving.IsApart);  // no se sabe hasta preguntarle qué datos da
        await DriveAsync(app, clock, 20);
        Assert.True(app.Driving.IsApart);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.Equal(trip, app.Saved["truck.trip"]);
    });

    /// <summary>Un clon que contesta a medias "¿qué datos das?" no debe hacer que los km de ese tramo se pierdan.</summary>
    [Theory]
    [InlineData("0120")]
    [InlineData("0140")]
    public Task An_incomplete_answer_is_still_the_truck(string unanswered) => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock)
        {
            RealVehicleIsTruck = true,
            WrapTransport = t => new BreakableTransport(t) { Answers = new() { [unanswered] = "NO DATA" } },
        };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        app.Show("Manejo");
        await DriveAsync(app, clock, 60);
        Assert.True(app.Live.Pids.Count < 28);
        Assert.False(app.Driving.IsApart);
        Assert.True(app.Driving.Trip.Liters > 0);
        Assert.NotEqual("0;0;0;0;0;0", app.Saved["truck.trip"]);
    });

    [Fact]
    public Task Going_from_the_simulator_to_the_truck_brings_its_data_back_at_once() => UiThread.RunAsync(async ui =>
    {
        var (app, _) = await ConnectAsync(ui, kind: ConnectionKind.Simulator);
        app.Show("Manejo");
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        Assert.Equal("—", Text(app, Computed.Gear));  // con otro auto no hay nada que medir
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        Assert.False(app.Driving.IsApart);
        Assert.Equal("— midiendo", Text(app, Computed.Gear));
    });

    [Fact]
    public Task Starting_again_does_not_show_the_last_consumption_as_current() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock) { RealVehicleIsTruck = true, WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        app.Show("Manejo");
        await DriveAsync(app, clock, 3);
        Assert.NotEqual("—", Text(app, Computed.Consumption));
        transport!.Silent = true;
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        Assert.Equal("—", Text(app, Computed.Consumption));
        transport.Silent = false;
        app.Live.StopCommand.Execute(null);
        await reading;
    });

    [Fact]
    public Task With_another_vehicle_there_is_distance_but_no_fuel_nor_gear() => UiThread.RunAsync(async ui =>
    {
        var (app, clock) = await ConnectAsync(ui, kind: ConnectionKind.Simulator);
        app.Show("Manejo");
        await DriveAsync(app, clock, 10);
        Assert.True(app.Driving.Trip.Kilometers > 0.05);
        Assert.Equal("—", Text(app, Computed.Consumption));
        Assert.StartsWith("—", Text(app, Computed.Gear));
        Assert.Equal("—", Text(app, Computed.FuelUsed));
        Assert.Equal("—", app.Live.TripAverage);
    });

    [Fact]
    public Task Without_one_of_the_three_readings_the_consumption_is_not_shown() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock) { WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.SimulatorTruck);
        app.Show("Manejo");
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Text(app, Computed.Consumption) != "—", "el consumo");
        transport!.Answers["0104"] = "NO DATA";
        await TestApp.WaitUntilAsync(() => Text(app, Computed.Consumption) == "—", "la raya");
        app.Live.StopCommand.Execute(null);
        await reading;
    });

    // ------------------------------------------------------------------ llenados

    /// <summary>Escribe un llenado en el formulario y lo guarda.</summary>
    internal static async Task<FillFormViewModel> FillAsync(
        TestApp app, double odometer, double gallons, double? cost = null, bool full = true, DateTime? when = null, FillRow? correcting = null)
    {
        app.Fuel.OpenForm(correcting);
        var form = app.Fuel.Form!;
        string Typed(double? number) => number?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        (form.Odometer, form.Gallons, form.Cost, form.IsFull) = (Typed(odometer), Typed(gallons), Typed(cost), full);
        if (when is { } local)
        {
            (form.Day, form.Time) = (local.Date, local.TimeOfDay);
        }
        await form.SaveCommand.ExecuteAsync(null);
        Assert.Equal(form.IsDone, !form.HasProblem);
        return form;
    }

    private static FuelState State(TestApp app) => app.Driving.Fills.State;

    [Fact]
    public Task From_full_to_full_it_calibrates_and_corrects_the_trip_already_done() => UiThread.RunAsync(async ui =>
    {
        var (app, clock) = await ConnectAsync(ui);
        app.Show("Viaje");
        Assert.Equal(("Sin calibrar", "Falta anotar el primer llenado completo.", 0.0), (app.Fuel.CalibrationState, app.Fuel.FillsNote, app.Fuel.FillsProgress));
        await FillAsync(app, 100_000, 12.5);
        Assert.Equal(("Sin calibrar", "El primer llenado ya cuenta. Con el próximo completo la app corrige su cálculo.", 0.1), (app.Fuel.CalibrationState, app.Fuel.FillsNote, app.Fuel.FillsProgress));

        await DriveAsync(app, clock, 100);
        double liters = app.Driving.Trip.Liters, gallons = liters / 3.785411784, km = app.Driving.Trip.Kilometers;
        await FillAsync(app, 100_000 + km, gallons * 1.2);
        Assert.Equal(1.2, app.Driving.Calibration, 3);
        Assert.Equal(liters * 1.2, app.Driving.Trip.Liters, 4);
        Assert.Equal(("Mejorando", "1 tanque comparado con lo que entró en la bomba. El cálculo puede fallar un 15 %: mientras más tanques coincidan, menos.", 0.64),
            (app.Fuel.CalibrationState, app.Fuel.FillsNote, Math.Round(app.Fuel.FillsProgress, 6)));
        Assert.StartsWith("Estimado, calibrado con 1 tanque.", app.Live.FuelNote);
        Assert.Matches(@"^Guardado\. Con el tanque anterior rindió \d+ km/gal\. El margen bajó de 30 % a 15 %\.$", app.Fuel.FillMessage);

        // Con el tablero marcando el doble, la mitad de lo cargado se gastó sin la app. Y lo cargado a medias también cuenta.
        await DriveAsync(app, clock, 60);
        double raw = (app.Driving.Trip.Liters - liters * 1.2) / 1.2 / 3.785411784, moved = app.Driving.Trip.Kilometers - km;
        await FillAsync(app, 100_000 + km + moved, raw * 1.2, full: false);
        Assert.Equal("Guardado. Ya cuenta en lo que queda en el tanque.", app.Fuel.FillMessage);
        clock.Advance(TimeSpan.FromMinutes(1));
        await FillAsync(app, 100_000 + km + moved * 2, raw * 1.2);
        Assert.Equal((2, 1.2), (State(app).Calibrations, Math.Round(app.Driving.Calibration, 2)));
        Assert.EndsWith("El margen bajó de 15 % a 12 %.", app.Fuel.FillMessage);  // los dos coinciden
        Assert.Equal(app.Driving.Calibration, new TestApp(ui, saved: app.Saved, clock: clock).Driving.Calibration);
        Assert.Equal(3, app.Fuel.Fills.Count(f => f.Detail.EndsWith("tanque lleno")));
    });

    [Fact]
    public Task The_first_full_tank_already_shows_what_is_left_with_a_wide_margin() => UiThread.RunAsync(async ui =>
    {
        var (app, clock) = await ConnectAsync(ui);
        app.Show("Viaje");
        Assert.Equal((false, "Capacidad: 20.1 gal", null), (app.Fuel.HasTank, app.Fuel.TankCapacity, app.Fuel.Gauge));
        Assert.StartsWith("Tu camioneta no reporta el nivel", app.Fuel.TankNote);
        Assert.False(app.Fuel.CorrectTankCommand.CanExecute(null));
        await FillAsync(app, 100_000, 12, full: false);
        Assert.Equal((false, "Guardado. Para saber cuánto queda hace falta un llenado completo."), (app.Fuel.HasTank, app.Fuel.FillMessage));
        clock.Advance(TimeSpan.FromMinutes(1));

        await FillAsync(app, 100_000, 5);
        Assert.Equal("20", app.Fuel.TankLeft);
        Assert.Equal((1.0, 1.0, "20", "", false), (app.Fuel.Gauge!.Low, app.Fuel.Gauge.High, app.Fuel.Gauge.Gallons, app.Fuel.Gauge.Range, app.Fuel.Gauge.IsLow));
        Assert.StartsWith("Falta manejar un poco", app.Fuel.TankNote);
        Assert.EndsWith("Puede fallar un 30 %; cada llenado completo que anotes lo baja.", app.Fuel.TankNote);
    });

    /// <summary>Un tanque de 40 L calibrado, 10 km por litro, y 10 L gastados en 100 km desde el último lleno.</summary>
    private static Dictionary<string, string> Calibrated() => new()
    {
        ["truck.fill-log"] = "1798050000;120000;13.2;400;T;1000;100|1798150000;120500;13.208602;;T;1500;150", ["truck.measured"] = "1600;160", ["truck.tank-capacity"] = "40",
    };

    [Fact]
    public Task The_tank_goes_down_while_driving_and_is_corrected_with_the_odometer() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock, saved: Calibrated()) { RealVehicleIsTruck = true };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        app.Show("Manejo");
        Assert.Equal((1, 1.0, "7.5 a 8.5"), (State(app).Calibrations, Math.Round(State(app).Calibration, 5), app.Fuel.TankLeft));
        var before = app.Fuel.Gauge!;
        await DriveAsync(app, clock, 120, i => { if (i % 4 == 0) { clock.Advance(TimeSpan.FromSeconds(3)); } });
        Assert.True(app.Fuel.Gauge!.Low < before.Low && app.Fuel.Gauge.High < before.High);
        var left = State(app).Tank!;
        Assert.Contains($"unos {Math.Floor(left.KilometersLow / 10) * 10:0} a ", app.Fuel.TankNote);
        Assert.Equal(app.Driving.Fills.Measured, new TestApp(ui, saved: app.Saved, clock: clock).Driving.Fills.Measured);  // se recuerda

        // 200 km según el tablero, casi la mitad sin la app: otros 10 L.
        app.Numbers.Enqueue(120_700);
        await app.Fuel.CorrectTankCommand.ExecuteAsync(null);
        Assert.Contains("En el último llenado marcaba 120,500 km.", app.Dialogs[^1]);
        Assert.Equal("Corregido.", app.Fuel.TankMessage);
        Assert.InRange(left.LitersHigh - State(app).Tank!.LitersHigh, 7, 9);
        Assert.Equal(State(app).Tank, new TestApp(ui, saved: app.Saved, clock: clock).Driving.Fills.State.Tank);
        foreach (var (typed, why) in new[]
                 {
                     (120_400.0, "en el último llenado el tablero marcaba 120,500 km, y no puede marcar menos."),
                     (120_550, "en el último llenado el tablero marcaba 120,500 km y la app ya midió 10"),
                     (220_750, "en el último llenado el tablero marcaba 120,500 km. Serían 100,250 km con un solo tanque."),
                 })
        {
            app.Numbers.Enqueue(typed);
            await app.Fuel.CorrectTankCommand.ExecuteAsync(null);
            Assert.StartsWith($"No se cambió: {why}", app.Fuel.TankMessage);
        }

        app.Numbers.Enqueue(18.2);
        await app.Fuel.WriteCapacityCommand.ExecuteAsync(null);
        Assert.Equal(("Capacidad: 18.2 gal", ""), (app.Fuel.TankCapacity, app.Fuel.TankMessage));
        app.Numbers.Enqueue(201);
        await app.Fuel.WriteCapacityCommand.ExecuteAsync(null);
        Assert.Equal("Capacidad: 18.2 gal", app.Fuel.TankCapacity);
        Assert.StartsWith("Esa capacidad no parece", app.Fuel.TankMessage);

        app.Numbers.Enqueue(122_500);
        await app.Fuel.CorrectTankCommand.ExecuteAsync(null);
        Assert.Equal(("0", "0", "", true), (app.Fuel.TankLeft, app.Fuel.Gauge!.Gallons, app.Fuel.Gauge.Range, app.Fuel.Gauge.IsLow));
        Assert.StartsWith("Debería estar en la reserva", app.Fuel.TankNote);

        // Un llenado nuevo deja atrás esa corrección.
        await FillAsync(app, 122_600, 11);
        Assert.Equal(1, app.Fuel.Gauge!.Low);
    });

    [Fact]
    public Task The_history_shows_what_was_paid_and_each_one_can_be_corrected_or_deleted() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock, saved: new() { ["truck.measured"] = "500;50" });
        await FillAsync(app, 64_320, 14.305, 472.07);
        var row = Assert.Single(app.Fuel.Fills);
        Assert.Equal(("Hoy, 06:00", "64,320 km · tanque lleno", "14.305 gal", "Q472.07", ""), (row.Title, row.Detail, row.Gallons, row.Cost, row.Note));
        Assert.Equal(("Q33.00", false, "Lo que pagaste el 25 de diciembre."), (app.Fuel.PriceShown, app.Fuel.UpdatesPrice, app.Fuel.PriceSource));
        Assert.EndsWith("El precio quedó en Q33.00 por galón, lo que pagaste, y ya no se descarga solo.", app.Fuel.FillMessage);

        // El mismo otra vez: avisa antes de duplicarlo.
        app.ConfirmAnswer = false;
        var again = await FillFormAsync(app, 64_320, 14.305);
        Assert.False(again.IsDone);
        Assert.StartsWith("Ya hay un llenado con 64,320 km.", app.Dialogs[^1]);
        app.ConfirmAnswer = true;

        app.Fuel.OpenForm(row);
        Assert.Equal(("Corregir llenado", "64320", "14.305", "472.07", true), (app.Fuel.Form!.Title, app.Fuel.Form.Odometer, app.Fuel.Form.Gallons, app.Fuel.Form.Cost, app.Fuel.Form.IsFull));
        app.Fuel.Form.Odometer = "64,313";
        app.Fuel.UpdatesPrice = true;
        await app.Fuel.Form.SaveCommand.ExecuteAsync(null);
        Assert.True(app.Fuel.UpdatesPrice);  // corregir los km no toca el precio
        Assert.Equal("64,313 km · tanque lleno", Assert.Single(app.Fuel.Fills).Detail);
        Assert.Equal((500, 50), (app.Driving.Fills.Fills[0].MeasuredKilometers, app.Driving.Fills.Fills[0].MeasuredLiters));

        for (int i = 1; i <= 6; i++)
        {
            clock.Advance(TimeSpan.FromDays(7));
            await FillAsync(app, 64_313 + i * 500, 13.2, 450);
        }
        Assert.Equal((5, "Ver los 7 llenados"), (app.Fuel.Fills.Count, app.Fuel.MoreFills));
        Assert.Equal("38 km/gal desde el lleno anterior", app.Fuel.Fills[0].Note);  // de la bomba, aunque la app no haya leído
        app.Fuel.ShowAllFillsCommand.Execute(null);
        Assert.Equal((7, false, "vie 25 dic 2026, 06:00"), (app.Fuel.Fills.Count, app.Fuel.HasMoreFills, app.Fuel.Fills[^1].Title));

        app.Fuel.OpenForm(app.Fuel.Fills[0]);
        await app.Fuel.Form!.DeleteCommand.ExecuteAsync(null);
        Assert.Equal((6, "Llenado borrado."), (app.Driving.Fills.Fills.Count, app.Fuel.FillMessage));
        Assert.Equal(app.Driving.Fills.Fills, new TestApp(ui, saved: app.Saved, clock: clock).Driving.Fills.Fills);
    });

    /// <summary>Como <see cref="FillAsync"/>, cuando se espera que no se guarde por una duda.</summary>
    private static async Task<FillFormViewModel> FillFormAsync(TestApp app, double odometer, double gallons)
    {
        app.Fuel.OpenForm();
        (app.Fuel.Form!.Odometer, app.Fuel.Form.Gallons) = ($"{odometer:0}", gallons.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await app.Fuel.Form.SaveCommand.ExecuteAsync(null);
        return app.Fuel.Form;
    }

    [Fact]
    public Task A_forgotten_fill_is_added_with_its_date_and_counts_only_what_came_after() => UiThread.RunAsync(async ui =>
    {
        var (app, clock) = await ConnectAsync(ui);
        app.Show("Viaje");
        clock.Advance(TimeSpan.FromSeconds(30));
        await DriveAsync(app, clock, 60);
        var (km, liters) = app.Driving.Fills.Measured;
        clock.Advance(TimeSpan.FromSeconds(60));  // otra vuelta igual, 1 minuto después
        await DriveAsync(app, clock, 60);
        Assert.InRange(app.Driving.Fills.Measured.Kilometers, km * 1.5, km * 2.5);

        // Se llenó a los dos minutos de haber salido, entre las dos. La hora local es seis menos.
        var form = await FillAsync(app, 50_000, 14, when: new DateTime(2026, 12, 25, 6, 2, 0));
        Assert.True(form.IsDone);
        var fill = app.Driving.Fills.Fills[0];
        Assert.Equal((km, liters), (Math.Round(fill.MeasuredKilometers, 6), Math.Round(fill.MeasuredLiters, 6)), new Near(km * 0.03));

        // Uno de antes de tener la app también vale: de la bomba sale el rendimiento, aunque no haya con qué calibrar.
        await FillAsync(app, 49_500, 13, when: new DateTime(2026, 12, 10, 8, 0, 0));
        Assert.Equal(["Hoy, 06:02", "jue 10 dic, 08:00"], app.Fuel.Fills.Select(f => f.Title));
        Assert.Equal((0, 500 / (14 * 3.785411784)), (State(app).Calibrations, State(app).KmPerLiter!.Value), new NearCount(1e-6));
        Assert.Equal(0, app.Driving.Fills.Fills[0].MeasuredKilometers, 6);
    });

    private sealed class Near(double tolerance) : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) a, (double, double) b) => Math.Abs(a.Item1 - b.Item1) <= tolerance && Math.Abs(a.Item2 - b.Item2) <= tolerance;

        public int GetHashCode((double, double) value) => 0;
    }

    private sealed class NearCount(double tolerance) : IEqualityComparer<(int, double)>
    {
        public bool Equals((int, double) a, (int, double) b) => a.Item1 == b.Item1 && Math.Abs(a.Item2 - b.Item2) <= tolerance;

        public int GetHashCode((int, double) value) => 0;
    }

    [Fact]
    public Task What_does_not_make_sense_is_not_saved_and_says_why() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock(), saved: Calibrated());
        app.Fuel.OpenForm();
        var form = app.Fuel.Form!;
        async Task<string> TryAsync(string odometer, string gallons, string cost = "", DateTime? when = null)
        {
            (form.Odometer, form.Gallons, form.Cost) = (odometer, gallons, cost);
            var at = when ?? new DateTime(2026, 12, 25, 6, 0, 0);
            (form.Day, form.Time) = (at.Date, at.TimeOfDay);
            await form.SaveCommand.ExecuteAsync(null);
            Assert.False(form.IsDone);
            return form.Problem;
        }

        Assert.Equal("Registrar llenado", form.Title);
        Assert.Equal("Escribe los kilómetros que marcaba el tablero.", await TryAsync("", "12"));
        Assert.Equal("Escribe cuántos galones cargaste.", await TryAsync("120,700", ""));
        Assert.Equal("Escribe cuántos galones cargaste.", await TryAsync("120,700", "0"));
        Assert.StartsWith("Al tanque le caben 10.6 galones.", await TryAsync("120,700", "162"));
        Assert.StartsWith("No se entiende el costo.", await TryAsync("120,700", "10", "Q350"));
        Assert.Equal("Esa fecha todavía no llega.", await TryAsync("120,700", "10", when: new DateTime(2026, 12, 25, 6, 1, 0)));
        Assert.Equal("No cuadra con los kilómetros: el 24 de diciembre marcaba 120,500 km y el 25 de diciembre, 12,070 km.", await TryAsync("12,070", "10"));
        Assert.Equal("Entre el 24 de diciembre y el 25 de diciembre la app midió 100 km, y con estos números serían 50 km.", await TryAsync("120,550", "10"));
        Assert.StartsWith("No cuadra con los kilómetros: el 24 de diciembre marcaba 120,501 km", await TryAsync("120,501", "10", when: new DateTime(2026, 12, 24, 0, 0, 0)));
        Assert.Empty(app.Dialogs);

        // Lo que puede estar bien solo se pregunta.
        app.ConfirmAnswer = false;
        Assert.Empty(await TryAsync("124,700", "10"));
        Assert.Equal("Son 4,200 km desde el llenado anterior.", app.Dialogs[^1]);
        Assert.Empty(await TryAsync("120,700", "10", "35.50"));
        Assert.Equal("El galón sale a Q3.55.", app.Dialogs[^1]);
        Assert.Equal(2, app.Driving.Fills.Fills.Count);

        form.Gallons = "10";
        form.Cost = "";
        Assert.Equal("El 24 de diciembre marcaba 120,500 km.", form.OdometerHint);
        Assert.Equal("Opcional. Con él se calcula lo que cuesta cada viaje.", form.PriceHint);
        form.Cost = "330";
        Assert.Equal("Sale a Q33.00 por galón.", form.PriceHint);
    });

    [Fact]
    public Task The_odometer_shows_whole_kilometers_and_a_short_drive_is_accepted() => UiThread.RunAsync(async ui =>
    {
        // El tablero pasó de 120,500.0 a 120,505.9 y marca 120,505: la app midió casi 6 km.
        var saved = Calibrated();
        saved["truck.measured"] = "1505.9;150.6";
        var app = new TestApp(ui, clock: new FakeClock(), saved: saved);
        app.Numbers.Enqueue(120_505);
        await app.Fuel.CorrectTankCommand.ExecuteAsync(null);
        Assert.Equal("Corregido.", app.Fuel.TankMessage);
        Assert.True((await FillAsync(app, 120_505, 3, full: false)).IsDone);
        Assert.True((await FillFormAsync(app, 120_504, 3)).HasProblem);
    });

    [Fact]
    public Task A_full_tank_that_could_not_calibrate_says_why() => UiThread.RunAsync(async ui =>
    {
        // Manejó 500 km y la app solo leyó 100: la bomba dice el rendimiento, pero no hay con qué corregir el cálculo.
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock, saved: new() { ["truck.fill-log"] = "1798050000;64320;14.305;472.07;T;30;3", ["truck.measured"] = "130;13" });
        await FillAsync(app, 64_820, 14, 480);
        Assert.StartsWith("Guardado. Con el tanque anterior rindió 36 km/gal.", app.Fuel.FillMessage);
        Assert.DoesNotContain("El margen bajó", app.Fuel.FillMessage);
        Assert.Equal("Sin calibrar", app.Fuel.CalibrationState);
        Assert.StartsWith("Hay 2 llenados completos, pero entre ellos la app leyó muy poco", app.Fuel.FillsNote);

        // Uno olvidado, de antes de los dos: no dice que desde ahí se cuenta lo que queda.
        await FillAsync(app, 63_833, 13, when: new DateTime(2026, 12, 10));
        Assert.Equal("Guardado con su fecha. Lo que queda se cuenta desde el lleno del 25 de diciembre. El tanque que terminó el 23 de diciembre rindió 34 km/gal.", app.Fuel.FillMessage);
        await FillAsync(app, 64_033, 5, cost: 100, full: false, when: new DateTime(2026, 12, 15));
        Assert.StartsWith("Guardado con su fecha. Lo que queda se cuenta desde el lleno del 25 de diciembre. El tanque que terminó el 23 de diciembre rindió 25 km/gal.", app.Fuel.FillMessage);
        Assert.Equal("Q34.29", app.Fuel.PriceShown);  // lo que costó uno viejo no es el precio de ahora
    });

    [Fact]
    public Task Near_the_reserve_it_never_says_it_does_not_know_yet() => UiThread.RunAsync(ui =>
    {
        bool wasLow = false;
        for (int used = 500; used < 760; used++)
        {
            var saved = Calibrated();
            (saved["truck.tank-capacity"], saved["truck.measured"]) = ("69", $"{1500 + used};{150 + used / 10.0}");
            var app = new TestApp(ui, saved: saved);
            Assert.DoesNotContain("Falta manejar", app.Fuel.TankNote);
            // En rojo desde que puede haber entrado a la reserva, el 10 % del tanque, y no antes.
            Assert.Equal(State(app).Tank!.LitersLow <= 6.9, app.Fuel.Gauge!.IsLow);
            Assert.True(app.Fuel.Gauge.IsLow || !wasLow);
            Assert.True(used > 500 || !app.Fuel.Gauge.IsLow);
            wasLow = app.Fuel.Gauge.IsLow;
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Each_fill_narrows_the_range_a_little_more() => UiThread.RunAsync(async ui =>
    {
        // Ocho meses de llenados: la bomba da 18 % más de lo estimado, con sus variaciones.
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock, saved: new() { ["truck.measured"] = "40;4" });
        await FillAsync(app, 64_320, 14.305, 472.07);
        double odometer = 64_320, km = 40, liters = 4;
        List<double> margins = [State(app).Error], widths = [Width()];
        double Width() => State(app).Tank!.KilometersHigh - State(app).Tank!.KilometersLow;
        foreach (double noise in new[] { 1.05, 0.97, 1.02, 0.96, 1.04, 0.99, 1.0, 0.98 })
        {
            clock.Advance(TimeSpan.FromDays(9));
            (odometer, km, liters) = (odometer + 450, km + 440, liters + 40);
            app.Driving.Fills.Add(440, 40);
            app.Driving.Save();
            await FillAsync(app, odometer, 40 * 450 / 440.0 * 1.18 * noise / 3.785411784);
            margins.Add(State(app).Error);
            widths.Add(Width());
        }
        Assert.Equal([0.30, 0.15, 0.13, 0.11, 0.10, 0.09, 0.09, 0.08, 0.08], margins.Select(m => Math.Round(m, 2)));
        Assert.True(widths.Zip(widths.Skip(1)).All(w => w.Second < w.First), string.Join(' ', widths.Select(w => $"{w:0}")));
        Assert.InRange(app.Driving.Calibration, 1.17, 1.19);
        Assert.Equal(("Calibrado", "Estimado, calibrado con 8 tanques"), (app.Fuel.CalibrationState, app.Fuel.CalibrationNote));
    });

    [Fact]
    public Task A_fill_that_was_never_written_down_is_noticed() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock(), saved: Calibrated());
        await FillAsync(app, 122_500, 10);  // 2000 km con 10 galones
        Assert.Equal("Guardado, pero el rendimiento con el tanque anterior no es creíble. ¿Faltó anotar un llenado? Agrégalo con su fecha.", app.Fuel.FillMessage);
        Assert.Equal(("", 1), (app.Fuel.Fills[0].Note, State(app).Calibrations));
    });

    [Fact]
    public Task The_tank_of_the_previous_version_starts_the_history() => UiThread.RunAsync(async ui =>
    {
        // Como lo dejaba la 0.9.0: el llenado se contaba, pero no se preguntaron los galones.
        var clock = new FakeClock();
        var trips = new TripStore(":memory:");
        var start = clock.GetUtcNow().AddMinutes(-30);
        trips.Save(new SavedTrip(0, start.AddHours(-3), start.AddHours(-2), new TripTotals(30, 3, 3000, 400, 80, 2800), 88, 33), []);
        trips.Save(new SavedTrip(0, start, start.AddMinutes(20), new TripTotals(8, 1, 1000, 100, 60, 2500), 87, 33), []);
        var app = new TestApp(ui, clock: clock, trips: trips, saved: new()
        {
            ["truck.trip"] = "8;1;1000;100;60;2500", ["truck.trip-last"] = $"{start.AddMinutes(20).ToUnixTimeSeconds()}", ["truck.trip-start"] = $"{start.ToUnixTimeSeconds()}",
            ["truck.trip-id"] = "2", ["truck.tank"] = "0.8;7", ["truck.tank-odometer"] = "64320",
        });
        Assert.Equal((38.0, 4.0), app.Driving.Fills.Measured, new Near(1e-9));
        var row = Assert.Single(app.Fuel.Fills);
        Assert.Equal(("Hoy, 05:30", "64,320 km · tanque lleno", "Faltan los galones", "Toca para escribirlos."), (row.Title, row.Detail, row.Gallons, row.Note));
        Assert.Equal((31.0, 3.2), (row.Fill.MeasuredKilometers, row.Fill.MeasuredLiters), new Near(1e-9));
        Assert.True(app.Fuel.HasTank);
        Assert.DoesNotContain("truck.tank", app.Saved.Keys);
        Assert.Equal(row.Fill, Assert.Single(new TestApp(ui, saved: app.Saved, clock: clock, trips: trips).Driving.Fills.Fills));  // una sola vez

        // Lo primero que se hace: escribir lo que faltaba. Lo que la app llevaba medido entonces no cambia.
        app.Fuel.OpenForm(row);
        (app.Fuel.Form!.Gallons, app.Fuel.Form.Cost) = ("14.305", "472.07");
        await app.Fuel.Form.SaveCommand.ExecuteAsync(null);
        Assert.Equal(row.Fill with { Gallons = 14.305, Cost = 472.07 }, Assert.Single(app.Driving.Fills.Fills));
        Assert.Equal(("14.305 gal", "Q472.07", ""), (app.Fuel.Fills[0].Gallons, app.Fuel.Fills[0].Cost, app.Fuel.Fills[0].Note));
    });

    [Fact]
    public Task Once_calibrated_the_engine_chosen_does_not_matter() => UiThread.RunAsync(async ui =>
    {
        var (app, clock) = await ConnectAsync(ui);
        await FillAsync(app, 100_000, 10);
        await DriveAsync(app, clock, 60);
        double liters = app.Driving.Trip.Liters, km = app.Driving.Trip.Kilometers;
        app.Fuel.SelectEngineCommand.Execute("3.0");
        Assert.Equal(liters * 88 / 74, app.Driving.Trip.Liters, 6);
        await FillAsync(app, 100_000 + km, liters * 1.1 / 3.785411784);
        Assert.Equal(liters * 1.1, app.Driving.Trip.Liters, 6);
        app.Fuel.SelectEngineCommand.Execute("2.5");
        Assert.Equal(liters * 1.1, app.Driving.Trip.Liters, 6);
    });

    [Theory]
    [InlineData("120,350", 120350.0, 120.35)]
    [InlineData("120.350", 120350.0, 120.35)]
    [InlineData("120350", 120350.0, 120350.0)]
    [InlineData("1,120,350", 1120350.0, null)]
    [InlineData(" 120 350 ", 120350.0, 120350.0)]
    [InlineData("120350.5", 120350.5, 120350.5)]
    [InlineData("12.345", 12345.0, 12.345)]
    [InlineData("12,5", 12.5, 12.5)]
    [InlineData("1,200.50", 1200.5, 1200.5)]
    [InlineData("1.200,50", 1200.5, 1200.5)]
    [InlineData("", null, null)]
    [InlineData(null, null, null)]
    public void A_comma_means_thousands_only_in_an_odometer(string? typed, double? odometer, double? gallons) =>
        Assert.Equal((odometer, gallons), (TypedNumber.Parse(typed, odometer: true), TypedNumber.Parse(typed)));

    // ------------------------------------------------------------------ marcha recomendada

    [Fact]
    public Task The_gear_card_says_when_to_shift() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock) { RealVehicleIsTruck = true, WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        app.Show("Manejo");
        var car = app.CreateCar();
        void Put(int rpm, int speed, int load)
        {
            transport!.Answers["010C"] = $"7E8 04 41 0C {rpm * 4 / 256:X2} {rpm * 4 % 256:X2}";
            transport.Answers["010D"] = $"7E8 03 41 0D {speed:X2}";
            transport.Answers["0104"] = $"7E8 03 41 04 {load * 255 / 100:X2}";
        }

        transport!.Answers["0105"] = "7E8 03 41 05 78";  // 80 °C: con el motor frío pide más RPM
        Put(1900, 63, 40);  // en 4ª, descansada
        List<string> gears = [];
        List<ShiftAdvice> advices = [];
        await DriveAsync(app, clock, 24, i =>
        {
            gears.Add(Text(app, Computed.Gear));
            advices.Add(car.Frame().Tiles[1].Shift);
            if (i == 14)
            {
                Put(1300, 58, 90);  // en 5ª, ahogada en una subida
            }
        });
        Assert.Equal(("— midiendo", "4.ª sube a 5.ª", "5.ª baja a 4.ª"), (gears[0], gears[13], gears[^1]));
        Assert.Equal((ShiftAdvice.None, ShiftAdvice.Up, ShiftAdvice.Down), (advices[0], advices[13], advices[^1]));
        Assert.All(car.Frame().Tiles.Where(t => t.Name != "Marcha"), t => Assert.Equal(ShiftAdvice.None, t.Shift));
        Assert.Equal((ShiftAdvice.None, "5.ª estimada"), (app.Driving.Shift, Text(app, Computed.Gear)));  // al detener, el consejo se quita solo

        // El adaptador deja de contestar con la flecha encendida: se apaga con el primer dato que falta, no al terminar la vuelta.
        await DriveAsync(app, clock, 6);
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => { clock.Advance(TimeSpan.FromSeconds(0.5)); return app.Driving.Shift == ShiftAdvice.Down; }, "la flecha");
        var atFailure = new List<ShiftAdvice>();
        app.Reader.Computed += () => atFailure.Add(app.Driving.Shift);
        transport!.Answers["0104"] = "NO DATA";
        await TestApp.WaitUntilAsync(() => atFailure.Contains(ShiftAdvice.None), "que se apague");
        app.Live.StopCommand.Execute(null);
        await reading;
    });

    // ------------------------------------------------------------------ precio

    private static readonly FuelPriceList Published = new(
        new DateOnly(2026, 12, 21), new Dictionary<FuelKind, double> { [FuelKind.Diesel] = 33.00, [FuelKind.Regular] = 25.98, [FuelKind.Super] = 28.49 });

    [Fact]
    public Task The_published_price_is_used_and_asked_once_a_day() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock);
        Assert.Equal("—", app.Fuel.PriceShown);
        await app.Fuel.UpdatePricesAsync();  // sin internet
        Assert.Equal("—", app.Fuel.PriceShown);
        app.PublishedPrices = Published;
        await app.Fuel.UpdatePricesAsync();
        Assert.Equal(1, app.PriceRequests);  // no insiste enseguida
        clock.Advance(TimeSpan.FromMinutes(11));
        await app.Fuel.UpdatePricesAsync();
        Assert.Equal(("Q33.00", "Diésel a Q33.00 por galón"), (app.Fuel.PriceShown, app.Fuel.PriceNote));
        Assert.Equal("Autoservicio en la capital. Ministerio de Energía y Minas, 21 de diciembre de 2026. Datos de livinginguatemala.com.", app.Fuel.PriceSource);
        await app.Fuel.UpdatePricesAsync();
        var again = new TestApp(ui, saved: app.Saved, clock: clock) { PublishedPrices = Published };
        await again.Fuel.UpdatePricesAsync();
        Assert.Equal(0, again.PriceRequests);  // cerrar y abrir la app no cuenta como otro día
        clock.Advance(TimeSpan.FromHours(25));
        await app.Fuel.UpdatePricesAsync();
        await again.Fuel.UpdatePricesAsync();
        Assert.Equal((3, 1), (app.PriceRequests, again.PriceRequests));

        app.Fuel.SelectKindCommand.Execute(app.Fuel.Kinds.Single(k => k.Name == "Súper"));
        Assert.Equal("Q28.49", app.Fuel.PriceShown);
        Assert.Equal("Q28.49", new TestApp(ui, saved: app.Saved, clock: clock).Fuel.PriceShown);
    });

    [Fact]
    public Task A_price_written_by_the_user_is_not_replaced() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock()) { PublishedPrices = Published };
        app.Numbers.Enqueue(31.5);
        await app.Fuel.WritePriceCommand.ExecuteAsync(null);
        Assert.Contains("galón de diésel", Assert.Single(app.Dialogs));
        Assert.Equal(("Q31.50", "Precio escrito por ti.", false), (app.Fuel.PriceShown, app.Fuel.PriceSource, app.Fuel.UpdatesPrice));
        await app.Fuel.UpdatePricesAsync();
        Assert.Equal((0, "Q31.50"), (app.PriceRequests, app.Fuel.PriceShown));
        app.Fuel.UpdatesPrice = true;  // al encenderlo otra vez, se busca enseguida
        await TestApp.WaitUntilAsync(() => app.Fuel.PriceShown == "Q33.00", "el precio publicado");
    });

    [Fact]
    public Task Each_price_says_where_it_came_from() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock) { PublishedPrices = Published };
        await app.Fuel.UpdatePricesAsync();
        app.Numbers.Enqueue(31.5);
        await app.Fuel.WritePriceCommand.ExecuteAsync(null);
        app.Fuel.SelectKindCommand.Execute(app.Fuel.Kinds.Single(k => k.Name == "Súper"));
        Assert.Equal("Q28.49", app.Fuel.PriceShown);
        Assert.StartsWith("Autoservicio en la capital.", app.Fuel.PriceSource);  // ese no lo escribió él
        app.PublishedPrices = null;
        app.Fuel.UpdatesPrice = true;  // sin internet
        var again = new TestApp(ui, saved: app.Saved, clock: clock);
        await again.Fuel.UpdatePricesAsync();
        Assert.Equal(1, again.PriceRequests);  // al abrir otra vez se vuelve a buscar, sin esperar al día siguiente
        app.Fuel.SelectKindCommand.Execute(app.Fuel.Kinds.Single(k => k.Name == "Diésel"));
        Assert.Equal(("Q31.50", "Precio escrito por ti."), (app.Fuel.PriceShown, app.Fuel.PriceSource));

        app.Fuel.UpdatesPrice = false;
        var fresh = new TestApp(ui, clock: clock);
        fresh.Fuel.UpdatesPrice = false;
        Assert.Equal("Todavía no hay precio. Escríbelo tú, o enciende la descarga.", fresh.Fuel.PriceSource);
    });

    [Fact]
    public Task The_trip_cost_follows_the_price() => UiThread.RunAsync(async ui =>
    {
        var (app, clock) = await ConnectAsync(ui);
        app.PublishedPrices = Published;
        await app.Fuel.UpdatePricesAsync();
        app.Show("Viaje");
        await DriveAsync(app, clock, 60);
        double gallons = app.Driving.Trip.Liters / 3.785411784;
        Assert.Equal((gallons * 33).ToString("'Q'0.00"), app.Live.TripCost);
        app.Numbers.Enqueue(66);
        await app.Fuel.WritePriceCommand.ExecuteAsync(null);
        Assert.Equal((gallons * 66).ToString("'Q'0.00"), app.Live.TripCost);
    });

    [Theory]
    [InlineData("""{"currency":"GTQ","unit":"gallon","monitoredDate":"2026-12-21","guatemalaCity":{"regular":25.98,"premium":28.49,"diesel":33.0}}""", true)]
    [InlineData("""{"currency":"USD","unit":"gallon","monitoredDate":"2026-12-21","guatemalaCity":{"regular":25.98,"premium":28.49,"diesel":33.0}}""", false)]
    [InlineData("""{"currency":"GTQ","unit":"liter","monitoredDate":"2026-12-21","guatemalaCity":{"regular":6.9,"premium":7.5,"diesel":8.7}}""", false)]
    [InlineData("""{"currency":"GTQ","unit":"gallon","monitoredDate":"21/12/2026","guatemalaCity":{"regular":25.98,"premium":28.49,"diesel":33.0}}""", false)]
    [InlineData("""{"currency":"GTQ","unit":"gallon","monitoredDate":"2026-12-21","guatemalaCity":{"regular":25.98,"premium":28.49,"diesel":0}}""", false)]
    [InlineData("""{"currency":"GTQ","unit":"gallon","monitoredDate":"2026-12-21","guatemalaCity":{"regular":25.98,"diesel":"33"}}""", false)]
    [InlineData("""[1,2]""", false)]
    [InlineData("<html>en mantenimiento</html>", false)]
    public void Only_a_price_list_that_makes_sense_is_accepted(string json, bool valid)
    {
        var list = LivingInGuatemalaPrices.Parse(json);
        Assert.Equal(valid, list is not null);
        if (list is not null)
        {
            Assert.Equal((new DateOnly(2026, 12, 21), 33.0, 28.49), (list.Date, list.Prices[FuelKind.Diesel], list.Prices[FuelKind.Super]));
        }
    }
}
