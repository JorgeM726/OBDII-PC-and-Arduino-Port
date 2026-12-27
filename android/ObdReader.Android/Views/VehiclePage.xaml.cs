using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

public partial class VehiclePage : ContentPage
{
    private readonly UpkeepViewModel _upkeep;
    private bool _opening;

    public VehiclePage(VehicleViewModel viewModel, UpkeepViewModel upkeep)
    {
        InitializeComponent();
        BindingContext = viewModel;
        UpkeepCard.BindingContext = _upkeep = upkeep;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _opening = false;
        _upkeep.OnPageShown();
    }

    protected override void OnDisappearing()
    {
        _upkeep.OnPageHidden();
        base.OnDisappearing();
    }

    private async void OnUpkeepTapped(object? sender, TappedEventArgs e)
    {
        if (_opening)
        {
            return;  // dos toques seguidos abrirían la pantalla dos veces
        }
        _opening = true;
        await Shell.Current.GoToAsync(UpkeepPage.Route);
    }
}
