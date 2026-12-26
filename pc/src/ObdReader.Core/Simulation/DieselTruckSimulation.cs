namespace ObdReader.Core.Simulation;

/// <summary>
/// Motor y manejo simulados de una pickup diésel con caja de 5: contesta los mismos PIDs que la Isuzu D-Max 2015 (docs/compatibility.md),
/// con el VIN incompleto, sin monitores y sin códigos. Repite un recorrido de dos minutos: ralentí, las cinco marchas, crucero a
/// 90 km/h, bajada sin acelerar y alto.
/// </summary>
public static class DieselTruckSimulation
{
    public const double CycleSeconds = 120;

    /// <summary>RPM por km/h en la marcha directa.</summary>
    public const double Direct = 29.0;

    private static readonly double[] Ratios = [4.008, 2.301, 1.427, 1.000, 0.745];

    public static readonly int[] Pids =
    [
        0x01, 0x02, 0x04, 0x05, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x1C, 0x1E, 0x1F, 0x21, 0x23, 0x2C, 0x2D, 0x30, 0x31, 0x33,
        0x3C, 0x3E, 0x42, 0x49, 0x4A, 0x4C, 0x4D,
    ];

    // Segundo, velocidad al final del tramo, marcha y carga durante el tramo. Marcha 0 = neutral.
    private static readonly (double Until, double Speed, int Gear, double Load)[] Legs =
    [
        (12, 0, 0, 28), (16, 20, 1, 60), (22, 38, 2, 70), (30, 58, 3, 72), (40, 75, 4, 70), (50, 90, 5, 65),
        (90, 90, 5, 41), (105, 55, 5, 0), (112, 30, 3, 0), (120, 0, 0, 28),
    ];

    public static (double Speed, double Rpm, double Load) At(double seconds)
    {
        double t = seconds % CycleSeconds, start = 0, from = 0;
        foreach (var (until, speed, gear, load) in Legs)
        {
            if (t < until)
            {
                double now = from + (speed - from) * (t - start) / (until - start);
                double rpm = gear == 0 ? 750 : Math.Max(750, now * Direct * Ratios[gear - 1]);
                return (now, rpm, load);
            }
            (start, from) = (until, speed);
        }
        return (0, 750, 28);
    }
}
