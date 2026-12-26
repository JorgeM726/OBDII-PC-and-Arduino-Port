using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Vehicles;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

public class LiveDataTests
{
    private const string List = "Todos";

    /// <summary>Los que el simulador da y la app sabe leer como dato. Los otros (01, 03, 13, 1C, 51) son de estado.</summary>
    private static readonly int[] Useful = [0x04, 0x05, 0x06, 0x07, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x1F, 0x21, 0x2F, 0x31, 0x33, 0x42, 0x46, 0x5C];

    private static async Task<TestApp> ConnectAndLoadAsync(
        UiThread ui, Func<Core.Transports.IObdTransport, Core.Transports.IObdTransport>? wrap = null, string view = List, Dictionary<string, string>? saved = null,
        ConnectionKind kind = ConnectionKind.BluetoothClassic)
    {
        var app = new TestApp(ui, saved: saved) { WrapTransport = wrap };
        app.Show(view);
        await app.ConnectAsync(kind);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        return app;
    }

    /// <summary>Lo que contesta la D-Max a "¿qué PIDs soportas?" (docs/compatibility.md).</summary>
    private static Dictionary<string, string> DMaxAnswers() => new()
    {
        ["0100"] = "7E8 06 41 00 D8 3F 80 17",
        ["0120"] = "7E8 06 41 20 A0 19 A0 15",
        ["0140"] = "7E8 06 41 40 40 D8 00 00",
        ["0123"] = "7E8 04 41 23 1A 90",
    };

    private static LivePidRow Row(TestApp app, int pid) => app.Live.Pids.Single(p => p.Pid == pid);

    private static LiveCard Card(TestApp app, int pid) => app.Live.SelectedView.Cards.Single(c => c.Pid == pid);

    private static long Now(TestApp app) => app.Session.Log.ReadFrom(0).NextPosition;

    /// <summary>Los PIDs consultados desde ese punto del registro.</summary>
    private static List<string> Asked(TestApp app, long since) =>
        [.. app.Session.Log.ReadFrom(since).Lines.Select(l => l.Split(">> ")).Where(l => l.Length == 2 && l[1].StartsWith("01")).Select(l => l[1])];

    private static async Task StopAsync(TestApp app, Task reading)
    {
        app.Live.StopCommand.Execute(null);
        await reading;
    }

    // ------------------------------------------------------------------ lista

    [Fact]
    public Task Loads_what_the_vehicle_gives_with_the_useful_ones_selected() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui);
        Assert.Equal(24, app.Live.Pids.Count);
        Assert.Equal(Useful, app.Live.Pids.Where(p => p.Selected).Select(p => p.Pid));
        Assert.Equal(Useful, app.Live.VisiblePids.Select(p => p.Pid));
        Assert.False(app.Live.HasConstantPids);  // solo se sabe de la D-Max
        Assert.Equal("01 0C", Row(app, 0x0C).PidHex);
        Assert.Equal("Temperatura del refrigerante", Row(app, 0x05).Name);  // los nombres cortos son de la D-Max
        Assert.Equal("El vehículo da 24 datos.", app.Session.Status);
    });

    [Fact]
    public Task Starts_updates_values_and_stops() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui);
        Row(app, 0x2F).Selected = false;
        Assert.False(app.IsEnabled(app.Live.StopCommand));
        Assert.True(app.Live.IsStale);
        var rpmValues = new HashSet<string>();
        Row(app, 0x0C).PropertyChanged += (_, _) => rpmValues.Add(Row(app, 0x0C).Value);

        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => rpmValues.Count(v => v.Length > 0) >= 3, "tres valores distintos de RPM");

        Assert.True(app.Session.IsLiveRunning);
        Assert.False(app.Live.IsStale);
        Assert.Equal("Leyendo datos en vivo…", app.Session.Status);
        Assert.Equal([true], app.ScreenRequests);
        app.AssertButtonsUpToDate();
        Assert.False(app.IsEnabled(app.Dtc.ReadCommand));  // el adaptador atiende una cosa a la vez
        Assert.True(app.IsEnabled(app.Live.StopCommand));
        Assert.Equal("88", Row(app, 0x05).Value);
        Assert.Equal("°C", Row(app, 0x05).Unit);
        Assert.Equal("7E8", Row(app, 0x05).Ecu);
        Assert.Matches(@"^\d\d:\d\d:\d\d$", Row(app, 0x05).Updated);
        Assert.Empty(Row(app, 0x2F).Value);  // no está marcado

        await StopAsync(app, reading);
        Assert.False(app.Session.IsLiveRunning);
        Assert.True(app.Live.IsStale);
        Assert.Equal("Lectura en vivo detenida.", app.Session.Status);
        Assert.Equal([true, false], app.ScreenRequests);
        Assert.True(app.IsEnabled(app.Dtc.ReadCommand));
    });

    [Fact]
    public Task The_list_needs_at_least_one_selected_parameter() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui);
        Assert.True(app.IsEnabled(app.Live.StartCommand));
        app.Live.SelectNoneCommand.Execute(null);
        Assert.False(app.IsEnabled(app.Live.StartCommand));
        app.Show("Manejo");
        Assert.True(app.IsEnabled(app.Live.StartCommand));  // los relojes no dependen de lo marcado
        app.Show(List);
        Assert.False(app.IsEnabled(app.Live.StartCommand));
        app.Live.SelectAllCommand.Execute(null);
        Assert.All(app.Live.Pids, p => Assert.True(p.Selected));
        Assert.True(app.IsEnabled(app.Live.StartCommand));

        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Row(app, 0x5C).Value.Length > 0, "la primera vuelta");
        app.Live.SelectNoneCommand.Execute(null);
        Assert.Empty(Row(app, 0x5C).Value);  // un número que ya no se lee no se queda en pantalla
        await Task.Delay(300);
        Assert.True(app.Session.IsLiveRunning);  // se espera a que marque otro
        Assert.All(app.Live.Pids, p => Assert.Empty(p.Value));
        Row(app, 0x05).Selected = true;
        await TestApp.WaitUntilAsync(() => Row(app, 0x05).Value == "88", "el que se volvió a marcar");
        await StopAsync(app, reading);
    });

    [Fact]
    public Task Marking_before_there_is_a_list_changes_nothing() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        app.Show(List);
        await app.ConnectAsync();
        app.Live.ToggleChoosingCommand.Execute(null);
        app.Live.SelectNoneCommand.Execute(null);
        app.Live.SelectAllCommand.Execute(null);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        Assert.Equal(Useful, app.Live.Pids.Where(p => p.Selected).Select(p => p.Pid));
    });

    [Fact]
    public Task A_vehicle_that_gives_nothing_is_a_problem_and_not_an_empty_list() => UiThread.RunAsync(async ui =>
    {
        var answers = new Dictionary<string, string>();
        var app = new TestApp(ui) { WrapTransport = t => new BreakableTransport(t) { Answers = answers } };
        await app.ConnectAsync();
        answers["0100"] = "NO DATA";  // se apagó la llave después de conectar
        await app.Live.StartCommand.ExecuteAsync(null);
        Assert.Equal((StatusKind.Problem, "Error: El vehículo no contestó qué datos da. Revisa que la llave esté en ON."), (app.Session.StatusKind, app.Session.Status));
        Assert.DoesNotContain("Leyendo datos en vivo…", app.Statuses);
    });

    [Theory]
    [InlineData(List)]
    [InlineData("Manejo")]
    public Task Start_loads_the_list_by_itself(string view) => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui);
        app.Show(view);
        Assert.False(app.IsEnabled(app.Live.StartCommand));
        await app.ConnectAsync();
        Assert.Empty(app.Live.Pids);
        Assert.True(app.IsEnabled(app.Live.StartCommand));
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => app.Live.Pids.Any(p => p.Value.Length > 0), "el primer valor");
        await StopAsync(app, reading);
        Assert.Equal(24, app.Live.Pids.Count);
    });

    [Fact]
    public Task Start_says_what_is_missing_when_nothing_is_selected() => UiThread.RunAsync(async ui =>
    {
        var first = await ConnectAndLoadAsync(ui);
        first.Live.SelectNoneCommand.Execute(null);

        var app = new TestApp(ui, saved: first.Saved);
        string hint = app.Live.EmptyListHint;
        app.Live.PropertyChanged += (_, e) => hint = e.PropertyName == nameof(LiveDataViewModel.EmptyListHint) ? app.Live.EmptyListHint : hint;
        Assert.Equal("Toca Iniciar para ver lo que da el vehículo.", hint);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Live.StartCommand.ExecuteAsync(null);
        Assert.False(app.Session.IsLiveRunning);
        Assert.Empty(app.Live.VisiblePids);
        Assert.Equal("No hay nada marcado. Toca Elegir qué ver y marca al menos uno.", hint);
    });

    [Fact]
    public Task If_the_list_cannot_be_loaded_nothing_starts() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = new TestApp(ui) { WrapTransport = t => transport = new BreakableTransport(t) };
        await app.ConnectAsync();
        transport!.Broken = true;
        await app.Live.StartCommand.ExecuteAsync(null);
        Assert.Equal("Error: Adaptador desconectado", app.Session.Status);
        Assert.DoesNotContain("Leyendo datos en vivo…", app.Statuses);
        Assert.False(app.Session.IsLiveRunning);
    });

    [Fact]
    public Task The_choice_is_remembered_even_for_what_this_vehicle_does_not_have() => UiThread.RunAsync(async ui =>
    {
        var first = await ConnectAndLoadAsync(ui, saved: new() { ["live.choices"] = "05-,23-" });  // 23 = riel de combustible: el simulador no lo tiene
        Assert.Equal(Useful.Except([0x05]), first.Live.Pids.Where(p => p.Selected).Select(p => p.Pid));
        Row(first, 0x01).Selected = true;
        Row(first, 0x0C).Selected = false;
        Assert.Equal("01+,05-,0C-,23-", first.Saved["live.choices"]);

        // Otro vehículo: se respeta lo decidido, y lo demás es lo propio de ese vehículo.
        var app = await ConnectAndLoadAsync(ui, t => new BreakableTransport(t) { Answers = DMaxAnswers() }, saved: first.Saved);
        Assert.Equal([0x01, 0x04, 0x0D, 0x0E, 0x0F, 0x10, 0x1F, 0x33, 0x42, 0x49], app.Live.VisiblePids.Select(p => p.Pid));
        app.Live.SelectNoneCommand.Execute(null);
        app = await ConnectAndLoadAsync(ui, saved: app.Saved);
        Assert.Equal([0x06, 0x07, 0x2F, 0x46, 0x5C], app.Live.VisiblePids.Select(p => p.Pid));  // los que la D-Max no tiene
        app.Live.SelectAllCommand.Execute(null);
        Assert.All(app.Live.Pids, p => Assert.True(new AppSettings(app).LiveMarks[p.Pid]));
    });

    [Fact]
    public Task What_is_marked_with_the_simulator_is_not_kept() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui, saved: new() { ["live.choices"] = "05-" }, kind: ConnectionKind.Simulator);
        Assert.Equal(Useful, app.Live.VisiblePids.Select(p => p.Pid));  // ni al revés: empieza con lo de siempre
        app.Live.SelectAllCommand.Execute(null);
        Assert.Equal("05-", app.Saved["live.choices"]);
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        Assert.Equal(Useful.Except([0x05]), app.Live.VisiblePids.Select(p => p.Pid));

        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        Row(app, 0x04).Selected = false;  // la lista sigue en pantalla, y es la del auto
        Assert.Equal("04-,05-", app.Saved["live.choices"]);
    });

    [Fact]
    public Task Opening_an_empty_list_does_not_end_the_reading() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui, view: "Manejo");
        app.Live.SelectNoneCommand.Execute(null);
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Card(app, 0x05).Shown != "—", "Manejo");
        app.Show(List);
        await Task.Delay(300);
        Assert.True(app.Session.IsLiveRunning);
        app.Show("Motor");
        await TestApp.WaitUntilAsync(() => Card(app, 0x42).Shown != "—", "Motor");
        await StopAsync(app, reading);
    });

    [Fact]
    public Task Only_the_selected_ones_are_shown_except_while_choosing() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui, saved: new() { ["live.choices"] = string.Join(',', Useful.Except([0x04, 0x05, 0x0C]).Select(p => $"{p:X2}-")) });
        Assert.False(app.Live.IsChoosing);
        Assert.Equal([0x04, 0x05, 0x0C], app.Live.VisiblePids.Select(p => p.Pid));

        app.Live.ToggleChoosingCommand.Execute(null);
        Assert.True(app.Live.IsChoosing);
        Assert.Equal(app.Live.Pids, app.Live.VisiblePids);
        Row(app, 0x05).Selected = false;
        Row(app, 0x0D).Selected = true;
        Assert.Equal(app.Live.Pids, app.Live.VisiblePids);  // al desmarcar no desaparece: se puede volver a marcar

        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Row(app, 0x0D).Value.Length > 0, "el valor recién marcado");
        app.Live.ToggleChoosingCommand.Execute(null);
        Assert.Equal([0x04, 0x0C, 0x0D], app.Live.VisiblePids.Select(p => p.Pid));
        await StopAsync(app, reading);
        Assert.Equal([0x04, 0x0C, 0x0D], app.Live.VisiblePids.Select(p => p.Pid));
        Assert.Empty(Row(app, 0x05).Value);
    });

    // ------------------------------------------------------------------ relojes y tarjetas

    [Fact]
    public Task The_dashboard_reads_only_what_it_shows_and_the_gauges_in_every_turn() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui, view: "Manejo");
        Assert.True(app.Live.IsDashboard);
        Assert.False(app.Live.IsList);
        Assert.All(app.Live.SelectedView.Gauges, g => Assert.Equal((0, "—"), (g.Value, g.Shown)));
        long before = Now(app);
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Asked(app, before).Count >= 24, "ocho vueltas");
        await StopAsync(app, reading);

        // RPM, velocidad y carga siempre: son los relojes, el consumo y la marcha. De lo demás, uno por vuelta y en orden.
        Assert.Equal(["010C", "010D", "0104", "0105", "010C", "010D", "0104", "0105"], Asked(app, before).Take(8));
        app.Show("Motor");
        before = Now(app);
        reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Asked(app, before).Count >= 20, "varias vueltas de Motor");
        await StopAsync(app, reading);
        Assert.Equal(
            ["010C", "0104", "010D", "0110", "010C", "0104", "010D", "010F", "010C", "0104", "010D", "0142", "010C", "0104", "010D", "0105"],
            Asked(app, before).Take(16));  // el refrigerante también: su máximo es del viaje completo
        app.Show("Manejo");
        var rpm = app.Live.SelectedView.First!;
        Assert.InRange(rpm.Value, 500, 5000);
        Assert.InRange(int.Parse(rpm.Shown.Replace("\u202F", "")), rpm.Value - 0.5, rpm.Value + 0.5);
        Assert.Equal(("88", "°C"), (Card(app, 0x05).Shown, Card(app, 0x05).Unit));
        Assert.Equal((1, 0), (Card(app, 0x05).Row, Card(app, 0x05).Column));
        Assert.Equal((1, 1), (Card(app, 0x04).Row, Card(app, 0x04).Column));
    });

    [Fact]
    public Task Changing_the_view_while_reading_changes_what_is_read() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui, view: "Manejo");
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Card(app, 0x05).Shown != "—", "la primera vuelta de Manejo");
        app.Show("Motor");
        Assert.NotEqual("—", app.Live.SelectedView.First!.Shown);  // lo que comparten las vistas ya está leído
        Assert.Equal("—", Card(app, 0x42).Shown);
        await TestApp.WaitUntilAsync(() => Card(app, 0x42).Shown != "—", "el voltaje en Motor");
        long before = Now(app);
        await TestApp.WaitUntilAsync(() => Asked(app, before).Count >= 20, "varias vueltas de Motor");
        await StopAsync(app, reading);
        Assert.DoesNotContain("010B", Asked(app, before));      // el turbo espera a que se confirme su escala
        Assert.Equal("—", Card(app, 0x0B).Shown);
        Assert.True(Card(app, 0x0B).HasNote);
        Assert.Equal("—", Card(app, 0x23).Shown);               // el simulador no lo tiene: no se pregunta
        Assert.DoesNotContain("0123", Asked(app, 0));
    });

    [Fact]
    public Task Coming_back_to_a_view_does_not_show_its_old_numbers_as_new() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui, view: "Motor");
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        var volts = Card(app, 0x42);
        await TestApp.WaitUntilAsync(() => volts.Shown == "14.1", "el voltaje");
        long before = Now(app);
        app.Show("Manejo");  // no lo consulta
        await TestApp.WaitUntilAsync(() => Asked(app, before).Count >= 10, "unas vueltas de Manejo");
        var rpm = app.Live.SelectedView.First!;
        var shown = new List<string>();
        volts.PropertyChanged += (_, e) => shown.Add(volts.Shown);
        rpm.PropertyChanged += (_, e) => shown.Add(rpm.Shown == "—" ? "RPM en blanco" : "RPM");
        app.Show("Motor");
        await TestApp.WaitUntilAsync(() => shown.Contains("14.1"), "el voltaje otra vez");
        Assert.Contains("—", shown.TakeWhile(s => s != "14.1"));
        Assert.DoesNotContain("RPM en blanco", shown);  // está en las dos vistas: se siguió leyendo
        await StopAsync(app, reading);
    });

    [Fact]
    public Task Losing_the_adapter_with_nothing_to_read_is_noticed_too() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = await ConnectAndLoadAsync(ui, t => transport = new BreakableTransport(t));
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Row(app, 0x04).Value.Length > 0, "el primer valor");
        app.Live.SelectNoneCommand.Execute(null);
        await Task.Delay(300);
        transport!.LinkLost = true;
        await reading;
        Assert.Equal(LinkState.Lost, app.Session.Link);
        Assert.False(app.Session.IsLiveRunning);
    });

    [Fact]
    public Task The_view_is_remembered() => UiThread.RunAsync(ui =>
    {
        var app = new TestApp(ui);
        Assert.Equal(["Manejo", "Motor", "Viaje", List], app.Live.Views.Select(v => v.Name));
        Assert.Equal("Manejo", app.Live.SelectedView.Name);
        app.Show("Motor");
        Assert.Equal(["Motor"], app.Live.Views.Where(v => v.IsSelected).Select(v => v.Name));
        var again = new TestApp(ui, saved: app.Saved);
        Assert.Equal("Motor", again.Live.SelectedView.Name);
        Assert.Equal("Manejo", new TestApp(ui, saved: new() { ["live.view"] = "Una que ya no existe" }).Live.SelectedView.Name);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Another_connection_clears_the_dashboard() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui, view: "Manejo");
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Card(app, 0x05).Shown != "—", "una vuelta completa");
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await reading;
        Assert.NotEqual("—", Card(app, 0x05).Shown);  // lo último leído se queda, en gris
        Assert.True(app.Live.IsStale);
        await app.ConnectAsync();
        Assert.All(app.Live.SelectedView.Cards.Where(c => c.Computed is null), c => Assert.Equal(("—", ""), (c.Shown, c.Unit)));
        Assert.All(app.Live.SelectedView.Gauges, g => Assert.Equal((0, "—"), (g.Value, g.Shown)));
    });

    [Fact]
    public Task A_gauge_without_answer_shows_a_dash_and_not_the_last_number() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = await ConnectAndLoadAsync(ui, t => transport = new BreakableTransport(t), view: "Manejo");
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        var rpm = app.Live.SelectedView.First!;
        await TestApp.WaitUntilAsync(() => rpm.Shown != "—" && Card(app, 0x05).Shown != "—", "la primera vuelta");
        transport!.Answers["010C"] = transport.Answers["0105"] = "NO DATA";
        await TestApp.WaitUntilAsync(() => rpm.Shown == "—" && Card(app, 0x05).Shown == "—", "la raya");
        Assert.Equal(0, rpm.Value);
        Assert.Equal("sin respuesta", Row(app, 0x0C).Value);
        transport.Answers["0105"] = "7E8 03 41 05 80";
        transport.Answers["010C"] = "7E8 04 41 0C 1A";  // le falta un byte
        await TestApp.WaitUntilAsync(() => Row(app, 0x0C).Value.StartsWith("(respuesta incompleta") && Card(app, 0x05).Shown == "88", "la respuesta cortada");
        Assert.Equal((0, "—"), (rpm.Value, rpm.Shown));
        await StopAsync(app, reading);
    });

    // ------------------------------------------------------------------ D-Max

    [Fact]
    public Task The_D_Max_is_recognized_by_what_it_supports() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui, t => new BreakableTransport(t) { Answers = DMaxAnswers() });
        Assert.Equal(28, app.Live.Pids.Count);
        Assert.Equal([0x04, 0x05, 0x0C, 0x0D, 0x0E, 0x0F, 0x10, 0x1F, 0x23, 0x33, 0x42, 0x49], app.Live.VisiblePids.Select(p => p.Pid));
        Assert.True(app.Live.HasConstantPids);
        Assert.Equal([0x11, 0x1E, 0x21, 0x2C, 0x2D, 0x30, 0x31, 0x3C, 0x3E, 0x4C, 0x4D], app.Live.ConstantPids.Select(p => p.Pid));
        Assert.False(app.Live.ShowsConstantPids);

        // Los constantes se leen solo si se abren.
        app.Live.SelectNoneCommand.Execute(null);
        Row(app, 0x23).Selected = true;
        long before = Now(app);
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Row(app, 0x23).Value.Length > 0 && Asked(app, before).Count >= 8, "dos vueltas");
        Assert.Equal(["0104", "0105", "010C", "010D", "0123"], Asked(app, before).Distinct().Order());  // y lo que necesita el viaje
        Assert.Empty(Row(app, 0x05).Value);  // pero no se muestra lo que no está marcado
        Assert.Equal(("68.0", "MPa"), (Row(app, 0x23).Value, Row(app, 0x23).Unit));  // 1A90 = 6800 × 10 kPa
        app.Live.ToggleConstantPidsCommand.Execute(null);
        await TestApp.WaitUntilAsync(() => Asked(app, before).Contains("0111"), "un parámetro constante");
        await StopAsync(app, reading);
    });

    [Fact]
    public void The_vehicle_data_is_consistent()
    {
        foreach (var view in DMax2015.Views)
        {
            Assert.Equal(view.IsTrip ? 0 : 2, view.Gauges.Count);
            foreach (int pid in view.Gauges.Select(g => g.Pid).Concat(view.Cards.Where(c => c.Computed is null).Select(c => c.Pid)))
            {
                Assert.True(DMax2015.Labels.ContainsKey(pid), $"Falta el nombre corto de {pid:X2}");
                Assert.False(DMax2015.IsConstant(pid), $"{pid:X2} siempre da lo mismo: no va en {view.Name}");
            }
            Assert.All(view.Gauges, g => Assert.Equal(0, g.Max % g.LabelEvery));
        }
        Assert.All(DMax2015.Labels.Keys.Where(pid => pid != 0x0B), pid => Assert.True(DMax2015.IsUseful(pid)));
        Assert.False(DMax2015.Matches(new HashSet<int> { 0x04, 0x05, 0x0C }));
    }

    // ------------------------------------------------------------------ fallas

    [Fact]
    public Task Disconnecting_while_reading_stops_the_loop_first() => UiThread.RunAsync(async ui =>
    {
        var app = await ConnectAndLoadAsync(ui);
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Row(app, 0x0C).Value.Length > 0, "el primer valor");
        await app.Connection.DisconnectCommand.ExecuteAsync(null);
        await reading;

        Assert.False(app.Session.IsLiveRunning);
        Assert.False(app.Session.IsConnected);
        Assert.Equal("Desconectado.", app.Session.Status);
        Assert.DoesNotContain(app.Statuses, s => s.StartsWith("Error"));
        Assert.Equal([true, false], app.ScreenRequests);
    });

    [Fact]
    public Task Losing_the_adapter_ends_the_reading_with_an_error() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = await ConnectAndLoadAsync(ui, t => transport = new BreakableTransport(t));
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Row(app, 0x0C).Value.Length > 0, "el primer valor");
        transport!.Broken = true;
        await reading;
        Assert.Equal("Error en la lectura en vivo: Adaptador desconectado", app.Session.Status);
        Assert.Equal(StatusKind.Problem, app.Session.StatusKind);
        Assert.False(app.Session.IsLiveRunning);
        Assert.True(app.Live.IsStale);
        Assert.Equal([true, false], app.ScreenRequests);
    });

    [Fact]
    public Task A_silent_adapter_shows_timeout_and_can_still_be_stopped() => UiThread.RunAsync(async ui =>
    {
        BreakableTransport? transport = null;
        var app = await ConnectAndLoadAsync(ui, t => transport = new BreakableTransport(t));
        transport!.Silent = true;
        var reading = app.Live.StartCommand.ExecuteAsync(null);
        await TestApp.WaitUntilAsync(() => Row(app, 0x04).Value == "timeout", "el timeout");
        await StopAsync(app, reading);
        Assert.Equal("Lectura en vivo detenida.", app.Session.Status);
    });
}
