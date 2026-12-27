using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Upkeep;
using ObdReader.Mobile.Presentation.Vehicles;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>El mantenimiento: qué toca, cuándo se avisa y cómo se anota. El reloj empieza el 25 de diciembre de 2026.</summary>
public class UpkeepTests
{
    private static readonly DateOnly Today = new(2026, 12, 25);

    private static ServiceRecord Did(string key, int monthsAgo, double? odometer) => new(key, Today.AddMonths(-monthsAgo), odometer);

    private static UpkeepRow Row(TestApp app, string name) => app.Services.Groups.SelectMany(g => g).Single(r => r.Name == name);

    private static string TitleOf(TestApp app, string name) => app.Services.Groups.Single(g => g.Any(r => r.Name == name)).Title;

    private static TestApp Open(UiThread ui, FakeClock clock, double? odometer = 64_820, params ServiceRecord[] done)
    {
        var app = new TestApp(ui, clock: clock);
        if (odometer is { } km)
        {
            app.Driving.TruckFills.Check(km);
        }
        app.Upkeep.Add(done);
        app.Services.OnPageShown();
        return app;
    }

    // ------------------------------------------------------------------ el plan

    [Fact]
    public void Every_item_of_the_plan_is_complete()
    {
        Assert.Equal(DMaxUpkeep.Items.Count, DMaxUpkeep.Items.Select(i => i.Key).Distinct().Count());
        Assert.All(DMaxUpkeep.Items, item =>
        {
            Assert.NotEmpty(item.Tasks);
            Assert.EndsWith(".", item.About);
            Assert.DoesNotContain(item.Key, c => c is ';' or '|' or '.');  // separan lo guardado
            Assert.Equal(item.Tasks.Length, item.Tasks.Select(item.KeyOf).Distinct().Count());
            Assert.All(item.Tasks, t => Assert.True(t.Cue.Length > 0 || t.Kilometers is not null || t.Months is not null || t.Severe is not null, item.Key));
            // En el manual van juntos: 5,000 km con 6 meses, 10,000 con 12… Solo se apartan dos: el filtro de la cabina y lo que va por tiempo.
            Assert.All(item.Tasks.Where(t => t is { Kilometers: not null } && item.Key != "filtro-cabina"), t => Assert.Equal((int)(t.Kilometers!.Value * 12 / 10_000), t.Months));
        });
    }

    [Theory]
    // Contra las páginas 6-123 a 6-127 del manual.
    [InlineData("aceite.Replace", Roads.None, 20_000, 24)]
    [InlineData("aceite.Replace", Roads.Dust, 5_000, 24)]
    [InlineData("aceite.Replace", Roads.ShortTrips, 20_000, 24)]
    [InlineData("aceite.Replace", Roads.Cold, 20_000, 24)]
    [InlineData("aceite.Replace", Roads.ShortTrips | Roads.Cold, 5_000, 24)]
    [InlineData("filtro-aire.Inspect", Roads.None, 5_000, 6)]
    [InlineData("filtro-aire.Inspect", Roads.Dust, 2_500, 6)]
    [InlineData("filtro-aire.Replace", Roads.Dust, 20_000, 48)]
    [InlineData("escape.Inspect", Roads.Dust, 10_000, 12)]
    [InlineData("escape.Inspect", Roads.Rough, 5_000, 12)]
    [InlineData("aceite-caja.Replace", Roads.Rough, 20_000, 48)]
    [InlineData("aceite-transferencia.Replace", Roads.Rough, 20_000, null)]
    [InlineData("crucetas.Lubricate", Roads.Dust, 5_000, 12)]
    [InlineData("pastillas.Inspect", Roads.ShortTrips, 5_000, 12)]
    [InlineData("refrigerante.Replace", Roads.Dust, null, 24)]
    [InlineData("grasa-baleros.Replace", Roads.None, 30_000, 36)]
    [InlineData("filtro-cabina.Replace", Roads.None, 15_000, 12)]
    [InlineData("mangueras-direccion.Replace", Roads.None, 80_000, 96)]
    public void The_intervals_are_the_ones_in_the_manual(string key, Roads roads, int? kilometers, int? months)
    {
        var (_, task) = DMaxUpkeep.Find(key)!.Value;
        Assert.Equal((kilometers, months), ((int?)task.KilometersOn(roads), task.Months));
    }

    [Fact]
    public Task What_only_the_4x4_has_is_hidden_and_what_rough_roads_need_appears() => UiThread.RunAsync(ui =>
    {
        var app = Open(ui, new FakeClock());
        Assert.True(app.Services.Is4x4);  // mientras no se diga, es mejor ver de más
        Assert.Contains(app.Upkeep.Read(), s => s.Key == "aceite-transferencia.Inspect");
        Assert.DoesNotContain(app.Upkeep.Read(), s => s.Key == "aceite-transferencia.Replace");

        app.Services.Roads.Single(r => r.Name == "Caminos malos o de piedra").IsOn = true;
        Assert.Contains(app.Upkeep.Read(), s => s.Key == "aceite-transferencia.Replace");
        Assert.Equal("4x4 · Caminos malos o de piedra", app.Services.TruckNote);
        app.Services.Is4x4 = false;
        Assert.DoesNotContain(app.Upkeep.Read(), s => s.Key.StartsWith("aceite-transferencia") || s.Key == "crucetas.Lubricate" || s.Item.Key == "hules-semiejes");
        Assert.Contains(app.Upkeep.Read(), s => s.Key == "crucetas.Inspect");

        var again = new TestApp(ui, saved: app.Saved);
        Assert.Equal((false, Roads.Rough), (again.Services.Is4x4, again.Upkeep.Roads));
        return Task.CompletedTask;
    });

    // ------------------------------------------------------------------ qué toca

    [Fact]
    public Task Without_records_nothing_is_overdue() => UiThread.RunAsync(ui =>
    {
        var app = Open(ui, new FakeClock());
        Assert.Equal(("Sin registro todavía", false), (app.Services.Summary, app.Services.HasDue));
        Assert.Equal(["Motor", "Combustible", "Enfriamiento", "Embrague y caja", "Cardán y ejes", "Dirección", "Frenos", "Suspensión", "Ruedas", "Cabina y chasis"], app.Services.Groups.Select(g => g.Title));
        Assert.Equal(DMaxUpkeep.Items.Count, app.Services.Groups.Sum(g => g.Count));
        Assert.Equal(("Sin registro · cada 20,000 km o 24 meses", 0.0), (Row(app, "Aceite del motor").Left, Row(app, "Aceite del motor").Progress));
        Assert.Equal(("Cuando se encienda su luz en el tablero", false), (Row(app, "Filtro de combustible").Left, Row(app, "Filtro de combustible").HasBar));
        Assert.Empty(app.Notices);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Each_one_says_what_is_left_or_by_how_much_it_is_overdue() => UiThread.RunAsync(ui =>
    {
        var app = Open(ui, new FakeClock(), 64_820,
            Did("aceite.Replace", 4, 60_020),        // faltan 15,200 km o 20 meses
            Did("fugas-frenos.Inspect", 5, 59_020),  // pasada por 800 km
            Did("juego-volante.Inspect", 8, 63_000), // pasada por 2 meses
            Did("fugas-ejes.Inspect", 7, 55_000),    // las dos cosas
            Did("pedal-freno.Inspect", 1, 60_520),   // faltan 700 km: pronto
            Did("refrigerante.Replace", 24, null),   // justo hoy
            Did("freno-mano.Inspect", 2, null));     // no se saben los km
        Assert.Equal("Faltan 15,200 km o 20 meses", Row(app, "Aceite del motor").Left);
        Assert.Equal(("Pasada por 800 km", "Vencidas", 1.0), (Row(app, "Fugas de los frenos").Left, TitleOf(app, "Fugas de los frenos"), Row(app, "Fugas de los frenos").Progress));
        Assert.Equal("Pasada por 2 meses", Row(app, "Juego del volante").Left);
        Assert.Equal("Pasada por 4,820 km y 30 días", Row(app, "Fugas en los ejes").Left);
        Assert.Equal(("Faltan 700 km o 5 meses", "Pronto"), (Row(app, "Pedal del freno").Left, TitleOf(app, "Pedal del freno")));
        Assert.Equal("Ya toca", Row(app, "Refrigerante").Left);
        Assert.Equal("Faltan 4 meses", Row(app, "Freno de mano").Left);
        Assert.Equal(("4 vencidas · 1 pronto", true), (app.Services.Summary, app.Services.HasDue));
        Assert.Equal("Fugas en los ejes", app.Services.Groups[0][0].Name);  // la más atrasada primero
        Assert.Equal("La última vez: 25 de agosto, 60,020 km", Row(app, "Aceite del motor").Last);
        Assert.Equal("La última vez: 25 de octubre, sin kilometraje", Row(app, "Freno de mano").Last);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_new_part_also_counts_as_checked() => UiThread.RunAsync(ui =>
    {
        var app = Open(ui, new FakeClock(), 64_820, Did("filtro-aire.Inspect", 12, 50_000), Did("filtro-aire.Replace", 1, 64_000));
        Assert.Equal(("Revisar", "Faltan 4,180 km o 5 meses"), (Row(app, "Filtro de aire").Action, Row(app, "Filtro de aire").Left));
        app.Services.Select(Row(app, "Filtro de aire"));
        Assert.Equal([("Revisar", "Cada 5,000 km o 6 meses"), ("Cambiar", "Cada 40,000 km o 48 meses")], app.Services.Selected!.Tasks.Select(t => (t.Action, t.Every)));
        Assert.Equal(("En tu manual: página 6-43", 5), (app.Services.Selected.Pages, app.Services.Selected.Steps.Count));
        Assert.Equal([("Cambio", "25 de noviembre, 64,000 km"), ("Revisión", "25 de diciembre de 2025, 50,000 km")], app.Services.Selected.History.Select(h => (h.Title, h.Detail)));

        // Borrar el cambio, que estaba mal anotado, vuelve a lo de antes.
        app.Services.DeleteCommand.Execute(app.Services.Selected.History[0]);
        Assert.Equal("Vencidas", TitleOf(app, "Filtro de aire"));
        Assert.Single(app.Services.Selected.History);
        app.ConfirmAnswer = false;
        app.Services.DeleteCommand.Execute(app.Services.Selected.History[0]);
        Assert.Single(app.Services.Selected.History);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_odometer_moves_with_what_is_driven_and_with_each_fill() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = Open(ui, clock, odometer: null, Did("fugas-frenos.Inspect", 1, 64_000));
        Assert.Equal("—", app.Services.Odometer);
        Assert.StartsWith("Escribe lo que marca el tablero", app.Services.OdometerNote);
        Assert.Equal("Faltan 5 meses", Row(app, "Fugas de los frenos").Left);  // sin el tablero, solo el tiempo

        await DrivingTests.FillAsync(app, 64_320, 14.305);
        Assert.Equal(("64,320 km", "Faltan 4,680 km o 5 meses"), (app.Services.Odometer, Row(app, "Fugas de los frenos").Left));
        app.Driving.TruckFills.Add(212.4, 20);  // lo que mide la app al manejar
        app.Services.Refresh();
        Assert.Equal("64,532 km", app.Services.Odometer);

        app.Numbers.Enqueue(64_600);  // 68 km se manejaron sin ella
        await app.Services.CorrectOdometerCommand.ExecuteAsync(null);
        Assert.Contains("La app calcula 64,532 km.", app.Dialogs[^1]);
        Assert.Equal("64,600 km", app.Services.Odometer);
        app.Numbers.Enqueue(64_000);
        await app.Services.CorrectOdometerCommand.ExecuteAsync(null);
        Assert.Equal("No se cambió. En el último llenado el tablero marcaba 64,320 km, y no puede marcar menos.", app.Services.OdometerNote);
        app.Numbers.Enqueue(646_000);  // un cero de más
        app.ConfirmAnswer = false;
        await app.Services.CorrectOdometerCommand.ExecuteAsync(null);
        Assert.Equal(("Son 581,400 km de diferencia con lo que calcula la app, 64,600 km.", 64_600), (app.Dialogs[^1], app.Upkeep.Odometer));
        app.Numbers.Enqueue(null);
        await app.Services.CorrectOdometerCommand.ExecuteAsync(null);
        Assert.Equal(64_600, new TestApp(ui, saved: app.Saved, clock: clock).Upkeep.Odometer);
    });

    [Fact]
    public Task The_simulator_does_not_move_the_odometer_of_the_truck() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = Open(ui, clock, 64_820);
        await app.ConnectAsync(ConnectionKind.SimulatorTruck);
        app.Driving.Fills.Add(300, 30);
        app.Driving.Fills.Check(12);
        app.Services.Refresh();
        Assert.Equal("64,820 km", app.Services.Odometer);
    });

    // ------------------------------------------------------------------ anotar

    [Fact]
    public Task One_thing_is_recorded_with_today_and_the_odometer_already_written() => UiThread.RunAsync(async ui =>
    {
        var app = Open(ui, new FakeClock(), 64_820.4, Did("filtro-aire.Inspect", 12, 50_000));
        app.Services.OpenForm(Row(app, "Filtro de aire"));
        var form = app.Services.Form!;
        Assert.Equal(("Revisión", "Filtro de aire", false, "64820", new DateTime(2026, 12, 25), "Guardar"), (form.Title, form.What, form.IsMany, form.Odometer, form.Day!.Value, form.SaveText));
        await form.SaveCommand.ExecuteAsync(null);
        Assert.True(form.IsDone);
        Assert.Equal(new ServiceRecord("filtro-aire.Inspect", Today, 64_820), app.Upkeep.Records[^1]);
        Assert.Equal("Faltan 5,000 km o 6 meses", Row(app, "Filtro de aire").Left);
        Assert.Equal(64_820.4, app.Upkeep.Odometer);  // lo calculado no es algo que se haya visto en el tablero
        Assert.Equal(app.Upkeep.Records, new TestApp(ui, saved: app.Saved).Upkeep.Records);
    });

    [Fact]
    public Task What_was_seen_in_the_dashboard_today_corrects_the_odometer_too() => UiThread.RunAsync(async ui =>
    {
        var app = Open(ui, new FakeClock());
        app.Services.OpenForm(Row(app, "Aceite del motor"));
        app.Services.Form!.Odometer = "65,100";
        await app.Services.Form.SaveCommand.ExecuteAsync(null);
        Assert.Equal((65_100, 65_100), (app.Upkeep.Records[^1].Odometer, app.Upkeep.Odometer));

        // De otro día no: es lo que marcaba entonces.
        app.Services.OpenForm(Row(app, "Filtro de aceite"));
        app.Services.Form!.Day = new DateTime(2026, 8, 1);
        Assert.Equal("", app.Services.Form.Odometer);  // lo calculado era de hoy
        app.Services.Form.Odometer = "61200";
        await app.Services.Form.SaveCommand.ExecuteAsync(null);
        Assert.Equal((61_200, 65_100), (app.Upkeep.Records.Single(r => r.Task == "filtro-aceite.Replace").Odometer, app.Upkeep.Odometer));

        // Y sin saberlo, solo cuenta el tiempo.
        app.Services.OpenForm(Row(app, "Refrigerante"));
        app.Services.Form!.Day = new DateTime(2026, 6, 25);
        await app.Services.Form.SaveCommand.ExecuteAsync(null);
        Assert.Equal((null, "Faltan 18 meses"), (app.Upkeep.Records.Single(r => r.Task == "refrigerante.Replace").Odometer, Row(app, "Refrigerante").Left));
    });

    [Fact]
    public Task What_does_not_add_up_is_not_saved() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = Open(ui, clock, odometer: null);
        await DrivingTests.FillAsync(app, 64_320, 14.305, when: new DateTime(2026, 12, 10, 9, 0, 0));
        async Task<string> TryAsync(string odometer, DateTime day)
        {
            app.Services.OpenForm(Row(app, "Aceite del motor"));
            (app.Services.Form!.Day, app.Services.Form.Odometer) = (day, odometer);
            await app.Services.Form.SaveCommand.ExecuteAsync(null);
            Assert.Equal(app.Services.Form.IsDone, !app.Services.Form.HasProblem);
            return app.Services.Form.Problem;
        }

        DateTime today = new(2026, 12, 25);
        Assert.Equal("No se entienden los kilómetros. Escribe solo el número, o déjalo vacío si no los sabes.", await TryAsync("sesenta", today));
        Assert.Equal("Esa fecha todavía no llega.", await TryAsync("64320", today.AddDays(1)));
        Assert.Equal("No cuadra: el 10 de diciembre el tablero marcaba 64,320 km.", await TryAsync("6432", today));
        Assert.Equal("No cuadra: el 10 de diciembre el tablero marcaba 64,320 km.", await TryAsync("64500", new DateTime(2026, 12, 1)));
        Assert.Equal("No cuadra: el 10 de diciembre el tablero marcaba 64,320 km.", await TryAsync("64000", new DateTime(2026, 12, 15)));
        Assert.Empty(app.Upkeep.Records);
        app.ConfirmAnswer = false;
        app.Services.OpenForm(Row(app, "Aceite del motor"));
        app.Services.Form!.Odometer = "643200";
        await app.Services.Form.SaveCommand.ExecuteAsync(null);
        Assert.Equal((false, 0), (app.Services.Form.IsDone, app.Upkeep.Records.Count));
        app.Services.OpenForm();
        app.Services.Form!.SelectServiceCommand.Execute("0");
        await app.Services.Form.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Marca al menos una cosa de la lista.", app.Services.Form.Problem);
    });

    [Fact]
    public Task A_whole_service_is_recorded_at_once() => UiThread.RunAsync(async ui =>
    {
        var app = Open(ui, new FakeClock(), 64_820, Did("fugas-frenos.Inspect", 7, 58_000), Did("aceite.Replace", 1, 64_000));
        app.Services.OpenForm();
        var form = app.Services.Form!;
        Assert.Equal(("Registrar un servicio", true, "Guardar 1"), (form.Title, form.IsMany, form.SaveText));
        ServiceChoice[] Marked() => [.. form.Groups.SelectMany(g => g).Where(c => c.IsSelected)];
        Assert.Equal("Fugas de los frenos: revisar", Assert.Single(Marked()).Name);  // lo que ya toca viene marcado

        form.SelectServiceCommand.Execute("10000");
        Assert.All(Marked(), c => Assert.Contains(c.Status.Kilometers, new double?[] { 5_000, 10_000 }));
        Assert.Contains(Marked(), c => c.Status.Key == "filtro-aire.Inspect");
        Assert.DoesNotContain(Marked(), c => c.Status.Key is "aceite.Replace" or "refrigerante.Replace" or "filtro-cabina.Replace");
        form.SelectServiceCommand.Execute("20000");
        Assert.Contains(Marked(), c => c.Status.Key == "refrigerante.Replace");  // 24 meses van con 20,000 km
        int count = Marked().Length;
        Assert.Equal($"Guardar {count}", form.SaveText);
        await form.SaveCommand.ExecuteAsync(null);
        Assert.Equal(count + 2, app.Upkeep.Records.Count);
        Assert.Matches(@"^Nada vencido · \d+ sin registro$", app.Services.Summary);
        app.Upkeep.Add(app.Upkeep.Read().Select(s => new ServiceRecord(s.Key, Today, 64_820)));
        Assert.Equal("Al día", app.Services.Summary);
    });

    [Fact]
    public Task A_service_from_yesterday_can_be_ahead_of_what_the_app_calculates() => UiThread.RunAsync(async ui =>
    {
        // Se manejó sin la app desde el último llenado, y el taller anotó más kilómetros.
        var app = Open(ui, new FakeClock(), odometer: null);
        await DrivingTests.FillAsync(app, 64_320, 14.305, when: new DateTime(2026, 12, 10, 9, 0, 0));
        app.Services.OpenForm(Row(app, "Aceite del motor"));
        (app.Services.Form!.Day, app.Services.Form.Odometer) = (new DateTime(2026, 12, 24), "64900");
        await app.Services.Form.SaveCommand.ExecuteAsync(null);
        Assert.Equal((true, 64_900, "Faltan 20,000 km o 24 meses"), (app.Services.Form.IsDone, app.Upkeep.Odometer, Row(app, "Aceite del motor").Left));
        Assert.Empty(app.Dialogs);
    });

    [Fact]
    public Task What_was_done_this_morning_does_not_turn_the_odometer_back() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = Open(ui, clock, 64_980);
        clock.Advance(TimeSpan.FromHours(6));
        await DrivingTests.FillAsync(app, 64_980, 10);  // un llenado, después del servicio
        app.Services.OpenForm(Row(app, "Aceite del motor"));
        app.Services.Form!.Odometer = "64900";
        await app.Services.Form.SaveCommand.ExecuteAsync(null);
        Assert.Equal((true, 64_980, 64_900), (app.Services.Form.IsDone, app.Upkeep.Odometer, app.Upkeep.Records[^1].Odometer));
    });

    [Fact]
    public Task A_missing_digit_is_asked_about() => UiThread.RunAsync(async ui =>
    {
        var app = Open(ui, new FakeClock());
        app.ConfirmAnswer = false;
        foreach (string typed in new[] { "6120", "61,20" })
        {
            app.Services.OpenForm(Row(app, "Aceite del motor"));
            (app.Services.Form!.Day, app.Services.Form.Odometer) = (new DateTime(2026, 8, 1), typed);
            await app.Services.Form.SaveCommand.ExecuteAsync(null);
            Assert.False(app.Services.Form.IsDone);
        }
        Assert.Contains("Con ese número, desde entonces van 58,700 km. Aceite del motor quedaría como vencida.", app.Dialogs);
        Assert.Empty(app.Upkeep.Records);
        // Puede ser verdad: se anota y sale vencida.
        app.ConfirmAnswer = true;
        await app.Services.Form!.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Vencidas", TitleOf(app, "Aceite del motor"));
    });

    [Fact]
    public Task Recording_what_is_due_does_not_announce_it() => UiThread.RunAsync(async ui =>
    {
        var app = Open(ui, new FakeClock(), 64_820, Did("fugas-frenos.Inspect", 2, 60_000));
        app.Services.OpenForm(Row(app, "Fugas de los frenos"));
        app.Services.Form!.Odometer = "65100";  // con esto ya tocaba
        await app.Services.Form.SaveCommand.ExecuteAsync(null);
        Assert.Equal((65_100, "Faltan 5,000 km o 6 meses"), (app.Upkeep.Odometer, Row(app, "Fugas de los frenos").Left));
        Assert.Empty(app.Notices);
    });

    [Fact]
    public Task Its_own_rounded_number_is_accepted() => UiThread.RunAsync(async ui =>
    {
        var app = Open(ui, new FakeClock(), odometer: null);
        await DrivingTests.FillAsync(app, 64_320.4, 14.305, when: new DateTime(2026, 12, 24, 9, 0, 0));
        app.Services.OpenForm(Row(app, "Aceite del motor"));
        await app.Services.Form!.SaveCommand.ExecuteAsync(null);
        Assert.Equal((true, ""), (app.Services.Form.IsDone, app.Services.Form.Problem));
    });

    [Fact]
    public Task A_long_way_without_fills_counts_here_but_does_not_empty_the_tank() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = Open(ui, clock, odometer: null);
        await DrivingTests.FillAsync(app, 60_000, 14.305);
        Assert.True(app.Fuel.HasTank);
        app.Numbers.Enqueue(64_000);
        await app.Services.CorrectOdometerCommand.ExecuteAsync(null);
        app.Fuel.Refresh();
        Assert.Equal(("64,000 km", false, (TankGauge?)null), (app.Services.Odometer, app.Fuel.HasTank, app.Fuel.Gauge));  // ni lleno ni vacío: no se sabe
        Assert.StartsWith("Van demasiados kilómetros desde el último llenado: falta anotar alguno.", app.Fuel.TankNote);

        // Y si aquello estaba mal escrito, el llenado siguiente lo corrige.
        clock.Advance(TimeSpan.FromHours(3));
        await DrivingTests.FillAsync(app, 60_400, 10);
        Assert.Equal((60_400, true), (app.Upkeep.Odometer, app.Fuel.HasTank));
    });

    [Fact]
    public Task What_was_seen_in_the_dashboard_another_day_also_counts() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = Open(ui, clock, odometer: null);
        app.Numbers.Enqueue(64_820);
        await app.Services.CorrectOdometerCommand.ExecuteAsync(null);
        clock.Advance(TimeSpan.FromDays(5));
        async Task<string> TryAsync(DateTime day, string odometer)
        {
            app.Services.OpenForm(Row(app, "Aceite del motor"));
            (app.Services.Form!.Day, app.Services.Form.Odometer) = (day, odometer);
            await app.Services.Form.SaveCommand.ExecuteAsync(null);
            return app.Services.Form.Problem;
        }

        Assert.Equal("No cuadra: el 25 de diciembre el tablero marcaba 64,820 km.", await TryAsync(new DateTime(2026, 12, 1), "66000"));
        Assert.Equal("No cuadra: el 25 de diciembre el tablero marcaba 64,820 km.", await TryAsync(new DateTime(2026, 12, 28), "64000"));
        Assert.Equal("", await TryAsync(new DateTime(2026, 12, 1), "64100"));
        Assert.Equal(64_820, app.Upkeep.Odometer);  // es de antes: no cambia lo de ahora
    });

    [Fact]
    public Task What_was_driven_after_the_service_is_added_to_what_the_shop_wrote() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = Open(ui, clock, odometer: null);
        await DrivingTests.FillAsync(app, 64_320, 14.305, when: new DateTime(2026, 12, 10, 9, 0, 0));
        // Hoy se manejaron 150 km con la app.
        app.Trips.Save(new(0, clock.GetUtcNow(), clock.GetUtcNow().AddHours(2), new TripTotals(150, 15, 7200, 0, 90, 2500), 85, 33), []);
        app.Driving.TruckFills.Add(150, 15);
        clock.Advance(TimeSpan.FromHours(3));
        Assert.Equal(64_470, app.Upkeep.Odometer);
        app.Services.OpenForm(Row(app, "Aceite del motor"));
        (app.Services.Form!.Day, app.Services.Form.Odometer) = (new DateTime(2026, 12, 24), "64900");
        await app.Services.Form.SaveCommand.ExecuteAsync(null);
        Assert.Equal((65_050, "Faltan 19,850 km o 24 meses"), (app.Upkeep.Odometer, Row(app, "Aceite del motor").Left));
    });

    [Fact]
    public Task The_list_and_the_notice_say_the_same() => UiThread.RunAsync(ui =>
    {
        // La revisión va más atrasada que el cambio, pero lo que toca es cambiarlo.
        var app = Open(ui, new FakeClock(), 64_820, Did("filtro-aire.Replace", 40, 24_000), Did("filtro-aire.Inspect", 5, 57_000), Did("crucetas.Inspect", 5, 50_000), Did("crucetas.Lubricate", 5, 50_000));
        Assert.Equal("Tocan 2 mantenimientos: Crucetas y manguito del cardán: revisar y engrasar · Filtro de aire: cambiar", app.Notices[^1]);
        Assert.Equal(("2 vencidas", "Cambiar"), (app.Services.Summary, Row(app, "Filtro de aire").Action));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_record_without_kilometers_says_so_if_only_they_count() => UiThread.RunAsync(ui =>
    {
        var app = Open(ui, new FakeClock(), 64_820, Did("aceite-transferencia.Replace", 5, null));
        app.Upkeep.Roads = Roads.Rough;
        app.Services.Select(Row(app, "Aceite de la transferencia"));
        Assert.Equal("Esto va solo por kilómetros, y ese registro no los tiene", app.Services.Selected!.Tasks.Single(t => t.Action == "Cambiar").Left);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_screen_follows_the_drive() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock) { RealVehicleIsTruck = true };
        app.Driving.TruckFills.Check(64_999.2);
        app.Upkeep.Add([Did("fugas-frenos.Inspect", 1, 60_000)]);
        app.Services.OnPageShown();
        Assert.False(app.Services.HasDue);
        var before = app.Services.Groups;
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        for (int i = 0; i < 35; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            app.Driving.Step(2_000, 60, 30, isDMax: true, app.Driving.Seconds);
        }
        Assert.Equal((false, true), (app.Services.HasDue, ReferenceEquals(before, app.Services.Groups)));  // no cambió qué toca: la lista no brinca
        for (int i = 0; i < 60; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            app.Driving.Step(2_000, 60, 30, isDMax: true, app.Driving.Seconds);
        }
        Assert.Equal((true, "Vencidas"), (app.Services.HasDue, TitleOf(app, "Fugas de los frenos")));
    });

    [Fact]
    public Task Coming_back_another_day_shows_what_is_due_now() => UiThread.RunAsync(ui =>
    {
        var clock = new FakeClock();
        var app = Open(ui, clock, null, new ServiceRecord("fugas-frenos.Inspect", new DateOnly(2026, 6, 26), null));
        Assert.False(app.Services.HasDue);
        app.NoticesAllowed = false;
        clock.Advance(TimeSpan.FromDays(1));
        app.Services.OnReturned();
        Assert.Equal((true, "Vencidas", true), (app.Services.HasDue, app.Services.Groups[0].Title, app.Services.IsMuted));
        return Task.CompletedTask;
    });

    // ------------------------------------------------------------------ avisos

    [Fact]
    public Task It_is_announced_once_when_it_is_due_and_goes_away_when_done() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = Open(ui, clock, 64_820, Did("fugas-frenos.Inspect", 2, 60_000), Did("fugas-ejes.Inspect", 2, 60_100), Did("filtro-aire.Replace", 2, 60_000));
        Assert.Empty(app.Notices);

        app.Driving.TruckFills.Add(180, 18);  // 65,000 km
        app.Reminder.Check();
        Assert.Equal(["Tocan 2 mantenimientos: Filtro de aire: revisar · Fugas de los frenos: revisar"], app.Notices);
        app.Reminder.Check();
        Assert.Single(app.Notices);  // ya se dijo
        app.Driving.TruckFills.Add(100, 10);  // 65,100: toca otra
        app.Reminder.Check();
        Assert.Equal("Tocan 3 mantenimientos: Filtro de aire: revisar · Fugas de los frenos: revisar y 1 más", app.Notices[^1]);

        // Al abrirla otra vez no se repite.
        app.Driving.TruckFills.Save();
        var again = new TestApp(ui, saved: app.Saved, clock: clock);
        again.Reminder.Check();
        Assert.StartsWith("~", Assert.Single(again.Notices));

        app.Upkeep.Add([new("filtro-aire.Inspect", Today, 65_100), new("fugas-frenos.Inspect", Today, 65_100)]);
        Assert.Equal("~Toca mantenimiento: Fugas en los ejes: revisar", app.Notices[^1]);
        app.Upkeep.Add([new("fugas-ejes.Inspect", Today, 65_100)]);
        Assert.Equal("x", app.Notices[^1]);
        app.Driving.TruckFills.Add(5_000, 500);
        app.Reminder.Check();
        Assert.StartsWith("Tocan 3 mantenimientos", app.Notices[^1]);  // la vez siguiente se avisa de nuevo
        app.Services.Refresh();
        Assert.Equal(3, app.Services.Groups[0].Count);  // los mismos que dice la lista
        await Task.CompletedTask;
    });

    [Fact]
    public Task In_the_car_it_is_announced_again_once() => UiThread.RunAsync(ui =>
    {
        var app = Open(ui, new FakeClock(), 64_820, Did("fugas-frenos.Inspect", 7, 64_000));
        const string Notice = "Toca mantenimiento: Fugas de los frenos: revisar";
        Assert.Equal([Notice], app.Notices);  // en el teléfono
        app.Reminder.IsInCar = true;
        Assert.Equal([Notice, Notice], app.Notices);
        app.Reminder.IsInCar = false;
        app.Reminder.IsInCar = true;
        app.Reminder.Check();
        Assert.Equal(2, app.Notices.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Without_permission_it_waits_until_it_is_given() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock) { NoticesAllowed = false };
        app.Upkeep.Add([Did("fugas-frenos.Inspect", 7, null)]);
        app.Services.OnPageShown();
        Assert.Equal((0, true), (app.Notices.Count, app.Services.IsMuted));
        await app.Services.AllowNoticesCommand.ExecuteAsync(null);
        Assert.Equal((1, false), (app.Notices.Count, app.Services.IsMuted));
    });

    [Fact]
    public Task With_the_app_closed_it_only_speaks_during_the_day() => UiThread.RunAsync(ui =>
    {
        var clock = new FakeClock();  // 6:00 en Guatemala
        var app = Open(ui, clock, null, Did("fugas-frenos.Inspect", 6, null) with { Date = new DateOnly(2026, 6, 26) });
        Assert.Empty(app.Notices);
        clock.Advance(TimeSpan.FromHours(20));  // 2:00 del día en que toca
        app.Reminder.CheckInBackground();
        Assert.Empty(app.Notices);
        clock.Advance(TimeSpan.FromHours(6));  // 8:00
        app.Reminder.CheckInBackground();
        Assert.Single(app.Notices);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Driving_past_the_limit_announces_it() => UiThread.RunAsync(async ui =>
    {
        var clock = new FakeClock();
        var app = new TestApp(ui, clock: clock) { RealVehicleIsTruck = true };
        app.Driving.TruckFills.Check(64_999.5);
        app.Upkeep.Add([Did("fugas-frenos.Inspect", 1, 60_000)]);
        await app.ConnectAsync(ConnectionKind.BluetoothClassic);
        await app.Live.LoadPidsCommand.ExecuteAsync(null);
        Assert.Empty(app.Notices);
        for (int i = 0; i < 90; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            app.Driving.Step(2_000, 60, 30, isDMax: true, app.Driving.Seconds);
        }
        Assert.Equal(["Toca mantenimiento: Fugas de los frenos: revisar"], app.Notices);
    });

    [Fact]
    public Task What_was_saved_by_another_version_or_is_damaged_is_ignored() => UiThread.RunAsync(ui =>
    {
        var app = new TestApp(ui, saved: new() { ["truck.service-log"] = "aceite.Replace;2026-08-01;61200|basura|;2026-08-01;1|x.y;2026-08-02;-5|aceite.Replace;hoy;3", ["truck.roads"] = "Dust, Rough" });
        Assert.Equal([new ServiceRecord("aceite.Replace", new(2026, 8, 1), 61_200), new ServiceRecord("x.y", new(2026, 8, 2), null)], app.Upkeep.Records);
        Assert.Equal(Roads.Dust | Roads.Rough, app.Upkeep.Roads);
        app.Services.OnPageShown();
        Assert.Equal(MaintenanceState.Fine, app.Upkeep.Read().Single(s => s.Key == "aceite.Replace").Check!.State);
        return Task.CompletedTask;
    });
}
