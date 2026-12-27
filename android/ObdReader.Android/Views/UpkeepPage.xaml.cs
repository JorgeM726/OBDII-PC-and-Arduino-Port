using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

/// <summary>Qué mantenimiento toca y qué está vencido. Se abre desde Vehículo o tocando el aviso.</summary>
public partial class UpkeepPage : ContentPage
{
    public const string Route = "mantenimiento";

    private readonly UpkeepViewModel _viewModel;
    private bool _opening;

    public UpkeepPage(UpkeepViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _opening = false;
        _viewModel.OnPageShown();
    }

    protected override void OnDisappearing()
    {
        _viewModel.OnPageHidden();
        base.OnDisappearing();
    }

    private async void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (_opening || e.Parameter is not UpkeepRow row)
        {
            return;  // dos toques seguidos abrirían la pantalla dos veces
        }
        _opening = true;
        _viewModel.Select(row);
        await Shell.Current.GoToAsync(UpkeepItemPage.Route);
    }

    private async void OnServiceClicked(object? sender, EventArgs e)
    {
        if (_opening)
        {
            return;
        }
        _opening = true;
        _viewModel.OpenForm();
        await Shell.Current.GoToAsync(ServicePage.Route);
    }

    private void OnTruckTapped(object? sender, TappedEventArgs e)
    {
        TruckPart.IsVisible = !TruckPart.IsVisible;
        TruckArrow.Rotation = TruckPart.IsVisible ? -90 : 90;
    }

    private async void OnBackTapped(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("..");
}
