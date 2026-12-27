using ObdReader.Core.Elm;
using ObdReader.Mobile.Presentation.Report;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Upkeep;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>El informe para el mecánico.</summary>
public class ReportTests
{
    private static string Text(DiagnosticReport report) => string.Join('\n', report.Sections.SelectMany(s =>
        new[] { $"# {s.Title}", s.Summary }.Concat(s.Rows.Select(r => $"{r.Name}: {r.Value}")).Append(s.Note)).Append(report.Footer).Prepend(report.Date).Prepend(report.FileName)).Replace('\u202F', ' ');

    private static ReportSection Section(TestApp app, string title) => app.Report.Report!.Sections.Single(s => s.Title == title);

    [Fact]
    public Task It_gathers_everything_a_mechanic_needs_and_only_reads() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock()) { RealVehicleIsTruck = true };
        app.Driving.TruckFills.Check(64_820);
        app.Upkeep.Add([new("fugas-frenos.Inspect", new DateOnly(2026, 5, 25), 60_000)]);
        Assert.False(app.IsEnabled(app.Report.ReadCommand));
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        Assert.Equal((true, false), (app.IsEnabled(app.Report.ReadCommand), app.IsEnabled(app.Report.ShareCommand)));
        app.Written.Clear();
        await app.Report.ReadCommand.ExecuteAsync(null);

        Assert.Equal("Informe listo. Revísalo antes de compartirlo.", app.Session.Status);
        Assert.All(app.Written, command => Assert.True(ReadOnlyCommands.IsAllowed(command.TrimEnd('\r')), command));
        Assert.Equal(("Informe de diagnóstico", "25 de diciembre de 2026, 06:00", "informe-obd-20261225-0600.pdf"), (app.Report.Report!.Title, app.Report.Report.Date, app.Report.Report.FileName));
        string text = Text(app.Report.Report);
        Assert.Contains("Vehículo: Isuzu D-Max 2.5 diésel, 4x4\n", text);
        Assert.Contains("El motor y la tracción son los elegidos en la app: la computadora no los dice.", text);
        Assert.Contains("Kilometraje: unos 64,820 km", text);
        Assert.Contains("RPM del motor: ", text);
        Assert.Contains("Refrigerante: ", text);
        Assert.Contains("Fugas de los frenos: revisar: Pasada por 30 días", text);
        Assert.Matches(@"\d+ revisiones no tienen registro: no se sabe si tocan\.", Section(app, "Mantenimiento").Note);
        Assert.True(Section(app, "Mantenimiento").IsProblem);
        Assert.StartsWith("Hecho con Lector OBD2 9.9.9. Solo lee la computadora del motor", app.Report.Report.Footer);
        Assert.DoesNotContain("simulador", text);
        // Lo que da la D-Max en sus contadores: cada aclaración dice de qué dato es.
        Assert.Contains("Norma que declara cumplir: es lo que dice su computadora.", Section(app, "Contadores de la computadora").Note);

        app.Report.ShowsUpkeep = false;
        Assert.DoesNotContain(app.Report.Report!.Sections, s => s.Title == "Mantenimiento");
        app.Report.Complaint = "  Tiembla en frío ";
        Assert.Equal("Tiembla en frío", Section(app, "Lo que se le nota").Summary);
        await app.Report.ShareCommand.ExecuteAsync(null);
        Assert.Same(app.Report.Report, Assert.Single(app.Reports));
    });

    [Fact]
    public Task The_vin_goes_only_if_it_is_asked_for() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock());
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Vehicle.ReadInfoCommand.ExecuteAsync(null);
        string vin = app.Vehicle.Vin;
        Assert.Equal(17, vin.Length);
        await app.Report.ReadCommand.ExecuteAsync(null);
        Assert.False(app.Report.ShowsVin);
        Assert.DoesNotContain(vin, Text(app.Report.Report!));
        Assert.Contains("VIN: No se incluye", Text(app.Report.Report!));
        app.Report.ShowsVin = true;
        Assert.Contains($"VIN: {vin}", Text(app.Report.Report!));
        Assert.DoesNotContain(TestApp.Adapter.Address, Text(app.Report.Report!));  // la dirección del adaptador, nunca
    });

    [Fact]
    public Task The_codes_come_with_their_states_and_what_was_saved_with_the_fault() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock());
        await app.ConnectAsync();
        await app.Dtc.ReadCommand.ExecuteAsync(null);
        await app.Report.ReadCommand.ExecuteAsync(null);
        var codes = Section(app, "Códigos de falla");
        Assert.Equal(($"{app.Dtc.Headline}. {app.Dtc.Detail}", true), (codes.Summary, codes.IsProblem));
        Assert.Equal(app.Dtc.Cards.Select(c => (c.Code, c.Description)), codes.Rows.Select(r => (r.Name.Split(' ')[0], r.Value)));
        Assert.Contains(" · confirmado", codes.Rows[0].Name);
        Assert.StartsWith("Los guardó la computadora cuando apareció P", Section(app, "Datos al momento de la falla").Summary);
        Assert.NotEmpty(Section(app, "Monitores de emisiones").Rows);
        // Un simulador, u otro auto: ni la D-Max, ni sus kilómetros, ni su mantenimiento.
        Assert.Equal("Datos del simulador: no son de un vehículo de verdad.", Section(app, "Vehículo").Summary);
        Assert.DoesNotContain("D-Max", Text(app.Report.Report!));
        Assert.DoesNotContain("Kilometraje", Text(app.Report.Report!));
    });

    [Fact]
    public Task What_does_not_answer_is_said_and_the_rest_goes_on() => UiThread.RunAsync(async ui =>
    {
        var answers = new Dictionary<string, string> { ["0902"] = "BUS ERROR", ["03"] = "BUS ERROR", ["020200"] = "BUS ERROR" };
        var app = new TestApp(ui, clock: new FakeClock()) { WrapTransport = t => new BreakableTransport(t) { Answers = answers } };
        await app.ConnectAsync();
        await app.Report.ReadCommand.ExecuteAsync(null);
        Assert.StartsWith("No se pudieron leer completos: puede haber fallas que no salen aquí. La luz de falla está encendida, y la computadora reporta ", Section(app, "Códigos de falla").Summary);
        Assert.True(Section(app, "Códigos de falla").IsProblem);
        Assert.Equal("Informe listo, pero le faltan datos. Revísalo antes de compartirlo.", app.Session.Status);
        Assert.Contains("los códigos de falla", Section(app, "Vehículo").Note);
        Assert.Contains("el VIN", Section(app, "Vehículo").Note);
        Assert.NotEmpty(Section(app, "Lecturas de ese momento").Rows);
    });

    [Fact]
    public Task An_incomplete_vin_is_not_given_as_good() => UiThread.RunAsync(async ui =>
    {
        // La computadora de la D-Max da 16 de los 17 caracteres: con ese VIN, el taller pediría mal los repuestos.
        var app = new TestApp(ui, clock: new FakeClock()) { RealVehicleIsTruck = true };
        app.Report.ShowsVin = true;
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Report.ReadCommand.ExecuteAsync(null);
        Assert.Contains("VIN incompleto: llegaron 16 de 17 caracteres.", Section(app, "Vehículo").Note);
        Assert.Contains("el correcto es el de la tarjeta de circulación", Section(app, "Vehículo").Note);
        app.Report.ShowsVin = false;
        Assert.DoesNotContain("incompleto", Section(app, "Vehículo").Note);
    });

    [Fact]
    public Task The_vin_of_another_vehicle_is_asked_for_again() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock());
        await app.ConnectAsync();
        app.Report.ShowsVin = true;
        await app.Report.ReadCommand.ExecuteAsync(null);
        Assert.True(app.Report.ShowsVin);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await app.ConnectAsync();  // el mismo
        await app.Report.ReadCommand.ExecuteAsync(null);
        Assert.True(app.Report.ShowsVin);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await app.ConnectAsync(ConnectionKind.SimulatorTruck);
        await app.Report.ReadCommand.ExecuteAsync(null);
        Assert.False(app.Report.ShowsVin);
    });

    [Fact]
    public Task What_is_done_after_reading_is_no_longer_due_in_the_report() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock()) { RealVehicleIsTruck = true };
        app.Driving.TruckFills.Check(64_820);
        app.Upkeep.Add([new("fugas-frenos.Inspect", new DateOnly(2026, 5, 25), 60_000)]);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Report.ReadCommand.ExecuteAsync(null);
        app.Upkeep.Add([new("fugas-frenos.Inspect", new DateOnly(2026, 12, 25), 64_820)]);
        Assert.Equal(("Nada vencido de lo que está anotado en la app.", false), (Section(app, "Mantenimiento").Summary, Section(app, "Mantenimiento").IsProblem));
        // Los kilómetros son los de cuando se leyó, como todo lo demás.
        app.Driving.TruckFills.Add(100, 10);
        app.Report.Complaint = "Vibra";
        Assert.Contains("Kilometraje: unos 64,820 km", Text(app.Report.Report!));
    });

    [Fact]
    public Task If_the_adapter_goes_silent_it_stops_asking_and_keeps_what_it_has() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? link = null;
        var app = new TestApp(ui) { WrapTransport = t => link = new BreakableTransport(t) };
        await app.ConnectAsync();
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        link!.Answering = command => link.Silent |= command == "0902";  // contestó los códigos y se calló
        await app.Report.ReadCommand.ExecuteAsync(null);
        Assert.NotEmpty(Section(app, "Códigos de falla").Rows);
        Assert.Contains("el VIN", Section(app, "Vehículo").Note);
        Assert.Contains("las lecturas de ese momento", Section(app, "Vehículo").Note);
        Assert.DoesNotContain(app.Report.Report!.Sections, s => s.Title == "Lecturas de ese momento");
    });

    [Fact]
    public Task Another_connection_forgets_the_report_and_a_failure_is_explained() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock()) { ShareProblem = "sin espacio" };
        await app.ConnectAsync();
        await app.Report.ReadCommand.ExecuteAsync(null);
        await app.Report.ShareCommand.ExecuteAsync(null);
        Assert.StartsWith("No se pudo crear el PDF.", app.Report.Problem);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.True(app.Report.HasReport);  // ya sin la camioneta, todavía se puede compartir
        await app.ConnectAsync(ConnectionKind.SimulatorTruck);
        Assert.Equal((false, false), (app.Report.HasReport, app.Report.HasProblem));
    });
}
