using System.Globalization;
using System.Text;
using ObdReader.Core.Calc;
using ObdReader.Core.Elm;
using ObdReader.Core.Obd;

namespace ObdReader.Core.Tests;

/// <summary>
/// Ejecuta los vectores de spec/test-vectors. La librería Arduino corre exactamente los mismos
/// archivos (arduino/ObdReader/tests/host), así se garantiza que ambas implementaciones coinciden.
/// </summary>
public class SharedVectorTests
{
    public static TheoryData<string[]> DtcDecode => Vectors.Data("dtc_decode.txt");
    public static TheoryData<string[]> DtcDescribe => Vectors.Data("dtc_describe.txt");
    public static TheoryData<string[]> PidDecode => Vectors.Data("pid_decode.txt");
    public static TheoryData<string[]> Parse => Vectors.Data("parse.txt");
    public static TheoryData<string[]> Clean => Vectors.Data("clean.txt");
    public static TheoryData<string[]> DtcResponse => Vectors.Data("dtc_response.txt");
    public static TheoryData<string[]> VinResponse => Vectors.Data("vin_response.txt");
    public static TheoryData<string[]> Monitor => Vectors.Data("monitor.txt");
    public static TheoryData<string[]> Dpn => Vectors.Data("dpn.txt");
    public static TheoryData<string[]> FuelDiesel => Vectors.Data("fuel_diesel.txt");
    public static TheoryData<string[]> KmPerGallon => Vectors.Data("km_per_gallon.txt");
    public static TheoryData<string[]> FuelCalibration => Vectors.Data("fuel_calibration.txt");
    public static TheoryData<string[]> Fuel => Vectors.Data("fuel_log.txt");
    public static TheoryData<string[]> Shift => Vectors.Data("shift.txt");
    public static TheoryData<string[]> Harsh => Vectors.Data("harsh_events.txt");
    public static TheoryData<string[]> Speed => Vectors.Data("speed_check.txt");
    public static TheoryData<string[]> MaintenanceData => Vectors.Data("maintenance.txt");
    public static TheoryData<string[]> TripData => Vectors.Data("trip.txt");
    public static TheoryData<string[]> Gear => Vectors.Data("gear.txt");

    private static double Num(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    /// <summary>Un número con esa tolerancia, o "-" si no aplica.</summary>
    private static void AssertClose(string expected, double? actual, double tolerance)
    {
        if (expected == "-")
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.NotNull(actual);
            Assert.Equal(Num(expected), actual.Value, tolerance);
        }
    }

    [Theory, MemberData(nameof(FuelDiesel))]
    public void Fuel_diesel(string[] f) => AssertClose(f[4], DieselFuel.LitersPerHour(Num(f[0]), Num(f[1]), Num(f[2]), Num(f[3])), 0.0002);

    [Theory, MemberData(nameof(KmPerGallon))]
    public void Km_per_gallon(string[] f) => AssertClose(f[2], DieselFuel.KmPerGallon(Num(f[0]), Num(f[1])), 0.002);

    [Theory, MemberData(nameof(FuelCalibration))]
    public void Fuel_calibration(string[] f) => AssertClose(f[2], DieselFuel.Calibrate(Num(f[0]), Num(f[1])), 0.0002);

    [Theory, MemberData(nameof(Fuel))]
    public void Fuel_log(string[] f)
    {
        Fill[] fills = f[2] == "-" ? [] : [.. Vectors.Lines(f[2]).Select(line => line.Split(',') is var v
            ? new Fill(Num(v[0]), v[1] == "?" ? null : Num(v[1]), v[2] == "T", Num(v[3]), Num(v[4])) : null!)];
        double[] now = [.. f[3].Split(',').Select(Num)];
        var state = FuelLog.Read(fills, now[0], now[1], Num(f[0]), Num(f[1]));
        Assert.Equal(int.Parse(f[4], CultureInfo.InvariantCulture), state.Calibrations);
        AssertClose(f[5], state.Calibration, 0.0001);
        AssertClose(f[6], state.Error, 0.0001);
        AssertClose(f[7], state.KmPerLiter, 0.0001);
        AssertClose(f[8], state.Tank?.LitersLow, 0.001);
        AssertClose(f[9], state.Tank?.LitersHigh, 0.001);
        AssertClose(f[10], state.Tank?.KilometersLow, 0.001);
        AssertClose(f[11], state.Tank?.KilometersHigh, 0.001);
    }

    /// <summary>Con llenados que no salen perfectos, como en la vida real, cada tanque acerca el cálculo a la verdad.</summary>
    [Fact]
    public void More_fills_bring_the_estimate_closer()
    {
        const double Truth = 1.18, KmPerLiter = 9.5;  // la app estima 18 % de menos
        var random = new Random(4);
        double NearOne(double spread) => 1 + (random.NextDouble() + random.NextDouble() + random.NextDouble() - 1.5) * 2 * spread;
        var (wrong, margin, covered, tries) = (new double[13], new double[13], 0, 300);
        for (int attempt = 0; attempt < tries; attempt++)
        {
            List<Fill> fills = [new(50_000, 60, true, 0, 0)];
            for (int tank = 1; tank <= 12; tank++)
            {
                double driven = 350 + random.NextDouble() * 200, used = driven / (KmPerLiter * NearOne(0.08)), last = fills[^1].MeasuredLiters;
                // Cada tanque se llena un poco distinto, y el cálculo falla según cómo se manejó.
                fills.Add(new(fills[^1].Odometer + driven, used * NearOne(0.04), true, fills[^1].MeasuredKilometers + driven, last + used / Truth * NearOne(0.06)));
                var state = FuelLog.Read(fills, fills[^1].MeasuredKilometers, fills[^1].MeasuredLiters, 69);
                wrong[tank] += Math.Abs(state.Calibration / Truth - 1) / tries;
                margin[tank] += state.Error / tries;
                covered += Math.Abs(state.Calibration / Truth - 1) <= state.Error ? 1 : 0;
            }
        }
        Assert.True(wrong[1] > wrong[3] && wrong[3] > wrong[6] && wrong[6] > wrong[12], string.Join(' ', wrong.Select(w => $"{w:0.000}")));
        Assert.True(margin[1] > margin[3] && margin[3] > margin[6] && margin[6] > margin[12], string.Join(' ', margin.Select(m => $"{m:0.000}")));
        Assert.InRange(margin[12], 0.05, 0.09);
        Assert.True(covered >= tries * 12 * 0.99);  // y el margen no promete de más
    }

    [Theory, MemberData(nameof(Shift))]
    public void Shift_advice(string[] f)
    {
        var advisor = new ShiftAdvisor(new GearboxSpec([4.008, 2.301, 1.427, 1.000, 0.745], 26, 33));
        var shown = new List<string>();
        foreach (string sample in Vectors.Lines(f[0]))
        {
            double[] v = [.. sample.Split(',').Select(Num)];
            advisor.Add(v[0], v[1], v[2], (int)v[3], v.Length > 4 ? v[4] : null);
            shown.Add(advisor.Advice switch { ShiftAdvice.Up => "S", ShiftAdvice.Down => "B", _ => "-" });
        }
        Assert.Equal(f[1], string.Join(' ', shown));
    }

    [Theory, MemberData(nameof(Harsh))]
    public void Harsh_events(string[] f)
    {
        var harsh = new HarshDriving();
        var found = new List<HarshEvent>();
        foreach (string sample in Vectors.Lines(f[0]))
        {
            double[] v = [.. sample.Split(',').Select(Num)];
            if (harsh.Add(v[0], v[1]) is { } finished)
            {
                found.Add(finished);
            }
        }
        if (harsh.Finish() is { } last)
        {
            found.Add(last);
        }
        string[] expected = f[1] == "-" ? [] : [.. Vectors.Lines(f[1])];
        Assert.Equal(expected.Length, found.Count);
        foreach (var (text, actual) in expected.Zip(found))
        {
            string[] e = text.Split(',');
            Assert.Equal(e[0] == "F", actual.IsBraking);
            AssertClose(e[1], actual.Time, 0.001);
            AssertClose(e[2], actual.Peak, 0.001);
            AssertClose(e[3], actual.SpeedBefore, 0.001);
            AssertClose(e[4], actual.SpeedAfter, 0.001);
        }
    }

    [Theory, MemberData(nameof(Speed))]
    public void Speed_against_gps(string[] f)
    {
        var check = new SpeedCheck();
        int used = Vectors.Lines(f[0]).Count(sample => sample.Split(',').Select(Num).ToArray() is var v && check.Add(v[0], v[1], v[2]));
        Assert.Equal((int.Parse(f[1], CultureInfo.InvariantCulture), used), (check.Totals.Count, check.Totals.Count));
        AssertClose(f[2], check.Ratio, 0.0001);
        Assert.Equal(check.Ratio, new SpeedCheck(check.Totals).Ratio);  // se puede guardar y seguir
    }

    [Theory, MemberData(nameof(MaintenanceData))]
    public void Maintenance_due(string[] f)
    {
        static double? Known(string text) => text == "-" ? null : Num(text);
        var check = Maintenance.Check(Known(f[0]), Known(f[1]), Known(f[2]), Known(f[3]));
        Assert.Equal(f[7], check?.State switch { null => "-", MaintenanceState.Fine => "BIEN", MaintenanceState.Soon => "PRONTO", _ => "TOCA" });
        AssertClose(f[4], check?.Progress, 0.00001);
        AssertClose(f[5], check?.KilometersLeft, 0.001);
        AssertClose(f[6], check?.DaysLeft, 0.001);
    }

    [Theory, MemberData(nameof(TripData))]
    public void Trip_totals(string[] f)
    {
        var trip = new Trip();
        foreach (string sample in Vectors.Lines(f[0]))
        {
            double[] v = [.. sample.Split(',').Select(Num)];
            trip.Add(v[0], v[1], v[2], v[3]);
        }
        AssertClose(f[1], trip.Kilometers, 0.0001);
        AssertClose(f[2], trip.Liters, 0.0001);
        AssertClose(f[3], trip.Seconds, 0.001);
        AssertClose(f[4], trip.IdleSeconds, 0.001);
        AssertClose(f[5], trip.MaxSpeed, 0.001);
        AssertClose(f[6], trip.MaxRpm, 0.001);
        AssertClose(f[7], trip.KmPerGallon, 0.01);
        Assert.Equal(trip.Seconds > 0 ? trip.Kilometers * 3600 / trip.Seconds : 0, trip.AverageSpeed, 0.001);
    }

    [Theory, MemberData(nameof(Gear))]
    public void Gear_by_rpm_and_speed(string[] f)
    {
        var box = new Gearbox(new GearboxSpec([4.008, 2.301, 1.427, 1.000, 0.745], 26, 33), f[0] == "-" ? null : Num(f[0]));
        var gears = new List<int>();
        double speed = 0;
        foreach (string sample in Vectors.Lines(f[1]))
        {
            double[] v = [.. sample.Split(',').Select(Num)];
            box.Add(v[0], v[1], speed = v[2]);
            gears.Add(box.Gear);
        }
        Assert.Equal(f[2], string.Join(' ', gears));
        AssertClose(f[3], box.Direct, 0.001);
        AssertClose(f[3] == "-" ? "-" : (Num(f[3]) * speed).ToString(CultureInfo.InvariantCulture), box.OutputRpm, 0.2);
    }

    [Theory, MemberData(nameof(DtcDecode))]
    public void Dtc_decode(string[] f)
    {
        byte[] b = Convert.FromHexString(f[0]);
        Assert.Equal(f[1], DtcDecoder.Decode(b[0], b[1]));
    }

    [Theory, MemberData(nameof(DtcDescribe))]
    public void Dtc_describe(string[] f) => Assert.Equal(f[1], DtcDescriptions.Describe(f[0]));

    [Theory, MemberData(nameof(PidDecode))]
    public void Pid_decode(string[] f)
    {
        int pid = Convert.ToInt32(f[0], 16);
        var reading = PidDefinitions.Decode("7E8", pid, Convert.FromHexString(f[1]));
        string expected = f[2];
        if (expected.StartsWith("value:", StringComparison.Ordinal))
        {
            double value = double.Parse(expected[6..], CultureInfo.InvariantCulture);
            Assert.NotNull(reading.Value);
            Assert.Equal(value, reading.Value!.Value, 3);
        }
        else if (expected.StartsWith("text:", StringComparison.Ordinal))
        {
            Assert.Null(reading.Value);
            Assert.Equal(expected[5..], reading.Display);
        }
        else
        {
            Assert.Equal("none", expected);
            Assert.Null(reading.Value);
        }
    }

    [Theory, MemberData(nameof(Parse))]
    public void Parse_lines(string[] f)
    {
        var messages = ResponseParser.Parse(Vectors.Lines(f[1]), Vectors.Family(f[0]));
        string actual = messages.Count == 0 ? "-" : string.Join(" ; ", messages.Select(m => $"{m.Ecu}={m.PayloadHex}"));
        Assert.Equal(f[2], actual);
    }

    [Theory, MemberData(nameof(Clean))]
    public void Clean_response(string[] f)
    {
        var lines = Elm327Connection.CleanResponse(Vectors.Unescape(f[1]), f[0]);
        Assert.Equal(f[2], lines.Count == 0 ? "-" : string.Join(" / ", lines));
    }

    [Theory, MemberData(nameof(DtcResponse))]
    public void Dtc_response(string[] f)
    {
        var family = Vectors.Family(f[0]);
        var messages = ResponseParser.Parse(Vectors.Lines(f[2]), family);
        bool isCan = family is ProtocolFamily.Can11 or ProtocolFamily.Can29;
        var dtcs = ObdDecoders.ExtractDtcs(messages, Convert.ToByte(f[1], 16), DtcKind.Confirmed, isCan);
        Assert.Equal(f[3], dtcs.Count == 0 ? "-" : string.Join(", ", dtcs.Select(d => $"{d.Code}@{d.Ecu}")));
    }

    [Theory, MemberData(nameof(VinResponse))]
    public void Vin_response(string[] f)
    {
        var family = Vectors.Family(f[0]);
        var messages = ResponseParser.Parse(Vectors.Lines(f[1]), family);
        string? vin = ObdDecoders.ExtractVin(messages, family is ProtocolFamily.Can11 or ProtocolFamily.Can29);
        Assert.Equal(f[2], vin ?? "-");
    }

    [Theory, MemberData(nameof(Monitor))]
    public void Monitor_status(string[] f)
    {
        var s = MonitorStatus.Parse("7E8", Convert.FromHexString(f[0]));
        Assert.Equal(f[1], $"MIL={(s.MilOn ? 1 : 0)} COUNT={s.DtcCount} CI={(s.CompressionIgnition ? 1 : 0)}");
        string available = string.Join(", ", s.Monitors.Where(m => m.Available).Select(m => m.Name));
        string incomplete = string.Join(", ", s.Monitors.Where(m => m.Available && !m.Complete).Select(m => m.Name));
        Assert.Equal(f[2], "AVAILABLE=" + (available.Length == 0 ? "-" : available));
        Assert.Equal(f[3], "INCOMPLETE=" + (incomplete.Length == 0 ? "-" : incomplete));
    }

    [Theory, MemberData(nameof(Dpn))]
    public void Dpn_parse(string[] f) => Assert.Equal(int.Parse(f[1], CultureInfo.InvariantCulture), ObdProtocols.ParseDpn(f[0]));

    public static TheoryData<string[]> VariantSequence => Vectors.Data("variant_sequence.txt");

    [Theory, MemberData(nameof(VariantSequence))]
    public void Variant_sequence(string[] f)
    {
        var variant = ObdProtocols.FindVariant(f[0]);
        Assert.Equal(f[1], variant is null ? "-" : string.Join(" ", variant.Sequence));
    }

    public static TheoryData<string[]> ReadOnlyData => Vectors.Data("read_only.txt");

    [Theory, MemberData(nameof(ReadOnlyData))]
    public void Read_only_commands(string[] f)
    {
        string command = Vectors.Unescape(f[0]);
        Assert.Equal(f[1], ReadOnlyCommands.IsAllowed(command) ? "SI" : "NO");
        Assert.Equal(f[2], ReadOnlyCommands.IsAllowedWhileConnecting(command) ? "SI" : "NO");
    }

    [Fact]
    public void Generated_tables_match_spec_csv()
    {
        var dtcRows = Vectors.ReadCsv("dtc-descriptions.csv");
        Assert.Equal(dtcRows.Count, SpecTables.DtcDescriptions.Count);
        foreach (var row in dtcRows)
        {
            Assert.Equal(row[1], SpecTables.DtcDescriptions[row[0]]);
        }

        var pidRows = Vectors.ReadCsv("pids.csv");
        Assert.Equal(pidRows.Count, SpecTables.Pids.Count);
        foreach (var row in pidRows)
        {
            var info = SpecTables.Pids[Convert.ToInt32(row[0], 16)];
            Assert.Equal((row[1], row[2], int.Parse(row[3], CultureInfo.InvariantCulture)), (info.Name, info.Unit, info.Decimals));
        }

        var variantRows = Vectors.ReadCsv("protocol-variants.csv");
        Assert.Equal(variantRows.Count, ObdProtocols.Variants.Count);
        for (int i = 0; i < variantRows.Count; i++)
        {
            var v = ObdProtocols.Variants[i];
            Assert.Equal(variantRows[i][0], v.Id);
            Assert.Equal(int.Parse(variantRows[i][1], CultureInfo.InvariantCulture), v.BaseProtocol);
            Assert.Equal(variantRows[i][2], string.Join(" ", v.Commands));
            Assert.Equal(variantRows[i][3], v.Name);
        }
    }
}

internal static class Vectors
{
    public static string SpecDir { get; } = FindSpecDir();

    private static string FindSpecDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "spec", "test-vectors");
            if (Directory.Exists(candidate))
            {
                return Path.Combine(dir.FullName, "spec");
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la carpeta spec/test-vectors.");
    }

    public static TheoryData<string[]> Data(string file)
    {
        var data = new TheoryData<string[]>();
        foreach (string line in File.ReadLines(Path.Combine(SpecDir, "test-vectors", file), Encoding.UTF8))
        {
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }
            data.Add(line.Split('|').Select(f => f.Trim()).ToArray());
        }
        return data;
    }

    public static List<string[]> ReadCsv(string file) =>
        File.ReadLines(Path.Combine(SpecDir, file), Encoding.UTF8)
            .Skip(1)
            .Where(l => l.Trim().Length > 0)
            .Select(l => l.Split(';'))
            .ToList();

    public static ProtocolFamily Family(string name) => name switch
    {
        "can11" => ProtocolFamily.Can11,
        "can29" => ProtocolFamily.Can29,
        "kwp" => ProtocolFamily.IsoKwp,
        "j1850" => ProtocolFamily.J1850,
        _ => throw new ArgumentException($"Familia desconocida: {name}"),
    };

    public static string[] Lines(string field) =>
        field == "-" ? [] : field.Split(" / ").Select(l => l.Trim()).ToArray();

    public static string Unescape(string s) => s.Replace("\\r", "\r").Replace("\\n", "\n").Replace("\\0", "\0");
}
