namespace ObdReader.Mobile.Presentation.Trips;

/// <summary>Semanas y meses, y cómo se escriben las fechas. En español siempre, sin depender del idioma del teléfono.</summary>
public static class TripPeriods
{
    private static readonly string[] Months =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    private static readonly string[] Days = ["dom", "lun", "mar", "mié", "jue", "vie", "sáb"];

    /// <summary>El lunes de esa semana, o el día 1 de ese mes.</summary>
    public static DateOnly StartOf(DateOnly day, bool monthly) =>
        monthly ? new DateOnly(day.Year, day.Month, 1) : day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    public static string Title(DateOnly start, bool monthly, DateOnly today)
    {
        if (monthly)
        {
            string month = Months[start.Month - 1];
            return $"{char.ToUpperInvariant(month[0])}{month[1..]}{(start.Year == today.Year ? string.Empty : $" {start.Year}")}";
        }
        var current = StartOf(today, monthly: false);
        if (start == current)
        {
            return "Esta semana";
        }
        if (start == current.AddDays(-7))
        {
            return "Semana pasada";
        }
        var end = start.AddDays(6);
        string from = start.Month == end.Month ? $"{start.Day}" : $"{start.Day} {Short(start)}";
        return $"{from} – {end.Day} {Short(end)}{(end.Year == today.Year ? string.Empty : $" {end.Year}")}";
    }

    /// <summary>"Hoy", "Ayer" o "jue 18 dic".</summary>
    public static string Day(DateOnly day, DateOnly today) =>
        day == today ? "Hoy" : day == today.AddDays(-1) ? "Ayer"
        : $"{Days[(int)day.DayOfWeek]} {day.Day} {Short(day)}{(day.Year == today.Year ? string.Empty : $" {day.Year}")}";

    /// <summary>"25 de diciembre", con el año si no es el de hoy.</summary>
    /// <param name="today">null = siempre con el año.</param>
    public static string LongDay(DateOnly day, DateOnly? today = null) =>
        $"{day.Day} de {Months[day.Month - 1]}{(day.Year == today?.Year ? string.Empty : $" de {day.Year}")}";

    private static string Short(DateOnly day) => Months[day.Month - 1][..3];
}
