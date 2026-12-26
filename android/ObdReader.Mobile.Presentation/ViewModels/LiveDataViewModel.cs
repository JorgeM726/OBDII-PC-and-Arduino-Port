using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Core.Obd;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Vehicles;

namespace ObdReader.Mobile.Presentation.ViewModels;

/// <summary>Un parámetro de la lista de la vista Todos.</summary>
public sealed partial class LivePidRow(int pid, string name) : ObservableObject
{
    public int Pid { get; } = pid;

    public string PidHex { get; } = $"01 {pid:X2}";

    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool Selected { get; set; }

    partial void OnSelectedChanged(bool value)
    {
        if (!value)
        {
            Clear();  // ya no se lee: ese número quedaría viejo
        }
    }

    internal void Clear() => Value = Unit = Ecu = Updated = string.Empty;

    [ObservableProperty]
    public partial string Value { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Unit { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Ecu { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Updated { get; set; } = string.Empty;
}

public sealed partial class LiveGauge(GaugeSpec spec) : ObservableObject
{
    public GaugeSpec Spec { get; } = spec;

    /// <summary>Dónde va la aguja.</summary>
    [ObservableProperty]
    public partial double Value { get; set; }

    [ObservableProperty]
    public partial string Shown { get; set; } = LiveDataViewModel.NoValue;
}

/// <param name="index">Lugar en la cuadrícula de dos columnas.</param>
public sealed partial class LiveCard(CardSpec spec, string name, int index) : ObservableObject
{
    /// <summary>Qué PID muestra, o -1 si es algo calculado.</summary>
    public int Pid { get; } = spec.Computed is null ? spec.Pid : -1;

    public Computed? Computed { get; } = spec.Computed;

    /// <summary>La del consumo: va en naranja y abre la pantalla Combustible.</summary>
    public bool IsConsumption => Computed == Vehicles.Computed.Consumption;

    public string Name { get; } = name;

    public string Note { get; } = spec.Note;

    public bool HasNote => Note.Length > 0;

    public int Row { get; } = index / 2;

    public int Column { get; } = index % 2;

    [ObservableProperty]
    public partial string Shown { get; set; } = LiveDataViewModel.NoValue;

    [ObservableProperty]
    public partial string Unit { get; set; } = string.Empty;

    /// <summary>Lo mínimo que abarca su mini gráfica. 0 = no lleva.</summary>
    public double ChartSpan { get; } = CarDashboard.SpanOf(LiveKey.Of(spec));

    public bool HasChart => ChartSpan > 0;

    [ObservableProperty]
    public partial IReadOnlyList<HistoryPoint> History { get; set; } = [];
}

/// <summary>Una vista de En vivo. La lista completa (Todos) no tiene relojes ni tarjetas.</summary>
public sealed partial class LiveView : ObservableObject
{
    internal LiveView(string name, IReadOnlyList<LiveGauge> gauges, IReadOnlyList<LiveCard> cards, bool isTrip = false)
    {
        (Name, Gauges, Cards, IsTrip) = (name, gauges, cards, isTrip);
    }

    public string Name { get; }

    /// <summary>Arriba va el resumen del viaje.</summary>
    public bool IsTrip { get; }

    public bool HasGauges => Gauges.Count > 0;

    public IReadOnlyList<LiveGauge> Gauges { get; }

    public LiveGauge? First => Gauges.ElementAtOrDefault(0);

    public LiveGauge? Second => Gauges.ElementAtOrDefault(1);

    public IReadOnlyList<LiveCard> Cards { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }
}

public sealed partial class LiveDataViewModel : SessionViewModel
{
    internal const string NoValue = LiveReader.NoValue;

    private readonly AppSettings _settings;
    private readonly LiveReader _reader;

    // Lo que el usuario marcó o desmarcó en Todos, lo soporte o no este vehículo. Con el simulador es aparte y no se guarda.
    private Dictionary<int, bool> _marks;
    private bool _savesMarks;

    public LiveDataViewModel(ObdSession session, AppSettings settings, LiveReader reader, FuelViewModel fuel) : base(session)
    {
        _settings = settings;
        _reader = reader;
        Fuel = fuel;
        LoadMarks();
        List = new LiveView("Todos", [], []);
        Views =
        [
            .. DMax2015.Views.Select(v => new LiveView(
                v.Name, [.. v.Gauges.Select(g => new LiveGauge(g))], [.. v.Cards.Select((c, i) => new LiveCard(c, LiveReader.NameOf(LiveKey.Of(c)), i))], v.IsTrip)),
            List,
        ];
        SelectedView = Views.FirstOrDefault(v => v.Name == settings.LiveView) ?? Views[0];
        SelectedView.IsSelected = true;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ObdSession.IsLiveRunning))
            {
                OnPropertyChanged(nameof(IsStale));
            }
        };
        reader.SupportedChanged += LoadRows;
        reader.Read += Show;
        reader.Blanked += Blank;
        reader.Computed += ShowComputed;
        reader.AddViewer(() => IsOnScreen && reader.IsPhoneInUse ? WhatToRead() : null);
        LoadRows();  // esta página se crea al abrirla, y ya puede haber conexión
        ShowComputed();
    }

    /// <summary>false en otra sección: no hace falta leer lo que nadie mira.</summary>
    public bool IsOnScreen { get; set; } = true;

    public IReadOnlyList<LiveView> Views { get; }

    public FuelViewModel Fuel { get; }

    private LiveView List { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsList), nameof(IsDashboard))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial LiveView SelectedView { get; private set; }

    public bool IsList => SelectedView == List;

    public bool IsDashboard => !IsList;

    /// <summary>Los números en pantalla no se están actualizando.</summary>
    public bool IsStale => !Session.IsLiveRunning;

    /// <summary>Todos los que soporta el vehículo.</summary>
    public ObservableCollection<LivePidRow> Pids { get; } = [];

    /// <summary>Los que se ven en Todos: los marcados o, para elegir, el resto también.</summary>
    public ObservableCollection<LivePidRow> VisiblePids { get; } = [];

    /// <summary>Los que en este vehículo contestan siempre lo mismo. Van aparte, plegados.</summary>
    public ObservableCollection<LivePidRow> ConstantPids { get; } = [];

    [ObservableProperty]
    public partial bool HasConstantPids { get; private set; }

    [ObservableProperty]
    public partial bool ShowsConstantPids { get; private set; }

    /// <summary>Qué decir cuando la lista de Todos está vacía.</summary>
    public string EmptyListHint => Pids.Count == 0
        ? "Toca Iniciar para ver lo que da el vehículo."
        : "No hay nada marcado. Toca Elegir qué ver y marca al menos uno.";

    /// <summary>Se están marcando los parámetros de la lista.</summary>
    [ObservableProperty]
    public partial bool IsChoosing { get; private set; }

    protected override IEnumerable<IRelayCommand> SessionCommands => [LoadPidsCommand, StartCommand, StopCommand];

    // Sin lista todavía, Iniciar la carga primero.
    private bool CanStart => CanUseAdapter && (Pids.Count == 0 || IsDashboard || Pids.Any(p => p.Selected));

    private bool CanStop => Session.IsLiveRunning;

    [RelayCommand]
    private void SelectView(LiveView view)
    {
        SelectedView.IsSelected = false;
        SelectedView = view;
        view.IsSelected = true;
        _settings.LiveView = view.Name;
    }

    // ------------------------------------------------------------------ viaje

    /// <summary>Promedio del viaje, "42". Una raya si todavía no hay con qué calcularlo.</summary>
    [ObservableProperty]
    public partial string TripAverage { get; private set; } = NoValue;

    [ObservableProperty]
    public partial string TripCost { get; private set; } = NoValue;

    [ObservableProperty]
    public partial string FuelNote { get; private set; } = string.Empty;

    [RelayCommand]
    private void NewTrip() => _reader.StartNewTrip();

    private void ShowComputed()
    {
        (TripAverage, TripCost) = (_reader.TripAverage, _reader.TripCost);
        FuelNote = $"{Fuel.CalibrationNote}. {Fuel.PriceNote}";
        foreach (var card in Views.SelectMany(v => v.Cards))
        {
            if (card.Computed is { } computed)
            {
                Put(card, _reader.Get(computed));
            }
        }
    }

    // ------------------------------------------------------------------ lista

    [RelayCommand(CanExecute = nameof(CanUseAdapter))]
    private Task<bool> LoadPidsAsync() => _reader.LoadSupportedAsync();

    /// <summary>Lo que da el vehículo conectado. Otra conexión puede ser otro vehículo: se descarta todo lo leído.</summary>
    private void LoadRows()
    {
        Reset();
        if (_reader.Supported.Count == 0)
        {
            LoadMarks();  // otra conexión; al actualizar la lista se conserva lo marcado
        }
        foreach (int pid in _reader.Supported)
        {
            bool dmax = _reader.IsDMax;
            var row = new LivePidRow(pid, _reader.NameInList(pid)) { Selected = _marks.GetValueOrDefault(pid, _reader.IsMarkedAtFirst(pid)) };
            row.PropertyChanged += OnRowPropertyChanged;
            Pids.Add(row);
            if (dmax && DMax2015.IsConstant(pid))
            {
                ConstantPids.Add(row);
            }
        }
        HasConstantPids = ConstantPids.Count > 0;
        RefreshVisible();
        StartCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ToggleChoosing()
    {
        IsChoosing = !IsChoosing;
        RefreshVisible();
    }

    [RelayCommand]
    private void ToggleConstantPids() => ShowsConstantPids = !ShowsConstantPids;

    [RelayCommand]
    private void SelectAll() => SetAll(true);

    [RelayCommand]
    private void SelectNone() => SetAll(false);

    private void SetAll(bool selected)
    {
        foreach (var row in Pids)
        {
            row.PropertyChanged -= OnRowPropertyChanged;
            row.Selected = selected;
            row.PropertyChanged += OnRowPropertyChanged;
            _marks[row.Pid] = selected;
        }
        SaveMarks();
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LivePidRow.Selected) && sender is LivePidRow row)
        {
            _marks[row.Pid] = row.Selected;
            SaveMarks();
        }
    }

    [MemberNotNull(nameof(_marks))]
    private void LoadMarks()
    {
        _savesMarks = !Session.IsConnected || Session.IsReadOnly;
        _marks = _savesMarks ? new(_settings.LiveMarks) : [];
    }

    private void SaveMarks()
    {
        if (_savesMarks)
        {
            _settings.LiveMarks = _marks;
        }
        StartCommand.NotifyCanExecuteChanged();
        RefreshVisible();
    }

    /// <summary>Deja en pantalla lo que toca cambiando solo lo necesario, para que la lista no salte.</summary>
    private void RefreshVisible()
    {
        var wanted = Pids.Where(p => IsChoosing || p.Selected).ToList();
        foreach (var row in VisiblePids.Except(wanted).ToList())
        {
            VisiblePids.Remove(row);
        }
        for (int i = 0; i < wanted.Count; i++)
        {
            if (i >= VisiblePids.Count || VisiblePids[i] != wanted[i])
            {
                VisiblePids.Insert(i, wanted[i]);
            }
        }
        OnPropertyChanged(nameof(EmptyListHint));
    }

    private void Reset()
    {
        foreach (var row in Pids)
        {
            row.PropertyChanged -= OnRowPropertyChanged;
        }
        Pids.Clear();
        VisiblePids.Clear();
        ConstantPids.Clear();
        HasConstantPids = false;
        foreach (var gauge in Views.SelectMany(v => v.Gauges))
        {
            (gauge.Value, gauge.Shown) = (0, NoValue);
        }
        foreach (var card in Views.SelectMany(v => v.Cards).Where(c => c.Computed is null))
        {
            Put(card, new LiveValue(NoValue, string.Empty));
        }
    }

    // ------------------------------------------------------------------ lectura

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => Session.StopLive();

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (Pids.Count == 0 && !await LoadPidsAsync())
        {
            return;
        }
        if (IsDashboard || Pids.Any(p => p.Selected))
        {
            await _reader.StartAsync();
        }
    }

    private LiveDemand WhatToRead() => IsList
        ? new([], VisiblePids.Where(p => p.Selected).Select(p => p.Pid).Union(ShowsConstantPids ? ConstantPids.Select(p => p.Pid) : []), Trip: false)
        : new(SelectedView.Gauges.Select(g => g.Spec.Pid), SelectedView.Cards.Where(c => !c.HasNote && c.Computed is null).Select(c => c.Pid), Trip: true);

    private void Show(LiveReading reading)
    {
        if (ReadRow(reading.Pid) is { } row)
        {
            (row.Value, row.Unit, row.Updated) = (reading.Text, reading.Value.Unit, DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
            row.Ecu = reading.Ecu;
        }
        Put(reading.Pid, reading.Value.Number is null ? new LiveValue(NoValue, string.Empty) : reading.Value);
    }

    private void Blank(int pid)
    {
        ReadRow(pid)?.Clear();
        Put(pid, new LiveValue(NoValue, string.Empty));
    }

    private void Put(int pid, LiveValue value)
    {
        foreach (var gauge in Views.SelectMany(v => v.Gauges).Where(g => g.Spec.Pid == pid))
        {
            (gauge.Value, gauge.Shown) = (value.Number ?? 0, value.Shown);
        }
        foreach (var card in Views.SelectMany(v => v.Cards).Where(c => c.Pid == pid && c.Computed is null))
        {
            Put(card, value);
        }
    }

    private void Put(LiveCard card, LiveValue value)
    {
        (card.Shown, card.Unit) = (value.Shown, value.Unit);
        if (card.HasChart)
        {
            card.History = _reader.History.Get(card.Computed is { } computed ? computed : card.Pid, _reader.Now);
        }
    }

    /// <summary>La fila de ese dato, si es de las que se leen: una recién desmarcada no recibe la respuesta que venía en camino.</summary>
    private LivePidRow? ReadRow(int pid) => Pids.FirstOrDefault(p => p.Pid == pid && (p.Selected || ConstantPids.Contains(p)));
}
