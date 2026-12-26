using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

/// <summary>El tanque, los llenados, el precio del galón y la calibración. Se abre desde En vivo, encima de las secciones.</summary>
public partial class FuelPage : ContentPage
{
    public const string Route = "combustible";

    private readonly FuelViewModel _viewModel;
    private bool _opening;

    public FuelPage(FuelViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_opening)
        {
            _opening = false;  // vuelve del formulario: lo que se dijo del llenado se queda a la vista
            return;
        }
        _ = _viewModel.OnPageShownAsync();
    }

    private Task OpenFormAsync(FillRow? row)
    {
        if (_opening)
        {
            return Task.CompletedTask;  // dos toques seguidos abrirían la pantalla dos veces
        }
        _opening = true;
        _viewModel.OpenForm(row);
        return Shell.Current.GoToAsync(FillPage.Route);
    }

    private async void OnNewFillClicked(object? sender, EventArgs e) => await OpenFormAsync(null);

    private async void OnFillTapped(object? sender, TappedEventArgs e) => await OpenFormAsync(e.Parameter as FillRow);

    private async void OnBackTapped(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("..");
}
