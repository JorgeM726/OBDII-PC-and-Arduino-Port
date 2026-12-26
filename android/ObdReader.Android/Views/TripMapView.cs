using ObdReader.Mobile.Drawing;
using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Views;

/// <summary>Por dónde fue el viaje.</summary>
public sealed class TripMapView : GraphicsView, IDrawable
{
    public static readonly BindableProperty MapProperty = BindableProperty.Create(
        nameof(Map), typeof(TripMap), typeof(TripMapView), propertyChanged: (view, _, _) => ((TripMapView)view).Invalidate());

    public TripMapView()
    {
        Drawable = this;
        InputTransparent = true;
        SizeChanged += (_, _) => HeightRequest = MapDrawing.HeightFor(Width);
        Loaded += (_, _) => Application.Current!.RequestedThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => Application.Current!.RequestedThemeChanged -= OnThemeChanged;
    }

    public TripMap? Map
    {
        get => (TripMap?)GetValue(MapProperty);
        set => SetValue(MapProperty, value);
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => Invalidate();

    void IDrawable.Draw(ICanvas canvas, RectF area)
    {
        if (Map is { } map && area.Width > 0)
        {
            MapDrawing.Draw(canvas, area, map, Palette.Current);
        }
    }
}
