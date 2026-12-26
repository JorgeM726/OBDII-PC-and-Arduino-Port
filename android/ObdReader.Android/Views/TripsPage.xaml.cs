using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

/// <summary>Los viajes guardados. Se abre desde En vivo → Viaje.</summary>
public partial class TripsPage : ContentPage
{
    public const string Route = "viajes";

    private readonly TripsViewModel _viewModel;
    private bool _opening;

    public TripsPage(TripsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        Show(viewModel.IsMonthly);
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

    private void OnWeekClicked(object? sender, EventArgs e) => Show(monthly: false);

    private void OnMonthClicked(object? sender, EventArgs e) => Show(monthly: true);

    private void Show(bool monthly)
    {
        _viewModel.IsMonthly = monthly;
        Paint(WeekTab, !monthly);
        Paint(MonthTab, monthly);
    }

    private static void Paint(Button tab, bool selected)
    {
        var colors = Application.Current!.Resources;
        tab.BackgroundColor = selected ? (Color)colors["Accent"] : Colors.Transparent;
        SemanticProperties.SetDescription(tab, selected ? $"Por {tab.Text.ToLowerInvariant()}, vista actual" : $"Por {tab.Text.ToLowerInvariant()}");
        if (selected)
        {
            tab.TextColor = (Color)colors["OnAccent"];
        }
        else
        {
            tab.SetAppTheme(Button.TextColorProperty, (Color)colors["HintLight"], (Color)colors["HintDark"]);
        }
    }

    private async void OnTripTapped(object? sender, TappedEventArgs e)
    {
        if (_opening || e.Parameter is not TripRow row)
        {
            return;  // dos toques seguidos abrirían la pantalla dos veces
        }
        _opening = true;
        _viewModel.Select(row);
        await Shell.Current.GoToAsync(TripPage.Route);
    }

    private async void OnBackTapped(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("..");
}
