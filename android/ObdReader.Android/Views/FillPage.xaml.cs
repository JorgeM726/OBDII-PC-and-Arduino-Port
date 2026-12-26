using CommunityToolkit.Mvvm.Input;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Views;

/// <summary>El formulario de un llenado. Se abre desde Combustible y se cierra al guardar o borrar.</summary>
public partial class FillPage : ContentPage
{
    public const string Route = "llenado";

    private readonly FillFormViewModel _form;

    public FillPage(FuelViewModel fuel)
    {
        InitializeComponent();
        BindingContext = _form = fuel.Form!;
        _form.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FillFormViewModel.ReceiptNote))
            {
                SemanticScreenReader.Announce(_form.ReceiptNote);
            }
        };
    }

    /// <summary>Se salió de la pantalla: lo que se esté leyendo ya no hace falta.</summary>
    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        _form.ReadReceiptCancelCommand.Execute(null);
    }

    private void OnFullClicked(object? sender, EventArgs e) => _form.IsFull = true;

    private void OnPartialClicked(object? sender, EventArgs e) => _form.IsFull = false;

    private async void OnSaveClicked(object? sender, EventArgs e) => await RunAsync(_form.SaveCommand);

    private async void OnDeleteClicked(object? sender, EventArgs e) => await RunAsync(_form.DeleteCommand);

    private async Task RunAsync(IAsyncRelayCommand command)
    {
        if (command.IsRunning || _form.IsDone)
        {
            return;  // dos toques seguidos lo guardarían dos veces
        }
        await command.ExecuteAsync(null);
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
