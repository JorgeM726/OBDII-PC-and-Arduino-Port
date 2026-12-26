using Android.App;
using Android.Content;
using Android.Content.PM;
using AndroidX.Car.App;
using AndroidX.Car.App.Validation;
using ObdReader.Mobile.Presentation.Driving;

namespace ObdReader.Mobile.Car;

/// <summary>
/// La puerta de entrada de Android Auto. Va como app de navegación porque es la única clase de app a la que Google le deja dibujar su
/// propia pantalla (docs/ANDROID.md §10.1).
/// </summary>
[Service(Name = "io.github.jorgem726.obdreader.CarDashboardService", Exported = true, Label = "Lector OBD2")]
[IntentFilter(["androidx.car.app.CarAppService"], Categories = ["androidx.car.app.category.NAVIGATION"])]
public sealed class CarDashboardService : CarAppService
{
    public override HostValidator CreateHostValidator() =>
        (ApplicationInfo!.Flags & ApplicationInfoFlags.Debuggable) != 0
            ? HostValidator.AllowAllHostsValidator!
            : new HostValidator.Builder(ApplicationContext!).AddAllowedHosts(Resource.Array.hosts_allowlist_sample)!.Build()!;

    public override Session OnCreateSession() => new DashboardSession();

    private sealed class DashboardSession : Session
    {
        public override Screen OnCreateScreen(Intent? intent) => new CarDashboardScreen(
            CarContext!, IPlatformApplication.Current!.Services.GetRequiredService<CarDashboard>());
    }
}
