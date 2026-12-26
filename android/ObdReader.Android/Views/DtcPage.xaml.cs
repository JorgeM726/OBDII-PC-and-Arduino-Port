using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

public partial class DtcPage : ContentPage
{
    public DtcPage(DtcViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
