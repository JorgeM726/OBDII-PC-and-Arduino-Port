using System.ComponentModel;
using ObdReader.Mobile.Presentation;

namespace ObdReader.Mobile.Views;

[ContentProperty(nameof(Action))]
public partial class FooterView : ContentView
{
    public static readonly BindableProperty SessionProperty = BindableProperty.Create(
        nameof(Session), typeof(ObdSession), typeof(FooterView), propertyChanged: (view, old, now) => ((FooterView)view).OnSessionChanged(old as ObdSession, now as ObdSession));

    public FooterView()
    {
        InitializeComponent();
        // Las páginas se crean de nuevo con cada ventana, y la sesión vive más que ellas.
        Loaded += (_, _) => Listen(true);
        Unloaded += (_, _) => Listen(false);
    }

    public ObdSession? Session
    {
        get => (ObdSession?)GetValue(SessionProperty);
        set => SetValue(SessionProperty, value);
    }

    /// <summary>
    /// Muestra también los avisos corrientes ("Listo para conectar…"), y su botón sigue ahí aunque se pueda reconectar: en Conexión,
    /// para poder elegir otra cosa; en Registro, para compartirlo.
    /// </summary>
    public bool KeepsAction { get; set; }

    /// <summary>La página donde se inicia y se detiene la lectura en vivo. En las otras se dice por qué su botón está apagado.</summary>
    public bool OwnsReading { get; set; }

    /// <summary>Lo que va cuando no hay nada que cancelar ni reconectar: casi siempre, el botón principal de la sección.</summary>
    public View? Action
    {
        get => ActionHost.Content;
        set => ActionHost.Content = value;
    }

    private bool _listening;

    private void OnSessionChanged(ObdSession? old, ObdSession? now)
    {
        if (_listening)
        {
            old?.PropertyChanged -= OnSessionPropertyChanged;
            now?.PropertyChanged += OnSessionPropertyChanged;
        }
        Refresh();
    }

    private void Listen(bool listen)
    {
        if (listen == _listening)
        {
            return;
        }
        _listening = listen;
        if (listen)
        {
            Session?.PropertyChanged += OnSessionPropertyChanged;
            Refresh();
        }
        else
        {
            Session?.PropertyChanged -= OnSessionPropertyChanged;
        }
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (Session is not { } session)
        {
            return;
        }
        // Sin conexión no hay nada más que decir en las otras secciones; por qué falló se ve en Conexión.
        bool mustConnect = !KeepsAction && session.Link == LinkState.Off && session.StatusKind != StatusKind.Busy;
        bool failed = session.StatusKind == StatusKind.Problem && !mustConnect;
        bool busy = session.StatusKind == StatusKind.Busy;
        bool reading = session.IsLiveRunning && !OwnsReading && !KeepsAction && !failed && !mustConnect && !busy;
        MessageText.Text = mustConnect ? "Conecta primero el adaptador, en Conexión."
            : reading ? "Hay una lectura en curso. Para usar esto, detenla en En vivo."
            : session.Status;
        Message.IsVisible = failed || mustConnect || busy || reading || KeepsAction;
        Message.Padding = failed ? new Thickness(14, 12) : new Thickness(2, 0);
        Message.BackgroundColor = failed ? (Color)Application.Current!.Resources["Fault"] : Colors.Transparent;
        if (failed)
        {
            MessageText.TextColor = Colors.White;
        }
        else
        {
            MessageText.SetAppTheme(Label.TextColorProperty, (Color)Application.Current!.Resources["HintLight"], (Color)Application.Current!.Resources["HintDark"]);
        }
        Cancel.IsVisible = session.IsConnecting;
        Reconnect.IsVisible = session.CanReconnect;
        ActionHost.IsVisible = !session.IsConnecting && (KeepsAction || !session.CanReconnect);
    }
}
