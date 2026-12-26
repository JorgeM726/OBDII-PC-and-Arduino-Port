using ObdReader.Mobile.Presentation.Receipts;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>Facturas inventadas, con el formato de las gasolineras de Guatemala.</summary>
public class ReceiptTests
{
    private static readonly DateOnly Today = new(2026, 12, 25);

    private static readonly string[] New =
    [
        "DTE  |  FACTURA  |  AAAAAAAA-000000000", "DATOS DEL EMISOR", "NIT 00000-0", "GASOLINERA DE EJEMPLO, SOCIEDAD ANONIMA", "KM. 100.5 CARRETERA DE EJEMPLO", "DATOS DEL COMPRADOR",
        "FECHA DE EMISIÓN 12/11/2026", "DESCRIPCIÓN  VALOR", "Efectivo  Q472.07", "CANT  DESCRIPCIÓN  PRECIO  VALOR", "14.305  S-C ULSD M  33.00  472.07", "TOTAL  Q472.07", "IMPUESTO IDP 18.60",
        "Fecha Tran: 12/11/2026 17:42:10",
    ];

    private static readonly string[] Old =
    [
        "FACTURA ELECTRONICA", "NIT 00000-0", "Fecha de Emision  03/02/2021", "CANT  DESCRIPCION  PRECIO  TOTAL", "9.84 DIESEL A-S  25.41  250.00", "TOTAL  250.00", "IMPUESTO IDP  12.79",
    ];

    private static string[] With(string[] rows, string old, string changed)
    {
        Assert.Contains(old, rows);
        return [.. rows.Select(r => r == old ? changed : r)];
    }

    private const string Item = "14.305  S-C ULSD M  33.00  472.07", Total = "TOTAL  Q472.07", Paid = "Efectivo  Q472.07";

    [Fact]
    public void Reads_both_formats()
    {
        Assert.Equal(new Receipt(14.305, 33, 472.07, new DateOnly(2026, 11, 12), new TimeOnly(17, 42)), Receipt.Read(New, Today));
        Assert.Equal(new Receipt(9.84, 25.41, 250, new DateOnly(2021, 2, 3), null), Receipt.Read(Old, Today));
        Assert.Equal(Receipt.Empty, Receipt.Read([], Today));
    }

    [Fact]
    public void Reads_a_total_over_a_thousand()
    {
        var rows = With(With(With(New, Item, "35.200  S-C ULSD M  35.10  1,235.52"), Total, "TOTAL  Q1,235.52"), Paid, "Efectivo  Q1,235.52");
        Assert.Equal((35.2, 35.1, 1235.52), Numbers(Receipt.Read(rows, Today)));
    }

    /// <summary>Lo que el lector confundió al leer facturas de verdad.</summary>
    [Theory]
    [InlineData("14.305  S-C ULSD M 33.00  472 07")]
    [InlineData("Km  14. 305 S-C ULSD M  33.00  472.07")]
    [InlineData("14,305  S-C UISD M  33,00  472,07")]
    [InlineData("14.3O5  S-C ULSD M  33.0O  472.07")]
    [InlineData("14.305  S-C ULSD M  33.00  9472.07")]
    [InlineData("14.305  S-C ULSD M  33.00")]  // el total está en su propio renglón
    [InlineData("14.305GAL  S-C ULSD M  Q.33.00  Q.472.07")]
    public void Small_misreadings_do_not_matter_if_the_account_adds_up(string item) =>
        Assert.Equal((14.305, 33.0, 472.07), Numbers(Receipt.Read(With(New, Item, item), Today)));

    private static (double?, double?, double?) Numbers(Receipt receipt) => (receipt.Gallons, receipt.Price, receipt.Total);

    [Theory]
    [InlineData("10.305  S-C ULSD M  33.00  472.07")]
    [InlineData("14.305  S-C ULSD M  38.00  472.07")]
    [InlineData("S-C ULSD M  33.00  472.07")]
    public void Without_a_match_only_the_repeated_total_is_trusted(string item) =>
        Assert.Equal((null, null, 472.07), Numbers(Receipt.Read(With(New, Item, item), Today)));

    [Fact]
    public void A_total_seen_once_is_not_enough()
    {
        var rows = With(With(New, Item, "14.305  S-C ULSD M"), Paid, "Efectivo");
        Assert.Equal((null, null, null), Numbers(Receipt.Read(rows, Today)));
    }

    /// <summary>Con dos decimales en los galones, unos centavos de más también cuadran.</summary>
    [Fact]
    public void Between_two_totals_that_fit_the_repeated_one_wins()
    {
        var rows = With(Old, "9.84 DIESEL A-S  25.41  250.00", "9.84 DIESEL A-S  25.41  250.08").Append("Efectivo  Q250.00").ToArray();
        Assert.Equal((9.84, 25.41, 250.0), Numbers(Receipt.Read(rows, Today)));
    }

    [Fact]
    public void Another_purchase_in_the_same_receipt_is_not_fuel()
    {
        string[] rows = ["2.00  CAFE  12.50  25.00", .. With(New, Total, "TOTAL  Q497.07"), "CAFE  25.00"];
        Assert.Equal((14.305, 33.0, 472.07), Numbers(Receipt.Read(rows, Today)));
    }

    /// <summary>Si el renglón del combustible se leyó mal, otro producto que sí cuadra no lo reemplaza. Y el total ya no es solo del combustible.</summary>
    [Fact]
    public void A_misread_fuel_line_is_not_replaced_by_another_product()
    {
        string[] rows = ["2.00  CAFE  12.50  25.00", .. With(With(With(New, Item, "10.305  S-C ULSD M  33.00  472.07"), Total, "TOTAL  Q497.07"), Paid, "Efectivo  Q497.07")];
        Assert.Equal((null, null, null), Numbers(Receipt.Read(rows, Today)));
    }

    [Theory]
    [InlineData("1.00  ADITIVO DIESEL  45.00  45.00")]
    [InlineData("1.00  ACEITE SUPER 15W40  45.00  45.00")]
    public void An_additive_is_not_fuel_even_if_it_says_diesel(string extra) =>
        Assert.Equal((14.305, 33.0, 472.07), Numbers(Receipt.Read([.. With(New, Total, "TOTAL  Q517.07"), extra], Today)));

    [Theory]
    [InlineData("TOTAL RECIBIDO  500.00", "EFECTIVO  500.00", 472.07)]
    [InlineData("TOTAL IMPUESTOS  18.60", "IDP  18.60", 472.07)]
    [InlineData("TOTAL IVA  48.59", "IVA  48.59", 472.07)]
    public void Cash_and_taxes_are_not_the_cost(string first, string second, double expected)
    {
        string[] rows = [.. With(New, Item, "10.305  S-C ULSD M  33.00  472.07"), first, second];
        Assert.Equal((null, null, expected), Numbers(Receipt.Read(rows, Today)));
        Assert.Null(Receipt.Read(["S-C ULSD M  33.00", "TOTAL  472.07", first, second], Today).Total);
    }

    [Fact]
    public void With_a_discount_the_cost_is_what_was_paid()
    {
        string[] rows = [.. With(With(New, Total, "TOTAL  Q457.76"), Paid, "Visa  Q457.76"), "DESCUENTO  14.31"];
        Assert.Equal((14.305, 33.0, 457.76), Numbers(Receipt.Read(rows, Today)));
    }

    /// <summary>12.50 galones a 25.41 y 25.41 galones a 12.50 cuestan lo mismo.</summary>
    [Theory]
    [InlineData("CANT  DESCRIPCION  PRECIO  TOTAL", "12.50 DIESEL A-S  25.41  317.63", null)]
    [InlineData("PRECIO  CANT  TOTAL", "DIESEL  25.41  12.50  317.63", null)]
    [InlineData("DIESEL", "DIESEL  25.41  12.50  317.63", 26.0)]
    [InlineData("DIESEL", "12.50 DIESEL A-S  25.41  317.63", 26.0)]
    [InlineData("DIESEL", "12.50 DIESEL A-S  25.41  317.63", null)]
    public void Gallons_and_price_are_not_swapped(string header, string item, double? usual) =>
        Assert.Equal((12.5, 25.41, 317.63), Numbers(Receipt.Read([header, item, "TOTAL  317.63"], Today, usual)));

    [Theory]
    [InlineData("12/11/2026 05:42:10 PM", "17:42")]
    [InlineData("12/11/2026 05:42PM", "17:42")]
    [InlineData("12/11/2026 01:15 p.m.", "13:15")]
    [InlineData("12/11/2026 12:05 AM", "00:05")]
    [InlineData("12/11/2026 HORA 17:42", "17:42")]
    [InlineData("12/11/202617:42", "17:42")]
    [InlineData("12/11/2026 17:42:10 PM", null)]
    [InlineData("12/11/2026 AUT:515404", null)]
    public void The_hour_can_come_in_many_ways(string sold, string? expected)
    {
        var rows = With(New, "Fecha Tran: 12/11/2026 17:42:10", $"Fecha Tran: {sold}");
        var receipt = Receipt.Read(rows, Today);
        Assert.Equal(new DateOnly(2026, 11, 12), receipt.Date);
        Assert.Equal(expected is null ? null : TimeOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), receipt.Time);
    }

    /// <summary>Un 6 leído como 0, o la fecha de una resolución: ante dos fechas gana la más nueva, y se avisa.</summary>
    [Fact]
    public void Between_two_dates_the_newest_wins_and_it_says_so()
    {
        var misread = Receipt.Read(With(New, "FECHA DE EMISIÓN 12/11/2026", "FECHA DE EMISIÓN 12/11/2020"), Today);
        Assert.Equal((new DateOnly(2026, 11, 12), new TimeOnly(17, 42), true), (misread.Date, misread.Time, misread.HasOtherDates));
        Assert.False(Receipt.Read([.. New, "RESOLUCION SAT 15/01/2026"], Today).HasOtherDates);
    }

    [Theory]
    [InlineData("12/88/2026", "12/11/2026", "2026-11-12")]  // un mes que no existe
    [InlineData("12/11/2076", "12/11/2026", "2026-11-12")]  // todavía no llega
    [InlineData("12/11/2026", "", "2026-11-12")]
    [InlineData("12/88/2026", "", null)]
    [InlineData("26/12/2026", "", null)]
    public void An_impossible_date_is_not_used(string issued, string sold, string? expected)
    {
        var rows = With(With(New, "FECHA DE EMISIÓN 12/11/2026", $"FECHA DE EMISIÓN {issued}"), "Fecha Tran: 12/11/2026 17:42:10", $"Fecha Tran: {sold}");
        Assert.Equal(expected is null ? null : DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Receipt.Read(rows, Today).Date);
    }

    // ------------------------------------------------------------------ de la foto a los renglones

    /// <summary>Los renglones puestos en un papel de 400 × 700, girado dentro de la foto.</summary>
    private static PhotoText Photo(string[] rows, double degrees = 0, double size = 1)
    {
        var (cos, sin) = (Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));
        PhotoPoint At(double x, double y) => new(500 + size * ((x - 200) * cos - (y - 350) * sin), 500 + size * ((x - 200) * sin + (y - 350) * cos));
        var pieces = rows.SelectMany((row, line) =>
        {
            string[] parts = row.Split("  ");
            return parts.Select((text, i) =>
            {
                double left = 400.0 * i / parts.Length, right = left + text.Length * 8, top = line * 40;
                PhotoPoint[] corners = [At(left, top), At(right, top), At(right, top + 20), At(left, top + 20)];
                // El lector siempre empieza por la esquina de arriba a la izquierda de la foto, no del texto.
                int first = Enumerable.Range(0, 4).MinBy(c => corners[c].X + corners[c].Y);
                return new TextPiece(text, [.. Enumerable.Range(first, 4).Select(c => corners[c % 4])]);
            });
        });
        return new PhotoText([.. pieces.Reverse()], 1000, 1000);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-10)]
    [InlineData(20)]
    [InlineData(90)]
    [InlineData(87)]
    [InlineData(180)]
    [InlineData(-90)]
    [InlineData(-97)]
    public async Task The_paper_can_be_tilted_sideways_or_upside_down(double degrees)
    {
        var app = new FakeReader(_ => Photo(New, degrees));
        Assert.Equal(Receipt.Read(New, Today), await ReceiptScanner.ScanAsync(app, "foto", Today, usualPrice: null, CancellationToken.None));
        Assert.Single(app.Areas);
    }

    /// <summary>Con dos decimales en los galones, de cabeza la cuenta también cuadra al revés.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(-90)]
    [InlineData(175)]
    [InlineData(85)]
    public async Task Upside_down_gallons_are_still_gallons(double degrees)
    {
        string[] rows = ["FECHA  03/02/2021", "DIESEL A-S", "12.50  DIESEL A-S  25.41  317.63", "TOTAL  317.63", "IMPUESTO IDP  16.25"];
        var receipt = await ReceiptScanner.ScanAsync(new FakeReader(_ => Photo(rows, degrees)), "foto", Today, usualPrice: null, CancellationToken.None);
        Assert.Equal((12.5, 25.41, 317.63), Numbers(receipt!));
    }

    [Fact]
    public async Task What_was_read_up_close_is_preferred()
    {
        var far = With(With(New, Item, "14.3  S-C ULSO"), "FECHA DE EMISIÓN 12/11/2026", "FECHA DE EMISIÓN 12/11/2020").Where(r => !r.StartsWith("Fecha Tran") && r != Total && r != Paid).ToArray();
        var near = With(New, Item, "10.305  S-C ULSD M  33.00  472.07");
        var receipt = await ReceiptScanner.ScanAsync(new FakeReader(area => area is null ? Photo(far, size: 0.5) : Photo(near)), "foto", Today, usualPrice: null, CancellationToken.None);
        Assert.Equal(new Receipt(null, null, 472.07, new DateOnly(2026, 11, 12), new TimeOnly(17, 42)), receipt);
    }

    [Fact]
    public void Rows_come_back_as_they_were_printed() => Assert.Equal(New, Photo(New, 7).Rows());

    [Fact]
    public async Task A_small_paper_is_read_again_from_up_close()
    {
        var app = new FakeReader(area => area is null ? Photo(With(New, Item, "14.3  S-C ULSO"), size: 0.5) : Photo(With(New, "FECHA DE EMISIÓN 12/11/2026", "FECHA")));
        Assert.Equal((14.305, 33.0, 472.07), Numbers((await ReceiptScanner.ScanAsync(app, "foto", Today, usualPrice: null, CancellationToken.None))!));
        var area = Assert.IsType<PhotoArea>(app.Areas[1]);
        Assert.InRange(area.Left, 0.35, 0.41);
        Assert.InRange(area.Bottom, 0.6, 0.65);
    }

    [Fact]
    public async Task A_photo_without_text_has_no_receipt()
    {
        var app = new FakeReader(_ => new PhotoText([], 1000, 1000));
        Assert.Null(await ReceiptScanner.ScanAsync(app, "foto", Today, usualPrice: null, CancellationToken.None));
    }

    private sealed class FakeReader(Func<PhotoArea?, PhotoText> read) : Services.IReceiptReader
    {
        public List<PhotoArea?> Areas { get; } = [];

        public Task<string?> GetPhotoAsync(bool camera) => throw new NotSupportedException();

        public Task<PhotoText> ReadAsync(string photo, PhotoArea? area, CancellationToken cancel)
        {
            Areas.Add(area);
            return Task.FromResult(read(area));
        }

        public void Discard(string photo) => throw new NotSupportedException();
    }

    // ------------------------------------------------------------------ en el formulario

    private static FillFormViewModel Open(TestApp app)
    {
        app.Fuel.OpenForm();
        return app.Fuel.Form!;
    }

    [Fact]
    public Task The_photo_fills_everything_but_the_kilometers() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock()) { Receipt = _ => Photo(New) };
        var form = Open(app);
        await form.ReadReceiptCommand.ExecuteAsync("camera");
        Assert.Equal(("14.305", "472.07", ""), (form.Gallons, form.Cost, form.Odometer));
        Assert.Equal((new DateTime(2026, 11, 12), new TimeSpan(17, 42, 0)), (form.Day, form.Time));
        Assert.Equal("Leí 14.305 galones a Q33.00, Q472.07 en total. Es del 12/11/2026. Compara con la factura y escribe los kilómetros.", form.ReceiptNote);
        Assert.False(form.IsReadingReceipt);
        Assert.Empty(app.Photos);  // la foto no se queda en el teléfono

        await form.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Escribe los kilómetros que marcaba el tablero.", form.Problem);
        form.Odometer = "120000";
        await form.SaveCommand.ExecuteAsync(null);
        var fill = Assert.Single(app.Driving.Fills.Fills);
        Assert.Equal((14.305, 472.07, new DateTimeOffset(2026, 11, 12, 17, 42, 0, TimeSpan.FromHours(-6))), (fill.Gallons, fill.Cost, fill.Date));
    });

    [Fact]
    public Task What_was_not_read_for_sure_stays_as_it_was() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock()) { Receipt = _ => Photo(With(New, Item, "10.305  S-C ULSD M  33.00  472.07")) };
        var form = Open(app);
        form.Gallons = "14.3";
        await form.ReadReceiptCommand.ExecuteAsync("gallery");
        Assert.Equal(("14.3", "472.07"), (form.Gallons, form.Cost));
        Assert.StartsWith("Leí el costo, Q472.07, pero no los galones con seguridad.", form.ReceiptNote);

        app.Receipt = _ => Photo(["TOTAL", "GRACIAS POR SU COMPRA"]);
        await form.ReadReceiptCommand.ExecuteAsync("gallery");
        Assert.Equal(("14.3", ""), (form.Gallons, form.Cost));
        Assert.StartsWith("No pude leer los galones y el costo con seguridad.", form.ReceiptNote);
        Assert.EndsWith("La fecha no se leyó: revísala.", form.ReceiptNote);
    });

    /// <summary>Se eligió la factura equivocada y luego la buena: de la primera no queda nada.</summary>
    [Fact]
    public Task A_second_photo_replaces_all_of_the_first() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock()) { Receipt = _ => Photo(New) };
        var form = Open(app);
        form.Cost = "100";
        await form.ReadReceiptCommand.ExecuteAsync("gallery");
        Assert.Equal(("14.305", "472.07", new DateTime(2026, 11, 12)), (form.Gallons, form.Cost, form.Day));

        app.Receipt = _ => Photo(["GRACIAS POR SU COMPRA"]);
        await form.ReadReceiptCommand.ExecuteAsync("gallery");
        Assert.Equal(("", "100", new DateTime(2026, 12, 25), new TimeSpan(6, 0, 0)), (form.Gallons, form.Cost, form.Day, form.Time));

        // Lo que se corrige a mano después de leer se respeta.
        app.Receipt = _ => Photo(New);
        await form.ReadReceiptCommand.ExecuteAsync("gallery");
        form.Gallons = "14.5";
        app.Receipt = _ => Photo(["GRACIAS POR SU COMPRA"]);
        await form.ReadReceiptCommand.ExecuteAsync("gallery");
        Assert.Equal("14.5", form.Gallons);
    });

    [Fact]
    public Task An_hour_that_has_not_come_is_not_used() => UiThread.RunAsync(async ui =>
    {
        var rows = New.Select(r => r.Replace("12/11/2026", "25/12/2026")).ToArray();  // en la prueba son las 06:00
        var app = new TestApp(ui, clock: new FakeClock()) { Receipt = _ => Photo(rows) };
        var form = Open(app);
        await form.ReadReceiptCommand.ExecuteAsync("camera");
        Assert.Equal((new DateTime(2026, 12, 25), new TimeSpan(6, 0, 0)), (form.Day, form.Time));
        Assert.Equal("Leí 14.305 galones a Q33.00, Q472.07 en total. Compara con la factura y escribe los kilómetros.", form.ReceiptNote);
        form.Odometer = "120000";
        await form.SaveCommand.ExecuteAsync(null);
        Assert.True(form.IsDone);
    });

    [Fact]
    public Task Without_a_photo_or_if_it_fails_nothing_changes() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock());
        var form = Open(app);
        string before = form.ReceiptNote;
        await form.ReadReceiptCommand.ExecuteAsync("camera");
        Assert.Equal(before, form.ReceiptNote);

        app.Receipt = _ => throw new InvalidOperationException("formato desconocido.");
        await form.ReadReceiptCommand.ExecuteAsync("gallery");
        Assert.Equal("No se pudo leer la foto: formato desconocido.", form.ReceiptNote);

        app.Receipt = _ => new PhotoText([], 1000, 1000);
        await form.ReadReceiptCommand.ExecuteAsync("gallery");
        Assert.StartsWith("No encontré texto en la foto.", form.ReceiptNote);
        Assert.Equal(("", ""), (form.Gallons, form.Cost));
        Assert.Empty(app.Photos);
        Assert.False(form.IsReadingReceipt);
    });

    [Fact]
    public Task Leaving_the_screen_stops_the_reading() => UiThread.RunAsync(async ui =>
    {
        var app = new TestApp(ui, clock: new FakeClock()) { Receipt = _ => Photo(New) };
        var form = Open(app);
        var reading = form.ReadReceiptCommand.ExecuteAsync("camera");
        form.ReadReceiptCancelCommand.Execute(null);
        await reading;
        Assert.Equal(("", ""), (form.Gallons, form.Cost));
        Assert.Empty(app.Photos);
    });
}
