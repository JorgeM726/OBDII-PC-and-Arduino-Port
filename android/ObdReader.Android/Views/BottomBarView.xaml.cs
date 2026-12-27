using System.ComponentModel;
using Microsoft.Maui.Controls.Shapes;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace ObdReader.Mobile.Views;

public partial class BottomBarView : ContentView
{
    private readonly ShellSection _section;
    private readonly Action<ShellContent> _open;
    private readonly List<(ShellContent Content, View Item, Border Pill, Path Icon, Label Title)> _items = [];

    /// <param name="open">Cómo se pasa a una sección al tocarla.</param>
    public BottomBarView(ShellSection section, Action<ShellContent> open)
    {
        InitializeComponent();
        (_section, _open) = (section, open);
        foreach (var content in section.Items)
        {
            AddItem(content);
        }
        section.PropertyChanged += OnSectionChanged;
        ShowCurrent();
    }

    /// <summary>Alto de la zona de gestos del sistema: la barra la cubre con su color, sin poner nada ahí.</summary>
    public double BottomInset
    {
        set => Items.Padding = new Thickness(4, 6, 4, 6 + value);
    }

    public void Detach() => _section.PropertyChanged -= OnSectionChanged;

    private void AddItem(ShellContent content)
    {
        var icon = new Path
        {
            Data = (Geometry)Application.Current!.Resources[$"Icon.{content.Route}"],
            StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            WidthRequest = 24,
            HeightRequest = 24,
            Aspect = Stretch.None,
        };
        var pill = new Border
        {
            Content = icon,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 15 },
            Padding = new Thickness(14, 3),
            HorizontalOptions = LayoutOptions.Center,
        };
        // Sin la letra grande del sistema: cinco nombres no caben más grandes, y se partirían a media palabra.
        var title = new Label { Text = content.Title, FontSize = 12, FontAutoScalingEnabled = false, LineBreakMode = LineBreakMode.NoWrap, HorizontalTextAlignment = TextAlignment.Center };
        var item = new VerticalStackLayout { Spacing = 2, Children = { pill, title }, Padding = new Thickness(0, 4) };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => _open(content);
        item.GestureRecognizers.Add(tap);
        Grid.SetColumn(item, _items.Count);
        Items.Children.Add(item);
        _items.Add((content, item, pill, icon, title));
    }

    private void OnSectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == ShellSection.CurrentItemProperty.PropertyName)
        {
            ShowCurrent();
        }
    }

    private void ShowCurrent()
    {
        foreach (var (content, item, pill, icon, title) in _items)
        {
            bool current = content == _section.CurrentItem;
            // La misma clase de valor en los dos casos: un recurso dinámico pierde contra un color puesto antes a mano.
            pill.BackgroundColor = current ? ColorOf("Accent") : Colors.Transparent;
            var (iconLight, iconDark) = current ? (ColorOf("OnAccent"), ColorOf("OnAccent")) : (ColorOf("HintLight"), ColorOf("HintDark"));
            icon.SetAppTheme<Brush>(Shape.StrokeProperty, new SolidColorBrush(iconLight), new SolidColorBrush(iconDark));
            string text = current ? "AccentText" : "Hint";
            title.SetAppTheme(Label.TextColorProperty, ColorOf(text + "Light"), ColorOf(text + "Dark"));
            SemanticProperties.SetDescription(item, current ? $"{content.Title}, sección actual" : content.Title);
            title.FontFamily = current ? "BarlowSemiBold" : "BarlowMedium";
        }
    }

    private static Color ColorOf(string key) => (Color)Application.Current!.Resources[key];
}
