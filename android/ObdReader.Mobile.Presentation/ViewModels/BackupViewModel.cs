using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using ObdReader.Mobile.Presentation.Backup;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Presentation.ViewModels;

/// <summary>Más → Respaldo: guardar todo en un archivo y recuperarlo.</summary>
public sealed partial class BackupViewModel(
    BackupService service, ObdSession session, DrivingComputer driving, IBackupFiles files, IDialogService dialogs, TrafficLog log, TimeProvider clock) : ObservableObject
{
    [ObservableProperty]
    public partial string Message { get; private set; } = string.Empty;

    [RelayCommand]
    private async Task SaveAsync()
    {
        Message = string.Empty;
        try
        {
            if (!driving.IsApart)
            {
                driving.Save();  // lo del viaje en curso, hasta ahora
            }
            BackupInfo? info = null;
            string name = $"lector-obd2-{TimeZoneInfo.ConvertTime(clock.GetUtcNow(), clock.LocalTimeZone):yyyyMMdd-HHmmss}.zip";
            string place = await files.SaveAsync(name, stream => info = service.Create(stream));
            Message = $"Listo: {Describe(info!)}. Quedó en {place} como {name}.";
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log.Append("ERROR", $"No se pudo guardar el respaldo: {ex.Message}");
            Message = "No se pudo guardar el respaldo. Revisa que haya espacio; el detalle está en Registro.";
        }
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        Message = string.Empty;
        if (session.IsLiveRunning)
        {
            Message = "Primero detén la lectura en En vivo.";
            return;
        }
        try
        {
            using var file = await files.PickAsync();
            if (file is null)
            {
                return;
            }
            var (info, problem) = service.Prepare(file);
            if (info is null)
            {
                Message = problem;
                return;
            }
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(info.Date, clock.LocalTimeZone).DateTime);
            if (!await dialogs.ConfirmAsync(
                    "Recuperar un respaldo",
                    $"Es del {TripPeriods.LongDay(date, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), clock.LocalTimeZone).DateTime))} y trae {Describe(info)}. Reemplaza todo lo que hay ahora en la app, que se pierde. Al terminar, la app se vuelve a abrir sola.",
                    accept: "Reemplazar", cancel: "Cancelar"))
            {
                service.Discard();
                return;
            }
            service.Accept();
            files.Restart();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log.Append("ERROR", $"No se pudo leer el respaldo: {ex.Message}");
            Message = "No se pudo leer ese archivo. No se cambió nada.";
        }
    }

    private static string Describe(BackupInfo info) =>
        $"{Count(info.Trips, "viaje", "viajes")}{(info.Services > 0 ? "," : " y")} {Count(info.Fills, "llenado", "llenados")}{(info.Services > 0 ? $" y {Count(info.Services, "mantenimiento", "mantenimientos")}" : string.Empty)}{(info.HasRoutes ? ", con sus rutas" : string.Empty)}";

    private static string Count(int number, string one, string many) => number == 1 ? $"1 {one}" : $"{number} {many}";
}
