namespace ObdReader.Core.Calc;

/// <summary>Un llenado del tanque, completo o a medias (spec §10.5).</summary>
/// <param name="Odometer">Los km que marcaba el tablero.</param>
/// <param name="Liters">null si no se sabe. 0 solo anota el kilometraje.</param>
/// <param name="MeasuredKilometers">Los que la app llevaba medidos en total en ese momento.</param>
/// <param name="MeasuredLiters">Los litros que llevaba estimados en total, sin calibrar.</param>
public sealed record Fill(double Odometer, double? Liters, bool IsFull, double MeasuredKilometers, double MeasuredLiters);

/// <summary>Lo que puede quedar en el tanque y para cuánto alcanza, siempre como un rango.</summary>
public sealed record TankEstimate(double LitersLow, double LitersHigh, double KilometersLow, double KilometersHigh);

/// <param name="Calibrations">Cuántos tanques sirvieron para calibrar.</param>
/// <param name="Calibration">Por cuánto se multiplica el consumo estimado.</param>
/// <param name="Error">Cuánto puede fallar el consumo ya calibrado: 0.15 = 15 %. Baja con cada tanque que coincide con los demás.</param>
/// <param name="KmPerLiter">El rendimiento medido en la bomba, de lleno a lleno. null si todavía no hay dos.</param>
/// <param name="Tank">null si no se ha anotado ningún tanque lleno.</param>
public sealed record FuelState(int Calibrations, double Calibration, double Error, double? KmPerLiter, TankEstimate? Tank);

/// <summary>
/// Lo que sale del historial de llenados: calibración, rendimiento y lo que queda en el tanque cuando el vehículo no lo reporta (spec §10.5).
/// </summary>
public static class FuelLog
{
    /// <summary>Cuánto puede fallar el consumo mientras no hay un tanque con qué compararlo.</summary>
    public const double UncalibratedError = 0.30;

    /// <summary>De aquí no baja: ni la pistola corta siempre igual, ni se maneja siempre igual.</summary>
    public const double MinError = 0.05;

    // Con un tanque, 15 %. Pesa como dos que se apartaron eso: hacen falta varios que coincidan para bajar de ahí.
    private const double FirstError = 0.15, FirstWeight = 2;

    /// <summary>Parte del tanque que no se cuenta para la autonomía.</summary>
    public const double Reserve = 0.10;

    private const double MinCoverage = 0.25, MaxCoverage = 1.1;
    private const double MinKmPerLiter = 4, MaxKmPerLiter = 20;
    private const double PriorKilometers = 200;
    private const double MinMeasuredKilometers = 20;

    /// <param name="fills">En orden de kilometraje.</param>
    /// <param name="measuredKilometers">Los que la app lleva medidos en total ahora.</param>
    /// <param name="measuredLiters">Los litros que lleva estimados en total ahora, sin calibrar.</param>
    /// <param name="uncalibrated">La calibración mientras no hay llenados con qué comparar.</param>
    public static FuelState Read(IReadOnlyList<Fill> fills, double measuredKilometers, double measuredLiters, double capacityLiters, double uncalibrated = 1)
    {
        int lastFull = -1;
        double pumpKilometers = 0, pumpLiters = 0;
        var compared = new List<(double Filled, double Estimated)>();
        for (int i = 0; i < fills.Count; i++)
        {
            if (!fills[i].IsFull)
            {
                continue;
            }
            if (Tank(fills, i) is { } tank)
            {
                pumpKilometers += tank.Kilometers;
                pumpLiters += tank.Liters;
                var (from, to) = (fills[lastFull], fills[i]);
                double coverage = (to.MeasuredKilometers - from.MeasuredKilometers) / tank.Kilometers, liters = to.MeasuredLiters - from.MeasuredLiters;
                double seen = tank.Liters * Math.Min(1, coverage);  // de lo cargado, lo que se gastó con la app leyendo
                if (coverage is >= MinCoverage and <= MaxCoverage && DieselFuel.Calibrate(seen, liters * uncalibrated) is not null)
                {
                    compared.Add((seen, liters));
                }
            }
            lastFull = i;
        }
        int calibrations = compared.Count;
        double calibration = calibrations > 0 ? compared.Sum(c => c.Filled) / compared.Sum(c => c.Estimated) : uncalibrated;
        double scatter = compared.Sum(c => Math.Pow(c.Filled / (c.Estimated * calibration) - 1, 2));
        double error = calibrations == 0 ? UncalibratedError
            : Math.Clamp(Math.Sqrt((FirstError * FirstError * FirstWeight + scatter) / (FirstWeight + calibrations - 1)), MinError, UncalibratedError);
        double? pump = pumpLiters > 0 ? pumpKilometers / pumpLiters : null;
        if (lastFull < 0)
        {
            return new(calibrations, calibration, error, pump, null);
        }

        // El rendimiento conocido pesa como 200 km frente a lo medido con este tanque: una bajada larga no debe duplicar la autonomía.
        var full = fills[lastFull];
        double known = pump ?? (measuredKilometers >= MinMeasuredKilometers && measuredLiters > 0 ? measuredKilometers / (measuredLiters * calibration) : 0);
        double economy = known > 0
            ? (measuredKilometers - full.MeasuredKilometers + PriorKilometers) / ((measuredLiters - full.MeasuredLiters) * calibration + PriorKilometers / known) : 0;

        // Dos cuentas a la vez, la que gasta de más y la que gasta de menos: lo cargado a medias se suma sin duda.
        double most = 0, least = 0;
        for (int i = lastFull; i < fills.Count; i++)
        {
            bool isLast = i == fills.Count - 1;
            double kilometers = (isLast ? measuredKilometers : fills[i + 1].MeasuredKilometers) - fills[i].MeasuredKilometers;
            double used = Math.Max(0, (isLast ? measuredLiters : fills[i + 1].MeasuredLiters) - fills[i].MeasuredLiters) * calibration;
            if (!isLast && economy > 0)
            {
                used += Math.Max(0, fills[i + 1].Odometer - fills[i].Odometer - kilometers) / economy;  // lo que se manejó sin la app
            }
            most += used * (1 + error);
            least += used * (1 - error);
            if (!isLast)
            {
                most = Math.Max(0, most - (fills[i + 1].Liters ?? 0));
                least = Math.Max(0, least - (fills[i + 1].Liters ?? 0));
            }
        }
        double low = Math.Max(0, capacityLiters - most), high = Math.Max(0, capacityLiters - least), reserve = capacityLiters * Reserve;
        // Si gasta más de lo estimado, también rinde menos: el mismo error cuenta en lo que queda y en para cuánto alcanza.
        return new(calibrations, calibration, error, pump, new(
            low, high, Math.Max(0, low - reserve) * economy / (1 + error), Math.Max(0, high - reserve) * economy / (1 - error)));
    }

    /// <summary>Lo recorrido y lo cargado desde el lleno anterior hasta ese. null si no es un lleno, no hay otro antes o no es creíble.</summary>
    public static (double Kilometers, double Liters)? Tank(IReadOnlyList<Fill> fills, int index)
    {
        double liters = 0;
        for (int i = index; fills[index].IsFull && i >= 0; i--)
        {
            if (i < index && fills[i].IsFull)
            {
                double kilometers = fills[index].Odometer - fills[i].Odometer;
                return liters > 0 && kilometers / liters is >= MinKmPerLiter and <= MaxKmPerLiter ? (kilometers, liters) : null;
            }
            if (fills[i].Liters is not { } loaded)
            {
                return null;
            }
            liters += loaded;
        }
        return null;
    }
}
