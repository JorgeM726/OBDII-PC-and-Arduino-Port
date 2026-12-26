using Microsoft.Data.Sqlite;
using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>Frenazos, acelerones y la ruta del viaje. Las coordenadas son inventadas: ninguna es de un lugar real del usuario.</summary>
public class RouteTests
{
    private const double Latitude = 10, Longitude = -20;

    /// <summary>A tantos metros al norte y al este del origen.</summary>
    private static GeoFix At(double north, double east, double? speed = 50, double accuracy = 5) =>
        new(Latitude + north / 111_195, Longitude + east / 111_195 / Math.Cos(Latitude * Math.PI / 180), speed, accuracy);

    private static async Task<(TestApp App, FakeClock Clock, BreakableTransport Transport)> ConnectAsync(UiThread ui, ConnectionKind kind = ConnectionKind.BluetoothClassic)
    {
        var clock = new FakeClock();
        BreakableTransport? transport = null;
        var app = new TestApp(ui, clock: clock) { RealVehicleIsTruck = true, WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(kind);
        app.Show("Manejo");
        return (app, clock, transport!);
    }

    private static void Speed(BreakableTransport transport, int kmh) => transport.Answers["010D"] = $"7E8 03 41 0D {kmh:X2}";

    [Fact]
    public Task A_hard_stop_is_saved_with_its_time_and_shown() => UiThread.RunAsync(async ui =>
    {
        var (app, clock, transport) = await ConnectAsync(ui);
        Speed(transport, 60);
        await DrivingTests.DriveAsync(app, clock, 30, i => Speed(transport, i < 20 ? 60 : Math.Max(0, 60 - (i - 19) * 20)));
        var trip = Assert.Single(app.Trips.List());
        var stop = Assert.Single(app.Trips.Events(trip.Id));
        Assert.InRange(stop.Second, 18, 22);
        Assert.InRange(stop.Peak, -6, -4.5);  // 20 km/h por segundo
        Assert.Equal((60.0, true), (stop.SpeedBefore, stop.IsBraking));

        app.TripList.Refresh();
        app.TripList.Select(app.TripList.Groups[0][0]);
        var detail = app.TripList.Selected!;
        Assert.Equal(("1 frenazo", false), (detail.EventsTitle, detail.HasMap));
        Assert.StartsWith("Frenazo, de 60 a ", Assert.Single(detail.Events).Text);
        Assert.Single(detail.Charts.Single(c => c.Title == "Velocidad").Marks);
        Assert.All(detail.Charts.Where(c => c.Title != "Velocidad"), c => Assert.Empty(c.Marks));
    });

    [Fact]
    public Task One_still_in_progress_when_reading_stops_belongs_to_that_trip() => UiThread.RunAsync(async ui =>
    {
        var (app, clock, transport) = await ConnectAsync(ui);
        Speed(transport, 60);
        await DrivingTests.DriveAsync(app, clock, 25, i => Speed(transport, i < 22 ? 60 : 60 - (i - 21) * 20));
        Assert.Single(app.Trips.Events(app.Trips.List()[0].Id));
        clock.Advance(TimeSpan.FromMinutes(40));
        Speed(transport, 40);
        await DrivingTests.DriveAsync(app, clock, 25);
        Assert.Empty(app.Trips.Events(app.Trips.List()[0].Id));
    });

    [Fact]
    public Task The_route_is_off_until_the_user_turns_it_on() => UiThread.RunAsync(async ui =>
    {
        var (app, clock, transport) = await ConnectAsync(ui);
        Speed(transport, 60);
        Assert.False(app.TripList.SavesRoute);
        await DrivingTests.DriveAsync(app, clock, 20, i => app.Move(At(i * 17, 0)));
        Assert.False(app.IsLocating);
        Assert.False(app.Routes.Any());

        app.LocationAnswer = false;
        app.TripList.SavesRoute = true;
        await TestApp.WaitUntilAsync(() => !app.TripList.SavesRoute, "que vuelva a apagarse");
        Assert.StartsWith("Falta el permiso", app.TripList.RouteNote);
        Assert.False(app.Route.IsOn);

        app.LocationAnswer = true;
        app.TripList.SavesRoute = true;
        await TestApp.WaitUntilAsync(() => app.Route.IsOn, "que se encienda");
        Assert.False(app.IsLocating);  // todavía no se está leyendo
        await DrivingTests.DriveAsync(app, clock, 40, i =>
        {
            Assert.True(app.IsLocating);
            app.Move(At(i * 17, i));
        });
        Assert.False(app.IsLocating);
        var trip = app.Trips.List()[0];
        var points = app.Routes.Points(trip.Id, trip.Start);
        Assert.InRange(points.Count, 36, 40);
        Assert.InRange(TripRoute.Meters(points[0], points[^1]), 600, 680);

        // Nunca en el registro ni en la hoja de cálculo.
        app.TripList.Refresh();
        app.TripList.Select(app.TripList.Groups[0][0]);
        Assert.True(app.TripList.Selected!.HasMap);
        await app.TripList.ShareCommand.ExecuteAsync(null);
        string shared = app.Shared[0].Content + string.Join('\n', app.Session.Log.ReadFrom(0).Lines);
        Assert.DoesNotContain("10.00", shared);
        Assert.DoesNotContain("-20", shared.Replace("2026-12-", string.Empty));

        app.TripList.OnPageShown();
        Assert.True(app.TripList.HasRoutes);
        await app.TripList.DeleteRoutesCommand.ExecuteAsync(null);
        Assert.Equal((false, false), (app.Routes.Any(), app.TripList.HasRoutes));
        Assert.Single(app.Trips.List());  // el viaje se queda
        app.TripList.SavesRoute = false;
        Assert.False(app.Route.IsOn);
    });

    [Fact]
    public Task With_the_simulator_the_gps_stays_off() => UiThread.RunAsync(async ui =>
    {
        var (app, clock, _) = await ConnectAsync(ui, ConnectionKind.SimulatorTruck);
        app.LocationAllowed = true;
        await app.Route.TurnOnAsync();
        await DrivingTests.DriveAsync(app, clock, 10, _ => Assert.False(app.IsLocating));
    });

    [Fact]
    public Task Standing_still_or_with_bad_signal_adds_no_points_and_deleting_a_trip_takes_its_route() => UiThread.RunAsync(async ui =>
    {
        var (app, clock, transport) = await ConnectAsync(ui);
        await app.Route.TurnOnAsync();
        Speed(transport, 60);
        await DrivingTests.DriveAsync(app, clock, 40, i => app.Move(i < 20 ? At(i * 17, 0) : i < 30 ? At(19 * 17 + i % 3, 2) : At(5000, 5000, accuracy: 300)));
        var trip = app.Trips.List()[0];
        Assert.InRange(app.Routes.Points(trip.Id, trip.Start).Count, 18, 20);
        Assert.Empty(app.Routes.Points(trip.Id, trip.Start.AddHours(1)));  // el mismo número, pero otro viaje
        app.TripList.Refresh();
        app.TripList.Select(app.TripList.Groups[0][0]);
        await app.TripList.DeleteCommand.ExecuteAsync(null);
        Assert.False(app.Routes.Any());
    });

    [Fact]
    public Task After_enough_steady_driving_it_tells_how_far_the_speed_is_from_the_gps() => UiThread.RunAsync(async ui =>
    {
        var (app, clock, transport) = await ConnectAsync(ui);
        await app.Route.TurnOnAsync();
        Speed(transport, 60);
        await DrivingTests.DriveAsync(app, clock, 80, i => app.Move(At(i * 17, 0, speed: 57.6)));
        app.TripList.OnPageShown();
        Assert.Equal("La camioneta reporta 4 % más velocidad que el GPS.", app.TripList.SpeedNote);
        Assert.Equal(app.Route.SpeedRatio, new TestApp(ui, saved: app.Saved).Route.SpeedRatio);  // se recuerda
    });

    [Fact]
    public Task A_slow_answer_after_the_speed_is_not_a_hard_stop() => UiThread.RunAsync(async ui =>
    {
        // Frena suave, a 2.2 m/s², y de vez en cuando otra respuesta tarda.
        var (app, clock, transport) = await ConnectAsync(ui);
        double begun = -1, last = -1;
        transport.Answering = command =>
        {
            double now = clock.GetElapsedTime(0).TotalSeconds;
            if (command == "010D")
            {
                begun = begun < 0 ? now : begun;
                Speed(transport, (int)Math.Max(0, 100 - Math.Max(0, now - begun - 20) * 8));
                last = now;
            }
            else if (command is "0104" && now - begun > 20 && (int)(now - begun) % 4 == 0)
            {
                clock.Advance(TimeSpan.FromSeconds(0.9));
            }
        };
        await DrivingTests.DriveAsync(app, clock, 34);
        Assert.True(last > begun + 30);
        Assert.Empty(app.Trips.Events(app.Trips.List()[0].Id));
    });

    [Fact]
    public Task A_position_before_the_first_reading_does_not_go_to_the_previous_trip() => UiThread.RunAsync(async ui =>
    {
        var (app, clock, transport) = await ConnectAsync(ui);
        await app.Route.TurnOnAsync();
        Speed(transport, 60);
        await DrivingTests.DriveAsync(app, clock, 20, i => app.Move(At(i * 17, 0)));
        var first = app.Trips.List()[0];
        int before = app.Routes.Points(first.Id, first.Start).Count;

        clock.Advance(TimeSpan.FromHours(10));
        app.Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ObdSession.IsLiveRunning) && app.Session.IsLiveRunning)
            {
                app.Move(At(9000, 9000));  // el GPS contesta antes que la camioneta
            }
        };
        await DrivingTests.DriveAsync(app, clock, 20, i => app.Move(At(9000 + i * 17, 9000)));
        Assert.Equal(before, app.Routes.Points(first.Id, first.Start).Count);
        var second = app.Trips.List()[0];
        Assert.NotEqual(first.Id, second.Id);
        Assert.InRange(app.Routes.Points(second.Id, second.Start).Count, 17, 20);
    });

    [Fact]
    public Task Losing_the_permission_later_is_told() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.Route.TurnOnAsync();
        app.TripList.OnPageShown();
        Assert.StartsWith("Se guarda mientras", app.TripList.RouteNote);
        app.LocationAllowed = false;  // "solo esta vez"
        app.TripList.OnPageShown();
        Assert.StartsWith("Falta el permiso", app.TripList.RouteNote);
    });

    [Fact]
    public void Deleting_a_route_leaves_nothing_in_the_files()
    {
        string path = Path.Combine(Path.GetTempPath(), $"rutas-{Guid.NewGuid():N}.db");
        var start = DateTimeOffset.FromUnixTimeSeconds(1_798_000_000);
        bool Contains(double degrees)
        {
            // SQLite guarda los enteros con el byte más alto primero.
            byte[] wanted = BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness((int)Math.Round(degrees * 1e6)));
            return Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*").Any(f =>
            {
                using var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                return bytes.AsSpan().IndexOf(wanted) >= 0;
            });
        }
        try
        {
            using var store = new RouteStore(path);
            store.Save(1, start, [new RoutePoint(0, 12.345678, -23.456789, 40)]);
            store.Save(2, start, [new RoutePoint(0, 34.567891, -45.678912, 40)]);
            Assert.True(Contains(12.345678));
            store.Delete(1);
            Assert.Equal((false, true), (Contains(12.345678), Contains(34.567891)));
            store.DeleteAll();
            Assert.Equal((false, false), (Contains(34.567891), store.Any()));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (string file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*"))
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public Task If_the_route_file_fails_the_trip_still_opens() => UiThread.RunAsync(ui =>
    {
        string missing = Path.Combine(Path.GetTempPath(), "obd-sin-esta-carpeta", Guid.NewGuid().ToString("N"), "rutas.db");
        var app = new TestApp(ui, clock: new FakeClock(), routes: new RouteStore(missing));
        app.Trips.Save(new SavedTrip(0, new FakeClock().GetUtcNow(), new FakeClock().GetUtcNow().AddMinutes(5), new TripTotals(3, 0.3, 300, 0, 50, 2000), 80, 33), [Sample(0, 40), Sample(1, 41)]);
        app.TripList.OnPageShown();
        app.TripList.Select(app.TripList.Groups[0][0]);
        Assert.False(app.TripList.Selected!.HasMap);
        Assert.Contains(app.Session.Log.ReadFrom(0).Lines, l => l.Contains("No se pudo leer la ruta"));
        return Task.CompletedTask;
    });

    [Fact]
    public void A_database_of_the_previous_version_keeps_its_trips_and_says_it_does_not_know_the_events()
    {
        string path = Path.Combine(Path.GetTempPath(), $"viajes-{Guid.NewGuid():N}.db");
        try
        {
            using (var old = new SqliteConnection($"Data Source={path}"))
            {
                old.Open();
                using var create = old.CreateCommand();
                create.CommandText = """
                    CREATE TABLE trip(id INTEGER PRIMARY KEY AUTOINCREMENT, start INTEGER NOT NULL, end INTEGER NOT NULL, km REAL NOT NULL, liters REAL NOT NULL, seconds REAL NOT NULL,
                        idle REAL NOT NULL, max_speed REAL NOT NULL, max_rpm REAL NOT NULL, max_coolant REAL, price REAL);
                    CREATE INDEX trip_start ON trip(start);
                    CREATE TABLE sample(trip INTEGER NOT NULL REFERENCES trip(id) ON DELETE CASCADE, second INTEGER NOT NULL, speed INTEGER NOT NULL, rpm INTEGER NOT NULL, load INTEGER NOT NULL,
                        fuel INTEGER NOT NULL, coolant INTEGER, PRIMARY KEY(trip, second)) WITHOUT ROWID;
                    INSERT INTO trip VALUES(1, 1767268800, 1767269400, 3, 0.5, 600, 200, 50, 2500, 70, 33);
                    INSERT INTO sample VALUES(1, 0, 10, 1000, 300, 1500, 40);
                    PRAGMA user_version=1;
                    """;
                create.ExecuteNonQuery();
            }
            using var store = new TripStore(path);
            var trip = Assert.Single(store.List());
            Assert.Equal((3, false), (trip.Totals.Kilometers, trip.KnowsEvents));
            Assert.Single(store.Samples(1));
            store.Save(trip with { KnowsEvents = true }, [], [new TripEvent(5, -4.2, 60, 20)]);
            Assert.False(store.List()[0].KnowsEvents);  // la primera parte sigue sin saberse
            long second = store.Save(trip with { Id = 0, KnowsEvents = true }, [], [new TripEvent(5, -4.2, 60, 20), new TripEvent(9, 2.5, 10, 40)]);
            Assert.Equal([new(5, -4.2, 60, 20), new(9, 2.5, 10, 40)], store.Events(second));
            Assert.True(store.List().Single(t => t.Id == second).KnowsEvents);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (string file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*"))
            {
                File.Delete(file);
            }
        }
    }

    // ------------------------------------------------------------------ el dibujo

    private static RoutePoint Point(int second, double north, double east) => At(north, east) is var fix ? new(second, fix.Latitude, fix.Longitude, 30) : null!;

    private static TripSample Sample(int second, double speed) => new(second, speed, 1500, 30, 3, null);

    [Fact]
    public void The_map_keeps_the_shape_with_north_up()
    {
        // Un cuadrado de 1 km: norte, este, sur.
        var map = TripRoute.Build([Point(0, 0, 0), Point(60, 1000, 0), Point(70, 1000, 20), Point(120, 1000, 1000), Point(180, 0, 1000)], [], [])!;
        var (a, b, d, e) = (map.Points[0], map.Points[1], map.Points[3], map.Points[4]);
        Assert.Equal(a.X, b.X, 3);
        Assert.True(b.Y < a.Y);                       // al norte, hacia arriba
        Assert.True(d.X > b.X);                       // al este, a la derecha
        Assert.Equal(a.Y - b.Y, d.X - b.X, 2);        // un kilómetro mide lo mismo en los dos sentidos
        Assert.Equal(a.Y, e.Y, 3);
        Assert.All(map.Points, p => Assert.True(p.X is > 0 and < 1 && p.Y is > 0 and < 1));
        Assert.Equal("200 m", map.GridText);
        Assert.Equal(0.2, map.GridSize / (a.Y - b.Y), 2);
    }

    [Fact]
    public void Colors_follow_the_speed_and_a_gap_is_not_joined()
    {
        RoutePoint[] points = [Point(0, 0, 0), Point(10, 100, 0), Point(20, 300, 0), Point(30, 600, 0), Point(200, 3000, 0), Point(300, 3010, 0)];
        var map = TripRoute.Build(points, [Sample(0, 10), Sample(10, 30), Sample(20, 60), Sample(30, 95)], [new(15, -4, 30, 5), new(100, 3, 10, 40), new(205, 3, 10, 40)])!;
        Assert.Equal([0, 1, 2, 3, 1, 1], map.Points.Select(p => p.Band));  // sin muestra cerca, la del GPS
        Assert.Equal([true, false, false, false, true, false], map.Points.Select(p => p.StartsLine));  // detenido no es un hueco
        Assert.Equal([true, false], map.Marks.Select(m => m.IsBraking));  // el del segundo 100 cae en el hueco: no se sabe dónde fue
        Assert.Equal((map.Points[1].Y + map.Points[2].Y) / 2, map.Marks[0].Y, 6);
        Assert.Null(TripRoute.Build([Point(0, 0, 0)], [], []));
    }
}
