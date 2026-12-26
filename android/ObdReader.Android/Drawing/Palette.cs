namespace ObdReader.Mobile.Drawing;

/// <summary>Los colores de Resources/Styles/Styles.xaml para lo que se dibuja a mano, en el teléfono y en el auto.</summary>
internal sealed record Palette(
    Color Page, Color Card, Color Text, Color Hint, Color Unit, Color Line, Color Arc, Color Track, Color Accent, Color OnAccent, Color Online, Color Fault, Color ShiftDown, Color OnShift)
{
    public static Palette Dark { get; } = Load("Dark");

    public static Palette Light { get; } = Load("Light");

    /// <summary>El del tema con que se ve la app en el teléfono.</summary>
    public static Palette Current => Application.Current!.RequestedTheme == AppTheme.Dark ? Dark : Light;

    private static Palette Load(string theme)
    {
        var colors = Application.Current!.Resources;
        Color Themed(string key) => (Color)colors[key + theme];
        return new(
            Themed("Page"), Themed("Card"), Themed("Text"), Themed("Hint"), Themed("Unit"), Themed("Line"), Themed("Arc"), Themed("Track"),
            (Color)colors["Accent"], (Color)colors["OnAccent"], Themed("Online"), (Color)colors["Fault"], Themed("ShiftDown"), Themed("OnShift"));
    }
}
