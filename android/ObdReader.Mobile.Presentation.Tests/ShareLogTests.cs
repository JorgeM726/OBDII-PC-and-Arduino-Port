using ObdReader.Core.Elm;
using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Presentation.Tests;

public class ShareLogTests
{
    private const string VinHex = "31 53 49";  // "1SI…": el comienzo del VIN del simulador

    [Fact]
    public Task Shares_the_whole_log_with_a_header() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        await app.Log.ShareCommand.ExecuteAsync(null);

        var (_, fileName, content) = Assert.Single(app.Shared);
        Assert.Matches(@"^registro-obd-\d{8}-\d{6}\.txt$", fileName);
        string[] lines = content.ReplaceLineEndings("\n").Split('\n');
        Assert.Equal("Lector OBD2 9.9.9 · Android de prueba", lines[0]);
        Assert.Matches(@"^Exportado: \d{4}-\d\d-\d\d \d\d:\d\d:\d\d$", lines[1]);
        Assert.StartsWith("Adaptador: ELM327 v1.5", lines[2]);
        Assert.StartsWith("Protocolo: 6) ISO 15765-4 CAN (11 bit ID, 500 kbaud)  ·  ATDP: ", lines[3]);
        Assert.Equal("Comandos AT no soportados: Ninguno", lines[4]);
        Assert.Contains(lines, l => l.EndsWith(" >> ATZ"));
        Assert.Contains(lines, l => l.EndsWith(" >> 0A"));
        Assert.Empty(app.Dialogs);  // no se leyó el VIN: no hay nada que preguntar
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_vin_is_shared_only_if_the_user_says_so(bool include) => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { ConfirmAnswer = include };
        await app.ConnectAsync();
        await app.Vehicle.ReadInfoCommand.ExecuteAsync(null);
        app.Terminal.Input = "09 02";
        await app.Terminal.SendCommand.ExecuteAsync(null);
        await app.Log.ShareCommand.ExecuteAsync(null);

        string content = Assert.Single(app.Shared).Content;
        Assert.Contains("El registro puede traer el VIN", Assert.Single(app.Dialogs));
        Assert.Equal(include, content.Contains(VinHex));
        Assert.Equal(include ? 0 : 2, content.Split("(oculto: puede contener el VIN)").Length - 1);
        Assert.Contains(" >> 0101", content);
        Assert.Contains("41 01 82", content);  // lo demás sigue ahí
    });

    [Fact]
    public Task An_error_that_quotes_the_answer_does_not_leak_the_vin() => UiThread.RunAsync(async ui =>
    {
        var answers = new Dictionary<string, string> { ["0902"] = "7E8 10 14 49 02 01 31 53 49\r7E8 21 4D 4F 42 44 32 50 43 <DATA ERROR" };
        var app = new TestApp(ui) { ConfirmAnswer = false, WrapTransport = t => new BreakableTransport(t) { Answers = answers } };
        await app.ConnectAsync();
        await app.Vehicle.ReadInfoCommand.ExecuteAsync(null);
        Assert.Equal("Error: Error del adaptador: <DATA ERROR", app.Session.Status);
        app.Session.Log.Append("ERROR", "algo que cita la respuesta: 7E8 21 4D 4F 42 44");
        await app.Log.ShareCommand.ExecuteAsync(null);

        string content = Assert.Single(app.Shared).Content;
        Assert.DoesNotContain("4D 4F", content);
        Assert.DoesNotContain(VinHex, content);
        Assert.Contains("Estado: Error: Error del adaptador: <DATA ERROR", content);
    });

    [Theory]
    [InlineData("NO DATA")]
    [InlineData("7E8 03 7F 09 11")]
    public Task If_the_vehicle_gives_no_vin_there_is_nothing_to_hide(string answer) => UiThread.RunAsync(async ui =>
    {
        var answers = new Dictionary<string, string> { ["0902"] = answer };
        var app = new TestApp(ui) { WrapTransport = t => new BreakableTransport(t) { Answers = answers } };
        await app.ConnectAsync();
        await app.Vehicle.ReadInfoCommand.ExecuteAsync(null);
        await app.Log.ShareCommand.ExecuteAsync(null);
        Assert.Empty(app.Dialogs);
        Assert.Contains("<< " + answer, Assert.Single(app.Shared).Content);  // dice por qué no hay VIN
    });

    [Fact]
    public Task A_partial_or_orphan_answer_is_hidden_too() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { ConfirmAnswer = false };
        app.Session.Log.Append(TrafficDirection.Received, "49 02 31 AA");  // su comando ya salió del registro
        app.Session.Log.Append(TrafficDirection.Sent, "0902");
        app.Session.Log.Append(TrafficDirection.Info, "TIMEOUT. Recibido parcialmente: 49 02 31 BB");
        app.Session.Log.Append(TrafficDirection.Sent, "0100");
        app.Session.Log.Append(TrafficDirection.Received, "41 00 BE CC");
        app.Session.Log.Append(TrafficDirection.Info, "TIMEOUT. Recibido parcialmente: 41 00 BE DD");
        await app.Log.ShareCommand.ExecuteAsync(null);

        string content = Assert.Single(app.Shared).Content;
        Assert.DoesNotContain("AA", content);
        Assert.DoesNotContain("BB", content);
        Assert.Contains("CC", content);
        Assert.Contains("DD", content);
    });

    [Fact]
    public Task If_sharing_fails_it_is_noted_in_the_log() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui) { ShareProblem = "sin espacio" };
        await app.Log.ShareCommand.ExecuteAsync(null);
        Assert.EndsWith("ERROR No se pudo compartir el registro: sin espacio", app.Session.Log.ReadFrom(0).Lines[^1]);
    });
}
