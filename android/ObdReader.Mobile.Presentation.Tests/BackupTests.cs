using System.IO.Compression;
using System.Text;
using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Backup;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.Upkeep;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>Guardar todo en un archivo y recuperarlo en otro teléfono, o después de volver a instalar.</summary>
public sealed class BackupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"respaldo-{Guid.NewGuid():N}");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class Settings : ISettingsStore
    {
        public Dictionary<string, string> Saved { get; } = [];

        public string? Get(string key) => Saved.GetValueOrDefault(key);

        public void Set(string key, string? value)
        {
            if (value is null)
            {
                Saved.Remove(key);
            }
            else
            {
                Saved[key] = value;
            }
        }
    }

    /// <summary>Un teléfono: su carpeta y sus ajustes.</summary>
    private sealed class Phone(string folder) : IDisposable
    {
        public string Folder { get; } = Directory.CreateDirectory(folder).FullName;
        public Settings Store { get; } = new();
        public TripStore Trips { get; private set; } = new(Path.Combine(folder, BackupService.TripsFile));
        public RouteStore Routes { get; private set; } = new(Path.Combine(folder, BackupService.RoutesFile));

        public BackupService Service => new(new AppSettings(Store), Trips, Routes, Folder, "9.9.9", new FakeClock());

        public MemoryStream Backup()
        {
            var file = new MemoryStream();
            Service.Create(file);
            file.Position = 0;
            return file;
        }

        /// <summary>Se cierra la app y se vuelve a abrir.</summary>
        public bool Reopen()
        {
            Dispose();
            bool applied = BackupService.ApplyAccepted(Folder, Store);
            (Trips, Routes) = (new(Path.Combine(Folder, BackupService.TripsFile)), new(Path.Combine(Folder, BackupService.RoutesFile)));
            return applied;
        }

        public void Dispose()
        {
            Trips.Dispose();
            Routes.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
    }

    private static readonly DateTimeOffset Start = new(2026, 12, 20, 14, 0, 0, TimeSpan.Zero);

    private Phone NewPhone(string name, int trips, bool routes = true)
    {
        var phone = new Phone(Path.Combine(_root, name));
        for (int i = 0; i < trips; i++)
        {
            var start = Start.AddDays(i);
            long id = phone.Trips.Save(
                new SavedTrip(0, start, start.AddMinutes(10), new TripTotals(10 + i, 1, 600, 60, 80, 2500), 85, 33), [new(0, 40, 1600, 30, 2, 80, 14.1), new(1, 41, 1650, 31, 2.1, null)], [new(1, 2.4, 0, 18)]);
            if (routes)
            {
                phone.Routes.Save(id, start, [new(0, 1.5, -2.5, 40), new(5, 1.501, -2.5, 41)]);  // en el golfo de Guinea
            }
        }
        var settings = new AppSettings(phone.Store)
        {
            Fills = [.. Enumerable.Range(0, trips).Select(i => new TankFill(Start.AddDays(i), 50_000 + i * 400, 12.5, 400, IsFull: true, i * 400, i * 40))],
            Measured = (trips * 400, trips * 40), TankCapacity = 76, SavesRoute = routes, CarTheme = CarTheme.Light,
        };
        settings.SetPrice(FuelKind.Diesel, 32, new DateOnly(2026, 12, 21));
        return phone;
    }

    [Fact]
    public void Everything_comes_back_on_another_phone()
    {
        using var old = NewPhone("viejo", trips: 3);
        using var fresh = NewPhone("nuevo", trips: 1);  // ya se había usado un poco
        fresh.Store.Set("car.tiles", "05");  // el respaldo no lo trae
        ServiceRecord[] services = [new("aceite.Replace", new DateOnly(2026, 8, 1), 60_000), new("refrigerante.Replace", new DateOnly(2026, 9, 1), null)];
        new AppSettings(old.Store).Services = services;
        using var file = old.Backup();

        var (info, problem) = fresh.Service.Prepare(file);
        Assert.Equal((new BackupInfo(new FakeClock().GetUtcNow(), 3, 3, HasRoutes: true, Services: 2), ""), (info, problem));
        Assert.Single(fresh.Trips.List());  // todavía no cambió nada
        fresh.Service.Accept();
        Assert.True(fresh.Reopen());

        Assert.Equal(services, new AppSettings(fresh.Store).Services);
        Assert.Equal(old.Trips.List(), fresh.Trips.List());
        Assert.All(old.Trips.List(), t =>
        {
            Assert.Equal(old.Trips.Samples(t.Id), fresh.Trips.Samples(t.Id));
            Assert.Equal(old.Trips.Events(t.Id), fresh.Trips.Events(t.Id));
            Assert.Equal(old.Routes.Points(t.Id, t.Start), fresh.Routes.Points(t.Id, t.Start));
            Assert.Equal(2, fresh.Routes.Points(t.Id, t.Start).Count);
        });
        Assert.Equal(old.Store.Saved.OrderBy(s => s.Key), fresh.Store.Saved.OrderBy(s => s.Key));
        Assert.Equal(["rutas.db", "viajes.db"], Directory.GetFileSystemEntries(fresh.Folder).Select(Path.GetFileName).Where(n => !n!.Contains('-')).Order());  // no queda nada suelto
        Assert.False(fresh.Reopen());  // una sola vez
        fresh.Trips.Save(fresh.Trips.List()[0], [new(7, 1, 900, 1, 1, null)]);  // y se puede seguir usando
        Assert.Equal(3, fresh.Trips.List().Count);
    }

    [Fact]
    public void A_backup_without_routes_leaves_none_of_the_previous_ones()
    {
        using var old = NewPhone("viejo", trips: 2, routes: false);
        using var fresh = NewPhone("nuevo", trips: 1);
        using var file = old.Backup();
        Assert.False(fresh.Service.Prepare(file).Info!.HasRoutes);
        fresh.Service.Accept();
        fresh.Reopen();
        Assert.Equal((2, false), (fresh.Trips.List().Count, fresh.Routes.Any()));  // si no, serían de otros viajes
    }

    /// <summary>Se apagó el teléfono entre un paso y otro: al abrir otra vez se termina.</summary>
    [Theory]
    [InlineData(BackupService.TripsFile)]
    [InlineData(BackupService.RoutesFile)]
    public void If_it_is_cut_halfway_it_finishes_the_next_time(string moved)
    {
        using var old = NewPhone("viejo", trips: 3);
        using var fresh = NewPhone("nuevo", trips: 1);
        using (var file = old.Backup())
        {
            fresh.Service.Prepare(file);
        }
        fresh.Service.Accept();
        fresh.Dispose();
        foreach (string name in moved == BackupService.RoutesFile ? new[] { BackupService.TripsFile, BackupService.RoutesFile } : [BackupService.TripsFile])
        {
            foreach (string leftover in Directory.GetFiles(fresh.Folder, name + "*"))
            {
                File.Delete(leftover);
            }
            File.Move(Path.Combine(fresh.Folder, "por-recuperar", name), Path.Combine(fresh.Folder, name));
        }
        Assert.True(fresh.Reopen());
        Assert.Equal((3, 3, true), (fresh.Trips.List().Count, new AppSettings(fresh.Store).Fills.Count, fresh.Routes.Any()));
    }

    [Fact]
    public void Chosen_but_not_accepted_changes_nothing()
    {
        using var old = NewPhone("viejo", trips: 3);
        using var fresh = NewPhone("nuevo", trips: 1);
        using var file = old.Backup();
        Assert.NotNull(fresh.Service.Prepare(file).Info);
        Assert.False(fresh.Reopen());  // la app se cerró con la pregunta abierta
        Assert.Single(fresh.Trips.List());
        Assert.DoesNotContain(Directory.GetDirectories(fresh.Folder), d => d.EndsWith("por-recuperar"));
    }

    [Fact]
    public void What_is_not_a_good_backup_is_refused_and_nothing_is_lost()
    {
        using var old = NewPhone("viejo", trips: 3);
        using var phone = NewPhone("nuevo", trips: 1);
        byte[] good = old.Backup().ToArray();
        MemoryStream With(Action<ZipArchive> change)
        {
            var file = new MemoryStream();
            file.Write(good);
            using (var zip = new ZipArchive(file, ZipArchiveMode.Update, leaveOpen: true))
            {
                change(zip);
            }
            file.Position = 0;
            return file;
        }

        void Replace(ZipArchive zip, string name, byte[] content)
        {
            zip.GetEntry(name)!.Delete();
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(content);
        }

        string manifest(string app, int format) => $$"""{"App":"{{app}}","Format":{{format}},"Version":"99.0","Date":"2026-12-25T12:00:00+00:00","HasRoutes":true}""";
        byte[] damaged = new byte[8192];
        Encoding.ASCII.GetBytes("SQLite format 3\0").CopyTo(damaged, 0);
        foreach (var (file, why) in new (Stream, string)[]
                 {
                     (new MemoryStream("no es un zip"u8.ToArray()), "no se puede leer como respaldo"),
                     (new MemoryStream(good[..(good.Length / 2)]), "no se puede leer como respaldo"),
                     (With(z => z.GetEntry("respaldo.json")!.Delete()), "no es un respaldo de esta app"),
                     (With(z => Replace(z, "respaldo.json", Encoding.UTF8.GetBytes(manifest("otra", 1)))), "no es un respaldo de esta app"),
                     (With(z => Replace(z, "respaldo.json", Encoding.UTF8.GetBytes(manifest("obdreader", 2)))), "de una versión más nueva (99.0)"),
                     (With(z => z.GetEntry("viajes.db")!.Delete()), "está incompleto"),
                     (With(z => z.GetEntry("rutas.db")!.Delete()), "está incompleto"),
                     (With(z => Replace(z, "viajes.db", damaged)), "está dañado"),
                     (With(z => Replace(z, "viajes.db", "hola"u8.ToArray())), "está dañado"),
                     (With(z => Replace(z, "ajustes.json", "{"u8.ToArray())), "no se puede leer como respaldo"),
                 })
        {
            var (info, problem) = phone.Service.Prepare(file);
            Assert.Null(info);
            Assert.Contains(why, problem);
        }
        Assert.False(phone.Reopen());
        Assert.Equal((1, 1), (phone.Trips.List().Count, new AppSettings(phone.Store).Fills.Count));
    }

    /// <summary>Si alguien agrega un ajuste y olvida ponerlo en la lista, se perdería al recuperar un respaldo.</summary>
    [Fact]
    public void Every_setting_is_in_the_backup()
    {
        var store = new Settings();
        var settings = new AppSettings(store)
        {
            LastConnection = new RememberedConnection(ConnectionKind.BluetoothClassic, "00:11:22:33:44:55", BluetoothMethod.Automatic, ProtocolOptions.FromKey("0")), ConnectOnOpen = true,
            LiveMarks = new Dictionary<int, bool> { [5] = true }, CarTiles = [0x05], CarTheme = CarTheme.Dark, Trip = new TripTotals(1, 1, 1, 1, 1, 1), TripMaxCoolant = 80,
            TripLastReading = Start, TripStart = Start, TripId = 1, GearDirect = 30, FuelKind = FuelKind.Diesel, PricesChecked = Start, UpdatesPrice = true, IsThreeLiters = false,
            Fills = [new TankFill(Start, 1, 1, 1, true, 1, 1)], Measured = (1, 1), OdometerCheck = new(1, 1, 1, Start), SavesRoute = true, SpeedCheck = new SpeedCheckTotals(1, 1, 1), TankCapacity = 76, LiveView = "Viaje",
            Services = [new("aceite.Replace", new DateOnly(2026, 8, 1), 60_000)], Is4x4 = true, Roads = Roads.Dust,
        };
        settings.SetTold(inCar: false, ["aceite.Replace"]);
        settings.SetTold(inCar: true, ["aceite.Replace"]);
        foreach (var kind in Enum.GetValues<FuelKind>())
        {
            settings.SetPrice(kind, 30, new DateOnly(2026, 12, 21));
        }
        var writable = typeof(AppSettings).GetProperties().Where(p => p.CanWrite).Select(p => p.Name);
        Assert.Equal(25, writable.Count());  // si agregaste uno, ponlo también arriba y en AppSettings.All
        Assert.Equal(store.Saved.OrderBy(s => s.Key), settings.Export().OrderBy(s => s.Key));
        settings.Import(new Dictionary<string, string> { ["car.theme"] = "Light", ["otra.cosa"] = "x" });
        Assert.Equal([new("car.theme", "Light")], store.Saved);
    }

    // ------------------------------------------------------------------ pantalla

    private sealed class Files : IBackupFiles
    {
        public Dictionary<string, byte[]> Downloads { get; } = [];
        public Stream? Picked { get; set; }
        public string? Failure { get; set; }
        public int Restarts { get; private set; }

        public Task<string> SaveAsync(string name, Action<Stream> write)
        {
            var file = new MemoryStream();
            write(file);
            if (Failure is { } why)
            {
                throw new IOException(why);
            }
            Downloads[name] = file.ToArray();
            return Task.FromResult("Descargas");
        }

        public Task<Stream?> PickAsync() => Task.FromResult(Picked);

        public void Restart() => Restarts++;
    }

    [Fact]
    public Task On_the_screen_it_says_what_it_brings_and_asks_before_replacing() => UiThread.RunAsync(async ui =>
    {
        using var phone = NewPhone("viejo", trips: 2);
        var clock = new FakeClock();
        var app = new TestApp(ui, saved: phone.Store.Saved, clock: clock, trips: phone.Trips, routes: phone.Routes) { RealVehicleIsTruck = true };
        var files = new Files();
        var screen = new BackupViewModel(phone.Service, app.Session, app.Driving, files, app, app.Session.Log, clock);
        await screen.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Listo: 2 viajes y 2 llenados, con sus rutas. Quedó en Descargas como lector-obd2-20261225-060000.zip.", screen.Message);

        app.Upkeep.Add([new("aceite.Replace", new DateOnly(2026, 8, 1), null)]);
        await screen.SaveCommand.ExecuteAsync(null);
        Assert.StartsWith("Listo: 2 viajes, 2 llenados y 1 mantenimiento, con sus rutas.", screen.Message);
        app.Upkeep.Remove(app.Upkeep.Records[0]);
        files.Downloads.Clear();
        await screen.SaveCommand.ExecuteAsync(null);

        await screen.RestoreCommand.ExecuteAsync(null);  // no eligió ninguno
        Assert.Equal(("", 0), (screen.Message, files.Restarts));

        files.Picked = new MemoryStream(files.Downloads.Values.Single());
        app.ConfirmAnswer = false;
        await screen.RestoreCommand.ExecuteAsync(null);
        Assert.StartsWith("Es del 25 de diciembre y trae 2 viajes y 2 llenados, con sus rutas. Reemplaza todo", app.Dialogs[^1]);
        Assert.Equal((0, false), (files.Restarts, Directory.Exists(Path.Combine(phone.Folder, "por-recuperar"))));

        files.Picked = new MemoryStream("otra cosa"u8.ToArray());
        await screen.RestoreCommand.ExecuteAsync(null);
        Assert.Contains("no se puede leer como respaldo", screen.Message);

        app.ConfirmAnswer = true;
        files.Picked = new MemoryStream(files.Downloads.Values.Single());
        await screen.RestoreCommand.ExecuteAsync(null);
        Assert.Equal((1, true), (files.Restarts, File.Exists(Path.Combine(phone.Folder, "por-recuperar", "listo"))));

        files.Failure = "sin espacio";
        await screen.SaveCommand.ExecuteAsync(null);
        Assert.StartsWith("No se pudo guardar el respaldo.", screen.Message);
        Assert.Contains(app.Session.Log.ReadFrom(0).Lines, l => l.Contains("sin espacio"));

        // Manejando se puede guardar, con el viaje en curso; recuperar, no.
        files.Failure = null;
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        app.Show("Manejo");
        await DrivingTests.DriveAsync(app, clock, 60, second =>
        {
            if (second == 55)
            {
                screen.SaveCommand.Execute(null);
                screen.RestoreCommand.Execute(null);
            }
        });
        Assert.Equal("Primero detén la lectura en En vivo.", screen.Message);
        using var other = NewPhone("nuevo", trips: 0, routes: false);
        Assert.Equal(3, other.Service.Prepare(new MemoryStream(files.Downloads.Values.Last())).Info!.Trips);
    });
}
