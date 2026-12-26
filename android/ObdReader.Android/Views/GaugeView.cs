using ObdReader.Mobile.Drawing;
using ObdReader.Mobile.Presentation.Vehicles;

namespace ObdReader.Mobile.Views;

/// <summary>Un reloj de tablero: escala de 270 grados, aguja y el número debajo.</summary>
public sealed class GaugeView : GraphicsView, IDrawable
{
    public static readonly BindableProperty SpecProperty = Property<GaugeSpec?>(nameof(Spec), null);
    public static readonly BindableProperty ValueProperty = BindableProperty.Create(
        nameof(Value), typeof(double), typeof(GaugeView), 0.0, propertyChanged: (view, _, now) => ((GaugeView)view).MoveNeedle((double)now));
    public static readonly BindableProperty ShownProperty = Property(nameof(Shown), string.Empty);
    public static readonly BindableProperty IsStaleProperty = Property(nameof(IsStale), true);

    private double _needle;

    public GaugeView()
    {
        Drawable = this;
        InputTransparent = true;
        Loaded += (_, _) => Application.Current!.RequestedThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => Application.Current!.RequestedThemeChanged -= OnThemeChanged;
    }

    public GaugeSpec? Spec
    {
        get => (GaugeSpec?)GetValue(SpecProperty);
        set => SetValue(SpecProperty, value);
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>El número que va debajo, ya con su formato.</summary>
    public string Shown
    {
        get => (string)GetValue(ShownProperty);
        set => SetValue(ShownProperty, value);
    }

    /// <summary>El dato no se está actualizando: el reloj se ve gris.</summary>
    public bool IsStale
    {
        get => (bool)GetValue(IsStaleProperty);
        set => SetValue(IsStaleProperty, value);
    }

    protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
    {
        double width = double.IsInfinity(widthConstraint) ? GaugeDrawing.DesignWidth : widthConstraint;
        base.MeasureOverride(width, width * GaugeDrawing.DesignHeight / GaugeDrawing.DesignWidth);
        return DesiredSize = new Size(width, width * GaugeDrawing.DesignHeight / GaugeDrawing.DesignWidth);
    }

    private static BindableProperty Property<T>(string name, T value) => BindableProperty.Create(
        name, typeof(T), typeof(GaugeView), value, propertyChanged: (view, _, _) => ((GaugeView)view).Refresh());

    private void Refresh()
    {
        SemanticProperties.SetDescription(this, Spec is null ? string.Empty : $"{Spec.Name}: {Shown} {Spec.Unit}");
        Invalidate();
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => Invalidate();

    /// <summary>La aguja va de una lectura a la siguiente sin saltar. El número de abajo es siempre el leído.</summary>
    private void MoveNeedle(double target)
    {
        this.AbortAnimation(nameof(MoveNeedle));
        if (!IsLoaded)
        {
            _needle = target;
            Invalidate();
            return;
        }
        this.Animate(nameof(MoveNeedle), value => { _needle = value; Invalidate(); }, _needle, target, length: 260, easing: Easing.CubicOut);
    }

    void IDrawable.Draw(ICanvas canvas, RectF area)
    {
        if (Spec is { } spec && area.Width > 0)
        {
            GaugeDrawing.Draw(canvas, area, spec, _needle, Shown, IsStale, Palette.Current);
        }
    }
}
