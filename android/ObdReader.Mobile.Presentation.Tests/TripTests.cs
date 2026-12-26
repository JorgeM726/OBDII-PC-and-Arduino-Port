using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>Los viajes se guardan solos, con sus muestras, y se consultan por semana y por mes.</summary>
public class TripTests
{
    private static async Task<TestApp> ConnectAsync(UiThread ui, FakeClock clock, TestApp? before = null, ConnectionKind kind = ConnectionKind.BluetoothClassic, bool truck = true)
    {
        var app = new TestApp(ui, saved: before?.Saved, clock: clock, trips: before?.Trips) { RealVehicleIsTruck = truck };
        app.Session.Log.Append("INFO", "prueba");
        await app.ConnectAsync(kind);
        app.Show("Manejo");
        return app;
    }

    [Fact]
    public Task A_drive_is_saved_and_continues_after_the_app_is_closed() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var start = clock.GetUtcNow();
        var app = await ConnectAsync(ui, clock);
        await DrivingTests.DriveAsync(app, clock, 60);
        var trip = Assert.Single(app.Trips.List());
        Assert.Equal((start, app.Driving.Trip.Kilometers, app.Driving.Trip.MaxRpm), (trip.Start, trip.Totals.Kilometers, trip.Totals.MaxRpm));
        Assert.InRange((trip.End - trip.Start).TotalSeconds, 58, 61);
        var samples = app.Trips.Samples(trip.Id);
        Assert.InRange(samples.Count, 57, 61);
        Assert.Equal(samples.Count, samples.Select(s => s.Second).Distinct().Count());
        Assert.Contains(samples, s => s.Coolant is > 30);
        // Lo que nadie está viendo también se guarda, de vez en cuando.
        Assert.InRange(samples.Count(s => s.Volts is > 10 and < 16), 2, 5);
        Assert.InRange(samples.Count(s => s.Rail is > 20_000 and < 120_000), 2, 5);
        Assert.InRange(samples.Count(s => s.Air is > 1 and < 200), 2, 5);
        Assert.InRange(samples.Count(s => s.Intake is > 0 and < 90), 2, 5);
        // Sumar las muestras da lo mismo que el viaje.
        double km = samples.Zip(samples.Skip(1), (a, b) => (a.Speed + b.Speed) / 2 * (b.Second - a.Second) / 3600).Sum();
        Assert.InRange(km, trip.Totals.Kilometers * 0.93, trip.Totals.Kilometers * 1.07);

        // Android cerró la app; a los 20 minutos se vuelve a abrir.
        clock.Advance(TimeSpan.FromMinutes(20));
        var again = await ConnectAsync(ui, clock, app);
        await DrivingTests.DriveAsync(again, clock, 20);
        var same = Assert.Single(again.Trips.List());
        Assert.Equal((trip.Id, trip.Start), (same.Id, same.Start));
        Assert.True(same.Totals.Kilometers > trip.Totals.Kilometers);
        Assert.InRange(again.Trips.Samples(trip.Id)[^1].Second, 1260, 1300);  // la parada queda como hueco

        // Más de media hora después es otro, y el primero no cambia.
        clock.Advance(TimeSpan.FromMinutes(31));
        await DrivingTests.DriveAsync(again, clock, 60);
        var both = again.Trips.List();
        Assert.Equal(2, both.Count);
        Assert.Equal((same.Totals, same.End), (both[1].Totals, both[1].End));
        Assert.True(both[0].Start - both[1].End > TimeSpan.FromMinutes(30));
        Assert.Equal(both[0].Id, again.Recorder.Current);
    });

    [Theory]
    [InlineData(ConnectionKind.SimulatorTruck, true)]
    [InlineData(ConnectionKind.BluetoothClassic, false)]
    public Task Neither_the_simulator_nor_another_vehicle_leave_trips(ConnectionKind kind, bool truck) => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = await ConnectAsync(ui, clock, kind: kind, truck: truck);
        await DrivingTests.DriveAsync(app, clock, 40);
        Assert.True(app.Driving.Trip.Seconds > 30);
        Assert.Empty(app.Trips.List());
        app.TripList.Refresh();
        Assert.StartsWith("Todavía no hay viajes", app.TripList.EmptyText);
    });

    [Fact]
    public Task Moving_a_few_meters_is_not_a_trip() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = await ConnectAsync(ui, clock);
        await DrivingTests.DriveAsync(app, clock, 12);  // en ralentí
        Assert.Empty(app.Trips.List());
        await DrivingTests.DriveAsync(app, clock, 45);
        Assert.InRange(app.Trips.Samples(Assert.Single(app.Trips.List()).Id)[0].Second, 0, 1);  // pero el principio no se pierde
    });

    [Fact]
    public Task If_the_database_fails_reading_goes_on() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        string folder = Path.Combine(Path.GetTempPath(), "obd-sin-esta-carpeta", Guid.NewGuid().ToString("N"));
        var app = new TestApp(ui, clock: clock, trips: new TripStore(Path.Combine(folder, "viajes.db"))) { RealVehicleIsTruck = true };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        app.Show("Manejo");
        await DrivingTests.DriveAsync(app, clock, 60);
        Assert.True(app.Driving.Trip.Kilometers > 0.1);
        Assert.Single(app.Session.Log.ReadFrom(0).Lines, l => l.Contains("No se pudo guardar el viaje"));  // una vez, no cada 15 segundos
        app.TripList.Refresh();
        Assert.StartsWith("No se pudieron leer", app.TripList.EmptyText);
    });

    [Fact]
    public Task The_trip_of_the_previous_version_is_kept_with_its_totals() => UiThread.RunAsync(ui =>
    {
        var clock = new FakeClock();
        var end = clock.GetUtcNow() - TimeSpan.FromMinutes(5);
        var app = new TestApp(ui, clock: clock, saved: new()
        {
            ["truck.trip"] = "3;0.5;600.4;200;50;2500", ["truck.trip-max-coolant"] = "70", ["truck.trip-last"] = $"{end.ToUnixTimeSeconds()}", ["fuel.price.Diesel"] = "33",
        });
        var trip = Assert.Single(app.Trips.List());  // está desde que se abre la app
        Assert.Equal((end - TimeSpan.FromSeconds(601), end, 70.0, 33.0), (trip.Start, trip.End, trip.MaxCoolant, trip.PricePerGallon));
        app.TripList.Refresh();
        app.TripList.Select(app.TripList.Groups[0][0]);
        Assert.Empty(app.TripList.Selected!.Charts);
        Assert.StartsWith("Este viaje es de antes", app.TripList.Selected.Note);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_finished_trip_keeps_its_price_and_its_own_maximum() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = await ConnectAsync(ui, clock);
        var settings = new AppSettings(app);
        settings.SetPrice(FuelKind.Diesel, 33, null);
        await DrivingTests.DriveAsync(app, clock, 60);
        app.TripList.Refresh();
        Assert.True(app.TripList.Groups[0][0].IsCurrent);
        double coolant = app.Trips.List()[0].MaxCoolant!.Value;
        await app.Connection.DisconnectCommand.ExecuteAsync(null);

        clock.Advance(TimeSpan.FromMinutes(45));
        app.TripList.Refresh();
        Assert.False(app.TripList.Groups[0][0].IsCurrent);  // ya terminó, aunque nadie haya leído nada después
        settings.SetPrice(FuelKind.Diesel, 35, null);
        BreakableTransport? transport = null;
        app.WrapTransport = t => transport = new BreakableTransport(t);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        transport!.Answers["0105"] = "7E8 03 41 05 96";  // 110 °C, ya en el viaje nuevo
        await DrivingTests.DriveAsync(app, clock, 60);
        var trips = app.Trips.List();
        Assert.Equal([35.0, 33.0], trips.Select(t => t.PricePerGallon!.Value));
        Assert.Equal([110.0, coolant], trips.Select(t => t.MaxCoolant!.Value));
    });

    [Fact]
    public Task With_the_simulator_connected_the_saved_trips_are_still_the_trucks() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = await ConnectAsync(ui, clock);
        await DrivingTests.DriveAsync(app, clock, 60);
        await DrivingTests.FillAsync(app, 100_000, 10, when: new DateTime(2026, 12, 20));
        var (km, liters) = app.Driving.Fills.Measured;
        await DrivingTests.FillAsync(app, 100_000 + km, liters * 1.3 / DieselFuel.LitersPerGallon);  // calibración 1.3
        Assert.Equal(1.3, app.Driving.TruckCalibration, 6);
        app.TripList.Refresh();
        var row = app.TripList.Groups[0][0];
        await app.Connection.DisconnectCommand.ExecuteAsync(null);

        await app.ConnectAsync(ConnectionKind.SimulatorTruck);
        app.TripList.Refresh();
        Assert.Equal((row.Economy, row.Cost), (app.TripList.Groups[0][0].Economy, app.TripList.Groups[0][0].Cost));
        app.TripList.Select(app.TripList.Groups[0][0]);
        Assert.Equal(string.Empty, app.TripList.Selected!.Note);
        await DrivingTests.DriveAsync(app, clock, 10);
        double simulated = app.Driving.Trip.Seconds;
        await app.TripList.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(simulated, app.Driving.Trip.Seconds);  // el del simulador sigue
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        app.Driving.Save();
        Assert.Empty(app.Trips.List());  // y el borrado no vuelve
    });

    [Fact]
    public Task While_driving_only_the_numbers_change_and_the_list_stays() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = await ConnectAsync(ui, clock);
        app.Trips.Save(Trip("2026-12-24T18:30:00", 10, 1), [new(0, 10, 1000, 10, 1, null), new(1, 10, 1000, 10, 1, null)]);
        await DrivingTests.DriveAsync(app, clock, 60);
        app.TripList.OnPageShown();
        var (groups, current, other, summary) = (app.TripList.Groups, app.TripList.Groups[0][0], app.TripList.Groups[0][1], app.TripList.Groups[0].Summary);
        app.TripList.Select(other);
        var open = app.TripList.Selected;
        await DrivingTests.DriveAsync(app, clock, 60);
        Assert.Same(groups, app.TripList.Groups);
        Assert.NotEqual((current, summary), (app.TripList.Groups[0][0], app.TripList.Groups[0].Summary));
        Assert.Same(open, app.TripList.Selected);  // el abierto no cambió: no se vuelve a leer
    });

    /// <summary>Un dato que nadie está viendo no debe detener el viaje si el adaptador no lo contesta.</summary>
    [Fact]
    public Task A_silent_answer_to_a_background_reading_does_not_stop_the_trip() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock) { RealVehicleIsTruck = true, WrapTransport = t => new BreakableTransport(t) { LoseAnswerTo = "0142" } };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        app.Show("Manejo");
        await DrivingTests.DriveAsync(app, clock, 45);
        Assert.Contains("0142\r", app.Written);
        var samples = app.Trips.Samples(Assert.Single(app.Trips.List()).Id);
        Assert.InRange(samples.Count, 40, 46);
        Assert.All(samples, s => Assert.Null(s.Volts));
        Assert.Contains(samples, s => s.Rail is not null);
        Assert.DoesNotContain(app.Statuses, s => s.StartsWith("Error"));
    });

    [Fact]
    public Task What_was_read_with_the_engine_off_or_from_the_simulator_is_not_of_the_next_trip() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = await ConnectAsync(ui, clock);
        app.Driving.OnExtra(0x42, 11.9);
        app.Driving.Step(0, 0, 0, isDMax: true, app.Driving.Seconds);  // llave en ON, motor apagado
        await DrivingTests.DriveAsync(app, clock, 3);
        app.Driving.OnExtra(0x42, 11.8);
        app.Driving.Stop();
        await DrivingTests.DriveAsync(app, clock, 3);
        app.Driving.KeepApart(true);
        app.Driving.OnExtra(0x42, 11.7);
        app.Driving.KeepApart(false);
        await DrivingTests.DriveAsync(app, clock, 60);
        Assert.All(app.Trips.Samples(Assert.Single(app.Trips.List()).Id), s => Assert.False(s.Volts < 12.5));
    });

    // ------------------------------------------------------------------ lista

    private static SavedTrip Trip(string start, double km, double liters, double? price = 33) =>
        new(0, DateTimeOffset.Parse(start + "-06:00", System.Globalization.CultureInfo.InvariantCulture), DateTimeOffset.Parse(start + "-06:00", System.Globalization.CultureInfo.InvariantCulture).AddMinutes(30),
            new TripTotals(km, liters, 1800, 300, 90, 2800), 86, price);

    [Fact]
    public Task They_are_grouped_by_week_and_by_month_with_totals() => UiThread.RunAsync(ui =>
    {
        // El reloj de la prueba marca el viernes 25 de diciembre de 2026 a las 6:00 de Guatemala.
        var app = new TestApp(ui, clock: new FakeClock());
        double gallon = DieselFuel.LitersPerGallon;
        foreach (var trip in new[]
                 {
                     Trip("2026-12-25T08:00:00", 30, gallon), Trip("2026-12-24T18:30:00", 10, gallon / 2), Trip("2026-12-21T07:00:00", 20, gallon / 2),
                     Trip("2026-12-20T09:00:00", 40, gallon, price: 30), Trip("2026-12-01T09:00:00", 1500, 30 * gallon), Trip("2025-11-30T09:00:00", 5, 0, price: null),
                     Trip("2026-12-25T09:00:00", 0.05, 0.01),
                 })
        {
            app.Trips.Save(trip, []);
        }
        var list = app.TripList;
        list.Refresh();
        Assert.Equal(["Esta semana", "Semana pasada", "30 nov – 6 dic", "24 – 30 nov 2025"], list.Groups.Select(g => g.Title));
        Assert.Equal("60.0 km · 30 km/gal · Q66.00", list.Groups[0].Summary);
        Assert.Equal(["Hoy, 08:00", "Ayer, 18:30", "lun 21 dic, 07:00"], list.Groups[0].Select(r => r.Title));
        Assert.Equal(("30.0 km · 30 min", "30 km/gal", "Q33.00", false), (list.Groups[0][0].Detail, list.Groups[0][0].Economy, list.Groups[0][0].Cost, list.Groups[0][0].IsCurrent));
        Assert.Equal("Q30.00", list.Groups[1][0].Cost);  // con el precio de ese día
        Assert.Equal(("5.0 km", "", ""), (list.Groups[3].Summary, list.Groups[3][0].Economy, list.Groups[3][0].Cost));
        list.IsMonthly = true;
        Assert.Equal(["Diciembre", "Noviembre 2025"], list.Groups.Select(g => g.Title));
        Assert.Equal("1\u202F600.0 km · 48 km/gal · Q1,086.00", list.Groups[0].Summary);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Deleting_the_current_trip_does_not_bring_it_back() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = await ConnectAsync(ui, clock);
        app.TripList.OnPageShown();
        await DrivingTests.DriveAsync(app, clock, 60);
        var row = Assert.Single(Assert.Single(app.TripList.Groups));  // la lista se actualizó sola
        Assert.True(row.IsCurrent);
        Assert.False(app.TripList.DeleteCommand.CanExecute(null));
        app.TripList.Select(row);
        Assert.Equal(["Consumo cada 100 m", "Velocidad", "RPM", "Refrigerante"], app.TripList.Selected!.Charts.Select(c => c.Title));
        Assert.Equal("Consumo y costo estimados, sin calibrar.", app.TripList.Selected.Note);

        await app.TripList.ShareCommand.ExecuteAsync(null);
        var file = Assert.Single(app.Shared);
        Assert.StartsWith("viaje-20261225-", file.FileName);
        Assert.Equal(app.Trips.Samples(row.Trip.Id).Count + 1, file.Content.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("2026-12-25T12:00:", file.Content);
        Assert.StartsWith("hora_utc,segundo,velocidad_kmh,rpm,carga_pct,consumo_l_h_estimado,refrigerante_c,voltaje_v,riel_kpa,aire_g_s,aire_admision_c\r\n", file.Content);
        Assert.All(file.Content.Split("\r\n", StringSplitOptions.RemoveEmptyEntries), l => Assert.Equal(10, l.Count(c => c == ',')));

        app.ConfirmAnswer = false;
        await app.TripList.DeleteCommand.ExecuteAsync(null);
        Assert.Single(app.Trips.List());
        app.ConfirmAnswer = true;
        await app.TripList.DeleteCommand.ExecuteAsync(null);
        Assert.Null(app.TripList.Selected);
        Assert.Equal(0, app.Driving.Trip.Kilometers);
        app.Driving.Save();
        Assert.Empty(app.Trips.List());
        await DrivingTests.DriveAsync(app, clock, 60);
        Assert.Single(app.Trips.List());  // lo que se maneja después es un viaje nuevo
    });

    [Fact]
    public void The_file_keeps_trips_between_openings_and_deleting_takes_the_samples()
    {
        string path = Path.Combine(Path.GetTempPath(), $"viajes-{Guid.NewGuid():N}.db");
        try
        {
            long id;
            using (var store = new TripStore(path))
            {
                id = store.Save(Trip("2026-12-25T08:00:00", 30, 3), [new(0, 40, 1600, 33.3, 2.345, 80), new(1, 41, 1650, 100, 0, null, 14.1, 45_130, 32.58, 41)]);
                Assert.Equal(id, store.Save(Trip("2026-12-25T08:00:00", 31, 3.1) with { Id = id }, [new(1, 99, 99, 9, 9, 9), new(2, 42, 1700, 0, 0, null)]));
            }
            using (var store = new TripStore(path))
            {
                Assert.Equal((31, 3.1, 86, 33), (store.List()[0].Totals.Kilometers, store.List()[0].Totals.Liters, store.List()[0].MaxCoolant, store.List()[0].PricePerGallon));
                Assert.Equal([new(0, 40, 1600, 33.3, 2.345, 80), new(1, 41, 1650, 100, 0, null, 14.1, 45_130, 32.58, 41), new(2, 42, 1700, 0, 0, null)], store.Samples(id));
                store.Delete(id);
                Assert.Empty(store.List());
                Assert.Empty(store.Samples(id));
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (string file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*"))
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public void The_file_of_the_previous_version_gets_the_new_columns_and_keeps_everything()
    {
        string path = Path.Combine(Path.GetTempPath(), $"viajes-{Guid.NewGuid():N}.db");
        try
        {
            using (var old = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
            {
                old.Open();
                using var create = old.CreateCommand();
                create.CommandText = """
                    CREATE TABLE trip(
                        id INTEGER PRIMARY KEY AUTOINCREMENT, start INTEGER NOT NULL, end INTEGER NOT NULL,
                        km REAL NOT NULL, liters REAL NOT NULL, seconds REAL NOT NULL, idle REAL NOT NULL, max_speed REAL NOT NULL, max_rpm REAL NOT NULL,
                        max_coolant REAL, price REAL, events INTEGER NOT NULL DEFAULT 0);
                    CREATE TABLE sample(
                        trip INTEGER NOT NULL REFERENCES trip(id) ON DELETE CASCADE, second INTEGER NOT NULL,
                        speed INTEGER NOT NULL, rpm INTEGER NOT NULL, load INTEGER NOT NULL, fuel INTEGER NOT NULL, coolant INTEGER,
                        PRIMARY KEY(trip, second)) WITHOUT ROWID;
                    CREATE TABLE event(
                        trip INTEGER NOT NULL REFERENCES trip(id) ON DELETE CASCADE, second INTEGER NOT NULL,
                        peak INTEGER NOT NULL, before INTEGER NOT NULL, after INTEGER NOT NULL,
                        PRIMARY KEY(trip, second)) WITHOUT ROWID;
                    INSERT INTO trip VALUES(1, 1767268800, 1767271800, 30, 2.6, 2990, 400, 80, 2800, 88, 33, 1);
                    INSERT INTO sample VALUES(1, 0, 40, 1600, 333, 2345, 80);
                    INSERT INTO event VALUES(1, 155, 200, 2, 17);
                    PRAGMA user_version=2;
                    """;
                create.ExecuteNonQuery();
            }
            for (int opened = 0; opened < 2; opened++)
            {
                using var store = new TripStore(path);
                Assert.Equal((30, true), (Assert.Single(store.List()).Totals.Kilometers, store.List()[0].KnowsEvents));
                Assert.Equal(new TripSample(0, 40, 1600, 33.3, 2.345, 80), store.Samples(1)[0]);
                Assert.Equal(new TripEvent(155, 2, 2, 17), Assert.Single(store.Events(1)));
                store.Save(store.List()[0], [new(1 + opened, 41, 1650, 30, 2, null, 14.2)]);
            }
            using var again = new TripStore(path);
            Assert.Equal(["", "14.2", "14.2"], again.Samples(1).Select(s => $"{s.Volts:0.0}"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (string file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*"))
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public void What_was_driven_since_a_moment_comes_from_the_trips()
    {
        using var store = new TripStore(":memory:");
        var start = DateTimeOffset.FromUnixTimeSeconds(1_798_200_000);
        // Uno viejo sin muestras, y uno de 100 s a 36 km/h que gasta el doble en la segunda mitad.
        store.Save(new SavedTrip(0, start.AddHours(-2), start.AddHours(-1), new TripTotals(40, 4, 3600), null, null), []);
        store.Save(new SavedTrip(0, start, start.AddSeconds(100), new TripTotals(1, 0.3, 100), null, null), [.. Enumerable.Range(0, 101).Select(i => new TripSample(i, 36, 1500, 30, i < 50 ? 1 : 2, null))]);
        Assert.Equal((41, 4.3), store.MeasuredSince(DateTimeOffset.MinValue));
        Assert.Equal((1, 0.3), store.MeasuredSince(start));
        Assert.Equal((0, 0), store.MeasuredSince(start.AddSeconds(100)));
        var (km, liters) = store.MeasuredSince(start.AddSeconds(50));
        Assert.Equal((0.5, 0.2), (Math.Round(km, 6), Math.Round(liters, 2)));
        (km, liters) = store.MeasuredSince(start.AddMinutes(-90));
        Assert.Equal((21, 2.3), (Math.Round(km, 6), Math.Round(liters, 6)));

        // Borrar un viaje no devuelve el diésel: si no, un llenado olvidado se compararía con km de más.
        store.Delete(store.List()[0].Id);
        Assert.Single(store.List());
        Assert.Equal((1, 0.3), store.MeasuredSince(start));
        Assert.Equal((41, 4.3), store.MeasuredSince(DateTimeOffset.MinValue));
    }

    // ------------------------------------------------------------------ gráficas

    [Fact]
    public void A_line_shows_stops_as_gaps_and_long_trips_are_averaged()
    {
        TripSample At(int second, double speed) => new(second, speed, 1500, 30, 3, null);
        var line = TripCharts.Line([At(0, 10), At(1, 20), At(100, 30), At(101, 40)], s => s.Speed);
        Assert.Equal([(0.0, 10.0, true), (1 / 101.0, 20, false), (100 / 101.0, 30, true), (1, 40, false)], line.Select(p => (p.X, p.Value, p.StartsLine)));
        var hours = TripCharts.Line([.. Enumerable.Range(0, 7201).Select(i => At(i, i % 2 == 0 ? 40 : 60))], s => s.Speed);
        Assert.InRange(hours.Count, 200, 241);
        Assert.All(hours.SkipLast(1), p => Assert.InRange(p.Value, 48, 52));
        Assert.Single(hours, p => p.StartsLine);
        Assert.Empty(TripCharts.Line([At(0, 10)], s => s.Coolant));
    }

    [Fact]
    public void Economy_is_split_by_distance()
    {
        // A 36 km/h, 10 m por segundo; la segunda mitad gasta el doble.
        TripSample At(int second, double liters) => new(second, 36, 1500, 30, liters, null);
        TripSample[] kilometer = [.. Enumerable.Range(0, 101).Select(i => At(i, i <= 50 ? 1.8 : 3.6))];
        var (bars, step) = TripCharts.Economy(kilometer, 1);
        Assert.Equal((0.1, 10), (step, bars.Count));
        Assert.Equal(36 / (1.8 / DieselFuel.LitersPerGallon), bars[0], 1);
        Assert.Equal(bars[0] / 2, bars[^1], 1);
        Assert.Equal(bars[0] / 2, TripCharts.Economy(kilometer, 2).Bars[0], 1);  // con la calibración
        var (many, wide) = TripCharts.Economy([.. Enumerable.Range(0, 9001).Select(i => At(i, 1.8))], 1);
        Assert.Equal((5, 18), (wide, many.Count));
        Assert.Equal([200.0], TripCharts.Economy([.. Enumerable.Range(0, 11).Select(i => At(i, 0))], 1).Bars);  // en bajada, sin gastar
        Assert.Empty(TripCharts.Economy([], 1).Bars);
    }

    [Theory]
    [InlineData(55, 60)]
    [InlineData(2990, 3000)]
    [InlineData(3001, 4000)]
    [InlineData(100, 100)]
    [InlineData(86, 100)]
    [InlineData(0, 1)]
    public void The_top_of_the_scale_is_a_round_number(double value, double expected) => Assert.Equal(expected, TripCharts.RoundUp(value), 6);
}
