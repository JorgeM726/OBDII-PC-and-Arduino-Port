using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using System.Runtime.Versioning;
using ObdReader.Mobile.Presentation;
using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Services;

/// <summary>
/// Servicio en primer plano de Android: con él, la lectura sigue aunque el teléfono esté bloqueado o haya otra app al frente. Muestra una
/// notificación fija con el botón Detener.
/// </summary>
[Service(Name = "io.github.jorgem726.obdreader.LiveReadingService", Exported = false, ForegroundServiceType = ForegroundService.TypeConnectedDevice | ForegroundService.TypeLocation)]
public sealed class LiveReadingService : Service
{
    private const string Channel = "lectura";
    private const string StopAction = "detener";
    private const int NotificationId = 1;

    // Los usa solo el hilo principal.
    private static bool _wanted, _started, _location;

    private PowerManager.WakeLock? _awake;

    /// <summary>
    /// Android cierra la app si el servicio se detiene antes de haber mostrado su notificación. Si la lectura se corta apenas empezar, se detiene
    /// solo en cuanto la muestra.
    /// </summary>
    public static void SetRunning(Context context, bool running)
    {
        _wanted = running;
        var intent = new Intent(context, typeof(LiveReadingService));
        if (running)
        {
            context.StartForegroundService(intent);
        }
        else if (_started)
        {
            context.StopService(intent);
        }
    }

    /// <summary>La ruta se está guardando: sin decirlo, Android corta el GPS al bloquear el teléfono.</summary>
    public static void UseLocation(Context context, bool location)
    {
        bool changed = _location != location;
        _location = location;
        if (changed && _started && _wanted)
        {
            try
            {
                context.StartForegroundService(new Intent(context, typeof(LiveReadingService)));  // se encendió a medio viaje
            }
            catch (Java.Lang.RuntimeException)
            {
                // Desde segundo plano no siempre deja: la ruta se guarda con la app a la vista.
            }
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == StopAction)
        {
            IPlatformApplication.Current?.Services.GetService<ObdSession>()?.StopLive();
            return StartCommandResult.NotSticky;
        }
        var notification = Build();
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            Show(notification);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }
        _started = true;
        if (!_wanted)
        {
            StopSelf();
        }
        else if (_awake is null)
        {
            _awake = ((PowerManager)GetSystemService(PowerService)!).NewWakeLock(WakeLockFlags.Partial, "ObdReader:lectura")!;
            _awake.Acquire(12 * 60 * 60 * 1000);  // con límite, por si algo impidiera soltarlo
        }
        return StartCommandResult.NotSticky;  // sin la app no hay nada que leer
    }

    [SupportedOSPlatform("android29.0")]
    private void Show(Notification notification)
    {
        if (_location)
        {
            try
            {
                StartForeground(NotificationId, notification, ForegroundService.TypeConnectedDevice | ForegroundService.TypeLocation);
                return;
            }
            catch (Java.Lang.RuntimeException)
            {
                // Empezado desde el auto, Android puede negar la ubicación. La lectura importa más: sigue sin ella.
            }
        }
        StartForeground(NotificationId, notification, ForegroundService.TypeConnectedDevice);
    }

    public override void OnDestroy()
    {
        _started = false;
        if (_awake is { IsHeld: true })
        {
            _awake.Release();
        }
        _awake = null;
        base.OnDestroy();
    }

    private Notification Build()
    {
        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        manager.CreateNotificationChannel(new NotificationChannel(Channel, "Lectura en vivo", NotificationImportance.Low));
        const PendingIntentFlags Flags = PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent;
        var stop = PendingIntent.GetService(this, 1, new Intent(this, typeof(LiveReadingService)).SetAction(StopAction), Flags);
        var open = PendingIntent.GetActivity(this, 0, PackageManager!.GetLaunchIntentForPackage(PackageName!), Flags);
        return new Notification.Builder(this, Channel)
            .SetContentTitle("Leyendo el auto")!
            .SetContentText("Solo lectura. Sigue aunque bloquees el teléfono.")!
            .SetSmallIcon(Resource.Drawable.ic_reading)!
            .SetContentIntent(open)!
            .SetOngoing(true)!
            .AddAction(new Notification.Action.Builder(null, "Detener", stop).Build())!
            .Build()!;
    }
}

public sealed class AndroidBackgroundReading(TrafficLog log) : IBackgroundReading
{
    private const string Asked = "notifications.asked";

    public void SetRunning(bool running)
    {
        var context = Platform.AppContext;
        if (!running)
        {
            LiveReadingService.SetRunning(context, false);
            return;
        }
        AskForNotifications();
        // Este servicio es para un dispositivo conectado: sin permiso de Bluetooth (solo pasa con el simulador), Android cerraría la app.
        if (OperatingSystem.IsAndroidVersionAtLeast(31) && context.CheckSelfPermission(Android.Manifest.Permission.BluetoothConnect) != Permission.Granted)
        {
            return;
        }
        try
        {
            LiveReadingService.SetRunning(context, true);
        }
        catch (Java.Lang.RuntimeException ex)
        {
            // Android no siempre deja empezarlo desde el auto. Se lee igual: ahí, Android Auto mantiene viva la app.
            log.Append("INFO", $"La lectura no puede seguir en segundo plano: {ex.Message}");
        }
    }

    /// <summary>Sin este permiso el servicio funciona, pero su notificación no se ve. Se pide una sola vez, con la app a la vista.</summary>
    private static void AskForNotifications()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && Platform.CurrentActivity is { HasWindowFocus: true } activity && !Preferences.Default.Get(Asked, false) &&
            activity.CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            Preferences.Default.Set(Asked, true);
            activity.RequestPermissions([Android.Manifest.Permission.PostNotifications], 33);
        }
    }
}
