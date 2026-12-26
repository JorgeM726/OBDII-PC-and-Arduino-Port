using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Obd;
using ObdReader.Mobile.Presentation.Services;

namespace ObdReader.Mobile.Presentation.ViewModels;

public sealed record ConnectionOption(ConnectionKind Kind, string Name)
{
    public override string ToString() => Name;
}

public sealed record BluetoothMethodOption(BluetoothMethod Method, string Name)
{
    public override string ToString() => Name;
}

public sealed partial class ConnectionViewModel : SessionViewModel
{
    /// <summary>Volver a la app después de este tiempo cuenta como abrirla: Android suele conservarla en memoria.</summary>
    private static readonly TimeSpan ReopenAfter = TimeSpan.FromMinutes(5);

    private const string NoPermission = "Sin permiso de Bluetooth no se puede conectar con el adaptador.";

    private readonly IBluetoothDiscovery _bluetooth;
    private readonly IBluetoothPermission _permission;
    private readonly IDialogService _dialogs;
    private readonly AppSettings _settings;
    private string? _rememberedDevice;
    private bool _pageShown;

    public ConnectionViewModel(
        ObdSession session, ITransportFactory transports, IBluetoothDiscovery bluetooth, IBluetoothPermission permission, IDialogService dialogs,
        AppSettings settings)
        : base(session)
    {
        _bluetooth = bluetooth;
        _permission = permission;
        _dialogs = dialogs;
        _settings = settings;
        Connections = [.. transports.AvailableKinds.Select(kind => new ConnectionOption(kind, NameOf(kind)))];
        var last = settings.LastConnection;
        _rememberedDevice = last?.DeviceAddress;
        ConnectOnOpen = settings.ConnectOnOpen;
        SelectedConnection = Connections.FirstOrDefault(c => c.Kind == last?.Kind) ?? Connections[0];
        SelectedProtocol = last?.Protocol ?? Protocols[0];
        SelectedMethod = Methods.First(m => m.Method == (last?.Method ?? BluetoothMethod.Automatic));
        session.ConnectionWorked += Remember;
    }

    public IReadOnlyList<ConnectionOption> Connections { get; }

    public IReadOnlyList<ProtocolOption> Protocols => ProtocolOptions.All;

    public IReadOnlyList<BluetoothMethodOption> Methods { get; } =
    [
        new(BluetoothMethod.Automatic, "Automático"),
        new(BluetoothMethod.SecureService, "1) Servicio SPP, seguro"),
        new(BluetoothMethod.InsecureService, "2) Servicio SPP, inseguro"),
        new(BluetoothMethod.SecureChannel1, "3) Canal 1, seguro"),
        new(BluetoothMethod.InsecureChannel1, "4) Canal 1, inseguro"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsDevice))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    public partial ConnectionOption SelectedConnection { get; set; }

    [ObservableProperty]
    public partial ProtocolOption SelectedProtocol { get; set; }

    [ObservableProperty]
    public partial BluetoothMethodOption SelectedMethod { get; set; }

    /// <summary>Al abrir la app, conectar con el último adaptador. Solo Bluetooth: el simulador nunca se conecta solo.</summary>
    [ObservableProperty]
    public partial bool ConnectOnOpen { get; set; }

    partial void OnConnectOnOpenChanged(bool value) => _settings.ConnectOnOpen = value;

    /// <summary>Adaptadores para elegir: primero los que parecen OBD.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<BluetoothDeviceInfo> Devices { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    public partial BluetoothDeviceInfo? SelectedDevice { get; set; }

    /// <summary>La conexión elegida necesita un dispositivo Bluetooth.</summary>
    public bool NeedsDevice => SelectedConnection.Kind == ConnectionKind.BluetoothClassic;

    protected override IEnumerable<IRelayCommand> SessionCommands => [ConnectCommand, DisconnectCommand, ShowPairedCommand, SearchCommand];

    private bool CanConnect => Session.CanConnect && (!NeedsDevice || SelectedDevice is not null);

    private bool CanDisconnect => Session.CanDisconnect;

    private bool CanChooseDevice => Session.CanConnect;

    // ------------------------------------------------------------------ dispositivos

    /// <summary>La página está a la vista. La primera vez es que se abrió la app.</summary>
    public async Task OnPageShownAsync()
    {
        bool opening = !_pageShown;
        _pageShown = true;
        await ShowPairedIfAllowedAsync();
        if (opening)
        {
            await ConnectOnOpenAsync();
        }
    }

    /// <summary>La app volvió al frente después de estar <paramref name="away"/> en segundo plano.</summary>
    public async Task OnAppResumedAsync(TimeSpan away)
    {
        if (!_pageShown)
        {
            return;  // la app apenas está abriendo
        }
        await Session.CheckLinkAsync();
        if (away >= ReopenAfter)
        {
            await ShowPairedIfAllowedAsync();
            await ConnectOnOpenAsync();
        }
    }

    /// <summary>
    /// Conecta con el último adaptador si sigue emparejado y no hay otra cosa en curso. Lo intenta una sola vez por apertura:
    /// si falla, decide el usuario.
    /// </summary>
    private Task ConnectOnOpenAsync() =>
        ConnectOnOpen && NeedsDevice && _rememberedDevice is not null && SelectedDevice?.Address == _rememberedDevice && ConnectCommand.CanExecute(null)
            ? ConnectCommand.ExecuteAsync(null)
            : Task.CompletedTask;

    /// <summary>Desde el auto: con lo que está elegido, o vuelve a conectar si se perdió.</summary>
    /// <returns>false si falta elegir el adaptador o dar el permiso, que solo se hace en el teléfono.</returns>
    public async Task<bool> ConnectLastAsync()
    {
        if (Session.CanReconnect)
        {
            await Session.ReconnectCommand.ExecuteAsync(null);
            return true;
        }
        await ShowPairedIfAllowedAsync();
        if (!ConnectCommand.CanExecute(null))
        {
            return false;
        }
        await ConnectCommand.ExecuteAsync(null);
        return true;
    }

    partial void OnSelectedConnectionChanged(ConnectionOption value)
    {
        if (_pageShown)
        {
            _ = ShowPairedIfAllowedAsync();
        }
    }

    /// <summary>
    /// Muestra los emparejados si ya hay permiso. Sin permiso no lo pide: se pide cuando el usuario toca un botón y ya
    /// leyó para qué es.
    /// </summary>
    private Task ShowPairedIfAllowedAsync() =>
        NeedsDevice && Devices.Count == 0 && ShowPairedCommand.CanExecute(null) && _permission.IsGranted
            ? ShowPairedCommand.ExecuteAsync(null)
            : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanChooseDevice))]
    private Task ShowPairedAsync() => Session.RunAsync("Buscando adaptadores emparejados…", async () =>
    {
        if (!await EnsurePermissionAsync())
        {
            return NoPermission;
        }
        SetDevices(await _bluetooth.GetPairedAsync());
        return Devices.Count == 0
            ? "No hay dispositivos emparejados. Empareja el adaptador en Ajustes → Conexiones → Bluetooth (PIN 1234 o 0000) y vuelve a intentar."
            : SelectedDevice is null ? "Elige tu adaptador en la lista." : $"Listo para conectar con {SelectedDevice.Name}.";
    });

    [RelayCommand(CanExecute = nameof(CanChooseDevice), IncludeCancelCommand = true)]
    private Task SearchAsync(CancellationToken ct) => Session.RunAsync("Buscando dispositivos Bluetooth…", async () =>
    {
        if (!await EnsurePermissionAsync())
        {
            return NoPermission;
        }
        SetDevices(await _bluetooth.GetPairedAsync());
        int found = 0;
        try
        {
            await foreach (var device in _bluetooth.ScanAsync(ct))
            {
                if (Devices.All(d => d.Address != device.Address))
                {
                    found++;
                }
                SetDevices([.. Devices.Where(d => d.Address != device.Address), device with { IsPaired = device.IsPaired || Devices.Any(d => d.Address == device.Address && d.IsPaired) }]);
            }
        }
        catch (OperationCanceledException)
        {
            // Detener la búsqueda conserva lo encontrado.
        }
        return found == 0
            ? "No se encontraron dispositivos nuevos. ¿El adaptador está conectado al auto y encendido?"
            : $"Se encontraron {found} dispositivo(s) nuevo(s). Elige tu adaptador en la lista.";
    });

    private async Task<bool> EnsurePermissionAsync()
    {
        if (_permission.IsGranted || await _permission.RequestAsync())
        {
            return true;
        }
        bool open = await _dialogs.ConfirmAsync(
            "Permiso de Bluetooth",
            "La app necesita el permiso \"Dispositivos cercanos\" para conectarse con el adaptador OBD. Ese permiso no da acceso a tu ubicación.\n\n" +
            "Puedes darlo en los ajustes de la app, en Permisos.",
            accept: "Abrir ajustes",
            cancel: "Ahora no");
        if (open)
        {
            _permission.OpenAppSettings();
        }
        return false;
    }

    private void SetDevices(IEnumerable<BluetoothDeviceInfo> devices)
    {
        string? selected = SelectedDevice?.Address ?? _rememberedDevice;
        Devices = [.. devices.OrderByDescending(d => d.LooksLikeObd).ThenByDescending(d => d.IsPaired).ThenBy(d => d.Display, StringComparer.CurrentCultureIgnoreCase)];
        // Al cambiar la lista, el selector de la pantalla pierde lo elegido: se repone. Si solo hay un OBD emparejado, es ese.
        var obd = Devices.Where(d => d.LooksLikeObd && d.IsPaired).ToList();
        SelectedDevice = Devices.FirstOrDefault(d => d.Address == selected) ?? (obd.Count == 1 ? obd[0] : null);
    }

    // ------------------------------------------------------------------ conexión

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        var target = NeedsDevice
            ? new ConnectionTarget(SelectedConnection.Kind, SelectedDevice, SelectedMethod.Method)
            : new ConnectionTarget(SelectedConnection.Kind);
        await Session.ConnectAsync(target, SelectedProtocol.ToConnectOptions());
    }

    /// <summary>Se guarda solo lo que funcionó, también si fue con Reconectar.</summary>
    private void Remember(ConnectionTarget target, ConnectOptions options)
    {
        SelectedProtocol = ProtocolOptions.FromOptions(options);
        var method = target.Device is null ? SelectedMethod.Method : target.Method;
        _rememberedDevice = target.Device?.Address ?? _rememberedDevice;
        _settings.LastConnection = new RememberedConnection(target.Kind, _rememberedDevice, method, SelectedProtocol);
    }

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private Task DisconnectAsync() => Session.DisconnectAsync();

    private static string NameOf(ConnectionKind kind) => kind switch
    {
        ConnectionKind.BluetoothClassic => "Bluetooth clásico",
        ConnectionKind.BluetoothLe => "Bluetooth LE",
        ConnectionKind.Wifi => "WiFi (TCP)",
        ConnectionKind.Simulator => "Simulador (sin adaptador)",
        ConnectionKind.SimulatorTruck => "Simulador: D-Max diésel manejando",
        ConnectionKind.SimulatorHardKLine => "Simulador: vehículo K-line difícil (para probar la búsqueda profunda)",
        _ => kind.ToString(),
    };
}
