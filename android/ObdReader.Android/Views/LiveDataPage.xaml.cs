using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

public partial class LiveDataPage : ContentPage
{
    private readonly LiveDataViewModel _viewModel;
    private bool _opening;

    public LiveDataPage(LiveDataViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.IsOnScreen = true;
        _ = _viewModel.Fuel.UpdatePricesAsync();
    }

    protected override void OnDisappearing()
    {
        // En otra sección se siguen sumando el viaje y sus datos, pero no se lee lo que solo se veía aquí.
        _viewModel.IsOnScreen = false;
        base.OnDisappearing();
    }

    private void OnFuelTapped(object? sender, TappedEventArgs e) => _ = OpenAsync(FuelPage.Route);

    private void OnTripsClicked(object? sender, EventArgs e) => _ = OpenAsync(TripsPage.Route);

    private async Task OpenAsync(string page)
    {
        if (_opening)
        {
            return;  // dos toques seguidos abrirían la pantalla dos veces
        }
        _opening = true;
        try
        {
            await Shell.Current.GoToAsync(page);
        }
        finally
        {
            _opening = false;
        }
    }
}

/// <summary>La tarjeta del consumo tiene su propio aspecto; las demás son iguales.</summary>
public sealed class CardTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Plain { get; set; }

    public DataTemplate? Consumption { get; set; }

    protected override DataTemplate? OnSelectTemplate(object item, BindableObject container) => item is LiveCard { IsConsumption: true } ? Consumption : Plain;
}
