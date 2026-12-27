using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using AndroidX.Activity.Result;
using AndroidX.Activity.Result.Contract;
using AndroidX.Core.View;
using Microsoft.Maui.Platform;
using ObdReader.Mobile.Services;

namespace ObdReader.Mobile;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ScreenOrientation = ScreenOrientation.Portrait,  // el diseño es solo vertical: acostado casi no queda espacio para los datos
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    // Compartida: si Android recrea la ventana con la cámara abierta, la nueva da por perdida la foto que esperaba la anterior.
    private static TaskCompletionSource<Android.Net.Uri?>? _photo;

    private ActivityResultLauncher? _camera, _gallery;
    private Android.Net.Uri? _destination;

    /// <summary>Abre la app de cámara del teléfono. Así esta app no necesita el permiso de cámara.</summary>
    /// <returns>null si se cerró sin tomar la foto.</returns>
    public Task<Android.Net.Uri?> TakePhotoAsync(Android.Net.Uri destination)
    {
        _destination = destination;
        return Open(_camera!, destination);
    }

    /// <summary>Abre el selector de fotos de Android, que entrega solo la elegida y no pide permiso.</summary>
    /// <returns>null si no eligió.</returns>
    public Task<Android.Net.Uri?> PickPhotoAsync() =>
        Open(_gallery!, new PickVisualMediaRequest.Builder().SetMediaType(ActivityResultContracts.PickVisualMedia.ImageOnly.Instance).Build());

    private static Task<Android.Net.Uri?> Open(ActivityResultLauncher launcher, Java.Lang.Object request)
    {
        _photo?.TrySetResult(null);
        _photo = new TaskCompletionSource<Android.Net.Uri?>();
        launcher.Launch(request);
        return _photo.Task;
    }

    private sealed class PhotoResult(Func<Java.Lang.Object?, Android.Net.Uri?> read) : Java.Lang.Object, IActivityResultCallback
    {
        public void OnActivityResult(Java.Lang.Object? result) => _photo?.TrySetResult(read(result));
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _photo?.TrySetResult(null);
        _camera = RegisterForActivityResult(new ActivityResultContracts.TakePicture(), new PhotoResult(r => r is Java.Lang.Boolean taken && taken.BooleanValue() ? _destination : null));
        _gallery = RegisterForActivityResult(new ActivityResultContracts.PickVisualMedia(), new PhotoResult(r => r as Android.Net.Uri));
        MatchSystemBars(Resources?.Configuration);
        if (savedInstanceState is null)
        {
            OpenFromNotice(Intent);  // recreada no: el aviso ya se atendió
        }
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        OpenFromNotice(intent);
    }

    private static void OpenFromNotice(Intent? intent)
    {
        // Al volver por Recientes, Android entrega otra vez el intent con que se abrió: no es que se haya tocado el aviso.
        if (intent?.Action == AndroidUpkeepNotifier.OpenAction && !intent.Flags.HasFlag(ActivityFlags.LaunchedFromHistory))
        {
            App.WantsUpkeep = true;
            _ = App.OpenUpkeepAsync();
        }
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        MatchSystemBars(newConfig);
    }

    /// <summary>La hora y la batería se ven sobre el fondo de la página: oscuras en el tema claro y al revés.</summary>
    private void MatchSystemBars(Configuration? configuration)
    {
        if (Window is null || WindowCompat.GetInsetsController(Window, Window.DecorView) is not { } bars)
        {
            return;
        }
        bool dark = configuration is not null && (configuration.UiMode & UiMode.NightMask) == UiMode.NightYes;
        bars.AppearanceLightStatusBars = !dark;
        bars.AppearanceLightNavigationBars = !dark;
        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            // Desde Android 15 estas barras son transparentes y se ve la página; antes hay que darles su color.
            var colors = Microsoft.Maui.Controls.Application.Current!.Resources;
            string theme = dark ? "Dark" : "Light";
            Window.SetStatusBarColor(((Color)colors["Page" + theme]).ToPlatform());
            Window.SetNavigationBarColor(((Color)colors["Card" + theme]).ToPlatform());
        }
    }
}
