using System.Globalization;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.Upkeep;
using ObdReader.Mobile.Presentation.Vehicles;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Report;

/// <summary>Lo que el usuario decide de su informe.</summary>
/// <param name="Complaint">Lo que le nota a la camioneta, con sus palabras.</param>
/// <param name="Odometer">Lo que debía marcar el tablero al leerlo. null si no se sabe.</param>
public sealed record ReportOptions(bool ShowsVin, bool ShowsUpkeep, string Complaint, double? Odometer);

/// <summary>Convierte lo leído en un informe que se entienda sin la app.</summary>
public static class ReportBuilder
{
    /// <param name="now">Hora del teléfono.</param>
    /// <param name="upkeep">null si no es la camioneta: su mantenimiento no viene al caso.</param>
    public static DiagnosticReport Build(ReportData data, ReportOptions options, UpkeepBook? upkeep, bool isThreeLiters, AppDetails app, DateTime now)
    {
        var sections = new List<ReportSection> { Vehicle(data, options, upkeep, isThreeLiters) };
        if (options.Complaint.Trim() is { Length: > 0 } complaint)
        {
            sections.Add(new("Lo que se le nota", complaint, []));
        }
        sections.Add(Codes(data));
        if (data.Freeze is { DtcCode: { } code } freeze)
        {
            // En la D-Max, los que siempre contestan lo mismo no dicen nada, y la presión del múltiple viene en otra escala: parecería un sensor dañado.
            sections.Add(new("Datos al momento de la falla", $"Los guardó la computadora cuando apareció {code}.", [.. freeze.Readings.Where(r => !data.IsDMax || DMax2015.IsUseful(r.Pid)).Select(r => new ReportRow(r.Name, $"{r.Display} {r.Unit}".Trim()))]));
        }
        if (data.Status is { } status && status.Monitors.Where(m => m.Available).ToList() is { Count: > 0 } monitors)
        {
            int ready = monitors.Count(m => m.Complete);
            sections.Add(new("Monitores de emisiones", $"{ready} de {monitors.Count} listos.", [.. monitors.Select(m => new ReportRow(m.Name, m.Complete ? "Listo" : "Falta"))],
                ready < monitors.Count ? "Falta: la computadora todavía no termina esa prueba desde el último borrado. No es una falla." : string.Empty));
        }
        if (data.Facts.Count > 0)
        {
            sections.Add(new("Contadores de la computadora", string.Empty, [.. data.Facts.Select(f => new ReportRow(f.Name, f.Value))], string.Join(" ", data.Facts.Where(f => f.HasNote).Select(f => $"{f.Name}: {UpkeepText.Lower(f.Note)}"))));
        }
        if (data.Values.Count > 0)
        {
            sections.Add(new("Lecturas de ese momento", string.Empty, data.Values));
        }
        if (options.ShowsUpkeep && upkeep is not null && Upkeep(upkeep) is { } services)
        {
            sections.Add(services);
        }
        return new DiagnosticReport(
            "Informe de diagnóstico", $"{TripPeriods.LongDay(DateOnly.FromDateTime(now))}, {now:HH:mm}", sections,
            $"Hecho con Lector OBD2 {app.AppVersion}. Solo lee la computadora del motor: no incluye ABS, bolsas de aire ni otros módulos, y no borra ni cambia nada.",
            $"informe-obd-{now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.pdf");
    }

    private static ReportSection Vehicle(ReportData data, ReportOptions options, UpkeepBook? upkeep, bool isThreeLiters)
    {
        var (rows, notes) = (new List<ReportRow>(), new List<string>());
        if (data.IsDMax)
        {
            rows.Add(new("Vehículo", $"Isuzu D-Max {(isThreeLiters ? "3.0" : "2.5")} diésel{(upkeep is null ? string.Empty : upkeep.Is4x4 ? ", 4x4" : ", 4x2")}"));
            notes.Add("El motor y la tracción son los elegidos en la app: la computadora no los dice.");
        }
        if (upkeep is not null && options.Odometer is { } km)
        {
            rows.Add(new("Kilometraje", $"unos {UpkeepText.Kilometers(km)}"));
        }
        if (data.Vin is { } vin)
        {
            rows.Add(new("VIN", options.ShowsVin ? vin : "No se incluye"));
            if (options.ShowsVin && VehicleViewModel.ProblemOf(vin) is { Length: > 0 } problem)
            {
                notes.Add($"VIN {UpkeepText.Lower(problem)}");
            }
        }
        rows.Add(new("Voltaje en el conector", data.Voltage));  // el que mide el adaptador: no siempre es igual al que reporta la computadora
        rows.Add(new("Protocolo", data.Protocol));
        rows.Add(new("Adaptador", data.Adapter));
        return new("Vehículo", data.IsSimulated ? "Datos del simulador: no son de un vehículo de verdad." : string.Empty, rows,
            string.Join(" ", data.Missing.Count > 0 ? notes.Append($"No se pudo leer: {string.Join(", ", data.Missing)}.") : notes));
    }

    private static ReportSection Codes(ReportData data) => data.Codes is not { } codes
        ? new("Códigos de falla", "No se pudieron leer completos: puede haber fallas que no salen aquí."
            + (data.Freeze?.DtcCode is { } saved ? $" Por lo menos está guardado {saved}." : string.Empty)
            + (data.Status is { } known ? $" La luz de falla está {(known.MilOn ? "encendida" : "apagada")}, y la computadora reporta {known.DtcCount} código(s) confirmado(s)." : string.Empty), [], IsProblem: true)
        : new("Códigos de falla", $"{codes.Headline}. {codes.Detail}", [.. codes.Cards.Select(c => new ReportRow($"{c.Code} · {string.Join(", ", c.Tags.Select(t => t.Text.ToLowerInvariant()))}", c.Description))],
            codes.Cards.Count > 0 ? "Confirmado: la computadora ya comprobó la falla; casi siempre enciende la luz. Pendiente: lo vio, pero todavía no lo confirma. Permanente: se quita solo cuando la computadora comprueba la reparación." : string.Empty,
            IsProblem: codes.State != DtcState.NoFaults);

    /// <returns>null si no se sabe de ninguna.</returns>
    private static ReportSection? Upkeep(UpkeepBook book)
    {
        var all = book.Read();
        if (all.All(s => s.Check is null))
        {
            return null;
        }
        var (due, soon, unknown) = (book.Due(), all.Where(s => s.Check?.State == Core.Calc.MaintenanceState.Soon).ToList(), book.Unknown);
        ReportRow Row(UpkeepStatus s) => new($"{s.Item.Name}: {UpkeepText.Lower(UpkeepText.Verb(s.Task.Kind))}", UpkeepText.Left(s.Check!));
        return new("Mantenimiento", due.Count + soon.Count == 0 ? "Nada vencido de lo que está anotado en la app." : "Lo que toca, según el manual y lo anotado en la app.",
            [.. due.Select(Row), .. soon.Select(Row)], unknown > 0 ? $"{(unknown == 1 ? "1 revisión no tiene" : $"{unknown} revisiones no tienen")} registro: no se sabe si tocan." : string.Empty, IsProblem: due.Count > 0);
    }
}
