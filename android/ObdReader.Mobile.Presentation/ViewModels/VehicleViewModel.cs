using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Elm;
using ObdReader.Core.Obd;
using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Presentation.ViewModels;

public sealed record MonitorRow(string Name, bool IsReady)
{
    public string State => IsReady ? "Listo" : "Falta";
}

public sealed record FreezeRow(string Name, string Value, string Unit);

/// <param name="Note">Aclaración, si hace falta.</param>
public sealed record VehicleFact(string Name, string Value, string Note = "")
{
    public bool HasNote => Note.Length > 0;
}

public sealed partial class VehicleViewModel : SessionViewModel
{
    private const string NoVin = "—";
    private const string NotRead = "Sin leer todavía.";
    private const int VinLength = 17;

    private readonly IClipboardService _clipboard;

    public VehicleViewModel(ObdSession session, IClipboardService clipboard) : base(session)
    {
        _clipboard = clipboard;
        session.Connected += Reset;
    }

    public ObservableCollection<MonitorRow> Monitors { get; } = [];

    public ObservableCollection<FreezeRow> FreezeFrame { get; } = [];

    /// <summary>Contadores desde el último borrado de códigos, y otros datos fijos.</summary>
    public ObservableCollection<VehicleFact> Facts { get; } = [];

    [ObservableProperty]
    public partial string FactsNote { get; private set; } = NotRead;

    [ObservableProperty]
    public partial string Vin { get; private set; } = NoVin;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyVinCommand))]
    public partial bool HasVin { get; private set; }

    /// <summary>Aviso si el VIN no trae los 17 caracteres. Vacío si está completo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVinNote))]
    public partial string VinNote { get; private set; } = string.Empty;

    public bool HasVinNote => VinNote.Length > 0;

    /// <summary>Hay monitores que mostrar (encabezado de la tabla).</summary>
    [ObservableProperty]
    public partial bool HasMonitors { get; private set; }

    /// <summary>"6 de 7 listos".</summary>
    [ObservableProperty]
    public partial string MonitorCount { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string MonitorSummary { get; private set; } = NotRead;

    [ObservableProperty]
    public partial string FreezeFrameDtc { get; private set; } = NotRead;

    protected override IEnumerable<IRelayCommand> SessionCommands => [ReadInfoCommand, ReadFreezeFrameCommand];

    [RelayCommand(CanExecute = nameof(CanUseAdapter))]
    private Task ReadInfoAsync() => Session.RunAsync("Leyendo información del vehículo…", async () =>
    {
        string? vin = await Session.UseAsync(c => c.ReadVinAsync());
        Vin = vin ?? "(el vehículo no reporta VIN por OBD)";
        HasVin = vin is not null;
        VinNote = ProblemOf(vin);

        var status = await Session.UseAsync(c => c.ReadMonitorStatusAsync());
        Monitors.Clear();
        if (status is null)
        {
            MonitorSummary = "La ECU no respondió el estado de monitores.";
        }
        else if (!status.Monitors.Any(m => m.Available))
        {
            // Todo en ceros: tampoco se sabe si es de chispa o diésel, así que no se dice.
            MonitorSummary = $"{status.Summary}   ·   Este vehículo no reporta monitores   ·   ECU {status.Ecu}";
        }
        else
        {
            MonitorSummary = $"{status.Summary}   ·   Encendido por {status.IgnitionType}   ·   ECU {status.Ecu}";
            foreach (var m in status.Monitors.Where(m => m.Available))
            {
                Monitors.Add(new MonitorRow(m.Name, m.Complete));
            }
        }
        MonitorCount = Monitors.Count == 0 ? string.Empty : $"{Monitors.Count(m => m.IsReady)} de {Monitors.Count} listos";
        HasMonitors = Monitors.Count > 0;
        await ReadFactsAsync();
        await Session.RefreshVoltageAsync();
        return "Información del vehículo actualizada.";
    });

    /// <summary>Qué le falta a un VIN. Vacío si está completo, o si no hay.</summary>
    internal static string ProblemOf(string? vin) => vin is null || vin.Length == VinLength
        ? string.Empty
        : $"Incompleto: llegaron {vin.Length} de {VinLength} caracteres. Hay autos cuya computadora no lo tiene bien grabado; el correcto es el de la tarjeta de circulación.";

    private async Task ReadFactsAsync()
    {
        Facts.Clear();
        FactsNote = NotRead;
        foreach (var fact in await ReadFactsAsync(Session))
        {
            Facts.Add(fact);
        }
        FactsNote = Facts.Count > 0 ? "\"El borrado\" es la última vez que un escáner borró los códigos de falla." : "Este vehículo no reporta estos datos.";
    }

    /// <summary>Los contadores que dé el vehículo. Los que no conteste no van.</summary>
    internal static async Task<IReadOnlyList<VehicleFact>> ReadFactsAsync(ObdSession session)
    {
        const string AtTop = "Es el tope del contador: ya no sube más. Puede ser real, si hace mucho que no se borran códigos, o que la computadora no lo use.";
        var facts = new List<VehicleFact>();
        int silent = 0;
        foreach (int pid in new[] { 0x30, 0x31, 0x21, 0x4D, 0x1C })
        {
            if (silent == 2)
            {
                break;  // el adaptador se quedó mudo: cada pregunta más serían varios segundos de espera
            }
            PidReading? reading;
            try
            {
                reading = (await session.UseAsync(c => c.ReadPidAsync(pid))).FirstOrDefault();
                silent = 0;
            }
            catch (Exception ex) when (ex is ObdException or ElmTimeoutException)
            {
                silent = ex is ElmTimeoutException ? silent + 1 : 0;
                continue;  // ese dato no; los demás sí
            }
            VehicleFact? fact = (pid, reading?.Value) switch
            {
                (0x30, 255) => new("Arranques en frío desde el borrado", "255 o más", AtTop),
                (0x30, { } count) => new("Arranques en frío desde el borrado", $"{count:0}"),
                (0x31, 65535) => new("Distancia desde el borrado", "65,535 km o más", AtTop),
                (0x31, { } km) => new("Distancia desde el borrado", Kilometers(km)),
                (0x21, { } km) => new("Recorrido con la luz de falla encendida", Kilometers(km)),
                (0x4D, { } minutes) => new("Tiempo con la luz de falla encendida", minutes < 60 ? $"{minutes:0} min" : $"{Math.Floor(minutes / 60):0} h {minutes % 60:0} min"),
                (0x1C, _) when reading is { Display.Length: > 0 } => new("Norma que declara cumplir", reading.Display, "Es lo que dice su computadora. Aun así contesta lo que la app le pregunta."),
                _ => null,
            };
            if (fact is not null)
            {
                facts.Add(fact);
            }
        }
        if (facts.Count > 1 && facts[0].Note == facts[1].Note)
        {
            facts[0] = facts[0] with { Note = string.Empty };  // los dos en su tope: se explica una vez
        }
        return facts;
    }

    private static string Kilometers(double km) => km.ToString("#,0", CultureInfo.InvariantCulture) + " km";

    [RelayCommand(CanExecute = nameof(CanUseAdapter))]
    private Task ReadFreezeFrameAsync() => Session.RunAsync("Leyendo freeze frame…", async () =>
    {
        var frame = await Session.UseAsync(c => c.ReadFreezeFrameAsync());
        FreezeFrame.Clear();
        if (frame?.DtcCode is null)
        {
            FreezeFrameDtc = "No hay freeze frame guardado.";
        }
        else
        {
            FreezeFrameDtc = $"Guardado por el código {frame.DtcCode}: {frame.DtcDescription}  (ECU {frame.Ecu})";
            foreach (var r in frame.Readings)
            {
                FreezeFrame.Add(new FreezeRow(r.Name, r.Display, r.Unit));
            }
        }
        return "Freeze frame leído.";
    });

    [RelayCommand(CanExecute = nameof(HasVin))]
    private Task CopyVinAsync() => _clipboard.SetTextAsync(Vin);

    private void Reset()
    {
        Vin = NoVin;
        HasVin = HasMonitors = false;
        VinNote = MonitorCount = string.Empty;
        MonitorSummary = FreezeFrameDtc = FactsNote = NotRead;
        Facts.Clear();
        Monitors.Clear();
        FreezeFrame.Clear();
    }
}
