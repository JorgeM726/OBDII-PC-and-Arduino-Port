using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

public class ConnectionTests
{
    private static int VariantOption(string id) =>
        100 + ObdReader.Core.Elm.ObdProtocols.Variants.Select(v => v.Id).ToList().IndexOf(id);

    [Fact]
    public Task Offers_only_the_connections_this_version_can_open() => UiThread.RunAsync(ui =>
    {
        var app = new TestApp(ui);
        Assert.Equal(
            ["Bluetooth clásico", "Simulador (sin adaptador)", "Simulador: D-Max diésel manejando", "Simulador: vehículo K-line difícil (para probar la búsqueda profunda)"],
            app.Connection.Connections.Select(c => c.Name));
        Assert.Equal(ConnectionKind.BluetoothClassic, app.Connection.SelectedConnection.Kind);
        Assert.Equal(0, app.Connection.SelectedProtocol.Number);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Connects_to_the_simulator_and_fills_the_adapter_card() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        app.Select(ConnectionKind.Simulator);
        Assert.True(app.IsEnabled(app.Connection.ConnectCommand));
        Assert.False(app.IsEnabled(app.Connection.DisconnectCommand));

        await app.ConnectAsync();

        Assert.Equal("Conectado usando ISO 15765-4 CAN (11 bit ID, 500 kbaud).", app.Session.Status);
        Assert.Equal("ELM327 v1.5  ·  Simulador ELM327 (sin hardware)", app.Session.AdapterInfo);
        Assert.StartsWith("6) ISO 15765-4 CAN (11 bit ID, 500 kbaud)\nATDP: ", app.Session.ProtocolInfo);
        Assert.Matches(@"^1[12]\.\d V$", app.Session.Voltage);
        Assert.Equal(("Ninguno", false), (app.Session.Unsupported, app.Session.HasUnsupported));
        Assert.Equal(("Simulador", "ELM327 v1.5", "CAN 11 bits, 500k"), (app.Session.AdapterName, app.Session.AdapterVersion, app.Session.Protocol));
        Assert.False(app.IsEnabled(app.Connection.ConnectCommand));
        Assert.True(app.IsEnabled(app.Connection.DisconnectCommand));
        Assert.False(app.Session.IsBusy);
    });

    [Fact]
    public Task The_link_state_follows_the_connection() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { WrapTransport = t => transport = new BreakableTransport(t) };
        var shown = new List<string>();
        app.Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ObdSession.LinkText) && shown.LastOrDefault() != app.Session.LinkText)
            {
                shown.Add(app.Session.LinkText);
            }
        };
        Assert.Equal((LinkState.Off, "Desconectado"), (app.Session.Link, app.Session.LinkText));
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        Assert.Equal((LinkState.On, StatusKind.Info), (app.Session.Link, app.Session.StatusKind));
        Assert.Equal("OBDII", app.Session.AdapterName);
        transport!.Broken = transport.LinkLost = true;
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.Equal((LinkState.Lost, StatusKind.Problem), (app.Session.Link, app.Session.StatusKind));
        Assert.Equal("Se perdió la conexión con el adaptador. Revisa que siga encendido y cerca, y toca Reconectar.", app.Session.Status);
        await app.Session.ReconnectCommand.ExecuteAsync(null);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.Equal((LinkState.Off, StatusKind.Info), (app.Session.Link, app.Session.StatusKind));
        Assert.Equal(["Conectando…", "Conectado", "Sin conexión", "Conectando…", "Conectado", "Desconectado"], shown);
    });

    [Fact]
    public Task Progress_texts_arrive_in_order_and_never_after_the_final_status() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync();
        Assert.Equal(
            [
                "Conectando…",
                "Abriendo conexión con el adaptador…",
                "Reiniciando el adaptador (ATZ)…",
                "Configurando el adaptador…",
                "Buscando el protocolo del vehículo (puede tardar hasta 30 s)…",
                "Conectado usando ISO 15765-4 CAN (11 bit ID, 500 kbaud).",
            ],
            app.Statuses);
    });

    [Fact]
    public Task Hard_kline_vehicle_needs_the_deep_search() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        app.Select(ConnectionKind.SimulatorHardKLine);
        await app.Connection.ConnectCommand.ExecuteAsync(null);

        Assert.False(app.Session.IsConnected);
        Assert.StartsWith("Error: El vehículo no respondió con ningún protocolo estándar.", app.Session.Status);
        Assert.Contains("Búsqueda profunda", app.Session.Status);
        Assert.False(app.Transports.Single().IsOpen);
        Assert.True(app.IsEnabled(app.Connection.ConnectCommand));
    });

    [Fact]
    public Task Deep_search_finds_the_hard_kline_vehicle() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync(ConnectionKind.SimulatorHardKLine, protocol: -1);

        Assert.Contains("[kwp-fast-8110f1]", app.Session.ProtocolInfo);
        Assert.StartsWith("5) ISO 14230-4 KWP (fast init, 10.4 kbaud)", app.Session.ProtocolInfo);
        Assert.Equal(
            "Conectado con la variante 'KWP fast init – físico a la ECU 10'. Queda elegida para conectar directo la próxima vez.",
            app.Session.Status);
        Assert.Contains("Búsqueda profunda 1/25: CAN 11 bits 500k – físico al motor (7E0)…", app.Statuses);
        Assert.Contains("Búsqueda profunda 5/25: KWP fast init – físico a la ECU 10…", app.Statuses);

        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.Equal(3, app.Dtc.Cards.Count);
        Assert.All(app.Dtc.Cards, d => Assert.Equal("10", d.Ecu));
    });

    [Fact]
    public Task Found_variant_can_be_forced_the_next_time() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync(ConnectionKind.SimulatorHardKLine, VariantOption("kwp-fast-8110f1"));
        Assert.Contains("[kwp-fast-8110f1]", app.Session.ProtocolInfo);
        Assert.Equal("Conectado usando ISO 14230-4 KWP (fast init, 10.4 kbaud).", app.Session.Status);
    });

    [Fact]
    public Task Cancelling_the_deep_search_closes_the_adapter_and_allows_retrying() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, responseDelay: TimeSpan.FromMilliseconds(15));
        app.Select(ConnectionKind.SimulatorHardKLine, protocol: -1);
        Assert.False(app.IsEnabled(app.Session.CancelConnectCommand));

        var connecting = app.Connection.ConnectCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => app.Session.Status.StartsWith("Búsqueda profunda"), "la búsqueda profunda");
        Assert.True(app.Session.IsBusy);
        Assert.True(app.IsEnabled(app.Session.CancelConnectCommand));
        app.Session.CancelConnectCommand.Execute(null);
        await connecting;

        Assert.Equal("Operación cancelada.", app.Session.Status);
        Assert.False(app.Session.IsConnected);
        Assert.False(app.Session.IsBusy);
        Assert.False(app.Transports.Single().IsOpen);
        Assert.False(app.IsEnabled(app.Session.CancelConnectCommand));

        await app.ConnectAsync();  // se puede volver a conectar
    });

    [Fact]
    public Task Cancelling_right_after_connecting_starts_also_works() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        app.Select(ConnectionKind.Simulator);
        var connecting = app.Connection.ConnectCommand.ExecuteAsync(null);
        app.Session.CancelConnectCommand.Execute(null);
        await connecting;
        Assert.Equal("Operación cancelada.", app.Session.Status);
        Assert.False(app.Session.IsConnected);
    });

    [Fact]
    public Task Disconnect_closes_the_adapter_and_resets_the_card() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync();
        await app.Connection.DisconnectCommand.ExecuteAsync(null);

        Assert.Equal("Desconectado.", app.Session.Status);
        Assert.All([app.Session.AdapterInfo, app.Session.ProtocolInfo, app.Session.Voltage, app.Session.Unsupported], v => Assert.Equal("—", v));
        Assert.All([app.Session.AdapterName, app.Session.AdapterVersion, app.Session.Protocol], v => Assert.Equal("—", v));
        Assert.False(app.Transports.Single().IsOpen);
        Assert.False(app.IsEnabled(app.Dtc.ReadCommand));
        Assert.True(app.IsEnabled(app.Connection.ConnectCommand));
    });

    [Fact]
    public Task Disconnect_works_even_if_the_adapter_is_already_gone() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync();
        transport!.Broken = true;
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.Equal("Error: Adaptador desconectado", app.Session.Status);

        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.True(transport.Disposed);
        Assert.False(app.Session.IsConnected);
        Assert.Equal("Desconectado.", app.Session.Status);
    });

    [Fact]
    public Task Connecting_again_discards_what_was_read_from_the_previous_vehicle() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync();
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        await app.Vehicle.ReadInfoCommand.ExecuteAsync(null);
        await app.Vehicle.ReadFreezeFrameCommand.ExecuteAsync(null);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.NotEmpty(app.Dtc.Cards);  // al desconectar se puede seguir consultando

        await app.ConnectAsync();
        Assert.Empty(app.Dtc.Cards);
        Assert.Equal(DtcState.NotRead, app.Dtc.State);
        Assert.Empty(app.Live.Pids);
        Assert.Equal("—", app.Vehicle.Vin);
        Assert.False(app.IsEnabled(app.Vehicle.CopyVinCommand));
        Assert.Empty(app.Vehicle.Monitors);
        Assert.Empty(app.Vehicle.FreezeFrame);
    });
}
