using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

public partial class MorePage : ContentPage
{
    private const string Code = "https://github.com/JorgeM726/OBDII-PC-and-Arduino-Port";

    private readonly LogViewModel _log;
    private bool _onScreen;

    public MorePage(TerminalViewModel terminal, LogViewModel log, CarViewModel car, BackupViewModel backup)
    {
        InitializeComponent();
        BindingContext = terminal;
        LogPart.BindingContext = _log = log;
        BackupPart.BindingContext = backup;
        About.Text = $"Lector OBD2 {AppInfo.Current.VersionString}. Copyright (C) 2026 Jorge Muñiz.\n\n"
            + "Es software libre, con licencia GNU GPL versión 3, y viene sin ninguna garantía. Puedes compartirlo y cambiarlo según esa licencia; el código está en GitHub.\n\n"
            + "Tipografía Barlow, © 2017 The Barlow Project Authors, licencia SIL OFL 1.1.";
        CarPart.BindingContext = car;
        Preview.Dashboard = car.Dashboard;
        Show(TerminalPart);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _onScreen = true;
        RefreshLog();
    }

    protected override void OnDisappearing()
    {
        _onScreen = false;
        RefreshLog();
        base.OnDisappearing();
    }

    private void OnTerminalClicked(object? sender, EventArgs e) => Show(TerminalPart);

    private void OnLogClicked(object? sender, EventArgs e) => Show(LogPart);

    private void OnCarClicked(object? sender, EventArgs e) => Show(CarPart);

    private void OnBackupClicked(object? sender, EventArgs e) => Show(BackupPart);

    private async void OnCodeClicked(object? sender, EventArgs e) => await Launcher.Default.TryOpenAsync(Code);

    private void Show(View part)
    {
        foreach (var (view, tab) in new (View, Button)[] { (TerminalPart, TerminalTab), (LogPart, LogTab), (CarPart, CarTab), (BackupPart, BackupTab) })
        {
            view.IsVisible = view == part;
            Paint(tab, view == part);
        }
        RefreshLog();
    }

    private static void Paint(Button tab, bool selected)
    {
        var colors = Application.Current!.Resources;
        tab.BackgroundColor = selected ? (Color)colors["Accent"] : Colors.Transparent;
        SemanticProperties.SetDescription(tab, selected ? $"{tab.Text}, vista actual" : tab.Text);
        if (selected)
        {
            tab.TextColor = (Color)colors["OnAccent"];
        }
        else
        {
            tab.SetAppTheme(Button.TextColorProperty, (Color)colors["HintLight"], (Color)colors["HintDark"]);
        }
    }

    /// <summary>El registro solo se actualiza mientras está a la vista.</summary>
    private void RefreshLog()
    {
        bool active = _onScreen && LogPart.IsVisible;
        if (active == _log.IsActive)
        {
            return;
        }
        _log.IsActive = active;
        if (active && _log.Lines.Count > 0)
        {
            // KeepLastItemInView solo actúa al agregar líneas; al mostrarlo hay que ir al final.
            Dispatcher.Dispatch(() => LinesView.ScrollTo(_log.Lines.Count - 1, position: ScrollToPosition.End, animate: false));
        }
    }
}
