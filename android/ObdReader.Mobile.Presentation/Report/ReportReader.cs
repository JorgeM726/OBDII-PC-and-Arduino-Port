using ObdReader.Core.Elm;
using ObdReader.Core.Obd;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Report;

/// <summary>Lo que la camioneta contestó para un informe.</summary>
/// <param name="Vin">null si no lo dio.</param>
/// <param name="Codes">null si no se pudieron leer completos.</param>
/// <param name="Status">La luz de falla y los monitores. null si no se supo.</param>
/// <param name="Values">Las lecturas de ese momento.</param>
/// <param name="Missing">Qué no se pudo leer.</param>
public sealed record ReportData(
    bool IsDMax, bool IsSimulated, string? Vin, string Voltage, string Protocol, string Adapter, DtcResult? Codes, MonitorStatus? Status, FreezeFrame? Freeze,
    IReadOnlyList<VehicleFact> Facts, IReadOnlyList<ReportRow> Values, IReadOnlyList<string> Missing);

/// <summary>Junta en una sola lectura todo lo que lleva el informe. Son las mismas consultas de las otras pantallas: ninguna cambia nada en el vehículo.</summary>
public sealed class ReportReader(LiveReader live)
{
    /// <summary>Con tantas preguntas seguidas sin respuesta, el adaptador se quedó mudo: seguir serían minutos de espera.</summary>
    private const int MaxSilent = 2;

    private readonly List<string> _missing = [];
    private int _silent;

    private ObdSession Session => live.Session;

    /// <returns>null si no se pudo leer; el motivo queda en el estado.</returns>
    public async Task<ReportData?> ReadAsync()
    {
        if (live.Supported.Count == 0 && !await live.LoadSupportedAsync())
        {
            return null;
        }
        ReportData? data = null;
        await Session.RunAsync("Leyendo la camioneta para el informe…", async () =>
        {
            _missing.Clear();
            _silent = 0;
            // Primero los códigos: son lo que más importa si algo se corta.
            var codes = await TryAsync(() => DtcViewModel.ReadAsync(Session), "los códigos de falla completos");
            var status = codes is null ? await TryAsync(() => Session.UseAsync(c => c.ReadMonitorStatusAsync()), "la luz de falla") : codes.Status;
            var freeze = await TryAsync(() => Session.UseAsync(c => c.ReadFreezeFrameAsync()), "los datos al momento de la falla");
            string? vin = await TryAsync(() => Session.UseAsync(c => c.ReadVinAsync()), "el VIN");
            var facts = await TryAsync(() => VehicleViewModel.ReadFactsAsync(Session), string.Empty) ?? [];
            int[] pids = [.. live.Supported.Where(p => LiveReader.IsNumber(p) && live.IsMarkedAtFirst(p))];
            var values = new List<ReportRow>();
            foreach (int pid in pids)
            {
                if ((await TryAsync(() => Session.UseAsync(c => c.ReadPidAsync(pid)), string.Empty))?.FirstOrDefault() is { Value: { } number } reading)
                {
                    var value = LiveReader.Format(reading, number);
                    values.Add(new ReportRow(live.NameInList(pid), $"{value.Shown} {value.Unit}".Trim()));
                }
            }
            if (values.Count < pids.Length)
            {
                _missing.Add(values.Count == 0 ? "las lecturas de ese momento" : $"{pids.Length - values.Count} de las {pids.Length} lecturas de ese momento");
            }
            if (_silent < MaxSilent)
            {
                await Session.RefreshVoltageAsync();
            }
            data = new ReportData(
                live.IsDMax, !Session.IsReadOnly, vin, Session.Voltage, Session.Protocol.Replace("\n", " · "), Session.AdapterVersion, codes, status, freeze, facts, values, [.. _missing]);
            return _missing.Count == 0 ? "Informe listo. Revísalo antes de compartirlo." : "Informe listo, pero le faltan datos. Revísalo antes de compartirlo.";
        });
        return data;
    }

    /// <summary>Que una consulta falle no impide las demás. Si se perdió el adaptador, sí.</summary>
    /// <param name="what">Lo que falta si no contesta. Vacío si se cuenta de otra forma.</param>
    private async Task<T?> TryAsync<T>(Func<Task<T>> read, string what)
    {
        if (_silent < MaxSilent)
        {
            try
            {
                var answer = await read();
                _silent = 0;
                return answer;
            }
            catch (Exception ex) when (ex is ObdException or ElmTimeoutException)
            {
                Session.Log.Append("ERROR", ex.Message);
                _silent = ex is ElmTimeoutException ? _silent + 1 : 0;
            }
        }
        if (what.Length > 0)
        {
            _missing.Add(what);
        }
        return default;
    }
}
