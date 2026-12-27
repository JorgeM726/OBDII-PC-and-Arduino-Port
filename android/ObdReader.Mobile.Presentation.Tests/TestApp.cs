using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Simulation;
using ObdReader.Core.Transports;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Receipts;
using ObdReader.Mobile.Presentation.Report;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Trips;
using ObdReader.Mobile.Presentation.Upkeep;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>La app completa sin pantallas: la sesión, los seis ViewModels y servicios falsos.</summary>
internal sealed class TestApp : IDialogService, IClipboardService, IScreenService, ITransportFactory, IBluetoothDiscovery, IBluetoothPermission, IShareService, ISettingsStore, IFuelPriceSource, IBackgroundReading, ILocationSource, IReceiptReader, IUpkeepNotifier, IReportFile
{
    private readonly SimulatorTransportFactory _simulators;
    private readonly Dictionary<ICommand, bool> _buttons = [];
    private readonly FakeClock? _clock;
    private Elm327Simulator? _lastSimulator;

    /// <param name="saved">Ajustes guardados. Pasar los de otra TestApp simula cerrar la app y volver a abrirla.</param>
    /// <param name="clock">Reloj de la app y del vehículo simulado.</param>
    /// <param name="trips">Los viajes guardados de otra TestApp.</param>
    public TestApp(UiThread ui, TimeSpan responseDelay = default, Dictionary<string, string>? saved = null, FakeClock? clock = null, TripStore? trips = null, RouteStore? routes = null)
    {
        Saved = saved ?? [];
        _clock = clock;
        var settings = Settings = new AppSettings(this);
        _simulators = new SimulatorTransportFactory(responseDelay);
        Session = new ObdSession(this, ui, this, new TrafficLog());
        Connection = new ConnectionViewModel(Session, this, this, this, this, settings);
        Dtc = new DtcViewModel(Session, this);
        Trips = trips ?? new TripStore(":memory:");
        Recorder = new TripRecorder(settings, Trips, Session.Log);
        Driving = new DrivingComputer(settings, Recorder, clock ?? TimeProvider.System);
        Fuel = new FuelViewModel(settings, Driving, this, this, this, clock ?? TimeProvider.System);
        Clock = clock ?? TimeProvider.System;
        Routes = routes ?? new RouteStore(":memory:");
        Route = new RouteRecorder(settings, Routes, Recorder, Driving, this, Session.Log, Clock);
        Reader = CreateReader();
        Live = new LiveDataViewModel(Session, settings, Reader, Fuel);
        TripList = new TripsViewModel(Trips, Routes, Recorder, Route, Driving, this, this, Session.Log, Clock);
        Vehicle = new VehicleViewModel(Session, this);
        Upkeep = new UpkeepBook(settings, Driving, Clock);
        Reminder = new UpkeepReminder(Upkeep, settings, Recorder, this, Clock);
        Services = new UpkeepViewModel(Upkeep, Driving, Recorder, Reminder, this, this);
        Report = new ReportViewModel(Reader, Upkeep, settings, this, new AppDetails("9.9.9", "Android de prueba"), Clock);
        Terminal = new TerminalViewModel(Session);
        Log = new LogViewModel(Session, ui, this, this, new AppDetails("9.9.9", "Android de prueba"));

        foreach (INotifyPropertyChanged source in new INotifyPropertyChanged[] { Session, Connection, Dtc, Live, Fuel, Vehicle, Services, Report, Terminal, Log })
        {
            source.PropertyChanged += (s, e) => ui.OnBoundChange($"{s!.GetType().Name}.{e.PropertyName}");
        }
        foreach (INotifyCollectionChanged source in new INotifyCollectionChanged[] { Live.Pids, Live.VisiblePids, Live.ConstantPids, Vehicle.Monitors, Vehicle.FreezeFrame, Terminal.History })
        {
            source.CollectionChanged += (s, _) => ui.OnBoundChange(s!.GetType().ToString());
        }
        foreach (INotifyPropertyChanged source in Live.Views.SelectMany(v => v.Gauges.Concat<INotifyPropertyChanged>(v.Cards).Append(v)))
        {
            source.PropertyChanged += (s, e) => ui.OnBoundChange($"{s!.GetType().Name}.{e.PropertyName}");
        }
        Live.Pids.CollectionChanged += (_, e) =>
        {
            foreach (LivePidRow row in e.NewItems ?? Array.Empty<LivePidRow>())
            {
                row.PropertyChanged += (_, change) => ui.OnBoundChange($"LivePidRow.{change.PropertyName}");
            }
        };
        Log.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LogViewModel.Lines))
            {
                Log.Lines.CollectionChanged += (_, _) => ui.OnBoundChange("LogViewModel.Lines");
            }
        };
        foreach (IRelayCommand command in new IRelayCommand[]
                 {
                     Connection.ConnectCommand, Connection.DisconnectCommand, Dtc.ReadCommand, Dtc.ClearCommand,
                     Live.LoadPidsCommand, Live.StartCommand, Live.StopCommand, Vehicle.ReadInfoCommand,
                     Vehicle.ReadFreezeFrameCommand, Vehicle.CopyVinCommand, Terminal.SendCommand,
                     Connection.ShowPairedCommand, Connection.SearchCommand, Report.ReadCommand, Report.ShareCommand, Session.ReconnectCommand, Session.CancelConnectCommand,
                 })
        {
            TrackButton(command, ui);
        }
        TrackButton(Connection.SearchCancelCommand, ui);
        ui.Finishing += AssertButtonsUpToDate;
        Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ObdSession.Status))
            {
                Statuses.Add(Session.Status);
            }
        };
    }

    public Dictionary<string, string> Saved { get; }

    public ObdSession Session { get; }
    public ConnectionViewModel Connection { get; }
    public DtcViewModel Dtc { get; }
    /// <summary>En la app se crea la primera vez que hace falta, y ya puede haber conexión.</summary>
    public LiveReader CreateReader() => new(Session, Driving, Fuel, Route, this, Clock);

    public LiveReader Reader { get; }

    private AppSettings Settings { get; }

    public CarDashboard CreateCar() => new(Settings, Reader, Connection);

    public List<bool> BackgroundRequests { get; } = [];

    void IBackgroundReading.SetRunning(bool running) => BackgroundRequests.Add(running);

    /// <summary>Lo que el lector ve en la foto de la factura. null = el usuario no toma ninguna.</summary>
    public Func<PhotoArea?, PhotoText>? Receipt { get; set; }

    /// <summary>Copias de trabajo que siguen en el teléfono.</summary>
    public List<string> Photos { get; } = [];

    Task<string?> IReceiptReader.GetPhotoAsync(bool camera)
    {
        if (Receipt is null)
        {
            return Task.FromResult<string?>(null);
        }
        Photos.Add(camera ? "camara.jpg" : "galeria.jpg");
        return Task.FromResult<string?>(Photos[^1]);
    }

    async Task<PhotoText> IReceiptReader.ReadAsync(string photo, PhotoArea? area, CancellationToken cancel)
    {
        await Task.Yield();
        cancel.ThrowIfCancellationRequested();
        return Receipt!(area);
    }

    void IReceiptReader.Discard(string photo) => Photos.Remove(photo);

    private TimeProvider Clock { get; }

    public UpkeepBook Upkeep { get; }
    public UpkeepReminder Reminder { get; }
    public UpkeepViewModel Services { get; }

    public ReportViewModel Report { get; }

    /// <summary>Los informes que se compartieron.</summary>
    public List<DiagnosticReport> Reports { get; } = [];

    Task IReportFile.ShareAsync(DiagnosticReport report)
    {
        if (ShareProblem is { } problem)
        {
            throw new IOException(problem);
        }
        Reports.Add(report);
        return Task.CompletedTask;
    }

    public bool NoticesAllowed { get; set; } = true;

    /// <summary>Los avisos de mantenimiento, en orden. "~" = solo cambió el texto; "x" = se quitó.</summary>
    public List<string> Notices { get; } = [];

    bool IUpkeepNotifier.IsAllowed => NoticesAllowed;

    Task IUpkeepNotifier.RequestAsync()
    {
        NoticesAllowed = true;
        return Task.CompletedTask;
    }

    void IUpkeepNotifier.Show(UpkeepNotice notice, bool alert) => Notices.Add($"{(alert ? string.Empty : "~")}{notice.Title}: {notice.Text}");

    void IUpkeepNotifier.Clear()
    {
        if (Notices.Count > 0 && Notices[^1] != "x")
        {
            Notices.Add("x");
        }
    }

    public DrivingComputer Driving { get; }
    public TripStore Trips { get; }
    public TripRecorder Recorder { get; }
    public RouteStore Routes { get; }
    public RouteRecorder Route { get; }

    public bool LocationAllowed { get; set; }

    /// <summary>Lo que contesta el usuario cuando se le pide la ubicación.</summary>
    public bool LocationAnswer { get; set; } = true;

    public bool IsLocating { get; private set; }

    /// <summary>El GPS da una posición.</summary>
    public void Move(GeoFix fix) => Moved?.Invoke(fix);

    private event Action<GeoFix>? Moved;

    event Action<GeoFix>? ILocationSource.Moved
    {
        add => Moved += value;
        remove => Moved -= value;
    }

    bool ILocationSource.IsAllowed => LocationAllowed;

    Task<bool> ILocationSource.RequestAsync() => Task.FromResult(LocationAllowed = LocationAnswer);

    void ILocationSource.SetRunning(bool running) => IsLocating = running;

    public TripsViewModel TripList { get; }
    public FuelViewModel Fuel { get; }
    public LiveDataViewModel Live { get; }
    public VehicleViewModel Vehicle { get; }
    public TerminalViewModel Terminal { get; }
    public LogViewModel Log { get; }

    /// <summary>Todos los textos de estado, en orden.</summary>
    public List<string> Statuses { get; } = [];

    public List<IObdTransport> Transports { get; } = [];

    /// <summary>A qué se pidió conectar, en orden.</summary>
    public List<ConnectionTarget> Targets { get; } = [];

    /// <summary>Todo lo que se escribió hacia el adaptador, comando por comando.</summary>
    public List<string> Written { get; } = [];

    /// <summary>Comandos enviados sin haber leído completa la respuesta anterior (spec §2: nunca debe pasar).</summary>
    public List<string> Overlaps { get; } = [];

    public Elm327Simulator Simulator => _lastSimulator!;

    /// <summary>Se aplica a cada simulador antes de conectar.</summary>
    public Action<Elm327Simulator>? SetupSimulator { get; set; }

    /// <summary>Si no es null, reemplaza al transporte del simulador.</summary>
    public Func<IObdTransport, IObdTransport>? WrapTransport { get; set; }

    /// <summary>El vehículo "real" de las pruebas es una D-Max manejando.</summary>
    public bool RealVehicleIsTruck { get; init; }

    public bool ConfirmAnswer { get; set; } = true;
    public List<string> Dialogs { get; } = [];
    public string? Clipboard { get; private set; }
    public List<bool> ScreenRequests { get; } = [];

    // ---- Bluetooth
    public static readonly BluetoothDeviceInfo Adapter = new("00:11:22:33:44:55", "OBDII", IsPaired: true);
    public List<BluetoothDeviceInfo> Paired { get; } = [Adapter];
    public List<BluetoothDeviceInfo> Nearby { get; } = [];

    /// <summary>La búsqueda no termina sola: espera a que la cancelen.</summary>
    public bool ScanForever { get; set; }

    /// <summary>Mensaje de la plataforma si no hay Bluetooth o está apagado.</summary>
    public string? BluetoothProblem { get; set; }

    public bool PermissionGranted { get; set; } = true;
    public bool PermissionAnswer { get; set; }
    public int PermissionRequests { get; private set; }
    public int SettingsOpened { get; private set; }

    public List<(string Title, string FileName, string Content)> Shared { get; } = [];
    public string? ShareProblem { get; set; }

    /// <summary>
    /// Lo que mostraría un botón enlazado al comando: solo vuelve a preguntar cuando el comando avisa que cambió,
    /// igual que en la pantalla. Preguntar directamente a CanExecute escondería un aviso que falta.
    /// </summary>
    public bool IsEnabled(ICommand command) => _buttons[command];

    /// <summary>Ningún botón se quedó con un estado viejo porque su comando no avisó.</summary>
    public void AssertButtonsUpToDate() => Assert.All(_buttons, b => Assert.Equal(b.Key.CanExecute(null), b.Value));

    public async Task ConnectAsync(ConnectionKind kind = ConnectionKind.Simulator, int protocol = 0)
    {
        Select(kind, protocol);
        if (kind == ConnectionKind.BluetoothClassic)
        {
            Connection.SelectedDevice = Adapter;
        }
        ScreenRequests.Clear();
        await Connection.ConnectCommand.ExecuteAsync(null);
        Assert.True(Session.IsConnected, Session.Status);
        Assert.Equal([true, false], ScreenRequests);  // encendida mientras conecta
        ScreenRequests.Clear();
    }

    /// <summary>Abre una vista de En vivo.</summary>
    public void Show(string view) => Live.SelectViewCommand.Execute(Live.Views.Single(v => v.Name == view));

    public void Select(ConnectionKind kind, int protocol = 0)
    {
        Connection.SelectedConnection = Connection.Connections.Single(c => c.Kind == kind);
        Connection.SelectedProtocol = Connection.Protocols.Single(p => p.Number == protocol);
    }

    public static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        for (int i = 0; i < 1000; i++)
        {
            if (condition())
            {
                return;
            }
            await Task.Delay(10);
        }
        Assert.Fail($"Tiempo agotado esperando: {what}");
    }

    private void TrackButton(ICommand command, UiThread ui)
    {
        _buttons[command] = command.CanExecute(null);
        command.CanExecuteChanged += (_, _) =>
        {
            ui.OnBoundChange("CanExecuteChanged");
            _buttons[command] = command.CanExecute(null);
        };
    }

    // ------------------------------------------------------------------ servicios falsos

    IReadOnlyList<ConnectionKind> ITransportFactory.AvailableKinds => [ConnectionKind.BluetoothClassic, .. _simulators.AvailableKinds];

    IObdTransport ITransportFactory.Create(ConnectionTarget target)
    {
        Targets.Add(target);
        // El "vehículo real" de las pruebas también es un simulador: lo que cambia es cómo lo trata la app.
        var transport = _simulators.Create(
            target.IsRealVehicle ? new ConnectionTarget(RealVehicleIsTruck ? ConnectionKind.SimulatorTruck : ConnectionKind.Simulator) : target);
        _lastSimulator = ((SimulatorTransport)transport).Simulator;
        if (_clock is not null)
        {
            var start = _clock.GetUtcNow();
            _lastSimulator.Clock = () => _clock.GetUtcNow() - start;
        }
        SetupSimulator?.Invoke(_lastSimulator);
        transport = new RecordingTransport(transport, Written, Overlaps);
        transport = WrapTransport?.Invoke(transport) ?? transport;
        Transports.Add(transport);
        return transport;
    }

    Task<bool> IDialogService.ConfirmAsync(string title, string message, string accept, string cancel)
    {
        Dialogs.Add(message);
        return Task.FromResult(ConfirmAnswer);
    }

    /// <summary>Lo que el usuario escribe en cada pregunta, en orden. null = cerró sin escribir.</summary>
    public Queue<double?> Numbers { get; } = new();

    Task<double?> IDialogService.AskNumberAsync(string title, string message, string accept, string cancel, string placeholder, bool odometer)
    {
        Dialogs.Add(message);
        return Task.FromResult(Numbers.Dequeue());
    }

    /// <summary>Lo que contesta la página de precios. null = sin internet.</summary>
    public FuelPriceList? PublishedPrices { get; set; }

    public int PriceRequests { get; private set; }

    Task<FuelPriceList?> IFuelPriceSource.GetAsync(CancellationToken ct)
    {
        PriceRequests++;
        return Task.FromResult(PublishedPrices);
    }

    Task IClipboardService.SetTextAsync(string text)
    {
        Clipboard = text;
        return Task.CompletedTask;
    }

    void IScreenService.KeepScreenOn(bool on) => ScreenRequests.Add(on);

    string? ISettingsStore.Get(string key) => Saved.GetValueOrDefault(key);

    void ISettingsStore.Set(string key, string? value)
    {
        if (value is null)
        {
            Saved.Remove(key);
        }
        else
        {
            Saved[key] = value;
        }
    }

    Task<IReadOnlyList<BluetoothDeviceInfo>> IBluetoothDiscovery.GetPairedAsync() => BluetoothProblem is { } problem
        ? throw new IOException(problem)
        : Task.FromResult<IReadOnlyList<BluetoothDeviceInfo>>([.. Paired]);

    async IAsyncEnumerable<BluetoothDeviceInfo> IBluetoothDiscovery.ScanAsync([EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var device in Nearby)
        {
            await Task.Yield();
            yield return device;
        }
        await Task.Delay(ScanForever ? Timeout.InfiniteTimeSpan : TimeSpan.Zero, ct);
    }

    bool IBluetoothPermission.IsGranted => PermissionGranted;

    Task<bool> IBluetoothPermission.RequestAsync()
    {
        PermissionRequests++;
        PermissionGranted = PermissionAnswer;
        return Task.FromResult(PermissionAnswer);
    }

    void IBluetoothPermission.OpenAppSettings() => SettingsOpened++;

    Task IShareService.ShareTextFileAsync(string title, string fileName, string content)
    {
        if (ShareProblem is { } problem)
        {
            throw new IOException(problem);
        }
        Shared.Add((title, fileName, content));
        return Task.CompletedTask;
    }
}

/// <summary>Un reloj que solo avanza cuando la prueba lo dice.</summary>
internal sealed class FakeClock : TimeProvider
{
    private long _ticks = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero).Ticks;

    /// <summary>Guatemala, corra donde corra la prueba.</summary>
    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("prueba", TimeSpan.FromHours(-6), null, null);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public override DateTimeOffset GetUtcNow() => new(GetTimestamp(), TimeSpan.Zero);

    public void Advance(TimeSpan time) => Interlocked.Add(ref _ticks, time.Ticks);
}

/// <summary>Anota cada escritura: es lo que de verdad saldría hacia el adaptador.</summary>
internal sealed class RecordingTransport(IObdTransport inner, List<string> written, List<string> overlaps) : IObdTransport
{
    private volatile bool _answering;

    public string Description => inner.Description;
    public bool IsOpen => inner.IsOpen;
    public Task OpenAsync(CancellationToken ct = default) => inner.OpenAsync(ct);
    public Task<byte[]> TakePendingInputAsync(CancellationToken ct = default) => inner.TakePendingInputAsync(ct);
    public ValueTask DisposeAsync() => inner.DisposeAsync();

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        int n = await inner.ReadAsync(buffer, ct);
        if (buffer.Span[..n].Contains((byte)'>'))
        {
            _answering = false;
        }
        return n;
    }

    public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        string command = Encoding.ASCII.GetString(data.Span);
        lock (written)
        {
            written.Add(command);
            if (_answering)
            {
                overlaps.Add(command);
            }
        }
        _answering = true;
        return inner.WriteAsync(data, ct);
    }
}

/// <summary>Transporte que falla cuando la prueba lo pide, como un adaptador que se desconecta.</summary>
internal sealed class BreakableTransport(IObdTransport inner) : IObdTransport
{
    public volatile bool Broken;
    public volatile bool Silent;

    /// <summary>El enlace se cayó y la plataforma ya lo sabe.</summary>
    public volatile bool LinkLost;

    /// <summary>El comando llega al vehículo, pero su respuesta se pierde.</summary>
    public string? LoseAnswerTo { get; set; }

    /// <summary>Respuestas que reemplazan a las del vehículo simulado, por comando.</summary>
    public Dictionary<string, string> Answers { get; init; } = [];

    /// <summary>Justo antes de contestar ese comando.</summary>
    public Action<string>? Answering { get; set; }

    private readonly Queue<byte> _scripted = new();

    public bool Disposed { get; private set; }
    public string Description => inner.Description;
    public bool IsOpen => !LinkLost && inner.IsOpen;

    public Task OpenAsync(CancellationToken ct = default) => inner.OpenAsync(ct);

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        if (Broken)
        {
            throw new IOException("Adaptador desconectado");
        }
        Answering?.Invoke(Encoding.ASCII.GetString(data.Span).TrimEnd('\r'));
        if (Answers.TryGetValue(Encoding.ASCII.GetString(data.Span).TrimEnd('\r'), out string? answer))
        {
            foreach (byte b in Encoding.ASCII.GetBytes(answer + "\r\r>"))
            {
                _scripted.Enqueue(b);
            }
            return;
        }
        if (!Silent)
        {
            await inner.WriteAsync(data, ct);
            if (LoseAnswerTo is { } command && Encoding.ASCII.GetString(data.Span) == command + "\r")
            {
                await inner.TakePendingInputAsync(ct);
            }
        }
    }

    public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (Broken)
        {
            throw new IOException("Adaptador desconectado");
        }
        int n = 0;
        while (n < buffer.Length && _scripted.TryDequeue(out byte b))
        {
            buffer.Span[n++] = b;
        }
        return n > 0 ? Task.FromResult(n) : inner.ReadAsync(buffer, ct);
    }

    public Task<byte[]> TakePendingInputAsync(CancellationToken ct = default) => inner.TakePendingInputAsync(ct);

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return Broken ? throw new IOException("Ya estaba cerrado") : inner.DisposeAsync();
    }
}
