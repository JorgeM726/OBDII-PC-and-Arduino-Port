using System.Globalization;

namespace ObdReader.Core.Obd;

public sealed record PidReading(string Ecu, int Pid, string Name, double? Value, string Display, string Unit);

/// <summary>Nombre, unidad y decimales de un PID (tabla generada desde spec/pids.csv).</summary>
public sealed record PidInfo(int Pid, string Name, string Unit, int Decimals);

/// <summary>
/// PIDs estándar del modo 01 (SAE J1979). Las fórmulas usan A, B, C, D = bytes de datos tras "41 PID".
/// Nombres y unidades vienen de spec/pids.csv; las fórmulas deben coincidir con la librería Arduino
/// (lo verifican los vectores spec/test-vectors/pid_decode.txt).
/// </summary>
public static class PidDefinitions
{
    private static double Pct(byte[] d) => d[0] * 100.0 / 255;
    private static double Trim(byte[] d) => (d[0] - 128) * 100.0 / 128;
    private static double Temp(byte[] d) => d[0] - 40;
    private static double Word(byte[] d) => (d[0] << 8) | d[1];
    private static double O2Voltage(byte[] d) => d[0] / 200.0;
    private static double CatalystTemp(byte[] d) => Word(d) / 10 - 40;

    private static readonly Dictionary<int, Func<byte[], double>> Formulas = new()
    {
        [0x04] = Pct,
        [0x05] = Temp,
        [0x06] = Trim, [0x07] = Trim, [0x08] = Trim, [0x09] = Trim,
        [0x0A] = d => d[0] * 3,
        [0x0B] = d => d[0],
        [0x0C] = d => Word(d) / 4,
        [0x0D] = d => d[0],
        [0x0E] = d => d[0] / 2.0 - 64,
        [0x0F] = Temp,
        [0x10] = d => Word(d) / 100,
        [0x11] = Pct,
        [0x14] = O2Voltage, [0x15] = O2Voltage, [0x16] = O2Voltage, [0x17] = O2Voltage,
        [0x18] = O2Voltage, [0x19] = O2Voltage, [0x1A] = O2Voltage, [0x1B] = O2Voltage,
        [0x1F] = Word,
        [0x21] = Word,
        [0x22] = d => Word(d) * 0.079,
        [0x23] = d => Word(d) * 10,
        [0x2C] = Pct,
        [0x2D] = Trim,
        [0x2E] = Pct,
        [0x2F] = Pct,
        [0x30] = d => d[0],
        [0x31] = Word,
        [0x32] = d => (short)((d[0] << 8) | d[1]) / 4.0,
        [0x33] = d => d[0],
        [0x3C] = CatalystTemp, [0x3D] = CatalystTemp, [0x3E] = CatalystTemp, [0x3F] = CatalystTemp,
        [0x42] = d => Word(d) / 1000,
        [0x43] = d => Word(d) * 100 / 255,
        [0x44] = d => 2.0 * Word(d) / 65536,
        [0x45] = Pct,
        [0x46] = Temp,
        [0x47] = Pct, [0x48] = Pct, [0x49] = Pct, [0x4A] = Pct, [0x4B] = Pct, [0x4C] = Pct,
        [0x4D] = Word,
        [0x4E] = Word,
        [0x52] = Pct,
        [0x59] = d => Word(d) * 10,
        [0x5A] = Pct,
        [0x5B] = Pct,
        [0x5C] = Temp,
        [0x5D] = d => Word(d) / 128 - 210,
        [0x5E] = d => Word(d) / 20,
        [0x61] = d => d[0] - 125,
        [0x62] = d => d[0] - 125,
        [0x63] = Word,
        [0xA6] = d => (((uint)d[0] << 24) | ((uint)d[1] << 16) | ((uint)d[2] << 8) | d[3]) / 10.0,
    };

    private static readonly Dictionary<int, Func<byte[], string>> Texts = new()
    {
        [0x01] = d => MonitorStatus.Parse(string.Empty, d).Summary,
        [0x02] = d => d[0] == 0 && d[1] == 0 ? "Ninguno" : DtcDecoder.Decode(d[0], d[1]),
        [0x03] = d => FuelSystemStatus(d[0]),
        [0x12] = d => SecondaryAir(d[0]),
        [0x13] = d => O2Present(d[0]),
        [0x1C] = d => ObdStandard(d[0]),
        [0x51] = d => FuelType(d[0]),
    };

    public static IEnumerable<PidInfo> All => SpecTables.Pids.Values;

    public static bool IsKnown(int pid) => SpecTables.Pids.ContainsKey(pid);

    public static string GetName(int pid) => SpecTables.Pids.TryGetValue(pid, out var info) ? info.Name : $"PID 0x{pid:X2} (sin definición)";

    public static PidReading Decode(string ecu, int pid, ReadOnlySpan<byte> data)
    {
        byte[] bytes = data.ToArray();
        if (!SpecTables.Pids.TryGetValue(pid, out var info))
        {
            return new PidReading(ecu, pid, GetName(pid), null, Convert.ToHexString(bytes), string.Empty);
        }
        try
        {
            if (Formulas.TryGetValue(pid, out var formula))
            {
                double value = formula(bytes);
                string format = info.Decimals > 0 ? "F" + info.Decimals : "0";
                return new PidReading(ecu, pid, info.Name, value, value.ToString(format, CultureInfo.CurrentCulture), info.Unit);
            }
            if (Texts.TryGetValue(pid, out var text))
            {
                return new PidReading(ecu, pid, info.Name, null, text(bytes), info.Unit);
            }
            return new PidReading(ecu, pid, info.Name, null, Convert.ToHexString(bytes), info.Unit);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
        {
            return new PidReading(ecu, pid, info.Name, null, $"(respuesta incompleta: {Convert.ToHexString(bytes)})", info.Unit);
        }
    }

    internal static string FuelSystemStatus(byte a) => a switch
    {
        0 => "—",
        1 => "Lazo abierto (motor aún frío)",
        2 => "Lazo cerrado (usando sensor de oxígeno)",
        4 => "Lazo abierto (carga alta o desaceleración)",
        8 => "Lazo abierto (falla del sistema)",
        16 => "Lazo cerrado con falla en un sensor de oxígeno",
        _ => $"Código {a}",
    };

    internal static string SecondaryAir(byte a) => a switch
    {
        1 => "Antes del catalizador",
        2 => "Después del catalizador",
        4 => "Desde la atmósfera / apagado",
        8 => "Bomba encendida para diagnóstico",
        _ => $"Código {a}",
    };

    internal static string O2Present(byte a)
    {
        var present = new List<string>();
        for (int i = 0; i < 8; i++)
        {
            if ((a & (1 << i)) != 0)
            {
                present.Add($"B{(i < 4 ? 1 : 2)}S{(i % 4) + 1}");
            }
        }
        return present.Count == 0 ? "Ninguno" : string.Join(", ", present);
    }

    internal static string ObdStandard(byte a) => a switch
    {
        1 => "OBD-II (CARB, California)",
        2 => "OBD (EPA, federal EE. UU.)",
        3 => "OBD y OBD-II",
        4 => "OBD-I",
        5 => "No cumple con OBD",
        6 => "EOBD (Europa)",
        7 => "EOBD y OBD-II",
        8 => "EOBD y OBD",
        9 => "EOBD, OBD y OBD-II",
        10 => "JOBD (Japón)",
        11 => "JOBD y OBD-II",
        12 => "JOBD y EOBD",
        13 => "JOBD, EOBD y OBD-II",
        21 => "WWH-OBD",
        _ => $"Código {a}",
    };

    internal static string FuelType(byte a) => a switch
    {
        0 => "No disponible",
        1 => "Gasolina",
        2 => "Metanol",
        3 => "Etanol",
        4 => "Diésel",
        5 => "Gas LP",
        6 => "Gas natural comprimido",
        7 => "Propano",
        8 => "Eléctrico",
        9 => "Bi-combustible: gasolina",
        12 => "Bi-combustible: gas LP",
        13 => "Bi-combustible: gas natural",
        17 => "Híbrido gasolina",
        18 => "Híbrido etanol",
        19 => "Híbrido diésel",
        20 => "Híbrido eléctrico",
        21 => "Híbrido eléctrico y combustión",
        22 => "Híbrido regenerativo",
        23 => "Bi-combustible: diésel",
        _ => $"Código {a}",
    };
}
