using ObdReader.Mobile.Drawing;
using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Views;

/// <summary>Una gráfica del viaje.</summary>
public sealed class TripChartView : GraphicsView, IDrawable
{
    public static readonly BindableProperty ChartProperty = BindableProperty.Create(
        nameof(Chart), typeof(TripChart), typeof(TripChartView), propertyChanged: (view, _, _) => ((TripChartView)view).OnChartChanged());

    public TripChartView()
    {
        Drawable = this;
        InputTransparent = true;
        Loaded += (_, _) => Application.Current!.RequestedThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => Application.Current!.RequestedThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => Invalidate();

    public TripChart? Chart
    {
        get => (TripChart?)GetValue(ChartProperty);
        set => SetValue(ChartProperty, value);
    }

    private void OnChartChanged()
    {
        SemanticProperties.SetDescription(this, Chart is null ? string.Empty : $"Gráfica de {Chart.Title}, de {Chart.Bottom:0} a {Chart.Top:0} {Chart.Unit}");
        Invalidate();
    }

    void IDrawable.Draw(ICanvas canvas, RectF area)
    {
        if (Chart is { } chart && area.Width > 0)
        {
            TripChartDrawing.Draw(canvas, area, chart, Palette.Current);
        }
    }
}
