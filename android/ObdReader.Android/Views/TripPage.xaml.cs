using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

/// <summary>Un viaje: sus números y sus gráficas. Si se borra, se cierra.</summary>
public partial class TripPage : ContentPage
{
    public const string Route = "viaje";

    private readonly TripsViewModel _viewModel;

    public TripPage(TripsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.OnPageShown();
    }

    protected override void OnDisappearing()
    {
        _viewModel.OnPageHidden();
        base.OnDisappearing();
    }

    private async void OnDeleteClicked(object? sender, EventArgs e)
    {
        await _viewModel.DeleteCommand.ExecuteAsync(null);
        if (_viewModel.Selected is null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }

    private async void OnBackTapped(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("..");
}
