using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

public partial class ConnectionPage : ContentPage
{
    private readonly ConnectionViewModel _viewModel;

    public ConnectionPage(ConnectionViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = _viewModel.OnPageShownAsync();
    }

    /// <summary>Tocar en cualquier parte de la fila abre su lista, no solo sobre el valor.</summary>
    private void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Grid row && row.Children.OfType<Picker>().FirstOrDefault() is { IsEnabled: true } picker)
        {
            picker.IsOpen = true;
        }
    }
}
