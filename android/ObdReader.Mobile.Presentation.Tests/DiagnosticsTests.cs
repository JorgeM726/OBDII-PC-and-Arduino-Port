using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

public class DiagnosticsTests
{
    [Fact]
    public Task Reads_the_four_codes_of_the_simulator() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        Assert.False(app.IsEnabled(app.Dtc.ReadCommand));
        await app.ConnectAsync();
        app.AssertButtonsUpToDate();
        await app.Dtc.ReadCommand.ExecuteAsync(null);

        Assert.Equal("Se encontraron 4 código(s).", app.Session.Status);
        // Un código es una sola tarjeta con todos sus estados.
        Assert.Equal(["P0301 Confirmado*", "P0420 Confirmado* Permanente", "P0171 Pendiente"], Cards(app));
        Assert.All(app.Dtc.Cards, c => Assert.False(string.IsNullOrWhiteSpace(c.Description)));
        Assert.All(app.Dtc.Cards, c => Assert.Equal("7E8", c.Ecu));
        Assert.Equal((DtcState.Faults, "Luz de falla encendida", "3 fallas; 2 están confirmadas"), (app.Dtc.State, app.Dtc.Headline, app.Dtc.Detail));

        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await app.ConnectAsync();
        Assert.Empty(app.Dtc.Cards);
        Assert.Equal((DtcState.NotRead, "Códigos sin leer"), (app.Dtc.State, app.Dtc.Headline));
    });

    /// <summary>Cada tarjeta en una línea. El asterisco es la etiqueta roja.</summary>
    private static IEnumerable<string> Cards(TestApp app) =>
        app.Dtc.Cards.Select(c => $"{c.Code} {string.Join(' ', c.Tags.Select(t => t.Text + (t.IsConfirmed ? "*" : "")))}");

    [Theory]
    [InlineData("NO DATA", "7E8 04 47 01 01 71", "7E8 06 41 01 00 07 65 04", "P0171 Pendiente", "Luz de falla apagada", "1 falla; 0 están confirmadas")]
    [InlineData("7E8 04 43 01 03 01", "NO DATA", "NO DATA", "P0301 Confirmado*", "Hay códigos de falla", "1 falla; 1 está confirmada. No se sabe si la luz de falla está encendida.")]
    [InlineData("7E8 04 43 01 03 01", "NO DATA", "7E8 06 41 01 82 07 65 04 <DATA ERROR", "P0301 Confirmado*", "Hay códigos de falla", "1 falla; 1 está confirmada. No se sabe si la luz de falla está encendida.")]
    public Task The_lamp_is_told_as_the_vehicle_reports_it(string confirmed, string pending, string status, string card, string headline, string detail) =>
        UiThread.RunAsync(async ui =>
        {
            var answers = new Dictionary<string, string> { ["03"] = confirmed, ["07"] = pending, ["0A"] = "NO DATA", ["0101"] = status };
            var app = new TestApp(ui) { WrapTransport = t => new BreakableTransport(t) { Answers = answers } };
            await app.ConnectAsync();
            await app.Dtc.ReadCommand.ExecuteAsync(null);
            Assert.Equal([card], Cards(app));
            Assert.Equal((DtcState.Faults, headline, detail), (app.Dtc.State, app.Dtc.Headline, app.Dtc.Detail));
        });

    // Un clon que falla o una ECU que no contesta no deben parecer un auto sin fallas.
    [Theory]
    [InlineData("NO DATA", "NO DATA", DtcState.Unknown, "No se sabe si hay códigos. La computadora del auto no contestó a la consulta de estado. Vuelve a leer.")]
    [InlineData("NO DATA", null, DtcState.Unknown, "Lectura incompleta. La computadora del auto reporta 2 código(s) confirmado(s) y solo se leyeron 0. Vuelve a leer.")]
    [InlineData("7E8 04 43 01 03 01", null, DtcState.Unknown, "Lectura incompleta. La computadora del auto reporta 2 código(s) confirmado(s) y solo se leyeron 1. Vuelve a leer.")]
    [InlineData("NO DATA", "7E8 06 41 01 80 07 65 04", DtcState.Unknown, "Luz de falla encendida. Pero la computadora no reporta ningún código. Vuelve a leer; si sigue igual, hace falta un escáner que lea los otros módulos.")]
    [InlineData("NO DATA", "7E8 06 41 01 00 07 65 04", DtcState.NoFaults, "Sin códigos de falla.")]
    [InlineData("7E8 04 43 01 03 01 <DATA ERROR", null, DtcState.NotRead, "Error: Error del adaptador: <DATA ERROR")]
    public Task Missing_answers_are_not_shown_as_no_codes(string confirmed, string? status, DtcState state, string expected) => UiThread.RunAsync(async ui =>
    {
        var answers = new Dictionary<string, string> { ["03"] = confirmed, ["07"] = "NO DATA", ["0A"] = "NO DATA" };
        if (status is not null)
        {
            answers["0101"] = status;
        }
        var app = new TestApp(ui) { WrapTransport = t => new BreakableTransport(t) { Answers = answers } };
        await app.ConnectAsync();
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.Equal(expected, app.Session.Status);
        Assert.Equal(state, app.Dtc.State);
        if (state == DtcState.NoFaults)
        {
            Assert.Equal("La computadora del auto contestó y reporta 0 códigos. La luz de falla está apagada.", app.Dtc.Detail);
        }
    });

    [Fact]
    public Task A_failed_reading_does_not_leave_the_previous_result_on_screen() => UiThread.RunAsync(async ui =>
    {
        var answers = new Dictionary<string, string> { ["03"] = "NO DATA", ["07"] = "NO DATA", ["0A"] = "NO DATA", ["0101"] = "7E8 06 41 01 00 07 65 04" };
        var app = new TestApp(ui) { WrapTransport = t => new BreakableTransport(t) { Answers = answers } };
        await app.ConnectAsync();
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.Equal((DtcState.NoFaults, "Sin códigos de falla"), (app.Dtc.State, app.Dtc.Headline));
        answers["03"] = "7E8 04 43 01 03 01 <DATA ERROR";
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.Equal((DtcState.NotRead, "Códigos sin leer", StatusKind.Problem), (app.Dtc.State, app.Dtc.Headline, app.Session.StatusKind));
    });

    /// <summary>Lo que contesta una Isuzu D-Max 2015: el primer byte del VIN sin grabar (FF) y ningún monitor.</summary>
    [Fact]
    public Task An_incomplete_vin_and_a_vehicle_without_monitors_are_told_as_such() => UiThread.RunAsync(async ui =>
    {
        var answers = new Dictionary<string, string>
        {
            ["0902"] = "7E8 10 14 49 02 01 FF 47 31\r7E8 21 4A 43 35 34 34 34 52\r7E8 22 37 32 35 32 33 36 37",
            ["0101"] = "7E8 06 41 01 00 00 00 00",
        };
        var app = new TestApp(ui) { WrapTransport = t => new BreakableTransport(t) { Answers = answers } };
        await app.ConnectAsync();
        await app.Vehicle.ReadInfoCommand.ExecuteAsync(null);

        Assert.Equal("G1JC5444R7252367", app.Vehicle.Vin);
        Assert.StartsWith("Incompleto: llegaron 16 de 17 caracteres.", app.Vehicle.VinNote);
        Assert.Equal("MIL apagada, 0 código(s) confirmado(s)   ·   Este vehículo no reporta monitores   ·   ECU 7E8", app.Vehicle.MonitorSummary);
        Assert.False(app.Vehicle.HasMonitors);
        Assert.Empty(app.Vehicle.Monitors);
        Assert.Empty(app.Vehicle.MonitorCount);

        answers.Clear();
        await app.Vehicle.ReadInfoCommand.ExecuteAsync(null);
        Assert.False(app.Vehicle.HasVinNote);
        Assert.True(app.Vehicle.HasMonitors);
    });

    [Fact]
    public Task If_the_adapter_restarts_when_cranking_the_app_says_to_reconnect() => UiThread.RunAsync(async ui =>
    {
        var answers = new Dictionary<string, string>();
        var app = new TestApp(ui) { WrapTransport = t => new BreakableTransport(t) { Answers = answers } };
        await app.ConnectAsync();
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        answers["010C"] = "LV RESET";
        await app.Live.StartCommand.ExecuteAsync(null);
        Assert.Equal("Error en la lectura en vivo: El adaptador se reinició solo (suele pasar al dar marcha). Hay que volver a conectar.", app.Session.Status);

        answers.Clear();
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        Assert.StartsWith("Error: El adaptador se reinició solo", app.Session.Status);  // no se consulta sin volver a configurar
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await app.ConnectAsync();
    });

    [Fact]
    public Task Clearing_asks_first_and_leaves_only_the_permanent_code() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync();
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        await app.Dtc.ClearCommand.ExecuteAsync(null);

        Assert.Contains("Hazlo con la llave en ON y el motor APAGADO.", Assert.Single(app.Dialogs));
        Assert.Equal(["P0420 Permanente"], Cards(app));
        Assert.Equal((DtcState.Faults, "Luz de falla apagada", "1 falla; 0 están confirmadas"), (app.Dtc.State, app.Dtc.Headline, app.Dtc.Detail));
        Assert.Equal("Códigos borrados. Se encontraron 1 código(s).", app.Session.Status);
    });

    [Fact]
    public Task When_the_answer_to_the_clear_is_lost_the_list_shows_what_is_left() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { WrapTransport = t => transport = new BreakableTransport(t) { LoseAnswerTo = "04" } };
        await app.ConnectAsync();
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        await app.Dtc.ClearCommand.ExecuteAsync(null);  // espera los 10 s del modo 04

        Assert.Equal(["P0420 Permanente"], Cards(app));
        Assert.StartsWith("No se pudo confirmar el borrado: ", app.Session.Status);
        Assert.EndsWith("Se encontraron 1 código(s).", app.Session.Status);
    });

    [Fact]
    public Task Nothing_is_cleared_without_confirmation() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { ConfirmAnswer = false };
        await app.ConnectAsync();
        await app.Dtc.ClearCommand.ExecuteAsync(null);
        Assert.Equal(2, app.Simulator.ConfirmedDtcs.Count);
        var (lines, _) = app.Session.Log.ReadFrom(0);
        Assert.DoesNotContain(lines, l => l.EndsWith(">> 04"));
    });

    [Fact]
    public Task Reads_vin_and_monitors_and_copies_the_vin() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync();
        await app.Vehicle.ReadInfoCommand.ExecuteAsync(null);

        Assert.Equal("1SIMOBD2PC0000001", app.Vehicle.Vin);
        Assert.Equal("Falta", app.Vehicle.Monitors.Single(m => m.Name == "Sistema evaporativo (EVAP)").State);
        Assert.Equal("Listo", app.Vehicle.Monitors.Single(m => m.Name == "Catalizador").State);
        Assert.DoesNotContain(app.Vehicle.Monitors, m => m.Name == "Aire secundario");  // este auto no lo tiene
        Assert.Equal($"{app.Vehicle.Monitors.Count - 1} de {app.Vehicle.Monitors.Count} listos", app.Vehicle.MonitorCount);
        Assert.Equal("MIL ENCENDIDA, 2 código(s) confirmado(s)   ·   Encendido por Chispa (gasolina)   ·   ECU 7E8", app.Vehicle.MonitorSummary);

        await app.Vehicle.CopyVinCommand.ExecuteAsync(null);
        Assert.Equal("1SIMOBD2PC0000001", app.Clipboard);
    });

    [Fact]
    public Task Reads_the_freeze_frame_and_reports_when_there_is_none() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync();
        await app.Vehicle.ReadFreezeFrameCommand.ExecuteAsync(null);
        Assert.StartsWith("Guardado por el código P0301: ", app.Vehicle.FreezeFrameDtc);
        Assert.Contains(app.Vehicle.FreezeFrame, r => r.Value == "2450" && r.Unit == "rpm");

        await app.Dtc.ClearCommand.ExecuteAsync(null);
        await app.Vehicle.ReadFreezeFrameCommand.ExecuteAsync(null);
        Assert.Equal("No hay freeze frame guardado.", app.Vehicle.FreezeFrameDtc);
        Assert.Empty(app.Vehicle.FreezeFrame);
    });

    [Fact]
    public Task Terminal_sends_uppercase_commands_and_keeps_the_history() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        app.Terminal.Input = "ati";
        Assert.False(app.IsEnabled(app.Terminal.SendCommand));  // sin conexión
        await app.ConnectAsync();
        Assert.True(app.IsEnabled(app.Terminal.SendCommand));
        await app.Terminal.SendCommand.ExecuteAsync(null);
        Assert.Equal(new TerminalEntry("ATI", "ELM327 v1.5"), Assert.Single(app.Terminal.History));
        Assert.Empty(app.Terminal.Input);
        Assert.False(app.IsEnabled(app.Terminal.SendCommand));  // sin texto

        app.Terminal.ReuseCommand.Execute(app.Terminal.History[0]);
        Assert.Equal("ATI", app.Terminal.Input);
        app.Terminal.ClearCommand.Execute(null);
        Assert.Empty(app.Terminal.History);
    });

    [Fact]
    public Task The_counters_since_the_codes_were_cleared_say_when_they_are_at_the_top() => UiThread.RunAsync(async ui =>
    {
        var truck = new TestApp(ui) { RealVehicleIsTruck = true };
        await truck.ConnectAsync(ConnectionKind.BluetoothClassic);
        Assert.Equal("Sin leer todavía.", truck.Vehicle.FactsNote);
        await truck.Vehicle.ReadInfoCommand.ExecuteAsync(null);
        Assert.Equal(
            ["Arranques en frío desde el borrado: 255 o más", "Distancia desde el borrado: 65,535 km o más", "Recorrido con la luz de falla encendida: 0 km", "Tiempo con la luz de falla encendida: 0 min"],
            truck.Vehicle.Facts.Take(4).Select(f => $"{f.Name}: {f.Value}"));
        Assert.Equal([false, true, false, false, true], truck.Vehicle.Facts.Select(f => f.HasNote));
        Assert.Equal("Norma que declara cumplir", truck.Vehicle.Facts[4].Name);
        await truck.Connection.DisconnectCommand.ExecuteAsync(null);

        var car = new TestApp(ui);
        await car.ConnectAsync();
        await car.Vehicle.ReadInfoCommand.ExecuteAsync(null);
        Assert.Equal(["3,400 km", "120 km"], car.Vehicle.Facts.Take(2).Select(f => f.Value));  // los que no da no salen
        await car.Connection.DisconnectCommand.ExecuteAsync(null);
        await car.ConnectAsync(ConnectionKind.BluetoothClassic);
        Assert.Empty(car.Vehicle.Facts);  // puede ser otro vehículo
    });
}
