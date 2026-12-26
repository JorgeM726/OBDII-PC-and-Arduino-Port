using Android.Content;
using Android.Locations;
using Android.OS;
using ObdReader.Mobile.Presentation.Services;
using Location = Android.Locations.Location;

namespace ObdReader.Mobile.Services;

/// <summary>El GPS del teléfono, directo de Android: sin los servicios de Google, que comparten la posición para afinarla.</summary>
public sealed class AndroidLocation : Java.Lang.Object, ILocationListener, ILocationSource
{
    private readonly LocationManager? _manager = (LocationManager?)Platform.AppContext.GetSystemService(Context.LocationService);
    private bool _running;

    public event Action<GeoFix>? Moved;

    public bool IsAllowed => Platform.AppContext.CheckSelfPermission(Android.Manifest.Permission.AccessFineLocation) == Android.Content.PM.Permission.Granted;

    public async Task<bool> RequestAsync()
    {
        await Permissions.RequestAsync<PreciseLocation>();
        return IsAllowed;  // también se puede dar solo la aproximada, y con esa no se dibuja una ruta
    }

    public void SetRunning(bool running)
    {
        running &= IsAllowed && _manager is not null;
        LiveReadingService.UseLocation(Platform.AppContext, running);
        if (running == _running)
        {
            return;
        }
        _running = running;
        if (!running)
        {
            _manager!.RemoveUpdates(this);
            return;
        }
        try
        {
            _manager!.RequestLocationUpdates(LocationManager.GpsProvider, 1000, 0, this, Looper.MainLooper);
        }
        catch (Java.Lang.RuntimeException)
        {
            _running = false;  // sin GPS, o se quitó el permiso: el viaje se guarda sin ruta
        }
    }

    public void OnLocationChanged(Location location) =>
        Moved?.Invoke(new GeoFix(location.Latitude, location.Longitude, location.HasSpeed ? location.Speed * 3.6 : null, location.HasAccuracy ? location.Accuracy : double.MaxValue));

    public void OnProviderDisabled(string provider)
    {
    }

    public void OnProviderEnabled(string provider)
    {
    }

    public void OnStatusChanged(string? provider, Availability status, Bundle? extras)
    {
    }

    private sealed class PreciseLocation : Permissions.BasePlatformPermission
    {
        // Android 12 en adelante exige pedir las dos juntas.
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            [(Android.Manifest.Permission.AccessFineLocation, true), (Android.Manifest.Permission.AccessCoarseLocation, true)];
    }
}
