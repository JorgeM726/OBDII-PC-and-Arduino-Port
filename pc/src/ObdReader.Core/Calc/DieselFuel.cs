namespace ObdReader.Core.Calc;

/// <summary>
/// Consumo de un diésel a partir de su carga y sus RPM (spec §10.1). Es una estimación: el auto no reporta cuánto inyecta.
/// </summary>
public static class DieselFuel
{
    public const double LitersPerGallon = 3.785411784;

    /// <summary>Por debajo de esta velocidad no hay rendimiento que mostrar: se muestra gal/h.</summary>
    public const double MinSpeed = 5;

    /// <summary>Tope de lo que se muestra: en bajada, sin inyectar, el rendimiento sería infinito.</summary>
    public const double MaxKmPerGallon = 200;

    // Cuánto del combustible máximo puede inyectar el motor a cada RPM.
    private static readonly (double Rpm, double Share)[] FullLoad = [(700, 0.50), (1000, 0.65), (1400, 0.90), (1800, 1.00), (2800, 1.00), (3600, 0.95)];

    /// <param name="loadPercent">PID 04.</param>
    /// <param name="fullLoadMm3">Combustible por inyección a plena carga, en mm³ (74 en el 2.5 L de la D-Max).</param>
    /// <param name="calibration">1 sin calibrar. Ver <see cref="Calibrate"/>.</param>
    public static double LitersPerHour(double rpm, double loadPercent, double fullLoadMm3, double calibration = 1, int cylinders = 4)
    {
        if (rpm <= 0 || loadPercent <= 0)
        {
            return 0;
        }
        double injectionsPerHour = rpm * 60 * cylinders / 2;
        return calibration * injectionsPerHour * Math.Min(loadPercent, 100) / 100 * fullLoadMm3 * FullLoadShare(rpm) / 1e6;
    }

    /// <summary>km por galón de este momento, o null si no aplica (detenido o casi).</summary>
    public static double? KmPerGallon(double speedKmh, double litersPerHour) =>
        speedKmh < MinSpeed ? null
        : litersPerHour <= 0 ? MaxKmPerGallon
        : Math.Min(MaxKmPerGallon, speedKmh / (litersPerHour / LitersPerGallon));

    /// <summary>
    /// Calibración con uno o más llenados de tanque: lo cargado entre lo que se había estimado con calibración 1. null si el resultado
    /// no es creíble (0.6 a 1.6): casi siempre es un llenado sin registrar o la app sin leer durante el viaje.
    /// </summary>
    public static double? Calibrate(double litersFilled, double litersEstimated)
    {
        double ratio = litersEstimated > 0 ? litersFilled / litersEstimated : 0;
        return ratio is >= 0.6 and <= 1.6 ? ratio : null;
    }

    /// <summary>Cuánto de su combustible máximo puede inyectar el motor a esas RPM.</summary>
    internal static double FullLoadShare(double rpm)
    {
        if (rpm <= FullLoad[0].Rpm)
        {
            return FullLoad[0].Share;
        }
        for (int i = 1; i < FullLoad.Length; i++)
        {
            var (low, high) = (FullLoad[i - 1], FullLoad[i]);
            if (rpm <= high.Rpm)
            {
                return low.Share + (high.Share - low.Share) * (rpm - low.Rpm) / (high.Rpm - low.Rpm);
            }
        }
        return FullLoad[^1].Share;
    }
}
