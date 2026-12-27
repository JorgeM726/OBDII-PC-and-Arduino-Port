using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

/// <summary>El informe para el mecánico. Se abre desde Códigos.</summary>
public partial class ReportPage : ContentPage
{
    public const string Route = "informe";

    public ReportPage(ReportViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    private async void OnBackTapped(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("..");
}
