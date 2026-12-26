namespace ObdReader.Core.Obd;

public sealed record MonitorInfo(string Name, bool Available, bool Complete);

/// <summary>
/// PID 01 del modo 01: estado de la luz MIL, número de códigos y monitores de "readiness"
/// (las autopruebas que la ECU debe completar, p. ej. antes de una verificación de emisiones).
/// </summary>
public sealed record MonitorStatus(string Ecu, bool MilOn, int DtcCount, bool CompressionIgnition, IReadOnlyList<MonitorInfo> Monitors)
{
    private static readonly string?[] SparkMonitors =
    [
        "Catalizador",
        "Catalizador calentado",
        "Sistema evaporativo (EVAP)",
        "Aire secundario",
        "Refrigerante del A/C",
        "Sensor de oxígeno",
        "Calentador del sensor de oxígeno",
        "EGR / VVT",
    ];

    private static readonly string?[] CompressionMonitors =
    [
        "Catalizador NMHC",
        "NOx / SCR",
        null,
        "Presión de sobrealimentación (turbo)",
        null,
        "Sensor de gases de escape",
        "Filtro de partículas (DPF)",
        "EGR / VVT",
    ];

    public string Summary => $"MIL {(MilOn ? "ENCENDIDA" : "apagada")}, {DtcCount} código(s) confirmado(s)";

    public string IgnitionType => CompressionIgnition ? "Compresión (diésel)" : "Chispa (gasolina)";

    /// <param name="data">Los 4 bytes A B C D que siguen a "41 01".</param>
    public static MonitorStatus Parse(string ecu, ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
        {
            throw new ArgumentException("El PID 01 necesita 4 bytes de datos.", nameof(data));
        }
        byte a = data[0], b = data[1], c = data[2], d = data[3];
        bool compression = (b & 0x08) != 0;

        var monitors = new List<MonitorInfo>
        {
            // Byte B: bits 0-2 = disponible, bits 4-6 = incompleto.
            new("Fallas de combustión (misfire)", (b & 0x01) != 0, (b & 0x10) == 0),
            new("Sistema de combustible", (b & 0x02) != 0, (b & 0x20) == 0),
            new("Componentes integrales", (b & 0x04) != 0, (b & 0x40) == 0),
        };

        // Byte C = disponible, byte D = incompleto (1 = todavía no se completa).
        string?[] names = compression ? CompressionMonitors : SparkMonitors;
        for (int i = 0; i < 8; i++)
        {
            if (names[i] is { } name)
            {
                monitors.Add(new MonitorInfo(name, (c & (1 << i)) != 0, (d & (1 << i)) == 0));
            }
        }
        return new MonitorStatus(ecu, (a & 0x80) != 0, a & 0x7F, compression, monitors);
    }
}

public sealed record FreezeFrame(string Ecu, string? DtcCode, string DtcDescription, IReadOnlyList<PidReading> Readings);
