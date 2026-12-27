using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Report;
using ObdReader.Mobile.Presentation.Services;
using ObdReader.Mobile.Presentation.Upkeep;

namespace ObdReader.Mobile.Presentation.ViewModels;

/// <summary>El informe para el mecánico: se lee la camioneta, se revisa en la pantalla y se comparte como PDF.</summary>
public sealed partial class ReportViewModel : SessionViewModel
{
    private readonly ReportReader _reader;
    private readonly UpkeepBook _upkeep;
    private readonly AppSettings _settings;
    private readonly IReportFile _file;
    private readonly AppDetails _app;
    private readonly TimeProvider _clock;
    private ReportData? _data;
    private DateTime _readAt;
    private double? _odometer;
    private string? _lastVin;

    public ReportViewModel(LiveReader live, UpkeepBook upkeep, AppSettings settings, IReportFile file, AppDetails app, TimeProvider clock) : base(live.Session)
    {
        (_reader, _upkeep, _settings, _file, _app, _clock) = (new ReportReader(live), upkeep, settings, file, app, clock);
        Session.Connected += Forget;  // puede ser otro vehículo
        upkeep.Changed += Build;  // se anotó un mantenimiento: que no diga que sigue vencido
    }

    protected override IEnumerable<IRelayCommand> SessionCommands => [ReadCommand];

    /// <summary>null mientras no se haya leído.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    [NotifyCanExecuteChangedFor(nameof(ShareCommand))]
    public partial DiagnosticReport? Report { get; private set; }

    public bool HasReport => Report is not null;

    /// <summary>El VIN identifica a la camioneta y a su dueño: va solo si se pide.</summary>
    [ObservableProperty]
    public partial bool ShowsVin { get; set; }

    [ObservableProperty]
    public partial bool ShowsUpkeep { get; set; } = true;

    /// <summary>"Tiembla en frío", con las palabras del usuario.</summary>
    [ObservableProperty]
    public partial string Complaint { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    partial void OnShowsVinChanged(bool value) => Build();

    partial void OnShowsUpkeepChanged(bool value) => Build();

    partial void OnComplaintChanged(string value) => Build();

    [RelayCommand(CanExecute = nameof(CanUseAdapter))]
    private async Task ReadAsync()
    {
        Forget();  // si esta lectura falla, que no se comparta la de antes
        if (await _reader.ReadAsync() is { } data)
        {
            (_data, _readAt, _odometer) = (data, TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), _clock.LocalTimeZone).DateTime, _upkeep.Odometer);
            if (_lastVin is not null && data.Vin != _lastVin)
            {
                ShowsVin = false;  // es otro vehículo: su VIN se pide otra vez
            }
            _lastVin = data.Vin ?? _lastVin;
            Build();
        }
    }

    private void Build() => Report = _data is null ? null : ReportBuilder.Build(
        _data, new ReportOptions(ShowsVin, ShowsUpkeep, Complaint, _odometer), _data is { IsDMax: true, IsSimulated: false } ? _upkeep : null, _settings.IsThreeLiters, _app, _readAt);

    [RelayCommand(CanExecute = nameof(HasReport))]
    private async Task ShareAsync()
    {
        Problem = string.Empty;
        try
        {
            await _file.ShareAsync(Report!);
        }
        catch (Exception ex)
        {
            Session.Log.Append("ERROR", $"No se pudo compartir el informe: {ex.Message}");
            Problem = "No se pudo crear el PDF. El detalle está en Más → Registro.";
        }
    }

    private void Forget()
    {
        _data = null;
        Problem = string.Empty;
        Build();
    }
}
