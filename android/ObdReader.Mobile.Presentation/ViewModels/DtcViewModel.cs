using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Elm;
using ObdReader.Core.Obd;
using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Presentation.ViewModels;

public sealed record DtcTag(string Text, bool IsConfirmed);

/// <summary>Un código con todos sus estados: el mismo puede estar confirmado y, a la vez, ser permanente.</summary>
public sealed record DtcCard(string Code, string Description, string Ecu, IReadOnlyList<DtcTag> Tags);

public enum DtcState
{
    NotRead,
    NoFaults,
    Faults,

    /// <summary>El vehículo no contestó, contestó a medias o se contradice: no se puede afirmar que no haya fallas.</summary>
    Unknown,
}

/// <param name="Count">Cuántos se leyeron, contando aparte cada estado del mismo código.</param>
/// <param name="Status">La luz de falla y los monitores. null si no se supo.</param>
public sealed record DtcResult(DtcState State, string Headline, string Detail, IReadOnlyList<DtcCard> Cards, int Count, MonitorStatus? Status);

public sealed partial class DtcViewModel : SessionViewModel
{
    private const string NotReadHeadline = "Códigos sin leer";
    private const string NotReadDetail = "Toca Leer códigos para preguntarle a la computadora del auto si guardó alguna falla.";

    private readonly IDialogService _dialogs;

    public DtcViewModel(ObdSession session, IDialogService dialogs) : base(session)
    {
        _dialogs = dialogs;
        session.Connected += Reset;
    }

    [ObservableProperty]
    public partial IReadOnlyList<DtcCard> Cards { get; private set; } = [];

    [ObservableProperty]
    public partial DtcState State { get; private set; }

    /// <summary>Lo principal en una frase: "Luz de falla encendida", "Sin códigos de falla"…</summary>
    [ObservableProperty]
    public partial string Headline { get; private set; } = NotReadHeadline;

    [ObservableProperty]
    public partial string Detail { get; private set; } = NotReadDetail;

    protected override IEnumerable<IRelayCommand> SessionCommands => [ReadCommand, ClearCommand];

    [RelayCommand(CanExecute = nameof(CanUseAdapter))]
    private Task ReadAsync() => Session.RunAsync("Leyendo códigos de falla…", RefreshAsync);

    /// <summary>Solo con el simulador: con un vehículo real la app no borra nada (spec §2b).</summary>
    private bool CanClear => CanUseAdapter && !Session.IsReadOnly;

    [RelayCommand(CanExecute = nameof(CanClear))]
    private async Task ClearAsync()
    {
        bool confirmed = await _dialogs.ConfirmAsync(
            "Borrar códigos",
            "¿Borrar los códigos de falla?\n\n" +
            "Esto apaga la luz MIL, borra el freeze frame y reinicia los monitores de readiness " +
            "(el auto no pasará una verificación de emisiones hasta completar sus ciclos de manejo).\n\n" +
            "Hazlo con la llave en ON y el motor APAGADO.",
            accept: "Sí",
            cancel: "No");
        if (!confirmed || !CanClear)
        {
            return;
        }
        await Session.RunAsync("Borrando códigos…", async () =>
        {
            string result;
            try
            {
                bool cleared = await Session.UseAsync(c => c.ClearDtcsAsync());
                result = cleared ? "Códigos borrados." : "La ECU no confirmó el borrado (¿motor encendido?).";
            }
            catch (Exception ex) when (ex is ElmTimeoutException or ObdException)
            {
                // La ECU pudo borrar aunque la respuesta se perdiera: se vuelve a leer para mostrar lo que quedó.
                result = $"No se pudo confirmar el borrado: {ex.Message}";
                Session.Log.Append("ERROR", ex.Message);
            }
            return $"{result} {await RefreshAsync()}";
        });
    }

    private void Reset()
    {
        Cards = [];
        Show(DtcState.NotRead, NotReadHeadline, NotReadDetail);
    }

    private async Task<string> RefreshAsync()
    {
        Reset();  // si esta lectura falla, que no quede en pantalla el "Sin códigos de falla" de la anterior
        var result = await ReadAsync(Session);
        Cards = result.Cards;
        Show(result.State, result.Headline, result.Detail);
        return result.State switch
        {
            DtcState.NoFaults => "Sin códigos de falla.",
            DtcState.Faults => $"Se encontraron {result.Count} código(s).",
            _ => $"{result.Headline}. {result.Detail}",
        };
    }

    private void Show(DtcState state, string headline, string detail) => (State, Headline, Detail) = (state, headline, detail);

    /// <summary>Lee los códigos y la luz de falla, y dice qué significan juntos.</summary>
    internal static async Task<DtcResult> ReadAsync(ObdSession session)
    {
        var dtcs = await session.UseAsync(c => c.ReadDtcsAsync());
        MonitorStatus? status = null;
        try
        {
            status = await session.UseAsync(c => c.ReadMonitorStatusAsync());
        }
        catch (Exception ex) when (dtcs.Count > 0 && ex is (ElmTimeoutException or ObdException))
        {
            session.Log.Append("ERROR", ex.Message);  // los códigos ya leídos se muestran, aunque no se sepa de la luz
        }
        DtcCard[] cards = [.. dtcs.OrderBy(d => d.Kind).ThenBy(d => d.Code).GroupBy(d => (d.Code, d.Ecu)).Select(g => new DtcCard(
            g.Key.Code, g.First().Description, g.Key.Ecu, [.. g.Select(d => d.Kind).Distinct().Select(k => new DtcTag(KindName(k), k == DtcKind.Confirmed))]))];
        DtcResult Result(DtcState state, string headline, string detail) => new(state, headline, detail, cards, dtcs.Count, status);

        // "No contestó" no es lo mismo que "no hay códigos": decir lo segundo cuando pasó lo primero sería engañoso.
        int confirmed = dtcs.Count(d => d.Kind == DtcKind.Confirmed);
        if (status is null && dtcs.Count == 0)
        {
            return Result(DtcState.Unknown, "No se sabe si hay códigos", "La computadora del auto no contestó a la consulta de estado. Vuelve a leer.");
        }
        if (status is not null && status.DtcCount > confirmed)
        {
            return Result(DtcState.Unknown, "Lectura incompleta",
                $"La computadora del auto reporta {status.DtcCount} código(s) confirmado(s) y solo se leyeron {confirmed}. Vuelve a leer.");
        }
        if (status?.MilOn == true && dtcs.Count == 0)
        {
            return Result(DtcState.Unknown, "Luz de falla encendida",
                "Pero la computadora no reporta ningún código. Vuelve a leer; si sigue igual, hace falta un escáner que lea los otros módulos.");
        }
        if (dtcs.Count == 0)
        {
            return Result(DtcState.NoFaults, "Sin códigos de falla", "La computadora del auto contestó y reporta 0 códigos. La luz de falla está apagada.");
        }
        int confirmedCards = cards.Count(c => c.Tags.Any(t => t.IsConfirmed));
        string count = $"{(cards.Length == 1 ? "1 falla" : $"{cards.Length} fallas")}; {(confirmedCards == 1 ? "1 está confirmada" : $"{confirmedCards} están confirmadas")}";
        return Result(
            DtcState.Faults,
            status is null ? "Hay códigos de falla" : status.MilOn ? "Luz de falla encendida" : "Luz de falla apagada",
            status is null ? $"{count}. No se sabe si la luz de falla está encendida." : count);
    }

    private static string KindName(DtcKind kind) => kind switch
    {
        DtcKind.Confirmed => "Confirmado",
        DtcKind.Pending => "Pendiente",
        DtcKind.Permanent => "Permanente",
        _ => kind.ToString(),
    };
}
