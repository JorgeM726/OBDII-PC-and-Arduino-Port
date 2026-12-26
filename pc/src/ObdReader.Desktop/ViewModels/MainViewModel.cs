using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using ObdReader.Core.Elm;
using ObdReader.Core.Obd;
using ObdReader.Core.Simulation;
using ObdReader.Core.Transports;
using ObdReader.Desktop.Transports;

namespace ObdReader.Desktop.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private const int MaxLogChars = 400_000;
    private static readonly int[] DefaultLivePids = [0x0C, 0x0D, 0x05, 0x04, 0x11, 0x0F, 0x42];

    private readonly Dispatcher _ui = Application.Current.Dispatcher;
    private readonly StringBuilder _log = new();
    private ObdClient? _client;
    private CancellationTokenSource? _liveCts;
    private CancellationTokenSource? _connectCts;

    private const int DeepSearchOption = -1;
    private const int VariantOptionBase = 100;

    public ICommand CancelConnectCommand { get; }

    private int _selectedConnectionType;
    private string? _selectedComPort;
    private BleDeviceInfo? _selectedBleDevice;
    private int _selectedBaudRate = 38400;
    private string _host = "192.168.0.10";
    private int _tcpPort = 35000;
    private int _selectedProtocol;
    private bool _isConnected;
    private bool _isBusy;
    private bool _isLiveRunning;
    private string _status = "Desconectado.";
    private string _adapterInfo = "—";
    private string _protocolInfo = "—";
    private string _voltage = "—";
    private string _unsupported = "—";
    private string _milStatus = string.Empty;
    private string _vin = "—";
    private string _monitorSummary = string.Empty;
    private string _freezeFrameDtc = string.Empty;
    private string _terminalInput = string.Empty;
    private string _terminalOutput = string.Empty;

    public MainViewModel()
    {
        // 0-9 = protocolos estándar; -1 = búsqueda profunda; 100+i = forzar la variante i (spec §3b).
        Protocols =
        [
            .. ObdProtocols.All.Select(p => new ProtocolOption(p.Number, $"{p.Number}) {p.Name}")),
            new ProtocolOption(DeepSearchOption, $"Búsqueda profunda: estándar + {ObdProtocols.Variants.Count} variantes K-line/CAN (hasta ~3 min)"),
            .. ObdProtocols.Variants.Select((v, i) => new ProtocolOption(VariantOptionBase + i, $"Variante: {v.Name}  [{v.Id}]")),
        ];

        CancelConnectCommand = new RelayCommand(() => _connectCts?.Cancel(), () => _connectCts is not null);
        RefreshPortsCommand = new RelayCommand(RefreshPorts);
        ScanBleCommand = new AsyncRelayCommand(ScanBleAsync, () => !IsConnected && !IsBusy);
        ConnectCommand = new AsyncRelayCommand(ConnectAsync, () => !IsConnected && !IsBusy);
        DisconnectCommand = new AsyncRelayCommand(DisconnectAsync, () => IsConnected && !IsBusy);
        ReadDtcsCommand = new AsyncRelayCommand(ReadDtcsAsync, CanUseAdapter);
        ClearDtcsCommand = new AsyncRelayCommand(ClearDtcsAsync, CanUseAdapter);
        LoadPidsCommand = new AsyncRelayCommand(LoadPidsAsync, CanUseAdapter);
        StartLiveCommand = new AsyncRelayCommand(StartLiveAsync, () => CanUseAdapter() && Pids.Any(p => p.Selected));
        StopLiveCommand = new RelayCommand(StopLive, () => IsLiveRunning);
        SelectAllPidsCommand = new RelayCommand(() => SetAllPids(true));
        SelectNoPidsCommand = new RelayCommand(() => SetAllPids(false));
        ReadVehicleInfoCommand = new AsyncRelayCommand(ReadVehicleInfoAsync, CanUseAdapter);
        ReadFreezeFrameCommand = new AsyncRelayCommand(ReadFreezeFrameAsync, CanUseAdapter);
        SendTerminalCommand = new AsyncRelayCommand(SendTerminalAsync, () => CanUseAdapter() && !string.IsNullOrWhiteSpace(TerminalInput));
        ClearTerminalCommand = new RelayCommand(() => TerminalOutput = string.Empty);
        ClearLogCommand = new RelayCommand(() => { _log.Clear(); OnPropertyChanged(nameof(LogText)); });
        SaveLogCommand = new RelayCommand(SaveLog);

        LoadCustomDescriptions();
        RefreshPorts();
    }

    // ------------------------------------------------------------------ listas fijas

    public IReadOnlyList<string> ConnectionTypes { get; } =
        ["Bluetooth clásico o USB (puerto COM)", "Bluetooth LE", "WiFi (TCP)", "Simulador (sin adaptador)",
         "Simulador: vehículo K-line difícil (para probar la búsqueda profunda)"];

    public ObservableCollection<BleDeviceInfo> BleDevices { get; } = [];

    public BleDeviceInfo? SelectedBleDevice { get => _selectedBleDevice; set => SetField(ref _selectedBleDevice, value); }

    public ICommand ScanBleCommand { get; }

    public IReadOnlyList<int> BaudRates { get; } = [38400, 9600, 57600, 115200, 230400, 500000];

    public IReadOnlyList<ProtocolOption> Protocols { get; }

    public ObservableCollection<string> ComPorts { get; } = [];

    public ObservableCollection<DtcRow> Dtcs { get; } = [];

    public ObservableCollection<LivePidRow> Pids { get; } = [];

    public ObservableCollection<MonitorRow> Monitors { get; } = [];

    public ObservableCollection<FreezeRow> FreezeFrame { get; } = [];

    // ------------------------------------------------------------------ comandos

    public ICommand RefreshPortsCommand { get; }
    public ICommand ConnectCommand { get; }
    public ICommand DisconnectCommand { get; }
    public ICommand ReadDtcsCommand { get; }
    public ICommand ClearDtcsCommand { get; }
    public ICommand LoadPidsCommand { get; }
    public ICommand StartLiveCommand { get; }
    public ICommand StopLiveCommand { get; }
    public ICommand SelectAllPidsCommand { get; }
    public ICommand SelectNoPidsCommand { get; }
    public ICommand ReadVehicleInfoCommand { get; }
    public ICommand ReadFreezeFrameCommand { get; }
    public ICommand SendTerminalCommand { get; }
    public ICommand ClearTerminalCommand { get; }
    public ICommand ClearLogCommand { get; }
    public ICommand SaveLogCommand { get; }

    // ------------------------------------------------------------------ propiedades enlazadas

    public int SelectedConnectionType
    {
        get => _selectedConnectionType;
        set
        {
            if (SetField(ref _selectedConnectionType, value))
            {
                OnPropertyChanged(nameof(IsSerial));
                OnPropertyChanged(nameof(IsBle));
                OnPropertyChanged(nameof(IsTcp));
            }
        }
    }

    public bool IsSerial => SelectedConnectionType == 0;

    public bool IsBle => SelectedConnectionType == 1;

    public bool IsTcp => SelectedConnectionType == 2;

    public string? SelectedComPort { get => _selectedComPort; set => SetField(ref _selectedComPort, value); }

    public int SelectedBaudRate { get => _selectedBaudRate; set => SetField(ref _selectedBaudRate, value); }

    public string Host { get => _host; set => SetField(ref _host, value); }

    public int TcpPort { get => _tcpPort; set => SetField(ref _tcpPort, value); }

    public int SelectedProtocol { get => _selectedProtocol; set => SetField(ref _selectedProtocol, value); }

    public bool IsConnected
    {
        get => _isConnected;
        private set
        {
            if (SetField(ref _isConnected, value))
            {
                OnPropertyChanged(nameof(IsDisconnected));
            }
        }
    }

    public bool IsDisconnected => !IsConnected;

    public bool IsBusy { get => _isBusy; private set => SetField(ref _isBusy, value); }

    public bool IsLiveRunning { get => _isLiveRunning; private set => SetField(ref _isLiveRunning, value); }

    public string Status { get => _status; private set => SetField(ref _status, value); }

    public string AdapterInfo { get => _adapterInfo; private set => SetField(ref _adapterInfo, value); }

    public string ProtocolInfo { get => _protocolInfo; private set => SetField(ref _protocolInfo, value); }

    public string Voltage { get => _voltage; private set => SetField(ref _voltage, value); }

    public string Unsupported { get => _unsupported; private set => SetField(ref _unsupported, value); }

    public string MilStatus { get => _milStatus; private set => SetField(ref _milStatus, value); }

    public string Vin { get => _vin; private set => SetField(ref _vin, value); }

    public string MonitorSummary { get => _monitorSummary; private set => SetField(ref _monitorSummary, value); }

    public string FreezeFrameDtc { get => _freezeFrameDtc; private set => SetField(ref _freezeFrameDtc, value); }

    public string TerminalInput { get => _terminalInput; set => SetField(ref _terminalInput, value); }

    public string TerminalOutput { get => _terminalOutput; private set => SetField(ref _terminalOutput, value); }

    public string LogText => _log.ToString();

    // ------------------------------------------------------------------ conexión

    private bool CanUseAdapter() => IsConnected && !IsBusy && !IsLiveRunning;

    private Task ScanBleAsync() => RunAsync("Buscando dispositivos Bluetooth LE (8 s)…", async () =>
    {
        var devices = await BleTransport.ScanAsync(TimeSpan.FromSeconds(8));
        BleDevices.Clear();
        foreach (var device in devices)
        {
            BleDevices.Add(device);
        }
        SelectedBleDevice = BleDevices.FirstOrDefault();
        int obd = devices.Count(d => d.LooksLikeObd);
        Status = devices.Count == 0
            ? "No se encontraron dispositivos BLE. ¿El adaptador está conectado al auto con la llave en ON?"
            : $"Se encontraron {devices.Count} dispositivo(s) BLE; {obd} parecen adaptadores OBD.";
    });

    private void RefreshPorts()
    {
        string? previous = SelectedComPort;
        ComPorts.Clear();
        foreach (string port in SerialPortTransport.GetPortNames())
        {
            ComPorts.Add(port);
        }
        SelectedComPort = previous is not null && ComPorts.Contains(previous) ? previous : ComPorts.LastOrDefault();
    }

    private Task ConnectAsync() => RunAsync("Conectando…", async () =>
    {
        IObdTransport transport = SelectedConnectionType switch
        {
            0 => new SerialPortTransport(SelectedComPort ?? throw new InvalidOperationException("Selecciona un puerto COM (empareja primero el adaptador Bluetooth en Windows)."), SelectedBaudRate),
            1 => new BleTransport(SelectedBleDevice ?? throw new InvalidOperationException("Pulsa 'Buscar' y elige el adaptador Bluetooth LE.")),
            2 => new TcpTransport(Host.Trim(), TcpPort),
            4 => new SimulatorTransport(new Elm327Simulator { CarProtocol = 5, RequiredHeader = "8110F1" }),
            _ => new SimulatorTransport(),
        };
        var options = SelectedProtocol switch
        {
            DeepSearchOption => new ConnectOptions(DeepSearch: true),
            >= VariantOptionBase => new ConnectOptions(VariantId: ObdProtocols.Variants[SelectedProtocol - VariantOptionBase].Id),
            _ => new ConnectOptions(SelectedProtocol),
        };
        var client = new ObdClient(transport);
        client.Elm.Traffic += OnTraffic;
        var progress = new Progress<string>(s => Status = s);
        _connectCts = new CancellationTokenSource();
        try
        {
            await client.ConnectAsync(options, progress, _connectCts.Token);
        }
        catch
        {
            client.Elm.Traffic -= OnTraffic;
            await client.DisposeAsync();
            Unsupported = client.UnsupportedAtCommands.Count == 0 ? "Ninguno" : string.Join(", ", client.UnsupportedAtCommands);
            throw;
        }
        finally
        {
            _connectCts.Dispose();
            _connectCts = null;
        }

        _client = client;
        IsConnected = true;
        AdapterInfo = $"{client.AdapterVersion}  ·  {transport.Description}";
        string variant = client.ActiveVariant is { } v ? $"  ·  Variante: {v.Name} [{v.Id}]" : string.Empty;
        ProtocolInfo = $"{client.ProtocolNumber}) {ObdProtocols.GetName(client.ProtocolNumber)}{variant}  ·  ATDP: {client.ProtocolDescription}";
        Voltage = await client.ReadBatteryVoltageAsync();
        Unsupported = client.UnsupportedAtCommands.Count == 0 ? "Ninguno" : string.Join(", ", client.UnsupportedAtCommands);
        Status = client.ActiveVariant is { } found && options.DeepSearch
            ? $"Conectado con la variante '{found.Name}'. Para conectar directo la próxima vez, elígela en 'Protocolo del vehículo'."
            : $"Conectado usando {ObdProtocols.GetName(client.ProtocolNumber)}.";
    });

    private async Task DisconnectAsync()
    {
        StopLive();
        if (_client is not null)
        {
            _client.Elm.Traffic -= OnTraffic;
            await _client.DisposeAsync();
            _client = null;
        }
        IsConnected = false;
        AdapterInfo = ProtocolInfo = Voltage = Unsupported = "—";
        Status = "Desconectado.";
        AppendLog("INFO", "Desconectado.");
    }

    public async Task ShutdownAsync()
    {
        if (IsConnected)
        {
            await DisconnectAsync();
        }
    }

    // ------------------------------------------------------------------ códigos

    private Task ReadDtcsAsync() => RunAsync("Leyendo códigos de falla…", async () =>
    {
        var client = RequireClient();
        var dtcs = await client.ReadDtcsAsync();
        Dtcs.Clear();
        foreach (var d in dtcs.OrderBy(d => d.Kind).ThenBy(d => d.Code))
        {
            Dtcs.Add(new DtcRow(d.Code, KindName(d.Kind), d.Ecu, d.Description));
        }
        var status = await client.ReadMonitorStatusAsync();
        MilStatus = status is null
            ? string.Empty
            : $"Luz de falla (MIL): {(status.MilOn ? "ENCENDIDA" : "apagada")}   ·   La ECU reporta {status.DtcCount} código(s) confirmado(s)";
        Status = dtcs.Count == 0 ? "Sin códigos de falla." : $"Se encontraron {dtcs.Count} código(s).";
    });

    private async Task ClearDtcsAsync()
    {
        var answer = MessageBox.Show(
            "¿Borrar los códigos de falla?\n\n" +
            "Esto apaga la luz MIL, borra el freeze frame y reinicia los monitores de readiness " +
            "(el auto no pasará una verificación de emisiones hasta completar sus ciclos de manejo).\n\n" +
            "Hazlo con la llave en ON y el motor APAGADO.",
            "Borrar códigos", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }
        await RunAsync("Borrando códigos…", async () =>
        {
            bool ok = await RequireClient().ClearDtcsAsync();
            Status = ok ? "Códigos borrados." : "La ECU no confirmó el borrado (¿motor encendido?).";
        });
        await ReadDtcsAsync();
    }

    private static string KindName(DtcKind kind) => kind switch
    {
        DtcKind.Confirmed => "Confirmado",
        DtcKind.Pending => "Pendiente",
        DtcKind.Permanent => "Permanente",
        _ => kind.ToString(),
    };

    // ------------------------------------------------------------------ datos en vivo

    private Task LoadPidsAsync() => RunAsync("Consultando PIDs soportados…", async () =>
    {
        var supported = await RequireClient().GetSupportedPidsAsync();
        Pids.Clear();
        foreach (int pid in supported.Where(p => p % 0x20 != 0))
        {
            Pids.Add(new LivePidRow(pid, PidDefinitions.GetName(pid)) { Selected = DefaultLivePids.Contains(pid) });
        }
        Status = $"El vehículo soporta {Pids.Count} parámetros en el modo 01.";
    });

    private void SetAllPids(bool selected)
    {
        foreach (var row in Pids)
        {
            row.Selected = selected;
        }
    }

    private async Task StartLiveAsync()
    {
        var client = RequireClient();
        _liveCts = new CancellationTokenSource();
        var ct = _liveCts.Token;
        IsLiveRunning = true;
        Status = "Leyendo datos en vivo…";
        CommandManager.InvalidateRequerySuggested();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var selected = Pids.Where(p => p.Selected).ToList();
                if (selected.Count == 0)
                {
                    break;
                }
                foreach (var row in selected)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var reading = (await client.ReadPidAsync(row.Pid, ct)).FirstOrDefault();
                        if (reading is null)
                        {
                            row.Value = "sin respuesta";
                        }
                        else
                        {
                            row.Value = reading.Display;
                            row.Unit = reading.Unit;
                            row.Ecu = reading.Ecu;
                        }
                    }
                    catch (ElmTimeoutException)
                    {
                        row.Value = "timeout";
                    }
                    catch (ObdException ex)
                    {
                        row.Value = ex.Message;
                    }
                    row.Updated = DateTime.Now.ToString("HH:mm:ss");
                }
                await Task.Delay(50, ct);
            }
            Status = "Lectura en vivo detenida.";
        }
        catch (OperationCanceledException)
        {
            Status = "Lectura en vivo detenida.";
        }
        catch (Exception ex)
        {
            Status = "Error en la lectura en vivo: " + ex.Message;
            AppendLog("ERROR", ex.ToString());
        }
        finally
        {
            IsLiveRunning = false;
            _liveCts.Dispose();
            _liveCts = null;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void StopLive() => _liveCts?.Cancel();

    // ------------------------------------------------------------------ vehículo

    private Task ReadVehicleInfoAsync() => RunAsync("Leyendo información del vehículo…", async () =>
    {
        var client = RequireClient();
        Vin = await client.ReadVinAsync() ?? "(el vehículo no reporta VIN por OBD)";
        var status = await client.ReadMonitorStatusAsync();
        Monitors.Clear();
        if (status is null)
        {
            MonitorSummary = "La ECU no respondió el estado de monitores.";
        }
        else
        {
            MonitorSummary = $"{status.Summary}   ·   Encendido por {status.IgnitionType}   ·   ECU {status.Ecu}";
            foreach (var m in status.Monitors)
            {
                Monitors.Add(new MonitorRow(m.Name, m.Available ? "Sí" : "No", !m.Available ? "—" : m.Complete ? "Completo" : "Incompleto"));
            }
        }
        Voltage = await client.ReadBatteryVoltageAsync();
        Status = "Información del vehículo actualizada.";
    });

    private Task ReadFreezeFrameAsync() => RunAsync("Leyendo freeze frame…", async () =>
    {
        var ff = await RequireClient().ReadFreezeFrameAsync();
        FreezeFrame.Clear();
        if (ff?.DtcCode is null)
        {
            FreezeFrameDtc = "No hay freeze frame guardado.";
        }
        else
        {
            FreezeFrameDtc = $"Guardado por el código {ff.DtcCode}: {ff.DtcDescription}  (ECU {ff.Ecu})";
            foreach (var r in ff.Readings)
            {
                FreezeFrame.Add(new FreezeRow(r.Name, r.Display, r.Unit));
            }
        }
        Status = "Freeze frame leído.";
    });

    // ------------------------------------------------------------------ terminal

    private Task SendTerminalAsync() => RunAsync("Enviando comando…", async () =>
    {
        string command = TerminalInput.Trim();
        TerminalInput = string.Empty;
        var lines = await RequireClient().Elm.SendAsync(command, TimeSpan.FromSeconds(10));
        var sb = new StringBuilder(TerminalOutput);
        sb.Append("> ").AppendLine(command);
        foreach (string line in lines)
        {
            sb.AppendLine(line);
        }
        sb.AppendLine();
        TerminalOutput = sb.ToString();
        Status = "Listo.";
    });

    // ------------------------------------------------------------------ registro

    private void OnTraffic(TrafficDirection direction, string text)
    {
        string prefix = direction switch
        {
            TrafficDirection.Sent => ">>",
            TrafficDirection.Received => "<<",
            _ => "··",
        };
        _ui.BeginInvoke(() => AppendLog(prefix, text));
    }

    private void AppendLog(string prefix, string text)
    {
        _log.Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append(' ').Append(prefix).Append(' ').AppendLine(text);
        if (_log.Length > MaxLogChars)
        {
            _log.Remove(0, _log.Length - MaxLogChars / 2);
        }
        OnPropertyChanged(nameof(LogText));
    }

    private void SaveLog()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Texto (*.txt)|*.txt",
            FileName = $"obd-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
        };
        if (dialog.ShowDialog() == true)
        {
            File.WriteAllText(dialog.FileName, _log.ToString(), Encoding.UTF8);
            Status = $"Registro guardado en {dialog.FileName}";
        }
    }

    private void LoadCustomDescriptions()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "dtc-descriptions.csv");
        if (File.Exists(path))
        {
            int n = DtcDescriptions.LoadCsv(path);
            AppendLog("INFO", $"Cargadas {n} descripciones de códigos desde {path}");
        }
    }

    // ------------------------------------------------------------------ utilidades

    private ObdClient RequireClient() => _client ?? throw new InvalidOperationException("No hay conexión con el adaptador.");

    private async Task RunAsync(string status, Func<Task> action)
    {
        IsBusy = true;
        Status = status;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            Status = "Operación cancelada.";
        }
        catch (Exception ex)
        {
            Status = "Error: " + ex.Message;
            AppendLog("ERROR", ex.Message);
        }
        finally
        {
            IsBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
