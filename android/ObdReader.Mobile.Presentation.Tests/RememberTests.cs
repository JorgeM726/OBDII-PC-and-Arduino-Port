using ObdReader.Core.Elm;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Transports;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>Lo que la app recuerda al cerrarla y volver a abrirla.</summary>
public class RememberTests
{
    private static async Task<Dictionary<string, string>> UseOnceAsync(UiThread ui, ConnectionKind kind = ConnectionKind.BluetoothClassic, int protocol = 0)
    {
        var app = new TestApp(ui);
        await app.ConnectAsync(kind, protocol);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        return app.Saved;
    }

    [Fact]
    public Task Opening_the_app_connects_with_the_last_adapter() => UiThread.RunAsync(async ui =>
    {
        var first = new TestApp(ui);
        first.Connection.SelectedMethod = first.Connection.Methods.Single(m => m.Method == BluetoothMethod.SecureChannel1);
        await first.ConnectAsync(ConnectionKind.BluetoothClassic, protocol: 6);

        var app = new TestApp(ui, saved: first.Saved);
        Assert.Equal(ConnectionKind.BluetoothClassic, app.Connection.SelectedConnection.Kind);
        Assert.Equal(6, app.Connection.SelectedProtocol.Number);
        await app.Connection.OnPageShownAsync();

        Assert.True(app.Session.IsConnected, app.Session.Status);
        Assert.True(app.Session.IsReadOnly);
        Assert.Equal(new ConnectionTarget(ConnectionKind.BluetoothClassic, TestApp.Adapter, BluetoothMethod.SecureChannel1), Assert.Single(app.Targets));
    });

    [Fact]
    public Task It_tries_only_once_per_opening() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, saved: await UseOnceAsync(ui));
        await app.Connection.OnPageShownAsync();
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await app.Connection.OnPageShownAsync();  // volver a la pestaña, o Android recreó la ventana
        Assert.False(app.Session.IsConnected);
        Assert.Single(app.Targets);
    });

    [Fact]
    public Task If_it_fails_the_user_decides() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, saved: await UseOnceAsync(ui)) { WrapTransport = _ => new SppTransport("OBDII", [], TimeSpan.FromSeconds(1)) };
        await app.Connection.OnPageShownAsync();
        Assert.StartsWith("Error: No se pudo conectar con OBDII.", app.Session.Status);
        Assert.Single(app.Targets);
        Assert.True(app.IsEnabled(app.Connection.ConnectCommand));
        Assert.False(app.Session.NeedsReconnect);
    });

    [Fact]
    public Task It_can_be_cancelled() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, TimeSpan.FromSeconds(30), await UseOnceAsync(ui));
        var opening = app.Connection.OnPageShownAsync();
        await TestApp.WaitUntilAsync(() => app.IsEnabled(app.Session.CancelConnectCommand), "que empiece a conectar");
        app.Session.CancelConnectCommand.Execute(null);
        await opening;
        Assert.Equal("Operación cancelada.", app.Session.Status);
        Assert.False(app.Session.IsConnected);
    });

    [Fact]
    public Task Turning_it_off_is_remembered() => UiThread.RunAsync(async ui =>
    {
        var saved = await UseOnceAsync(ui);
        var second = new TestApp(ui, saved: saved);
        Assert.True(second.Connection.ConnectOnOpen);
        second.Connection.ConnectOnOpen = false;

        var app = new TestApp(ui, saved: saved);
        Assert.False(app.Connection.ConnectOnOpen);
        await app.Connection.OnPageShownAsync();
        Assert.Empty(app.Targets);
        Assert.Equal("Listo para conectar con OBDII.", app.Session.Status);  // el adaptador queda elegido
    });

    [Theory]
    [InlineData("nunca se ha conectado")]
    [InlineData("ya no está emparejado")]
    [InlineData("sin permiso")]
    [InlineData("Bluetooth apagado")]
    [InlineData("lo último fue el simulador")]
    public Task It_does_not_connect_on_its_own_when(string reason) => UiThread.RunAsync(async ui =>
    {
        var saved = reason == "nunca se ha conectado" ? [] : await UseOnceAsync(ui);
        if (reason == "lo último fue el simulador")
        {
            await new TestApp(ui, saved: saved).ConnectAsync(ConnectionKind.Simulator);
        }
        var app = new TestApp(ui, saved: saved) { PermissionGranted = reason != "sin permiso" };
        app.BluetoothProblem = reason == "Bluetooth apagado" ? "Bluetooth está apagado." : null;
        if (reason == "ya no está emparejado")
        {
            app.Paired.Clear();
            app.Paired.Add(new BluetoothDeviceInfo("BB", "V-LINK", IsPaired: true));
        }
        await app.Connection.OnPageShownAsync();
        Assert.Empty(app.Targets);
        Assert.Equal(0, app.PermissionRequests);
        Assert.False(app.Session.IsConnected);
    });

    [Fact]
    public Task With_several_adapters_the_last_one_is_chosen() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, saved: await UseOnceAsync(ui));
        app.Paired.Add(new BluetoothDeviceInfo("BB", "V-LINK", IsPaired: true));
        await app.Connection.OnPageShownAsync();
        Assert.Equal(TestApp.Adapter, app.Targets.Single().Device);
    });

    [Fact]
    public Task Only_what_worked_is_remembered() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, saved: await UseOnceAsync(ui, protocol: 6));
        app.Select(ConnectionKind.BluetoothClassic, protocol: 3);  // la D-Max simulada no contesta por ISO 9141
        app.Connection.SelectedDevice = TestApp.Adapter;
        await app.Connection.ConnectCommand.ExecuteAsync(null);
        Assert.False(app.Session.IsConnected);
        Assert.Equal(6, new TestApp(ui, saved: app.Saved).Connection.SelectedProtocol.Number);
    });

    [Fact]
    public Task The_variant_found_by_the_deep_search_connects_directly_next_time() => UiThread.RunAsync(async ui =>
    {
        var first = new TestApp(ui) { SetupSimulator = s => (s.CarProtocol, s.RequiredHeader) = (5, "8110F1") };
        await first.ConnectAsync(ConnectionKind.BluetoothClassic, protocol: -1);
        Assert.Contains("[kwp-fast-8110f1]", first.Connection.SelectedProtocol.Name);  // se ve en el selector
        Assert.Equal("kwp-fast-8110f1", first.Saved["connection.protocol"]);

        var app = new TestApp(ui, saved: first.Saved) { SetupSimulator = first.SetupSimulator };
        await app.Connection.OnPageShownAsync();
        Assert.True(app.Session.IsConnected, app.Session.Status);
        Assert.DoesNotContain(app.Statuses, s => s.StartsWith("Búsqueda profunda"));
    });

    [Fact]
    public Task A_deep_search_that_was_not_needed_is_never_repeated_on_its_own() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var first = new TestApp(ui) { WrapTransport = t => transport = new BreakableTransport(t) };
        await first.ConnectAsync(ConnectionKind.BluetoothClassic, protocol: -1);  // contesta por un protocolo estándar
        Assert.Equal(0, first.Connection.SelectedProtocol.Number);
        transport!.Broken = transport.LinkLost = true;
        await first.Dtc.ReadCommand.ExecuteAsync(null);

        Action<Core.Simulation.Elm327Simulator> silentVehicle = s => (s.CarProtocol, s.RequiredHeader) = (5, "FFFFFF");
        first.SetupSimulator = silentVehicle;
        await first.Session.ReconnectCommand.ExecuteAsync(null);
        var app = new TestApp(ui, saved: first.Saved) { SetupSimulator = silentVehicle };
        await app.Connection.OnPageShownAsync();
        Assert.Single(app.Targets);
        Assert.DoesNotContain(first.Statuses.Concat(app.Statuses), s => s.StartsWith("Búsqueda profunda"));
    });

    [Fact]
    public Task Coming_back_after_a_while_counts_as_opening() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, saved: await UseOnceAsync(ui)) { WrapTransport = _ => new SppTransport("OBDII", [], TimeSpan.FromSeconds(1)) };
        await app.Connection.OnPageShownAsync();  // en casa: el adaptador no está
        Assert.False(app.Session.IsConnected);
        app.WrapTransport = null;
        await app.Connection.OnAppResumedAsync(TimeSpan.FromMinutes(4));  // solo cambió de app un momento
        Assert.Single(app.Targets);

        await app.Connection.OnAppResumedAsync(TimeSpan.FromMinutes(6));
        Assert.True(app.Session.IsConnected, app.Session.Status);
        await app.Connection.OnAppResumedAsync(TimeSpan.FromHours(2));  // ya está conectada
        Assert.Equal(2, app.Targets.Count);

        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        app.Connection.ConnectOnOpen = false;
        await app.Connection.OnAppResumedAsync(TimeSpan.FromHours(2));
        Assert.Equal(2, app.Targets.Count);
    });

    [Theory]
    [InlineData(1, false)]
    [InlineData(600, true)]
    public Task A_link_lost_in_the_background_is_noticed_when_coming_back(int minutes, bool connects) => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui, saved: await UseOnceAsync(ui)) { WrapTransport = t => transport = new BreakableTransport(t) };
        await app.Connection.OnPageShownAsync();
        transport!.Broken = transport.LinkLost = true;
        await app.Connection.OnAppResumedAsync(TimeSpan.FromMinutes(minutes));
        Assert.Equal(connects, app.Session.IsConnected);
        Assert.Equal(!connects, app.Session.CanReconnect);
        Assert.Equal(connects ? 2 : 1, app.Targets.Count);
    });

    [Fact]
    public Task Coming_back_while_reading_does_not_interrupt() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, saved: await UseOnceAsync(ui));
        await app.Connection.OnAppResumedAsync(TimeSpan.FromHours(1));  // la ventana se crea antes de mostrar la página
        Assert.Empty(app.Targets);
        await app.Connection.OnPageShownAsync();
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => app.Session.IsLiveRunning, "la lectura");
        await app.Connection.OnAppResumedAsync(TimeSpan.FromHours(1));
        Assert.True(app.Session.IsLiveRunning);
        app.Live.StopCommand.Execute(null);
        await reading;
        Assert.Single(app.Targets);
    });

    [Fact]
    public Task If_Bluetooth_was_off_coming_back_finds_the_adapter() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, saved: await UseOnceAsync(ui)) { BluetoothProblem = "Bluetooth está apagado." };
        await app.Connection.OnPageShownAsync();
        app.BluetoothProblem = null;
        await app.Connection.OnAppResumedAsync(TimeSpan.FromMinutes(10));
        Assert.True(app.Session.IsConnected, app.Session.Status);
    });

    [Fact]
    public Task Using_the_simulator_keeps_the_adapter_and_its_method() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        app.Connection.SelectedMethod = app.Connection.Methods.Single(m => m.Method == BluetoothMethod.InsecureChannel1);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await app.ConnectAsync(ConnectionKind.Simulator);
        var last = new AppSettings(app).LastConnection!;
        Assert.Equal((ConnectionKind.Simulator, TestApp.Adapter.Address, BluetoothMethod.InsecureChannel1), (last.Kind, last.DeviceAddress, last.Method));
    });

    [Fact]
    public Task Damaged_settings_count_as_never_saved() => UiThread.RunAsync(ui =>
    {
        var saved = new Dictionary<string, string>
        {
            ["connection.kind"] = "99", ["connection.method"] = "Telepatía", ["connection.protocol"] = "variante-que-ya-no-existe",
            ["live.choices"] = "0C+,zz+,,-1+,05,+,11-",
        };
        var app = new TestApp(ui, saved: saved);
        Assert.Equal(ConnectionKind.BluetoothClassic, app.Connection.SelectedConnection.Kind);
        Assert.Equal(BluetoothMethod.Automatic, app.Connection.SelectedMethod.Method);
        Assert.Equal(0, app.Connection.SelectedProtocol.Number);
        Assert.Equal(new Dictionary<int, bool> { [0x0C] = true, [0x11] = false }, new AppSettings(app).LiveMarks);
        return Task.CompletedTask;
    });

    [Fact]
    public void Every_protocol_option_can_be_saved_and_read_back()
    {
        Assert.All(ProtocolOptions.All, o => Assert.Same(o, ProtocolOptions.FromKey(o.ToKey())));
        Assert.Equal(ProtocolOptions.All.Count, ProtocolOptions.All.Select(o => o.ToKey()).Distinct().Count());
    }
}

/// <summary>El botón Reconectar de la barra inferior.</summary>
public class ReconnectTests
{
    [Fact]
    public Task After_losing_the_adapter_one_tap_connects_the_same_way() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui)
        {
            WrapTransport = t => transport = new BreakableTransport(t),
            SetupSimulator = s => (s.CarProtocol, s.RequiredHeader) = (5, "8110F1"),
        };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic, protocol: -1);
        Assert.False(app.IsEnabled(app.Session.ReconnectCommand));
        transport!.Broken = transport.LinkLost = true;
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.True(app.Session.CanReconnect);
        Assert.True(app.IsEnabled(app.Session.ReconnectCommand));

        app.Statuses.Clear();
        await app.Session.ReconnectCommand.ExecuteAsync(null);
        Assert.True(app.Session.IsConnected, app.Session.Status);
        Assert.True(app.Session.IsReadOnly);
        Assert.False(app.Session.NeedsReconnect);
        Assert.Equal(app.Targets[0], app.Targets[1]);
        Assert.DoesNotContain(app.Statuses, s => s.StartsWith("Búsqueda profunda"));  // directo con la variante encontrada
    });

    [Fact]
    public Task After_the_adapter_restarts_it_closes_the_old_connection_first() => UiThread.RunAsync(async ui =>
    {
        var answers = new Dictionary<string, string>();
        var transports = new List<BreakableTransport>();
        var app = new TestApp(ui)
        {
            WrapTransport = t =>
            {
                transports.Add(new BreakableTransport(t) { Answers = answers });
                return transports[^1];
            },
        };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        answers["03"] = "LV RESET";
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.True(app.Session.IsConnected);
        Assert.True(app.Session.CanReconnect);

        answers.Clear();
        await app.Session.ReconnectCommand.ExecuteAsync(null);
        Assert.True(transports[0].Disposed);
        Assert.Equal(2, transports.Count);
        Assert.True(app.Session.IsConnected);
        Assert.False(app.Session.CanReconnect);
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.Equal(3, app.Dtc.Cards.Count);
    });

    [Fact]
    public Task If_it_fails_the_button_stays_and_disconnecting_removes_it() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        transport!.Broken = transport.LinkLost = true;
        await app.Dtc.ReadCommand.ExecuteAsync(null);

        app.WrapTransport = _ => new SppTransport("OBDII", [], TimeSpan.FromSeconds(1));
        await app.Session.ReconnectCommand.ExecuteAsync(null);
        Assert.StartsWith("Error: No se pudo conectar con OBDII.", app.Session.Status);
        Assert.True(app.IsEnabled(app.Session.ReconnectCommand));

        app.WrapTransport = null;
        await app.Session.ReconnectCommand.ExecuteAsync(null);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.False(app.Session.CanReconnect);
    });

    [Fact]
    public Task If_it_restarts_while_connecting_it_is_offered_and_then_remembered() => UiThread.RunAsync(async ui =>
    {
        var answers = new Dictionary<string, string> { ["0100"] = "LV RESET" };  // se dio marcha mientras conectaba
        var app = new TestApp(ui) { WrapTransport = t => new BreakableTransport(t) { Answers = answers } };
        app.Select(ConnectionKind.BluetoothClassic);
        app.Connection.SelectedDevice = TestApp.Adapter;
        await app.Connection.ConnectCommand.ExecuteAsync(null);
        Assert.False(app.Session.IsConnected);
        Assert.True(app.IsEnabled(app.Session.ReconnectCommand));
        Assert.Null(new AppSettings(app).LastConnection);

        answers.Clear();
        await app.Session.ReconnectCommand.ExecuteAsync(null);
        Assert.True(app.Session.IsConnected, app.Session.Status);
        Assert.Equal(TestApp.Adapter.Address, new AppSettings(app).LastConnection?.DeviceAddress);
    });

    [Fact]
    public Task Disconnecting_a_reading_whose_link_dropped_leaves_nothing_pending() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui, TimeSpan.FromMilliseconds(40)) { WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => app.Live.Pids.Any(p => p.Value.Length > 0), "el primer valor");
        transport!.Broken = transport.LinkLost = true;
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await reading;
        Assert.Equal("Desconectado.", app.Session.Status);
        Assert.False(app.Session.CanReconnect);
        app.AssertButtonsUpToDate();
    });

    [Fact]
    public Task Losing_the_adapter_during_live_data_offers_it_too() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        transport!.Broken = transport.LinkLost = true;
        await app.Live.StartCommand.ExecuteAsync(null);
        Assert.True(app.IsEnabled(app.Session.ReconnectCommand));
        app.AssertButtonsUpToDate();
    });
}
