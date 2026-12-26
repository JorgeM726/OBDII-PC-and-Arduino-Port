namespace ObdReader.Mobile.Views;

public partial class PidRowView : ContentView
{
    public static readonly BindableProperty IsChoosingProperty = BindableProperty.Create(nameof(IsChoosing), typeof(bool), typeof(PidRowView), false);

    public static readonly BindableProperty IsStaleProperty = BindableProperty.Create(nameof(IsStale), typeof(bool), typeof(PidRowView), false);

    public PidRowView()
    {
        InitializeComponent();
    }

    /// <summary>Se están marcando los parámetros: se ve la casilla.</summary>
    public bool IsChoosing
    {
        get => (bool)GetValue(IsChoosingProperty);
        set => SetValue(IsChoosingProperty, value);
    }

    /// <summary>El valor no se está actualizando: se ve gris.</summary>
    public bool IsStale
    {
        get => (bool)GetValue(IsStaleProperty);
        set => SetValue(IsStaleProperty, value);
    }
}
