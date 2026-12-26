using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Elm;
using ObdReader.Core.Obd;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation;

/// <summary>De qué trata el texto de estado: así la pantalla sabe si mostrarlo, y cómo.</summary>
public enum StatusKind
{
    Info,

    /// <summary>Hay algo en curso.</summary>
    Busy,

    Problem,
}

public enum LinkState
{
    Off,
    Connecting,
    On,

    /// <summary>Se perdió, o el adaptador se reinició: hay que volver a conectar.</summary>
    Lost,
}

/// <summary>
/// La conexión con el adaptador y el estado que comparten todas las pestañas. Sus propiedades cambian solo en el hilo
/// de la interfaz; las llamadas al núcleo corren en segundo plano (<see cref="UseAsync"/>).
/// </summary>
public sealed partial class ObdSession : ObservableObject
{
    private const string Empty = "—";
    private const string None = "Ninguno";

    private readonly ITransportFactory _transports;
    private readonly IUiDispatcher _ui;
    private readonly IScreenService _screen;
    private ObdClient? _client;
    private (ConnectionTarget Target, ConnectOptions Options)? _last;
    private CancellationTokenSource? _connectCts;
    private CancellationTokenSource? _liveCts;
    private Task _live = Task.CompletedTask;

    public ObdSession(ITransportFactory transports, IUiDispatcher ui, IScreenService screen, TrafficLog log)
    {
        _transports = transports;
        _ui = ui;
        _screen = screen;
        Log = log;
    }

    public TrafficLog Log { get; }

    /// <summary>Hay una conexión nueva: las pestañas descartan lo que leyeron de la anterior (puede ser otro vehículo).</summary>
    public event Action? Connected;

    /// <summary>
    /// El vehículo contestó con este destino y estas opciones, listas para repetirlas: en lugar de la búsqueda profunda, lo
    /// que encontró.
    /// </summary>
    public event Action<ConnectionTarget, ConnectOptions>? ConnectionWorked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConnect), nameof(CanDisconnect), nameof(CanUseAdapter), nameof(Link), nameof(LinkText))]
    public partial bool IsConnected { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConnect), nameof(CanDisconnect), nameof(CanUseAdapter), nameof(CanReconnect))]
    [NotifyCanExecuteChangedFor(nameof(ReconnectCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConnect), nameof(CanUseAdapter), nameof(CanReconnect))]
    [NotifyCanExecuteChangedFor(nameof(ReconnectCommand))]
    public partial bool IsLiveRunning { get; private set; }

    /// <summary>Se está conectando: se puede cancelar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Link), nameof(LinkText))]
    [NotifyCanExecuteChangedFor(nameof(CancelConnectCommand))]
    public partial bool IsConnecting { get; private set; }

    /// <summary>Se perdió el adaptador, o se reinició y perdió su configuración: se arregla volviendo a conectar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReconnect), nameof(Link), nameof(LinkText))]
    [NotifyCanExecuteChangedFor(nameof(ReconnectCommand))]
    public partial bool NeedsReconnect { get; private set; }

    public LinkState Link => IsConnecting ? LinkState.Connecting : NeedsReconnect ? LinkState.Lost : IsConnected ? LinkState.On : LinkState.Off;

    public string LinkText => Link switch
    {
        LinkState.Connecting => "Conectando…",
        LinkState.On => "Conectado",
        LinkState.Lost => "Sin conexión",
        _ => "Desconectado",
    };

    [ObservableProperty]
    public partial string Status { get; private set; } = "Desconectado.";

    [ObservableProperty]
    public partial StatusKind StatusKind { get; private set; }

    [ObservableProperty]
    public partial string AdapterInfo { get; private set; } = Empty;

    [ObservableProperty]
    public partial string AdapterName { get; private set; } = Empty;

    [ObservableProperty]
    public partial string AdapterVersion { get; private set; } = Empty;

    /// <summary>El protocolo en pocas palabras, y la variante si hizo falta una.</summary>
    [ObservableProperty]
    public partial string Protocol { get; private set; } = Empty;

    [ObservableProperty]
    public partial string ProtocolInfo { get; private set; } = Empty;

    [ObservableProperty]
    public partial string Voltage { get; private set; } = Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsupported))]
    public partial string Unsupported { get; private set; } = Empty;

    public bool HasUnsupported => Unsupported is not (Empty or None);

    /// <summary>
    /// Hay un vehículo de verdad: el núcleo rechaza todo lo que no sea lectura (spec §2b) y la app no ofrece borrar códigos.
    /// </summary>
    [ObservableProperty]
    public partial bool IsReadOnly { get; private set; }

    /// <summary>Si el enlace se cae durante los datos en vivo, primero termina de cerrarse esa conexión.</summary>
    public bool CanConnect => !IsConnected && !IsBusy && !IsLiveRunning;

    public bool CanDisconnect => IsConnected && !IsBusy;

    public bool CanReconnect => NeedsReconnect && !IsBusy && !IsLiveRunning;

    /// <summary>El adaptador atiende un comando a la vez: nada más puede usarlo durante otra operación o la lectura en vivo.</summary>
    public bool CanUseAdapter => IsConnected && !IsBusy && !IsLiveRunning;

    // ------------------------------------------------------------------ conexión

    public Task<bool> ConnectAsync(ConnectionTarget target, ConnectOptions options) => ConnectAsync(target, options, again: false);

    /// <summary>Vuelve a conectar igual que la última vez.</summary>
    [RelayCommand(CanExecute = nameof(CanReconnect))]
    private async Task ReconnectAsync()
    {
        if (_last is not { } last)
        {
            return;
        }
        if (IsConnected)
        {
            await DisconnectAsync();
        }
        await ConnectAsync(last.Target, last.Options, again: true);
    }

    [RelayCommand(CanExecute = nameof(IsConnecting))]
    private void CancelConnect() => _connectCts?.Cancel();

    private async Task<bool> ConnectAsync(ConnectionTarget target, ConnectOptions options, bool again)
    {
        using var cts = new CancellationTokenSource();
        _connectCts = cts;
        _last = (target, options);
        IsConnecting = true;
        NeedsReconnect = false;
        // La búsqueda profunda tarda minutos, y con la pantalla apagada Android congela la app.
        _screen.KeepScreenOn(true);
        try
        {
            return await RunAsync("Conectando…", () => OpenAsync(target, options, cts.Token));
        }
        finally
        {
            _screen.KeepScreenOn(false);
            _connectCts = null;
            IsConnecting = false;
            NeedsReconnect |= again && !IsConnected;
        }
    }

    private async Task<string> OpenAsync(ConnectionTarget target, ConnectOptions options, CancellationToken ct)
    {
        var client = new ObdClient(_transports.Create(target), readOnly: target.IsRealVehicle);
        client.Elm.Traffic += Log.Append;
        try
        {
            await Task.Run(() => client.ConnectAsync(options, new StatusProgress(this), ct), ct);
        }
        catch
        {
            client.Elm.Traffic -= Log.Append;
            Unsupported = DescribeUnsupported(client);
            await DisposeAsync(client);
            throw;
        }

        _client = client;
        IsReadOnly = target.IsRealVehicle;
        IsConnected = true;
        AdapterInfo = $"{client.AdapterVersion}  ·  {client.Elm.Transport.Description}";
        AdapterName = target.Device?.Name ?? "Simulador";
        AdapterVersion = client.AdapterVersion;
        Protocol = ProtocolOptions.ShortName(client.ProtocolNumber) + (client.ActiveVariant is { } active ? $"\n{active.Id}" : string.Empty);
        string variant = client.ActiveVariant is { } v ? $"\nVariante: {v.Name} [{v.Id}]" : string.Empty;
        ProtocolInfo = $"{client.ProtocolNumber}) {ObdProtocols.GetName(client.ProtocolNumber)}{variant}{DescribeAtdp(client)}";
        Unsupported = DescribeUnsupported(client);
        // La búsqueda profunda no se repite sola: tarda minutos. La próxima vez, directo a lo que encontró.
        var worked = options.DeepSearch ? new ConnectOptions(VariantId: client.ActiveVariant?.Id) : options;
        _last = (target, worked);
        Connected?.Invoke();
        ConnectionWorked?.Invoke(target, worked);
        await RefreshVoltageAsync();
        if (client.ActiveVariant is { } found && options.DeepSearch)
        {
            return $"Conectado con la variante '{found.Name}'. Queda elegida para conectar directo la próxima vez.";
        }
        return $"Conectado usando {ObdProtocols.GetName(client.ProtocolNumber)}.";
    }

    // Hay clones que contestan solo "AUTO,": no aporta nada.
    private static string DescribeAtdp(ObdClient client) =>
        client.ProtocolDescription.Trim(' ', ',') is { Length: > 0 } text && text != "AUTO" ? $"\nATDP: {text}" : string.Empty;

    public async Task DisconnectAsync()
    {
        IsBusy = true;
        try
        {
            await StopLiveAsync();
            await CloseAsync("Desconectado.", StatusKind.Info);
        }
        finally
        {
            NeedsReconnect = false;  // también si el enlace se cayó mientras se detenía la lectura
            IsBusy = false;
        }
    }

    private async Task CloseAsync(string status, StatusKind kind)
    {
        var client = _client;
        _client = null;
        IsConnected = IsReadOnly = false;
        AdapterInfo = AdapterName = AdapterVersion = Protocol = ProtocolInfo = Voltage = Unsupported = Empty;
        SetStatus(status, kind);
        Log.Append("INFO", status);
        if (client is not null)
        {
            await DisposeAsync(client);
            client.Elm.Traffic -= Log.Append;
        }
    }

    /// <summary>
    /// Tras un error: si el enlace se cayó, la sesión queda desconectada. Si el adaptador se reinició, sigue el enlace, pero
    /// el núcleo ya no consulta nada hasta volver a conectar.
    /// </summary>
    private async Task RecoverAsync(Exception error)
    {
        if (error is AdapterResetException)
        {
            NeedsReconnect = true;
        }
        await CloseIfLostAsync();
    }

    private async Task CloseIfLostAsync()
    {
        if (_client is { } client && !client.Elm.Transport.IsOpen)
        {
            NeedsReconnect = true;  // antes de cerrar, que puede tardar: la pantalla no debe pasar por "Desconectado"
            await CloseAsync("Se perdió la conexión con el adaptador. Revisa que siga encendido y cerca, y toca Reconectar.", StatusKind.Problem);
        }
    }

    /// <summary>Al volver a la app: si el enlace se cayó mientras nadie lo usaba, que la pantalla no diga que sigue conectada.</summary>
    public async Task CheckLinkAsync()
    {
        if (IsBusy || IsLiveRunning)
        {
            return;  // esa operación lo notará
        }
        IsBusy = true;
        try
        {
            await CloseIfLostAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RefreshVoltageAsync()
    {
        try
        {
            string volts = await UseAsync(c => c.ReadBatteryVoltageAsync());
            Voltage = volts.EndsWith('V') ? volts.TrimEnd('V', ' ') + " V" : volts;
        }
        catch (ElmTimeoutException)
        {
            Voltage = Empty;  // Un clon sin ATRV no debe estropear lo demás.
        }
    }

    // Cerrar un transporte real puede bloquear y hasta fallar si el enlace ya se cayó: eso no debe tapar el resultado.
    private async Task DisposeAsync(ObdClient client)
    {
        try
        {
            await Task.Run(() => client.DisposeAsync().AsTask());
        }
        catch (Exception ex)
        {
            Log.Append("ERROR", $"Al cerrar la conexión: {ex.Message}");
        }
    }

    // Sin versión, el adaptador nunca contestó: no se sabe qué soporta.
    private static string DescribeUnsupported(ObdClient client) =>
        client.UnsupportedAtCommands.Count > 0 ? string.Join(", ", client.UnsupportedAtCommands)
        : client.AdapterVersion.Length == 0 ? Empty
        : None;

    // ------------------------------------------------------------------ operaciones

    /// <summary>Usa el cliente fuera del hilo de la interfaz: el núcleo puede hacer trabajo síncrono y E/S bloqueante.</summary>
    public Task<T> UseAsync<T>(Func<ObdClient, Task<T>> call)
    {
        var client = _client ?? throw new InvalidOperationException("No hay conexión con el adaptador.");
        return Task.Run(() => call(client));
    }

    /// <summary>
    /// Ejecuta una operación con el indicador de ocupado. <paramref name="action"/> devuelve el texto de estado final;
    /// los errores se muestran en el estado y se registran. Devuelve true si terminó bien.
    /// </summary>
    public async Task<bool> RunAsync(string status, Func<Task<string>> action)
    {
        IsBusy = true;
        SetStatus(status, StatusKind.Busy);
        try
        {
            SetStatus(await action(), StatusKind.Info);
            return true;
        }
        catch (OperationCanceledException)
        {
            SetStatus("Operación cancelada.", StatusKind.Info);
        }
        catch (Exception ex)
        {
            SetStatus("Error: " + ex.Message, StatusKind.Problem);
            Log.Append("ERROR", ex.InnerException is { } detail ? $"{ex.Message} {detail.Message}" : ex.Message);
            await RecoverAsync(ex);
        }
        finally
        {
            IsBusy = false;
        }
        return false;
    }

    private void SetStatus(string text, StatusKind kind) => (Status, StatusKind) = (text, kind);

    // ------------------------------------------------------------------ datos en vivo

    /// <summary>Ejecuta el bucle de lectura en vivo hasta que termine, falle o se llame a <see cref="StopLive"/>.</summary>
    public Task RunLiveAsync(Func<CancellationToken, Task> loop) => _live = RunLiveCoreAsync(loop);

    public void StopLive() => _liveCts?.Cancel();

    /// <summary>Para una espera que no consulta nada: si el enlace se cayó, falla igual que fallaría una consulta.</summary>
    public void ThrowIfLost()
    {
        if (_client is { } client && !client.Elm.Transport.IsOpen)
        {
            throw new IOException("Se perdió la conexión con el adaptador.");
        }
    }

    private Task StopLiveAsync()
    {
        StopLive();
        return _live;
    }

    private async Task RunLiveCoreAsync(Func<CancellationToken, Task> loop)
    {
        using var cts = new CancellationTokenSource();
        _liveCts = cts;
        IsLiveRunning = true;
        _screen.KeepScreenOn(true);
        SetStatus("Leyendo datos en vivo…", StatusKind.Info);
        try
        {
            await loop(cts.Token);
            SetStatus("Lectura en vivo detenida.", StatusKind.Info);
        }
        catch (OperationCanceledException)
        {
            SetStatus("Lectura en vivo detenida.", StatusKind.Info);
        }
        catch (Exception ex)
        {
            SetStatus("Error en la lectura en vivo: " + ex.Message, StatusKind.Problem);
            Log.Append("ERROR", ex.ToString());
            await RecoverAsync(ex);
        }
        finally
        {
            _screen.KeepScreenOn(false);
            _liveCts = null;
            IsLiveRunning = false;
        }
    }

    /// <summary>Progreso de la conexión → estado, en el hilo de la interfaz y en orden.</summary>
    private sealed class StatusProgress(ObdSession session) : IProgress<string>
    {
        public void Report(string value) => session._ui.Post(() => session.Status = value);
    }
}
