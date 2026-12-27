using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

public partial class DtcPage : ContentPage
{
    private bool _opening;

    public DtcPage(DtcViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _opening = false;
    }

    private async void OnReportClicked(object? sender, EventArgs e)
    {
        if (_opening)
        {
            return;  // dos toques seguidos abrirían la pantalla dos veces
        }
        _opening = true;
        await Shell.Current.GoToAsync(ReportPage.Route);
    }
}
