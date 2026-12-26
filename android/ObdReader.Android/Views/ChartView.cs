using ObdReader.Mobile.Drawing;
using ObdReader.Mobile.Presentation.Driving;

namespace ObdReader.Mobile.Views;

/// <summary>La mini gráfica de una tarjeta.</summary>
public sealed class ChartView : GraphicsView, IDrawable
{
    public static readonly BindableProperty HistoryProperty = Property<IReadOnlyList<HistoryPoint>>(nameof(History), []);
    public static readonly BindableProperty SpanProperty = Property(nameof(Span), 0.0);
    public static readonly BindableProperty IsStaleProperty = Property(nameof(IsStale), true);
    public static readonly BindableProperty LineColorProperty = Property<Color?>(nameof(LineColor), null);

    public ChartView()
    {
        Drawable = this;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);  // el número ya lo dice
    }

    public IReadOnlyList<HistoryPoint> History
    {
        get => (IReadOnlyList<HistoryPoint>)GetValue(HistoryProperty);
        set => SetValue(HistoryProperty, value);
    }

    /// <summary>Lo mínimo que abarca de abajo arriba.</summary>
    public double Span
    {
        get => (double)GetValue(SpanProperty);
        set => SetValue(SpanProperty, value);
    }

    public bool IsStale
    {
        get => (bool)GetValue(IsStaleProperty);
        set => SetValue(IsStaleProperty, value);
    }

    /// <summary>null = naranja, o gris si no se está leyendo.</summary>
    public Color? LineColor
    {
        get => (Color?)GetValue(LineColorProperty);
        set => SetValue(LineColorProperty, value);
    }

    private static BindableProperty Property<T>(string name, T value) => BindableProperty.Create(
        name, typeof(T), typeof(ChartView), value, propertyChanged: (view, _, _) => ((ChartView)view).Invalidate());

    void IDrawable.Draw(ICanvas canvas, RectF area)
    {
        var colors = Palette.Current;
        canvas.Antialias = true;
        ChartDrawing.Draw(canvas, area.Inflate(-3, -3), History, Span, LineColor ?? (IsStale ? colors.Hint : colors.Accent), 1.8f);
    }
}
