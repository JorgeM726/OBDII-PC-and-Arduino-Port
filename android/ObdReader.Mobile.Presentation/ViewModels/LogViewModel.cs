using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Presentation.ViewModels;

/// <summary>
/// Pestaña Registro. La lectura en vivo produce decenas de líneas por segundo, así que la pantalla se actualiza por
/// lotes y solo mientras está a la vista (<see cref="IsActive"/>); el registro completo sigue en <see cref="TrafficLog"/>.
/// </summary>
public sealed partial class LogViewModel : ObservableObject
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(200);

    private readonly TrafficLog _log;
    private readonly IUiDispatcher _ui;
    private readonly IDialogService _dialogs;
    private readonly IShareService _share;
    private readonly AppDetails _app;
    private long _position;
    private int _refreshPending;

    public LogViewModel(ObdSession session, IUiDispatcher ui, IDialogService dialogs, IShareService share, AppDetails app)
    {
        _dialogs = dialogs;
        _share = share;
        _app = app;
        Session = session;
        _log = session.Log;
        _ui = ui;
        _log.Appended += ScheduleRefresh;
    }

    public ObdSession Session { get; }

    [ObservableProperty]
    public partial ObservableCollection<string> Lines { get; private set; } = [];

    /// <summary>true mientras la pestaña está a la vista. Al activarse se pone al día de una sola vez.</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    partial void OnIsActiveChanged(bool value)
    {
        if (value)
        {
            (var lines, _position) = _log.ReadFrom(0);
            Lines = new ObservableCollection<string>(lines);
        }
    }

    [RelayCommand]
    private void Clear()
    {
        _log.Clear();
        Lines = [];
    }

    /// <summary>Comparte el registro como archivo. Si trae el VIN, pregunta; cerrar la pregunta lo deja oculto.</summary>
    [RelayCommand]
    private async Task ShareAsync()
    {
        var (lines, _) = _log.ReadFrom(0);
        bool includeVin = LogExport.ContainsVin(lines) && await _dialogs.ConfirmAsync(
            "Compartir registro",
            "El registro puede traer el VIN del vehículo, que lo identifica. ¿Quieres incluirlo en el archivo?",
            accept: "Incluir VIN",
            cancel: "Ocultar VIN");
        var now = DateTime.Now;
        try
        {
            await _share.ShareTextFileAsync("Registro del lector OBD2", LogExport.FileName(now), LogExport.Build(Session, lines, includeVin, _app, now));
        }
        catch (Exception ex)
        {
            _log.Append("ERROR", $"No se pudo compartir el registro: {ex.Message}");
        }
    }

    // Puede llegar desde cualquier hilo.
    private void ScheduleRefresh()
    {
        if (Interlocked.Exchange(ref _refreshPending, 1) == 0)
        {
            _ = RefreshLaterAsync();
        }
    }

    private async Task RefreshLaterAsync()
    {
        await Task.Delay(RefreshInterval).ConfigureAwait(false);
        Volatile.Write(ref _refreshPending, 0);
        _ui.Post(Refresh);
    }

    private void Refresh()
    {
        if (!IsActive)
        {
            return;
        }
        (var lines, _position) = _log.ReadFrom(_position);
        foreach (string line in lines)
        {
            Lines.Add(line);
        }
        while (Lines.Count > TrafficLog.MaxLines)
        {
            Lines.RemoveAt(0);
        }
    }
}
