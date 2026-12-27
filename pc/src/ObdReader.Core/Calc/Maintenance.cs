namespace ObdReader.Core.Calc;

public enum MaintenanceState
{
    Fine,

    /// <summary>Falta poco: conviene ir planeándola.</summary>
    Soon,

    /// <summary>Ya toca, o se pasó.</summary>
    Due,
}

/// <summary>Cuánto falta para una revisión.</summary>
/// <param name="Progress">0 = recién hecha, 1 = ya toca. Pasa de 1 si está vencida.</param>
/// <param name="KilometersLeft">Negativo si se pasó. null si no se cuenta por kilómetros.</param>
/// <param name="DaysLeft">Negativo si se pasó. null si no se cuenta por tiempo.</param>
public sealed record MaintenanceCheck(double Progress, double? KilometersLeft, double? DaysLeft, MaintenanceState State);

/// <summary>Una revisión que toca cada tantos kilómetros o cada tanto tiempo, lo que ocurra primero (spec §10.9).</summary>
public static class Maintenance
{
    private const double SoonKilometers = 1000, SoonDays = 30, SoonShare = 0.2;

    /// <param name="everyKilometers">Cada cuántos toca. null si solo va por tiempo.</param>
    /// <param name="kilometers">Los recorridos desde la última vez. null si no se saben.</param>
    /// <returns>null si no hay con qué contar.</returns>
    public static MaintenanceCheck? Check(double? everyKilometers, double? kilometers, double? everyDays, double? days)
    {
        double? kilometersLeft = everyKilometers - kilometers, daysLeft = everyDays - days;
        if (kilometersLeft is null && daysLeft is null)
        {
            return null;
        }
        bool isDue = kilometersLeft <= 0 || daysLeft <= 0;
        bool isSoon = (kilometersLeft <= SoonKilometers && kilometersLeft <= everyKilometers * SoonShare) || (daysLeft <= SoonDays && daysLeft <= everyDays * SoonShare);
        return new(
            Math.Max(0, Math.Max(kilometers / everyKilometers ?? 0, days / everyDays ?? 0)), kilometersLeft, daysLeft,
            isDue ? MaintenanceState.Due : isSoon ? MaintenanceState.Soon : MaintenanceState.Fine);
    }
}
