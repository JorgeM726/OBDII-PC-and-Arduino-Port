using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

/// <summary>Anotar lo que se hizo: una cosa, o un servicio completo. Se cierra al guardar.</summary>
public partial class ServicePage : ContentPage
{
    public const string Route = "servicio";

    private readonly ServiceFormViewModel _form;

    public ServicePage(UpkeepViewModel upkeep)
    {
        InitializeComponent();
        BindingContext = _form = upkeep.Form!;
    }

    private void OnChoiceTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is ServiceChoice choice)
        {
            choice.IsSelected = !choice.IsSelected;
            SemanticScreenReader.Announce(choice.IsSelected ? "Marcada" : "Sin marcar");
        }
    }

    private async void OnSaveClicked(object? sender, EventArgs e)
    {
        if (_form.SaveCommand.IsRunning || _form.IsDone)
        {
            return;  // dos toques seguidos lo guardarían dos veces
        }
        await _form.SaveCommand.ExecuteAsync(null);
        if (_form.IsDone)
        {
            await Shell.Current.GoToAsync("..");
        }
        else if (_form.HasProblem)
        {
            SemanticScreenReader.Announce(_form.Problem);
        }
    }

    private async void OnBackTapped(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("..");
}
