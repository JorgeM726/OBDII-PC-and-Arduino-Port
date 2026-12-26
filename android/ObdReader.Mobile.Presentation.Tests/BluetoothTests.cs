using ObdReader.Core.Elm;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Transports;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>Elegir el adaptador, los permisos y lo que pasa cuando el enlace se cae.</summary>
public class BluetoothTests
{
    [Fact]
    public Task Opening_the_page_lists_the_paired_devices_and_picks_the_only_obd() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        app.Paired.Insert(0, new BluetoothDeviceInfo("AA", "Audífonos", IsPaired: true));
        Assert.False(app.IsEnabled(app.Connection.ConnectCommand));  // falta elegir adaptador
        _ = app.Connection.OnPageShownAsync();
        await TestApp.WaitUntilAsync(() => !app.Session.IsBusy && app.Connection.Devices.Count > 0, "la lista");

        Assert.Equal(["OBDII  ·  OBD", "Audífonos"], app.Connection.Devices.Select(d => d.Display));
        Assert.Equal(TestApp.Adapter, app.Connection.SelectedDevice);
        Assert.Equal("Listo para conectar con OBDII.", app.Session.Status);
        Assert.True(app.IsEnabled(app.Connection.ConnectCommand));
        Assert.Equal(0, app.PermissionRequests);
    });

    [Fact]
    public Task With_two_obd_adapters_the_user_chooses() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        app.Paired.Add(new BluetoothDeviceInfo("BB", "V-LINK", IsPaired: true));
        await app.Connection.ShowPairedCommand.ExecuteAsync(null);
        Assert.Null(app.Connection.SelectedDevice);
        Assert.Equal("Elige tu adaptador en la lista.", app.Session.Status);
        Assert.False(app.IsEnabled(app.Connection.ConnectCommand));
    });

    [Fact]
    public Task Without_permission_nothing_is_asked_until_the_user_taps() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { PermissionGranted = false, PermissionAnswer = true };
        _ = app.Connection.OnPageShownAsync();
        await Task.Delay(50);
        Assert.Equal(0, app.PermissionRequests);
        Assert.Empty(app.Connection.Devices);

        await app.Connection.ShowPairedCommand.ExecuteAsync(null);
        Assert.Equal(1, app.PermissionRequests);
        Assert.Single(app.Connection.Devices);
        Assert.Empty(app.Dialogs);
    });

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public Task Denying_the_permission_explains_it_and_offers_the_settings(bool openSettings, int opened) => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { PermissionGranted = false, PermissionAnswer = false, ConfirmAnswer = openSettings };
        await app.Connection.ShowPairedCommand.ExecuteAsync(null);

        Assert.Contains("Dispositivos cercanos", Assert.Single(app.Dialogs));
        Assert.Equal(opened, app.SettingsOpened);
        Assert.Equal("Sin permiso de Bluetooth no se puede conectar con el adaptador.", app.Session.Status);
        Assert.Empty(app.Connection.Devices);
        Assert.False(app.IsEnabled(app.Connection.ConnectCommand));
        Assert.True(app.IsEnabled(app.Connection.ShowPairedCommand));
    });

    [Fact]
    public Task Bluetooth_off_or_nothing_paired_say_what_to_do() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { BluetoothProblem = "Bluetooth está apagado." };
        await app.Connection.ShowPairedCommand.ExecuteAsync(null);
        Assert.Equal("Error: Bluetooth está apagado.", app.Session.Status);

        app.BluetoothProblem = null;
        app.Paired.Clear();
        await app.Connection.ShowPairedCommand.ExecuteAsync(null);
        Assert.StartsWith("No hay dispositivos emparejados.", app.Session.Status);
    });

    [Fact]
    public Task Searching_adds_new_devices_and_keeps_the_choice() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        var second = new BluetoothDeviceInfo("BB", "V-LINK", IsPaired: true);
        app.Paired.Add(second);  // con dos OBD no se elige solo: lo que quede elegido es lo que eligió el usuario
        app.Nearby.Add(new BluetoothDeviceInfo("CC", "Televisor", IsPaired: false));
        app.Nearby.Add(TestApp.Adapter with { IsPaired = false });  // ya estaba: no se repite ni pierde lo de emparejado
        app.Nearby.Add(new BluetoothDeviceInfo("DD", "", IsPaired: false));
        await app.Connection.ShowPairedCommand.ExecuteAsync(null);
        app.Connection.SelectedDevice = second;
        await app.Connection.SearchCommand.ExecuteAsync(null);

        Assert.Equal(
            ["OBDII  ·  OBD", "V-LINK  ·  OBD", "(sin nombre) DD  ·  sin emparejar", "Televisor  ·  sin emparejar"],
            app.Connection.Devices.Select(d => d.Display));
        Assert.Equal(second, app.Connection.SelectedDevice);
        Assert.Equal("Se encontraron 2 dispositivo(s) nuevo(s). Elige tu adaptador en la lista.", app.Session.Status);
    });

    [Fact]
    public Task Stopping_the_search_keeps_what_was_found() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { ScanForever = true };
        app.Nearby.Add(new BluetoothDeviceInfo("CC", "ELM327", IsPaired: false));
        var searching = app.Connection.SearchCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => app.Connection.Devices.Count == 2, "el dispositivo encontrado");
        Assert.True(app.IsEnabled(app.Connection.SearchCancelCommand));
        Assert.False(app.IsEnabled(app.Connection.ConnectCommand));
        app.Connection.SearchCancelCommand.Execute(null);
        await searching;

        Assert.Equal(2, app.Connection.Devices.Count);
        Assert.StartsWith("Se encontraron 1 dispositivo(s)", app.Session.Status);
        Assert.False(app.IsEnabled(app.Connection.SearchCancelCommand));
    });

    [Fact]
    public Task Connects_with_the_chosen_device_and_method() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.Connection.ShowPairedCommand.ExecuteAsync(null);
        app.Connection.SelectedMethod = app.Connection.Methods.Single(m => m.Method == BluetoothMethod.SecureChannel1);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        Assert.Equal(new ConnectionTarget(ConnectionKind.BluetoothClassic, TestApp.Adapter, BluetoothMethod.SecureChannel1), Assert.Single(app.Targets));
    });

    [Fact]
    public Task Losing_the_adapter_leaves_the_app_ready_to_connect_again() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        transport!.Broken = transport.LinkLost = true;
        await app.Dtc.ReadCommand.ExecuteAsync(null);

        Assert.StartsWith("Se perdió la conexión con el adaptador.", app.Session.Status);
        Assert.False(app.Session.IsConnected);
        Assert.True(transport.Disposed);
        Assert.True(app.IsEnabled(app.Connection.ConnectCommand));
        Assert.Contains(app.Session.Log.ReadFrom(0).Lines, l => l.EndsWith("ERROR Adaptador desconectado"));

        app.WrapTransport = null;
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
    });

    [Fact]
    public Task Losing_the_adapter_during_live_data_also_disconnects() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        var live = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => app.Live.Pids.Any(p => p.Updated.Length > 0), "la primera lectura");
        transport!.Broken = transport.LinkLost = true;
        await live;

        Assert.StartsWith("Se perdió la conexión con el adaptador.", app.Session.Status);
        Assert.False(app.Session.IsConnected);
        Assert.Equal([true, false], app.ScreenRequests);
        Assert.True(app.IsEnabled(app.Connection.ConnectCommand));
    });

    [Fact]
    public Task It_cannot_connect_again_until_the_lost_connection_is_closed() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        bool? couldConnect = null;
        app.Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ObdSession.IsConnected) && !app.Session.IsConnected)
            {
                couldConnect = app.Session.CanConnect;  // la lectura en vivo aún no termina
            }
        };
        transport!.Broken = transport.LinkLost = true;
        await app.Live.StartCommand.ExecuteAsync(null);
        Assert.False(couldConnect);
        Assert.True(app.IsEnabled(app.Connection.ConnectCommand));
    });

    [Fact]
    public Task If_the_link_never_opened_nothing_is_said_about_the_adapter() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { WrapTransport = _ => new SppTransport("OBDII", [], TimeSpan.FromSeconds(1)) };
        app.Select(ConnectionKind.BluetoothClassic);
        app.Connection.SelectedDevice = TestApp.Adapter;
        await app.Connection.ConnectCommand.ExecuteAsync(null);
        Assert.StartsWith("Error: No se pudo conectar con OBDII.", app.Session.Status);
        Assert.Equal("—", app.Session.Unsupported);
        Assert.True(app.IsEnabled(app.Connection.ConnectCommand));
    });

    [Fact]
    public Task Stopping_live_data_finishes_the_current_request() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, responseDelay: TimeSpan.FromMilliseconds(40));
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        for (int i = 0; i < 3; i++)
        {
            int before = app.Written.Count;
            var live = app.Live.StartCommand.ExecuteAsync(null);
            await TestApp.WaitUntilAsync(() => app.Written.Count > before, "una consulta en curso");
            app.Live.StopCommand.Execute(null);
            await live;
            await app.Dtc.ReadCommand.ExecuteAsync(null);
            Assert.Equal("Se encontraron 4 código(s).", app.Session.Status);
        }
        Assert.Empty(app.Overlaps);
    });
}

/// <summary>Con un vehículo real la app solo lee (spec §2b).</summary>
public class ReadOnlyVehicleTests
{
    [Fact]
    public Task Codes_cannot_be_cleared_in_a_real_vehicle() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.True(app.Session.IsReadOnly);
        Assert.Equal(3, app.Dtc.Cards.Count);
        Assert.False(app.IsEnabled(app.Dtc.ClearCommand));

        await app.Dtc.ClearCommand.ExecuteAsync(null);  // aunque algo lo ejecutara a pesar del botón apagado
        await Assert.ThrowsAsync<ReadOnlyException>(() => app.Session.UseAsync(c => c.ClearDtcsAsync()));

        Assert.DoesNotContain("04\r", app.Written);
        Assert.Equal(2, app.Simulator.ConfirmedDtcs.Count);
    });

    [Theory]
    [InlineData("04")]
    [InlineData("2EF19000")]
    [InlineData("ATCAF0")]
    [InlineData("STPX H:7E0, D:04")]
    [InlineData("0100\r04")]
    public Task The_terminal_rejects_everything_that_is_not_reading(string command) => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        int before = app.Written.Count;
        app.Terminal.Input = command;
        await app.Terminal.SendCommand.ExecuteAsync(null);

        Assert.Equal(before, app.Written.Count);
        Assert.StartsWith("Bloqueado por seguridad:", Assert.Single(app.Terminal.History).Response);
        Assert.True(app.Session.IsConnected);

        app.Terminal.Input = "010c";
        await app.Terminal.SendCommand.ExecuteAsync(null);
        Assert.Contains("41 0C", app.Terminal.History[1].Response);
    });

    [Fact]
    public Task Using_the_whole_app_only_sends_read_commands() => UiThread.RunAsync(async ui =>
    {
        // Un vehículo que obliga a recorrer la búsqueda profunda: es cuando más configuración se envía.
        var app = new TestApp(ui) { SetupSimulator = s => (s.CarProtocol, s.RequiredHeader) = (5, "8110F1") };
        await app.ConnectAsync(ConnectionKind.BluetoothClassic, protocol: -1);
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        await app.Vehicle.ReadInfoCommand.ExecuteAsync(null);
        await app.Vehicle.ReadFreezeFrameCommand.ExecuteAsync(null);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        app.Live.SelectAllCommand.Execute(null);
        var live = app.Live.StartCommand.ExecuteAsync(null);
        foreach (var view in app.Live.Views.Where(v => v.HasGauges))
        {
            app.Show(view.Name);
            await TestApp.WaitUntilAsync(() => view.Cards.Count(c => c.Shown != "—") >= 3, view.Name);
        }
        app.Show("Todos");
        await TestApp.WaitUntilAsync(() => app.Live.Pids.All(p => p.Updated.Length > 0), "todos los PIDs");
        app.Live.StopCommand.Execute(null);
        await live;
        await app.Connection.DisconnectCommand.ExecuteAsync(null);

        Assert.True(app.Written.Count > 50);
        Assert.All(app.Written, w => Assert.EndsWith("\r", w));
        int connected = app.Written.IndexOf("ATDP\r");  // lo último que se envía al conectar
        string[] setup = ["ATZ", "ATD", "ATPC", "ATE0", "ATL0", "ATS1", "ATH1", "ATAT1", "ATCAF1", "ATI", "ATDPN", "0100"];
        var allowed = setup.Concat(Enumerable.Range(0, 10).Select(n => $"ATSP{n}")).Concat(ObdProtocols.Variants.SelectMany(v => v.Commands)).ToHashSet();
        Assert.All(app.Written.Take(connected), w => Assert.Contains(w[..^1], allowed));
        Assert.Contains("ATSH8110F1\r", app.Written);
        Assert.All(app.Written.Skip(connected), w => Assert.True(ReadOnlyCommands.IsAllowed(w[..^1]), w));
    });

    [Fact]
    public Task The_simulator_can_still_clear_and_the_limit_does_not_stay_behind() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.False(app.Session.IsReadOnly);

        await app.ConnectAsync();
        Assert.True(app.IsEnabled(app.Dtc.ClearCommand));
        await app.Dtc.ClearCommand.ExecuteAsync(null);
        Assert.Single(app.Dtc.Cards);
    });

    [Fact]
    public void Every_kind_that_is_not_a_simulator_counts_as_a_real_vehicle() => Assert.All(
        Enum.GetValues<ConnectionKind>(),
        kind => Assert.Equal(!kind.ToString().StartsWith("Simulator"), new ConnectionTarget(kind).IsRealVehicle));
}
