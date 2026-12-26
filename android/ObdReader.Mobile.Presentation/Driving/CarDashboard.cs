using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Vehicles;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Driving;

public sealed record DashboardGauge(GaugeSpec Spec, double Value, string Shown);

/// <param name="ChartSpan">0 = sin mini gráfica.</param>
/// <param name="Shift">En la de la marcha, si conviene cambiarla.</param>
public sealed record DashboardTile(LiveKey Key, string Name, LiveValue Value, double ChartSpan, IReadOnlyList<HistoryPoint> History, ShiftAdvice Shift = ShiftAdvice.None);

/// <summary>Cuánto puede quedar en el tanque, siempre como un rango.</summary>
/// <param name="Low">De 0 (vacío) a 1 (lleno).</param>
/// <param name="Gallons">"15.5 a 17".</param>
/// <param name="Range">"460 a 600". Vacío si todavía no se sabe para cuánto alcanza.</param>
/// <param name="IsLow">Puede estar en la reserva.</param>
public sealed record TankGauge(double Low, double High, string Gallons, string Range, bool IsLow);

/// <summary>El botón principal del tablero en el auto.</summary>
public enum DashboardAction
{
    None,
    Connect,
    Start,
    Stop,
}

/// <summary>Los colores del tablero en el auto.</summary>
public enum CarTheme
{
    /// <summary>Lo que pida el radio: de día claro y de noche oscuro.</summary>
    Radio,
    Light,
    Dark,
}

/// <summary>Lo que se dibuja en la pantalla del auto en este momento.</summary>
/// <param name="IsStale">Los números no se están actualizando: van en gris.</param>
/// <param name="Message">Qué pasa, si hay algo que decir. Vacío mientras se lee con normalidad.</param>
/// <param name="View">Cuál de <see cref="CarDashboard.Views"/> es.</param>
/// <param name="Page">Cuál de sus páginas, desde 0. Con más tarjetas de las que caben hay varias.</param>
/// <param name="Tank">El medidor de combustible, en todas las vistas. null si no se sabe cuánto queda.</param>
public sealed record DashboardFrame(
    IReadOnlyList<DashboardGauge> Gauges, IReadOnlyList<DashboardTile> Tiles, bool IsStale, bool IsProblem, string Message, int View, int Page, int Pages, TankGauge? Tank = null);

/// <summary>
/// El tablero de Android Auto, sin nada de Android: qué vistas y tarjetas lleva, qué se lee para él y qué dice en cada estado. Comparte
/// la lectura con el teléfono (<see cref="LiveReader"/>).
/// </summary>
public sealed class CarDashboard
{
    /// <summary>Las que caben a la vez: más chicas no se leen de reojo.</summary>
    public const int MaxTiles = 6;

    private readonly AppSettings _settings;
    private readonly LiveReader _reader;
    private readonly ConnectionViewModel _connection;
    private bool _onScreen;
    private bool _opening;
    private int _view, _page;

    public CarDashboard(AppSettings settings, LiveReader reader, ConnectionViewModel connection)
    {
        (_settings, _reader, _connection) = (settings, reader, connection);
        Tiles = settings.CarTiles is { } saved ? [.. saved.Where(IsAvailable).Take(MaxTiles)] : Default;
        settings.LiveMarksChanged += () => Changed?.Invoke();
        reader.AddViewer(() => _onScreen ? WhatToRead() : null);
        reader.Computed += () => Changed?.Invoke();
        reader.Read += _ => Changed?.Invoke();
        reader.Blanked += _ => Changed?.Invoke();
        reader.SupportedChanged += () => Changed?.Invoke();
        Session.PropertyChanged += (_, _) => Changed?.Invoke();
    }

    public static IReadOnlyList<LiveKey> Available { get; } = [.. DMax2015.CarCards.Select(LiveKey.Of)];

    private static IReadOnlyList<LiveKey> Default { get; } = [.. Available.Take(MaxTiles)];

    /// <summary>Las pestañas: el tablero que arma el usuario y las mismas vistas de En vivo.</summary>
    public static IReadOnlyList<string> Views { get; } = ["Mi tablero", .. DMax2015.CarViews.Select(v => v.Name), "Todos"];

    private static int All => Views.Count - 1;

    /// <summary>Hay algo nuevo que dibujar.</summary>
    public event Action? Changed;

    public event Action? ThemeChanged;

    private ObdSession Session => _reader.Session;

    /// <summary>Las tarjetas elegidas, en orden. Puede no haber ninguna: entonces los relojes ocupan todo.</summary>
    public IReadOnlyList<LiveKey> Tiles { get; private set; }

    public void SetTiles(IEnumerable<LiveKey> tiles)
    {
        _settings.CarTiles = Tiles = [.. tiles.Where(IsAvailable).Distinct().Take(MaxTiles)];
        Changed?.Invoke();
    }

    public void RestoreTiles()
    {
        _settings.CarTiles = null;
        Tiles = Default;
        Changed?.Invoke();
    }

    public CarTheme Theme
    {
        get => _settings.CarTheme;
        set
        {
            _settings.CarTheme = value;
            ThemeChanged?.Invoke();
            Changed?.Invoke();
        }
    }

    /// <param name="radio">Si el radio pide los colores oscuros.</param>
    public bool IsDark(bool radio) => Theme == CarTheme.Radio ? radio : Theme == CarTheme.Dark;

    /// <summary>El botón del auto: lo contrario de lo que se está viendo. Para volver a lo que diga el radio, en el teléfono.</summary>
    public void SwitchTheme(bool radio) => Theme = IsDark(radio) ? CarTheme.Light : CarTheme.Dark;

    /// <param name="view">Cuál de <see cref="Views"/>.</param>
    public void Show(int view)
    {
        (_view, _page) = (view, 0);
        Changed?.Invoke();
    }

    /// <summary>Las tarjetas que siguen; después de las últimas, las primeras.</summary>
    public void ShowMore()
    {
        var frame = Frame();
        _page = (frame.Page + 1) % frame.Pages;
        Changed?.Invoke();
    }

    /// <summary>El tablero está a la vista en el auto: se lee lo que muestra.</summary>
    public bool IsOnScreen
    {
        get => _onScreen;
        set
        {
            _onScreen = value;
            Changed?.Invoke();
        }
    }

    public DashboardAction Action =>
        Session.IsConnecting || Session.IsBusy ? DashboardAction.None
        : Session.IsLiveRunning ? DashboardAction.Stop
        : Session.IsConnected && !Session.NeedsReconnect ? DashboardAction.Start
        : DashboardAction.Connect;

    /// <summary>
    /// Se abrió el tablero en el auto. Con el adaptador conectado empieza a leer; si no, se conecta solo con el último, si el usuario tiene
    /// encendido "Conectar al abrir la app". Con el simulador no: eso se pide con el botón.
    /// </summary>
    public async Task OpenAsync()
    {
        IsOnScreen = true;
        bool tried = false;
        while (_onScreen && (Session.IsBusy || Session.IsConnecting))
        {
            tried |= Session.IsConnecting;  // ya lo está haciendo el teléfono: si le falla, no se repite solo
            await Task.Delay(200);
        }
        if (!_onScreen)
        {
            return;
        }
        await Session.CheckLinkAsync();  // puede haberse caído mientras nadie leía
        if (Session.IsConnected || (!tried && _connection.ConnectOnOpen && _connection.NeedsDevice))
        {
            await RunAsync();
        }
    }

    /// <summary>El botón del auto.</summary>
    /// <returns>false si falta algo que solo se puede hacer en el teléfono: elegir el adaptador o dar el permiso.</returns>
    public async Task<bool> PressAsync()
    {
        if (Action == DashboardAction.Stop)
        {
            Session.StopLive();
            return true;
        }
        await Session.CheckLinkAsync();
        return await RunAsync();
    }

    /// <summary>Conecta si hace falta y empieza a leer. Vuelve cuando la lectura ya empezó, no cuando termina.</summary>
    private async Task<bool> RunAsync()
    {
        if (_opening || Session.IsLiveRunning)
        {
            return true;
        }
        _opening = true;
        try
        {
            if ((!Session.IsConnected || Session.NeedsReconnect) && !await _connection.ConnectLastAsync())
            {
                return false;
            }
            if (Session.IsConnected)
            {
                _ = _reader.StartAsync();
            }
            return true;
        }
        finally
        {
            _opening = false;
        }
    }

    /// <summary>Lo que se ve en el auto.</summary>
    public DashboardFrame Frame() => FrameOf(_view);

    /// <summary>Mi tablero, aunque en el auto se esté viendo otra pestaña.</summary>
    public DashboardFrame Preview() => FrameOf(0);

    private DashboardFrame FrameOf(int view)
    {
        var (tiles, page, pages) = PageOf(view);
        string message = Message;
        return new(
            [.. GaugesOf(view).Select(g => _reader.Get(g.Pid) is var value ? new DashboardGauge(g, value.Number ?? 0, value.Shown) : null!)],
            [.. tiles.Select(t => TileOf(t, view == All ? _reader.NameInList(t.Pid) : LiveReader.NameOf(t)))],
            IsStale: !Session.IsLiveRunning,
            IsProblem: Session.StatusKind == StatusKind.Problem,
            message.Length == 0 && tiles.Count == 0 && view == All ? "No hay nada marcado en Todos. Se elige en el teléfono." : message,
            view, page, pages, _reader.Tank);
    }

    private static IReadOnlyList<GaugeSpec> GaugesOf(int view) => view == 0 ? DMax2015.CarGauges : view == All ? [] : DMax2015.CarViews[view - 1].Gauges;

    private (IReadOnlyList<LiveKey> Tiles, int Page, int Pages) PageOf(int view)
    {
        var supported = _reader.Supported;
        IReadOnlyList<LiveKey> tiles = view == All ? Marked
            : [.. (view == 0 ? Tiles : DMax2015.CarViews[view - 1].Cards.Select(LiveKey.Of)).Where(t => t.Computed is not null || supported.Count == 0 || supported.Contains(t.Pid))];
        int pages = Math.Max(1, (tiles.Count + MaxTiles - 1) / MaxTiles), page = Math.Min(_page, pages - 1);
        return ([.. tiles.Skip(page * MaxTiles).Take(MaxTiles)], page, pages);
    }

    /// <summary>Lo marcado en la vista Todos del teléfono, menos lo que contesta un texto. Con el simulador, lo que trae de fábrica.</summary>
    private IReadOnlyList<LiveKey> Marked
    {
        get
        {
            var marks = !Session.IsConnected || Session.IsReadOnly ? _settings.LiveMarks : new Dictionary<int, bool>();
            return [.. _reader.Supported.Where(p => LiveReader.IsNumber(p) && marks.GetValueOrDefault(p, _reader.IsMarkedAtFirst(p))).Select(p => (LiveKey)p)];
        }
    }

    private string Message => Session.StatusKind == StatusKind.Problem || Session.StatusKind == StatusKind.Busy ? Session.Status
        : Session.IsLiveRunning ? Session.IsReadOnly ? string.Empty : "Simulador: estos números no son de tu vehículo."
        : Session.IsConnected ? "Conectado. Toca la pantalla y pulsa Iniciar."
        : "Sin conexión con el adaptador. Toca la pantalla y pulsa Conectar.";  // Android Auto esconde el botón solo

    private DashboardTile TileOf(LiveKey key, string name) => new(
        key, name, _reader.Get(key), SpanOf(key), SpanOf(key) > 0 ? _reader.History.Get(key, _reader.Now) : [], key.Computed == Computed.Gear ? _reader.Shift : ShiftAdvice.None);

    /// <summary>Lo mínimo que abarca la mini gráfica de ese dato. 0 = no lleva.</summary>
    public static double SpanOf(LiveKey key) =>
        key.Computed is { } computed ? computed == Computed.Consumption ? DMax2015.ConsumptionChartSpan : 0
        : DMax2015.Labels.TryGetValue(key.Pid, out var label) ? label.ChartSpan : 0;

    private LiveDemand WhatToRead() => new(GaugesOf(_view).Select(g => g.Pid), PageOf(_view).Tiles.Where(t => t.Computed is null).Select(t => t.Pid), Trip: true);

    private static bool IsAvailable(LiveKey key) => Available.Contains(key);
}
