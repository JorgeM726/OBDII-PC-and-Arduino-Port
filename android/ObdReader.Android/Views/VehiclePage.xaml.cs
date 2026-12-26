using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

public partial class VehiclePage : ContentPage
{
    public VehiclePage(VehicleViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
