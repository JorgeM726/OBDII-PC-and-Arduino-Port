using ObdReader.Mobile.Presentation;

namespace ObdReader.Mobile.Views;

public partial class HeaderView : ContentView
{
    public static readonly BindableProperty TitleProperty = BindableProperty.Create(nameof(Title), typeof(string), typeof(HeaderView), string.Empty);
    public static readonly BindableProperty SessionProperty = BindableProperty.Create(nameof(Session), typeof(ObdSession), typeof(HeaderView));

    public HeaderView()
    {
        InitializeComponent();
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public ObdSession? Session
    {
        get => (ObdSession?)GetValue(SessionProperty);
        set => SetValue(SessionProperty, value);
    }
}
