using System.Globalization;
using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Upkeep;

/// <summary>Cómo se dice cada cosa del mantenimiento.</summary>
public static class UpkeepText
{
    private const double DaysPerMonth = 365.25 / 12;

    /// <summary>"Revisar".</summary>
    public static string Verb(UpkeepKind kind) => kind switch
    {
        UpkeepKind.Replace => "Cambiar",
        UpkeepKind.Lubricate => "Engrasar",
        UpkeepKind.Tighten => "Apretar",
        UpkeepKind.Drain => "Sacar el agua",
        UpkeepKind.Rotate => "Rotar",
        _ => "Revisar",
    };

    /// <summary>"Ya lo revisé", para el botón.</summary>
    public static string Done(UpkeepKind kind) => kind switch
    {
        UpkeepKind.Replace => "Ya se cambió",
        UpkeepKind.Lubricate => "Ya se engrasó",
        UpkeepKind.Tighten => "Ya se apretó",
        UpkeepKind.Drain => "Ya se sacó",
        UpkeepKind.Rotate => "Ya se rotó",
        _ => "Ya se revisó",
    };

    /// <summary>"Cambio", para el historial.</summary>
    public static string Noun(UpkeepKind kind) => kind switch
    {
        UpkeepKind.Replace => "Cambio",
        UpkeepKind.Lubricate => "Engrase",
        UpkeepKind.Tighten => "Apriete",
        UpkeepKind.Drain => "Drenado",
        UpkeepKind.Rotate => "Rotación",
        _ => "Revisión",
    };

    /// <summary>"cada 5,000 km o 6 meses".</summary>
    public static string Every(UpkeepStatus status) =>
        status.Task.Cue.Length > 0 ? status.Task.Cue
        : "Cada " + string.Join(" o ", new[] { status.Kilometers is { } km ? Kilometers(km) : null, status.Task.Months is { } months ? $"{months} meses" : null }.OfType<string>());

    /// <summary>"Faltan 3,200 km o 4 meses", "Pasada por 800 km".</summary>
    public static string Left(MaintenanceCheck check)
    {
        string? kilometers = check.KilometersLeft is { } km && (check.State != MaintenanceState.Due || km <= 0) ? Kilometers(Rounded(Math.Abs(km))) : null;
        string? time = check.DaysLeft is { } days && (check.State != MaintenanceState.Due || days <= 0) ? Span(Math.Abs(days)) : null;
        if (check.State != MaintenanceState.Due)
        {
            return $"{(kilometers is null && time == "1 día" ? "Falta" : "Faltan")} {string.Join(" o ", new[] { kilometers, time }.OfType<string>())}";
        }
        // Lo que venció justo hoy no se pasó por nada.
        string late = string.Join(" y ", new[] { Rounded(check.KilometersLeft ?? 0) < 0 ? kilometers : null, check.DaysLeft < 0 ? time : null }.OfType<string>());
        return late.Length == 0 ? "Ya toca" : $"Pasada por {late}";
    }

    /// <summary>El kilometraje es un cálculo: de 100 km para arriba, de 10 en 10.</summary>
    private static double Rounded(double km) => Math.Abs(km) < 100 ? Math.Round(km) : Math.Round(km / 10) * 10;

    /// <summary>"5 meses", "12 días".</summary>
    private static string Span(double days)
    {
        int months = (int)Math.Round(days / DaysPerMonth);
        return days >= 60 ? $"{months} meses" : days is >= 1 and < 2 ? "1 día" : $"{days:0} días";
    }

    public static string Kilometers(double km) => FuelViewModel.Kilometers(Math.Round(km));

    /// <summary>"12 de agosto, 61,200 km".</summary>
    public static string When(ServiceRecord record, DateOnly today) =>
        TripPeriods.LongDay(record.Date, today) + (record.Odometer is { } km ? $", {Kilometers(km)}" : ", sin kilometraje");

    /// <summary>"filtro de aire", para seguir una frase.</summary>
    public static string Lower(string name) => char.ToLower(name[0], CultureInfo.InvariantCulture) + name[1..];
}
