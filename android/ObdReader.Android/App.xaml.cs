using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.ViewModels;
using ObdReader.Mobile.Services;

namespace ObdReader.Mobile;

public partial class App : Application
{
    private readonly MauiScreenService _screen;
    private readonly ConnectionViewModel _connection;
    private readonly LiveReader _reader;
    private DateTime _leftAt = DateTime.UtcNow;
    private int _section;

    public App(MauiScreenService screen, ConnectionViewModel connection, LiveReader reader)
    {
        InitializeComponent();
        _screen = screen;
        _connection = connection;
        _reader = reader;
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
        _ = _connection.OnAppResumedAsync(DateTime.UtcNow - _leftAt);
    }
}
