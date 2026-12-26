using Android.App;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using AndroidX.Core.View;
using Microsoft.Maui.Platform;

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
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        MatchSystemBars(Resources?.Configuration);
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
