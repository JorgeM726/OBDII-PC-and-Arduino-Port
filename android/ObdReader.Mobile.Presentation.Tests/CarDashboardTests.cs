using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Transports;
using ObdReader.Mobile.Presentation.Vehicles;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>El tablero de Android Auto, sin Android: qué lee, qué muestra y qué hace su botón.</summary>
public class CarDashboardTests
{
    private static string Names(CarDashboard car) => string.Join(", ", car.Frame().Tiles.Select(t => t.Name));

    private static List<string> Asked(TestApp app, long since) =>
        [.. app.Session.Log.ReadFrom(since).Lines.Select(l => l.Split(">> ")).Where(l => l.Length == 2 && l[1].StartsWith("01")).Select(l => l[1])];

    /// <summary>Se leen de vez en cuando para el viaje, aunque no estén en ese tablero.</summary>
    private static readonly string[] OnlySaved = ["0110", "010F"];

    [Fact]
    public Task Opening_it_connects_and_reads_with_the_phone_locked() => UiThread.RunAsync(async ui =>
    {
        var first = new TestApp(ui) { RealVehicleIsTruck = true };
        await first.ConnectAsync(ConnectionKind.BluetoothClassic);
        await first.Connection.DisconnectCommand.ExecuteAsync(null);

        // Android Auto arranca la app sin abrir ninguna pantalla del teléfono.
        var app = new TestApp(ui, saved: first.Saved) { RealVehicleIsTruck = true };
        app.Live.IsOnScreen = false;
        var car = app.CreateCar();
        Assert.Equal((DashboardAction.Connect, "Sin conexión con el adaptador. Toca la pantalla y pulsa Conectar."), (car.Action, car.Frame().Message));
        await car.OpenAsync();
        await TestApp.WaitUntilAsync(() => car.Frame().Tiles.All(t => t.Value.Shown != "—" || t.Key.Computed is not null), "todas las tarjetas");

        var frame = car.Frame();
        Assert.Equal((false, false, ""), (frame.IsStale, frame.IsProblem, frame.Message));
        Assert.Equal(DashboardAction.Stop, car.Action);
        Assert.Equal(["RPM del motor", "Velocidad"], frame.Gauges.Select(g => g.Spec.Name));
        Assert.Equal("Consumo, Marcha, Refrigerante, Riel de combustible, Voltaje, Distancia", Names(car));
        Assert.True(app.Session.IsReadOnly);
        Assert.Equal([true], app.BackgroundRequests);

        // Solo lo que muestra el auto y lo que necesita el viaje.
        long before = app.Session.Log.ReadFrom(0).NextPosition;
        await TestApp.WaitUntilAsync(() => Asked(app, before).Count >= 12, "tres vueltas");
        Assert.Equal(["0104", "0105", "010C", "010D", "0123", "0142"], Asked(app, before).Except(OnlySaved).Distinct().Order());

        Assert.True(await car.PressAsync());
        await TestApp.WaitUntilAsync(() => !app.Session.IsLiveRunning, "que se detenga");
        Assert.Equal((true, DashboardAction.Start, "Conectado. Toca la pantalla y pulsa Iniciar."), (car.Frame().IsStale, car.Action, car.Frame().Message));
        Assert.Equal([true, false], app.BackgroundRequests);
    });

    [Fact]
    public Task The_phone_and_the_car_share_one_reading() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { RealVehicleIsTruck = true };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        app.Show("Motor");
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => app.Session.IsLiveRunning, "la lectura del teléfono");
        var car = app.CreateCar();
        car.SetTiles([0x49, Computed.Gear]);
        await car.OpenAsync();  // no empieza otra
        await TestApp.WaitUntilAsync(() => car.Frame().Tiles[0].Value.Shown != "—", "el pedal, que solo pide el auto");
        await TestApp.WaitUntilAsync(() => app.Live.SelectedView.Cards.First(c => c.Pid == 0x23).Shown != "—", "el riel, que solo pide el teléfono");
        Assert.Empty(app.Overlaps);

        car.IsOnScreen = false;
        long before = app.Session.Log.ReadFrom(0).NextPosition;
        await TestApp.WaitUntilAsync(() => Asked(app, before).Count >= 24, "varias vueltas sin el auto");
        Assert.DoesNotContain("0149", Asked(app, before).Skip(4));
        app.Live.StopCommand.Execute(null);
        await reading;
    });

    [Fact]
    public Task The_tiles_are_chosen_and_remembered() => UiThread.RunAsync(ui =>
    {
        var app = new TestApp(ui);
        var car = app.CreateCar();
        car.SetTiles([0x42, Computed.Gear, 0x42, 0x0B, 0x05]);  // repetido, y el turbo todavía no se puede elegir
        Assert.Equal("Voltaje, Marcha, Refrigerante", Names(car));
        Assert.Equal("42,Gear,05", app.Saved["car.tiles"]);
        Assert.Equal("Voltaje, Marcha, Refrigerante", Names(new TestApp(ui, saved: app.Saved).CreateCar()));
        car.SetTiles(CarDashboard.Available);
        Assert.Equal(CarDashboard.MaxTiles, car.Tiles.Count);
        car.SetTiles([]);
        Assert.Empty(new TestApp(ui, saved: app.Saved).CreateCar().Frame().Tiles);  // solo relojes también vale
        car.RestoreTiles();
        Assert.StartsWith("Consumo, Marcha", Names(new TestApp(ui, saved: app.Saved).CreateCar()));
        Assert.Equal("Voltaje", Names(new TestApp(ui, saved: new() { ["car.tiles"] = "42,zz,Nada,,1234" }).CreateCar()));
        return Task.CompletedTask;
    });

    [Fact]
    public Task On_the_phone_the_tiles_are_added_moved_and_removed() => UiThread.RunAsync(ui =>
    {
        var app = new TestApp(ui);
        var car = app.CreateCar();
        var screen = new CarViewModel(car);
        string Chosen() => string.Join(", ", screen.Chosen.Select(t => t.Name));
        Assert.Equal(("6 de 6 tarjetas", false), (screen.Count, screen.AddCommand.CanExecute(screen.Others[0])));
        Assert.Equal(CarDashboard.Available.Count, screen.Chosen.Count + screen.Others.Count);
        screen.RemoveCommand.Execute(screen.Chosen[1]);
        Assert.Equal("Consumo, Refrigerante, Riel de combustible, Voltaje, Distancia", Chosen());
        Assert.True(screen.AddCommand.CanExecute(screen.Others[0]));
        screen.AddCommand.Execute(screen.Others.Single(t => t.Name == "Pedal"));
        screen.MoveUpCommand.Execute(screen.Chosen[5]);
        screen.MoveUpCommand.Execute(screen.Chosen[0]);  // la primera no sube más
        Assert.Equal("Consumo, Refrigerante, Riel de combustible, Voltaje, Pedal, Distancia", Chosen());
        Assert.Equal(Chosen(), Names(car));
        screen.RestoreCommand.Execute(null);
        Assert.StartsWith("Consumo, Marcha, Refrigerante", Chosen());
        Assert.False(app.Saved.ContainsKey("car.tiles"));
        return Task.CompletedTask;
    });

    // ------------------------------------------------------------------ pestañas

    [Fact]
    public Task The_tabs_are_the_views_of_the_phone_and_each_reads_only_what_it_shows() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { RealVehicleIsTruck = true };
        app.Live.IsOnScreen = false;
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        Assert.Equal(["Mi tablero", .. app.Live.Views.Select(v => v.Name)], CarDashboard.Views);
        var car = app.CreateCar();
        await car.OpenAsync();
        Assert.Equal((0, 0, 1), (car.Frame().View, car.Frame().Page, car.Frame().Pages));

        string[] saved = [.. DrivingComputer.Extras.Select(p => $"01{p:X2}")];
        async Task<List<string>> ReadsAsync(int view, int page = 0)
        {
            car.Show(view);
            for (int i = 0; i < page; i++)
            {
                car.ShowMore();
            }
            Assert.Equal((view, page), (car.Frame().View, car.Frame().Page));
            long before = app.Session.Log.ReadFrom(0).NextPosition;
            await TestApp.WaitUntilAsync(() => Asked(app, before).Count(a => a == "010C") >= 2, "que termine la vuelta que ya iba");
            await TestApp.WaitUntilAsync(() => car.Frame().Tiles.All(t => t.Value.Shown != "—" || t.Key.Computed is not null), "todas las tarjetas");
            before = app.Session.Log.ReadFrom(0).NextPosition;
            await TestApp.WaitUntilAsync(() => Asked(app, before).Count(a => a == "010C") >= 8, "ocho vueltas");
            return [.. Asked(app, before).Distinct().Order()];
        }

        Assert.Equal(["0104", "0105", "010C", "010D"], (await ReadsAsync(1)).Except(saved));
        Assert.Equal("Consumo, Marcha, Refrigerante, Carga del motor, Distancia, Tiempo de viaje", Names(car));

        Assert.Equal(["0104", "0105", "010C", "010D", "010F", "0110", "0123", "0142"], await ReadsAsync(2));
        Assert.Equal(["RPM del motor", "Carga del motor"], car.Frame().Gauges.Select(g => g.Spec.Name));
        Assert.Equal("Riel de combustible, Flujo de aire, Aire de admisión, Voltaje, Salida de la caja", Names(car));  // sin el turbo: falta su escala

        // Viaje no pide nada propio: solo lo que siempre necesita el viaje. No cabe en una página.
        Assert.Equal(["0104", "0105", "010C", "010D"], (await ReadsAsync(3)).Except(saved));
        Assert.Equal((0, 2), (car.Frame().Gauges.Count, car.Frame().Pages));
        Assert.Equal("Promedio del viaje, Gasto estimado, Distancia, Tiempo de viaje, Velocidad promedio, Velocidad máxima", Names(car));
        car.ShowMore();
        Assert.Equal("Combustible usado, En ralentí, RPM máximas, Refrigerante máximo", Names(car));
        car.ShowMore();
        Assert.Equal(0, car.Frame().Page);  // después de la última, la primera

        // Todos: lo mismo que en el teléfono, por páginas, y solo se lee la que se ve.
        var first = await ReadsAsync(4);
        string names = Names(car);
        var second = await ReadsAsync(4, page: 1);
        Assert.Equal(2, car.Frame().Pages);
        Assert.Equal(app.Live.Pids.Where(p => p.Selected).Select(p => p.Name), $"{names}, {Names(car)}".Split(", "));
        Assert.Contains("010E", first);
        Assert.DoesNotContain("010E", second);
        Assert.Contains("0149", second);

        car.ShowMore();
        car.Show(1);
        Assert.Equal((1, 0, 1), (car.Frame().View, car.Frame().Page, car.Frame().Pages));
        await car.PressAsync();
        await TestApp.WaitUntilAsync(() => !app.Session.IsLiveRunning, "que se detenga");
    });

    [Fact]
    public Task Everything_in_the_car_follows_what_is_marked_on_the_phone() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { RealVehicleIsTruck = true };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        var car = app.CreateCar();
        car.Show(4);
        await car.OpenAsync();
        await TestApp.WaitUntilAsync(() => app.Session.IsLiveRunning, "la lectura");
        app.Live.SelectNoneCommand.Execute(null);
        Assert.Equal((0, "No hay nada marcado en Todos. Se elige en el teléfono."), (car.Frame().Tiles.Count, car.Frame().Message));
        app.Live.Pids.First(p => p.Pid == 0x42).Selected = true;
        app.Live.Pids.First(p => p.Pid == 0x01).Selected = true;  // contesta un texto: no cabe en una tarjeta
        Assert.Equal(("Voltaje", ""), (Names(car), car.Frame().Message));

        // El teléfono sigue mostrando cómo queda Mi tablero, no la pestaña del auto.
        Assert.StartsWith("Consumo, Marcha", string.Join(", ", car.Preview().Tiles.Select(t => t.Name)));
        Assert.Equal((0, 2), (car.Preview().View, car.Preview().Gauges.Count));

        // Detenida la lectura no llega nada nuevo, pero lo que se marca en el teléfono se ve de una vez.
        await car.PressAsync();
        await TestApp.WaitUntilAsync(() => !app.Session.IsLiveRunning, "que se detenga");
        int changes = 0;
        car.Changed += () => changes++;
        app.Live.Pids.First(p => p.Pid == 0x05).Selected = true;
        Assert.Equal((true, "Refrigerante, Voltaje"), (changes > 0, Names(car)));

        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.Equal("Refrigerante, Voltaje", Names(car));  // sin conexión tampoco se olvida
    });

    [Fact]
    public Task With_another_vehicle_everything_has_its_own_names_and_the_trip_keeps_counting() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);  // el simulador de gasolina
        app.Live.IsOnScreen = false;
        await app.ConnectAsync();
        var car = app.CreateCar();
        car.Show(4);
        await car.OpenAsync();
        await TestApp.WaitUntilAsync(() => car.Frame().Tiles.All(t => t.Value.Shown != "—"), "la primera página");
        List<string> names = [];
        for (int i = 0; i < car.Frame().Pages; i++)
        {
            names.AddRange(car.Frame().Tiles.Select(t => t.Name));
            car.ShowMore();
        }
        Assert.Equal(app.Live.Pids.Where(p => p.Selected).Select(p => p.Name), names);
        Assert.DoesNotContain("Turbo", names);  // ese motor no tiene

        long before = app.Session.Log.ReadFrom(0).NextPosition;
        await TestApp.WaitUntilAsync(() => Asked(app, before).Count >= 24, "varias vueltas");
        Assert.All(["0104", "010C", "010D"], pid => Assert.InRange(Asked(app, before).Count(a => a == pid), 4, 24));
        await car.PressAsync();
        await TestApp.WaitUntilAsync(() => !app.Session.IsLiveRunning, "que se detenga");
    });

    [Fact]
    public Task The_colors_are_switched_in_the_car_and_chosen_on_the_phone() => UiThread.RunAsync(ui =>
    {
        var app = new TestApp(ui);
        var car = app.CreateCar();
        var screen = new CarViewModel(car);
        string Chosen() => screen.Themes.Single(t => t.IsSelected).Name;
        Assert.Equal(("Según el radio", true, false), (Chosen(), car.IsDark(radio: true), car.IsDark(radio: false)));

        car.SwitchTheme(radio: false);  // de día el radio pide claro
        Assert.Equal(("Oscuro", true, true), (Chosen(), car.IsDark(radio: true), car.IsDark(radio: false)));
        car.SwitchTheme(radio: false);
        Assert.Equal(("Claro", false, false), (Chosen(), car.IsDark(radio: true), car.IsDark(radio: false)));
        Assert.Equal(CarTheme.Light, new TestApp(ui, saved: app.Saved).CreateCar().Theme);

        screen.SelectThemeCommand.Execute(screen.Themes[0]);
        Assert.Equal(("Según el radio", CarTheme.Radio), (Chosen(), car.Theme));
        Assert.Equal(CarTheme.Radio, new TestApp(ui, saved: new() { ["car.theme"] = "7" }).CreateCar().Theme);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_cost_of_the_trip_can_go_on_the_board() => UiThread.RunAsync(ui =>
    {
        var trip = new Dictionary<string, string> { ["truck.trip"] = "12;1.5;900;60;80;2500", ["fuel.price.Diesel"] = "30" };
        var app = new TestApp(ui, saved: trip);
        var car = app.CreateCar();
        car.SetTiles([Computed.TripCost, Computed.TripAverage]);
        Assert.Equal(["Gasto estimado Q11.89 ", "Promedio del viaje 30 km/gal"], car.Frame().Tiles.Select(t => $"{t.Name} {t.Value.Shown} {t.Value.Unit}"));

        trip.Remove("fuel.price.Diesel");
        car = new TestApp(ui, saved: trip).CreateCar();
        car.SetTiles([Computed.TripCost]);
        Assert.Equal("—", car.Frame().Tiles[0].Value.Shown);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_fuel_gauge_goes_in_every_view_once_there_is_a_full_tank() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock, saved: new() { ["truck.measured"] = "1000;100" });
        var car = app.CreateCar();
        Assert.Null(car.Frame().Tank);
        int changes = 0;
        car.Changed += () => changes++;
        await DrivingTests.FillAsync(app, 64_320, 14.305, 472.07);
        Assert.True(changes > 0);
        for (int view = 0; view < CarDashboard.Views.Count; view++)
        {
            car.Show(view);
            Assert.Equal(new TankGauge(1, 1, "20", "520 a 980", IsLow: false), car.Frame().Tank);
        }
        Assert.NotNull(car.Preview().Tank);

        // Con el simulador no se muestra el de la camioneta: sus números no son de ella.
        await app.ConnectAsync(ConnectionKind.SimulatorTruck);
        Assert.Null(car.Frame().Tank);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.NotNull(car.Frame().Tank);
    });

    [Fact]
    public Task What_the_vehicle_does_not_give_is_left_out() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync();
        var car = app.CreateCar();
        await car.OpenAsync();
        await TestApp.WaitUntilAsync(() => app.Session.IsLiveRunning, "la lectura");
        Assert.Equal("Consumo, Marcha, Refrigerante, Voltaje, Distancia", Names(car));  // el simulador de gasolina no da el riel
        Assert.Equal("Simulador: estos números no son de tu vehículo.", car.Frame().Message);  // en la camioneta parecerían reales
        await car.PressAsync();
        await TestApp.WaitUntilAsync(() => !app.Session.IsLiveRunning, "que se detenga");
    });

    [Fact]
    public Task Without_an_adapter_chosen_it_says_it_must_be_done_on_the_phone() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { PermissionGranted = false };
        var car = app.CreateCar();
        await car.OpenAsync();
        Assert.False(await car.PressAsync());
        Assert.Equal(0, app.PermissionRequests);  // en el auto no se pregunta nada
        Assert.Empty(app.Targets);
    });

    [Fact]
    public Task Losing_the_adapter_is_told_and_the_button_reconnects() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { RealVehicleIsTruck = true, WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        var car = app.CreateCar();
        await car.OpenAsync();
        await TestApp.WaitUntilAsync(() => car.Frame().Gauges[0].Shown != "—", "las RPM");
        transport!.Broken = transport.LinkLost = true;
        await TestApp.WaitUntilAsync(() => app.Session.Link == LinkState.Lost && !app.Session.IsLiveRunning, "la pérdida");
        var frame = car.Frame();
        Assert.Equal((true, true, DashboardAction.Connect), (frame.IsStale, frame.IsProblem, car.Action));
        Assert.StartsWith("Se perdió la conexión", frame.Message);
        Assert.True(await car.PressAsync());
        await TestApp.WaitUntilAsync(() => app.Session.IsLiveRunning, "que vuelva a leer sola");
        await car.PressAsync();
        await TestApp.WaitUntilAsync(() => !app.Session.IsLiveRunning, "que se detenga");
    });

    [Fact]
    public Task A_link_lost_while_idle_is_noticed_and_it_connects_again() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { RealVehicleIsTruck = true, WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        var car = app.CreateCar();
        foreach (var open in new Func<Task>[] { car.OpenAsync, car.PressAsync })
        {
            transport!.Broken = transport.LinkLost = true;  // te alejaste con la app conectada pero sin leer
            int statuses = app.Statuses.Count;
            await open();
            await TestApp.WaitUntilAsync(() => app.Session.IsLiveRunning, "que lea sola");
            Assert.DoesNotContain(app.Statuses.Skip(statuses), s => s.StartsWith("Error"));
            await car.PressAsync();
            await TestApp.WaitUntilAsync(() => !app.Session.IsLiveRunning, "que se detenga");
        }
        Assert.Equal(3, app.Targets.Count);
    });

    [Fact]
    public Task Opening_it_while_the_phone_connects_waits_and_then_reads() => UiThread.RunAsync(async ui =>
    {
        var first = new TestApp(ui) { RealVehicleIsTruck = true };
        await first.ConnectAsync(ConnectionKind.BluetoothClassic);
        await first.Connection.DisconnectCommand.ExecuteAsync(null);

        var app = new TestApp(ui, saved: first.Saved) { RealVehicleIsTruck = true };
        var car = app.CreateCar();
        var phone = app.Connection.ConnectCommand.ExecuteAsync(null);
        Assert.True(app.Session.IsBusy);
        await car.OpenAsync();
        await phone;
        await TestApp.WaitUntilAsync(() => app.Session.IsLiveRunning, "que empiece a leer");
        Assert.Single(app.Targets);
        await car.PressAsync();
        await TestApp.WaitUntilAsync(() => !app.Session.IsLiveRunning, "que se detenga");

        // Si al teléfono le falla, el auto no lo repite por su cuenta.
        var away = new TestApp(ui, saved: first.Saved) { WrapTransport = _ => new SppTransport("OBDII", [], TimeSpan.FromSeconds(1)) };
        car = away.CreateCar();
        phone = away.Connection.ConnectCommand.ExecuteAsync(null);
        await car.OpenAsync();
        await phone;
        Assert.Single(away.Targets);
        Assert.False(away.Session.IsConnected);
    });

    [Fact]
    public Task With_another_vehicle_it_also_stops_when_nobody_watches() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock);
        await app.ConnectAsync();
        app.Show("Manejo");
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => app.Reader.Get(0x0C).Number > 0, "las RPM");
        app.Live.IsOnScreen = false;
        await TestApp.WaitUntilAsync(() => app.Reader.Get(0x0C).Number is null, "que olvide las RPM que ya no lee");
        clock.Advance(TimeSpan.FromMinutes(4));
        await TestApp.WaitUntilAsync(() => !app.Session.IsLiveRunning, "que se detenga");
        await reading;
    });

    [Fact]
    public Task With_the_simulator_refreshing_the_list_keeps_what_was_marked() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync();
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        app.Live.Pids.First(p => p.Pid == 0x05).Selected = false;
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        Assert.False(app.Live.Pids.First(p => p.Pid == 0x05).Selected);
    });

    [Fact]
    public Task With_nobody_watching_it_keeps_the_trip_and_stops_after_the_engine_does() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock) { RealVehicleIsTruck = true };
        BreakableTransport? transport = null;
        app.WrapTransport = t => transport = new BreakableTransport(t);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        app.Show("Manejo");
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => app.Live.SelectedView.First!.Shown != "—", "las RPM");
        app.Live.IsOnScreen = false;
        async Task TurnsAsync(int turns)
        {
            for (int i = 0; i < turns && app.Session.IsLiveRunning; i++)
            {
                long before = app.Session.Log.ReadFrom(0).NextPosition;
                await TestApp.WaitUntilAsync(() => !app.Session.IsLiveRunning || Asked(app, before).Count(c => c == "010C") >= 2, "una vuelta");
                clock.Advance(TimeSpan.FromSeconds(4));
            }
        }

        await TurnsAsync(60);  // cuatro minutos manejando con el teléfono guardado
        Assert.True(app.Session.IsLiveRunning);
        Assert.True(app.Driving.Trip.Kilometers > 2);
        transport!.Answers["010C"] = "7E8 04 41 0C 00 00";
        await TurnsAsync(60);
        Assert.False(app.Session.IsLiveRunning);  // motor apagado y nadie mirando: deja de preguntar
        await reading;
    });

    // ------------------------------------------------------------------ mini gráficas

    [Fact]
    public void The_history_shows_gaps_as_gaps_and_forgets_the_old()
    {
        var history = new LiveHistory();
        history.Add(0x05, 0, 80);
        history.Add(0x05, 4, 81);
        history.Add(0x05, 30, 85);  // 26 s sin leer
        history.Break(0x05);
        history.Add(0x05, 34, 86);  // no contestó en medio
        Assert.Equal(
            [new(36, 80, true), new(32, 81, false), new(6, 85, true), new(2, 86, true)],
            history.Get(0x05, 36));
        Assert.Equal([new(171, 85, true), new(167, 86, true)], history.Get(0x05, 201));
        Assert.Empty(history.Get(0x42, 36));
        history.Clear();
        Assert.Empty(history.Get(0x05, 36));
    }

    [Fact]
    public Task Only_what_has_a_trend_gets_a_chart_and_another_vehicle_clears_it() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { RealVehicleIsTruck = true };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        var car = app.CreateCar();
        await car.OpenAsync();
        await TestApp.WaitUntilAsync(() => car.Frame().Tiles.Single(t => t.Name == "Riel de combustible").History.Count >= 2, "dos puntos del riel");
        var tiles = car.Frame().Tiles.ToDictionary(t => t.Name);
        Assert.Equal(["Consumo", "Refrigerante", "Riel de combustible", "Voltaje"], tiles.Values.Where(t => t.ChartSpan > 0).Select(t => t.Name));
        Assert.All(tiles["Riel de combustible"].History, p => Assert.InRange(p.Value, 20, 110));  // en MPa, como se muestra
        Assert.Empty(tiles["Marcha"].History);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        Assert.All(car.Frame().Tiles, t => Assert.Empty(t.History));
    });
}
