using Android.App;
using Android.App.Job;
using Android.Content;
using AndroidX.Car.App;
using AndroidX.Car.App.Notification;
using AndroidX.Core.App;
using ObdReader.Mobile.Car;
using ObdReader.Mobile.Presentation;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Upkeep;

namespace ObdReader.Mobile.Services;

/// <summary>
/// El aviso de mantenimiento. Lleva la extensión de Android Auto: sin ella solo se vería en el teléfono (https://developer.android.com/training/cars/apps/navigation).
/// </summary>
public sealed class AndroidUpkeepNotifier(TrafficLog log) : IUpkeepNotifier
{
    /// <summary>Con esto el aviso abre Mantenimiento. No es la acción de abrir la app: con esa, Android la traería al frente sin decir qué se tocó.</summary>
    public const string OpenAction = "io.github.jorgem726.obdreader.MANTENIMIENTO";

    private const string Channel = "mantenimiento";
    private const int NotificationId = 2;
    private const string ShownDuring = "upkeep.shown-during";

    private static Context Context => Platform.AppContext;

    private static NotificationManager Manager => (NotificationManager)Context.GetSystemService(Context.NotificationService)!;

    public bool IsAllowed => Manager.AreNotificationsEnabled() && Manager.GetNotificationChannel(Channel) is not { Importance: NotificationImportance.None };

    public async Task RequestAsync()
    {
        if (!Manager.AreNotificationsEnabled() && OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            bool canAsk = Permissions.ShouldShowRationale<Permissions.PostNotifications>();
            if (await Permissions.RequestAsync<Permissions.PostNotifications>() == PermissionStatus.Granted || canAsk || Permissions.ShouldShowRationale<Permissions.PostNotifications>())
            {
                return;  // Android preguntó, y el usuario ya contestó
            }
        }
        if (!IsAllowed)
        {
            // Ya se negó, o se apagó en los ajustes: Android no lo vuelve a preguntar.
            Context.StartActivity(new Intent(Android.Provider.Settings.ActionAppNotificationSettings)
                .PutExtra(Android.Provider.Settings.ExtraAppPackage, Context.PackageName).AddFlags(ActivityFlags.NewTask));
        }
    }

    public void Show(UpkeepNotice notice, bool alert)
    {
        // Al reiniciar el teléfono, o al actualizar la app, los avisos los borra Android y no el usuario.
        string session = $"{Android.Provider.Settings.Global.GetInt(Context.ContentResolver, Android.Provider.Settings.Global.BootCount, 0)}/{Context.PackageManager?.GetPackageInfo(Context.PackageName!, 0)?.LastUpdateTime}";
        if (!alert && Manager.GetActiveNotifications()?.Any(n => n.Id == NotificationId) != true && Preferences.Default.Get(ShownDuring, string.Empty) == session)
        {
            return;  // lo quitó el usuario: no vuelve por un cambio de texto
        }
        Preferences.Default.Set(ShownDuring, session);
        Manager.CreateNotificationChannel(new NotificationChannel(Channel, "Mantenimiento", NotificationImportance.High) { Description = "Cuando toca una revisión o un cambio" });
        const PendingIntentFlags Flags = PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent;
        var open = PendingIntent.GetActivity(Context, NotificationId, new Intent(Context, typeof(MainActivity)).SetAction(OpenAction)
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop), Flags);  // si hay otra ventana encima, como la cámara, se cierra: no se abre la app dos veces
        var lines = new NotificationCompat.InboxStyle();
        foreach (string line in notice.Lines)
        {
            lines.AddLine(line);
        }
        var car = new CarAppExtender.Builder().SetImportance(alert ? NotificationManagerCompat.ImportanceHigh : NotificationManagerCompat.ImportanceLow)!
            // En el auto abre el tablero: ahí no se puede mostrar una pantalla del teléfono.
            .SetContentIntent(CarPendingIntent.GetCarApp(
                Context, NotificationId, new Intent(Intent.ActionView).SetComponent(new ComponentName(Context, Java.Lang.Class.FromType(typeof(CarDashboardService)))), 0)!)!
            .Build()!;
        var builder = new NotificationCompat.Builder(Context, Channel)
            .SetSmallIcon(Resource.Drawable.ic_reading)!
            .SetContentTitle(notice.Title)!
            .SetContentText(notice.Text)!
            .SetStyle(lines)!
            .SetContentIntent(open)!
            .SetAutoCancel(true)!
            .SetSilent(!alert)!
            .SetOnlyAlertOnce(!alert)!  // lo que decide si se asoma otra vez en el radio
            .SetCategory(NotificationCompat.CategoryReminder)!
            .SetPriority(NotificationCompat.PriorityHigh)!
            .Extend(car)!;
        try
        {
            CarNotificationManager.From(Context)!.Notify(NotificationId, builder);
        }
        catch (Java.Lang.RuntimeException ex)
        {
            log.Append("INFO", $"No se pudo mostrar el aviso de mantenimiento: {ex.Message}");
        }
    }

    public void Clear() => Manager.Cancel(NotificationId);
}

/// <summary>
/// Lo que toca por fecha se revisa varias veces al día aunque no se abra la app. No usa internet ni despierta el teléfono: Android lo junta con lo que ya iba a
/// hacer.
/// </summary>
[Service(Name = "io.github.jorgem726.obdreader.UpkeepJob", Exported = false, Permission = "android.permission.BIND_JOB_SERVICE")]
public sealed class UpkeepJob : JobService
{
    private const int JobId = 1;
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    public static void Schedule(Context context)
    {
        var scheduler = (JobScheduler)context.GetSystemService(JobSchedulerService)!;
        if (scheduler.GetPendingJob(JobId) is null)  // volver a programarlo empezaría la cuenta de cero cada vez que se abre la app
        {
            scheduler.Schedule(new JobInfo.Builder(JobId, new ComponentName(context, Java.Lang.Class.FromType(typeof(UpkeepJob))))
                .SetPeriodic((long)Every.TotalMilliseconds)!.SetPersisted(true)!.Build()!);
        }
    }

    public override bool OnStartJob(JobParameters? @params)
    {
        IPlatformApplication.Current?.Services.GetService<UpkeepReminder>()?.CheckInBackground();
        return false;  // ya terminó
    }

    public override bool OnStopJob(JobParameters? @params) => false;
}
