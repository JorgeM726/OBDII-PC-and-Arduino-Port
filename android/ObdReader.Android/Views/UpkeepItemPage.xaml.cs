using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

/// <summary>Una parte de la camioneta: cómo va, cómo se revisa y qué se le ha hecho.</summary>
public partial class UpkeepItemPage : ContentPage
{
    public const string Route = "revision";

    private readonly UpkeepViewModel _viewModel;
    private bool _opening;

    public UpkeepItemPage(UpkeepViewModel viewModel)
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

    private async void OnDoneClicked(object? sender, EventArgs e)
    {
        if (_opening || (sender as Button)?.CommandParameter is not UpkeepRow row)
        {
            return;
        }
        _opening = true;
        _viewModel.OpenForm(row);
        await Shell.Current.GoToAsync(ServicePage.Route);
    }

    private async void OnBackTapped(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("..");
}
