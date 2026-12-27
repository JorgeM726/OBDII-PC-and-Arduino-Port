using Android.App;
using Android.Content;
using Android.Content.PM;
using AndroidX.Car.App;
using AndroidX.Car.App.Validation;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Upkeep;

namespace ObdReader.Mobile.Car;

/// <summary>
/// La puerta de entrada de Android Auto. Va como app de navegación porque es la única clase de app a la que Google le deja dibujar su
/// propia pantalla (docs/ANDROID.md §10.1).
/// </summary>
[Service(Name = "io.github.jorgem726.obdreader.CarDashboardService", Exported = true, Label = CarDashboardService.AppName)]
[IntentFilter(["androidx.car.app.CarAppService"], Categories = ["androidx.car.app.category.NAVIGATION"])]
public sealed class CarDashboardService : CarAppService
{
#if DEV_APP
    internal const string AppName = "Lector OBD2 (dev)";  // para distinguirla en el radio de la publicada
#else
    internal const string AppName = "Lector OBD2";
#endif

    public override HostValidator CreateHostValidator() =>
        (ApplicationInfo!.Flags & ApplicationInfoFlags.Debuggable) != 0
            ? HostValidator.AllowAllHostsValidator!
            : new HostValidator.Builder(ApplicationContext!).AddAllowedHosts(Resource.Array.hosts_allowlist_sample)!.Build()!;

    public override Session OnCreateSession() => new DashboardSession();

    private sealed class DashboardSession : Session
    {
        public override Screen OnCreateScreen(Intent? intent) => new CarDashboardScreen(
            CarContext!, IPlatformApplication.Current!.Services.GetRequiredService<CarDashboard>(), IPlatformApplication.Current.Services.GetRequiredService<UpkeepReminder>());
    }
}
