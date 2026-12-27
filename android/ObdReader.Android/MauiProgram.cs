using Microsoft.Maui.Handlers;
using ObdReader.Mobile.Presentation;
using ObdReader.Mobile.Presentation.Backup;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.Upkeep;
using ObdReader.Mobile.Presentation.ViewModels;
using ObdReader.Mobile.Navigation;
using ObdReader.Mobile.Services;
using ObdReader.Mobile.Views;

namespace ObdReader.Mobile;

public static class MauiProgram
{
    // Un clon Bluetooth típico contesta 5–15 consultas por segundo: el simulador lleva el mismo ritmo, y así se ven
    // el progreso y el botón Cancelar como con un adaptador real.
    private static readonly TimeSpan SimulatorDelay = TimeSpan.FromMilliseconds(70);

    public static MauiApp CreateMauiApp()
    {
        // Antes que nada: si el usuario aceptó recuperar un respaldo, sus datos se ponen en su lugar cuando nadie los ha abierto.
        string folder = FileSystem.AppDataDirectory;
        BackupService.ApplyAccepted(folder, new MauiSettingsStore());
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<AppShell, BottomTabsShellRenderer>());
        // Sin la raya de Android debajo: estos campos ya van dentro de una tarjeta.
        PickerHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) => handler.PlatformView.Background = null);
        EntryHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) => handler.PlatformView.Background = null);
        EditorHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) => handler.PlatformView.Background = null);
        DatePickerHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) => handler.PlatformView.Background = null);
        TimePickerHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) => handler.PlatformView.Background = null);
        builder.ConfigureFonts(fonts =>
        {
            fonts.AddFont("Barlow-Regular.ttf", "Barlow");
            fonts.AddFont("Barlow-Medium.ttf", "BarlowMedium");
            fonts.AddFont("Barlow-SemiBold.ttf", "BarlowSemiBold");
            fonts.AddFont("BarlowSemiCondensed-SemiBold.ttf", "BarlowNumbers");
        });

        builder.Services.AddSingleton<IUiDispatcher, MauiUiDispatcher>();
        builder.Services.AddSingleton<IDialogService, MauiDialogService>();
        builder.Services.AddSingleton<IClipboardService, MauiClipboardService>();
        builder.Services.AddSingleton<MauiScreenService>();
        builder.Services.AddSingleton<IScreenService>(services => services.GetRequiredService<MauiScreenService>());
        builder.Services.AddSingleton<IShareService, MauiShareService>();
        builder.Services.AddSingleton<ISettingsStore, MauiSettingsStore>();
        builder.Services.AddSingleton<AppSettings>();
        builder.Services.AddSingleton(TimeProvider.System);
        // Un nombre genérico: si no, Android manda el modelo del teléfono y su versión.
        var web = new HttpClient { Timeout = TimeSpan.FromSeconds(15), DefaultRequestHeaders = { { "User-Agent", "Mozilla/5.0 (Android)" } } };
        builder.Services.AddSingleton<IFuelPriceSource>(new LivingInGuatemalaPrices(web));
        builder.Services.AddSingleton<AndroidBluetooth>();
        builder.Services.AddSingleton<IBluetoothDiscovery>(services => services.GetRequiredService<AndroidBluetooth>());
        builder.Services.AddSingleton<IBluetoothPermission>(services => services.GetRequiredService<AndroidBluetooth>());
        builder.Services.AddSingleton<ITransportFactory>(new AndroidTransportFactory(new SimulatorTransportFactory(SimulatorDelay)));
        builder.Services.AddSingleton(new AppDetails(
            AppInfo.Current.VersionString,
            $"Android {DeviceInfo.Current.VersionString} ({DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model})"));

        // La sesión y los ViewModels viven tanto como la app: Android puede recrear la ventana sin perder la conexión.
        builder.Services.AddSingleton<TrafficLog>();
        builder.Services.AddSingleton<ObdSession>();
        builder.Services.AddSingleton(new TripStore(Path.Combine(folder, BackupService.TripsFile)));
        builder.Services.AddSingleton<TripRecorder>();
        builder.Services.AddSingleton(new RouteStore(Path.Combine(folder, BackupService.RoutesFile)));  // aparte: no va en el respaldo
        builder.Services.AddSingleton<ILocationSource, AndroidLocation>();
        builder.Services.AddSingleton<RouteRecorder>();
        builder.Services.AddSingleton<DrivingComputer>();
        builder.Services.AddSingleton<IReceiptReader, AndroidReceiptReader>();
        builder.Services.AddSingleton<FuelViewModel>();
        builder.Services.AddSingleton<IReportFile, AndroidReportFile>();
        builder.Services.AddSingleton<ReportViewModel>();
        builder.Services.AddSingleton<IUpkeepNotifier, AndroidUpkeepNotifier>();
        builder.Services.AddSingleton<UpkeepBook>();
        builder.Services.AddSingleton<UpkeepReminder>();
        builder.Services.AddSingleton<UpkeepViewModel>();
        builder.Services.AddSingleton<IBackgroundReading, AndroidBackgroundReading>();
        builder.Services.AddSingleton<LiveReader>();
        builder.Services.AddSingleton<CarDashboard>();
        builder.Services.AddSingleton<CarViewModel>();
        builder.Services.AddSingleton<IBackupFiles, AndroidBackupFiles>();
        builder.Services.AddSingleton(services => new BackupService(
            services.GetRequiredService<AppSettings>(), services.GetRequiredService<TripStore>(), services.GetRequiredService<RouteStore>(), folder,
            AppInfo.Current.VersionString, TimeProvider.System));
        builder.Services.AddSingleton<BackupViewModel>();
        builder.Services.AddSingleton<ConnectionViewModel>();
        builder.Services.AddSingleton<DtcViewModel>();
        builder.Services.AddSingleton<LiveDataViewModel>();
        builder.Services.AddSingleton<TripsViewModel>();
        builder.Services.AddSingleton<VehicleViewModel>();
        builder.Services.AddSingleton<TerminalViewModel>();
        builder.Services.AddSingleton<LogViewModel>();

        // Las páginas se crean de nuevo con cada ventana: una página no puede estar en dos.
        builder.Services.AddTransient<ConnectionPage>();
        builder.Services.AddTransient<DtcPage>();
        builder.Services.AddTransient<LiveDataPage>();
        builder.Services.AddTransient<VehiclePage>();
        builder.Services.AddTransient<MorePage>();
        builder.Services.AddTransient<FuelPage>();
        Routing.RegisterRoute(FuelPage.Route, typeof(FuelPage));
        builder.Services.AddTransient<FillPage>();
        Routing.RegisterRoute(FillPage.Route, typeof(FillPage));
        builder.Services.AddTransient<TripsPage>();
        Routing.RegisterRoute(TripsPage.Route, typeof(TripsPage));
        builder.Services.AddTransient<TripPage>();
        Routing.RegisterRoute(TripPage.Route, typeof(TripPage));
        builder.Services.AddTransient<UpkeepPage>();
        Routing.RegisterRoute(UpkeepPage.Route, typeof(UpkeepPage));
        builder.Services.AddTransient<UpkeepItemPage>();
        Routing.RegisterRoute(UpkeepItemPage.Route, typeof(UpkeepItemPage));
        builder.Services.AddTransient<ServicePage>();
        Routing.RegisterRoute(ServicePage.Route, typeof(ServicePage));
        builder.Services.AddTransient<ReportPage>();
        Routing.RegisterRoute(ReportPage.Route, typeof(ReportPage));

        return builder.Build();
    }
}
