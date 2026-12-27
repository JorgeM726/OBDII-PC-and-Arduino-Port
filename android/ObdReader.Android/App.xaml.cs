using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Upkeep;
using ObdReader.Mobile.Presentation.ViewModels;
using ObdReader.Mobile.Services;
using ObdReader.Mobile.Views;

namespace ObdReader.Mobile;

public partial class App : Application
{
    private readonly MauiScreenService _screen;
    private readonly ConnectionViewModel _connection;
    private readonly LiveReader _reader;
    private readonly UpkeepReminder _reminder;
    private readonly UpkeepViewModel _upkeep;
    private DateTime _leftAt = DateTime.UtcNow;
    private int _section;

    public App(MauiScreenService screen, ConnectionViewModel connection, LiveReader reader, UpkeepReminder reminder, UpkeepViewModel upkeep)
    {
        InitializeComponent();
        _screen = screen;
        _connection = connection;
        _reader = reader;
        (_reminder, _upkeep) = (reminder, upkeep);
    }

    /// <summary>Se tocó el aviso de mantenimiento. Si la app apenas está abriendo, espera a que haya dónde mostrarlo.</summary>
    public static bool WantsUpkeep { get; set; }

    public static async Task OpenUpkeepAsync()
    {
        if (WantsUpkeep && Shell.Current is { CurrentPage: { } page } shell)
        {
            WantsUpkeep = false;
            // La pila de Shell empieza con null: la sección.
            var pages = shell.Navigation.NavigationStack.ToList();
            int at = pages.FindIndex(p => p is UpkeepPage);
            if (at < 0)
            {
                await shell.GoToAsync(UpkeepPage.Route);
            }
            else if (at < pages.Count - 1 && page is not ServicePage)  // a medio anotar un servicio, no se le quita
            {
                await shell.GoToAsync(string.Join('/', Enumerable.Repeat("..", pages.Count - 1 - at)));  // ya estaba más abajo: no se abre otra
            }
        }
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        // Android puede recrear la ventana (al cambiar el tamaño de letra, por ejemplo): se vuelve a la misma sección.
        var shell = new AppShell();
        var sections = shell.Items[0].Items[0];
        sections.CurrentItem = sections.Items[_section];
        sections.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellSection.CurrentItem))
            {
                _section = sections.Items.IndexOf(sections.CurrentItem);
            }
        };
        shell.Loaded += async (_, _) => await OpenUpkeepAsync();
        var window = new Window(shell);
        window.Activated += (_, _) => _screen.Reapply();
        window.Stopped += (_, _) => (_leftAt, _reader.IsPhoneInUse) = (DateTime.UtcNow, false);
        window.Resumed += (_, _) => OnReturned();
        window.Created += (_, _) => OnReturned();  // Android puede cerrar la ventana y conservar la app en memoria
        return window;
    }

    private void OnReturned()
    {
        _reader.IsPhoneInUse = true;
        _reminder.Check();
        _upkeep.OnReturned();
        _ = _connection.OnAppResumedAsync(DateTime.UtcNow - _leftAt);
    }
}
