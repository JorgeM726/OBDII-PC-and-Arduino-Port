using ObdReader.Mobile.Drawing;
using ObdReader.Mobile.Presentation.Driving;

namespace ObdReader.Mobile.Views;

/// <summary>El tablero del auto en pequeño, dibujado con el mismo código que usa el radio.</summary>
public sealed class DashboardPreview : GraphicsView, IDrawable
{
    // Un radio común, sin la barra de Android Auto ni la franja donde sale el botón.
    private const float BoardWidth = 800, BoardHeight = 320;

    private CarDashboard? _dashboard;

    public DashboardPreview()
    {
        Drawable = this;
        InputTransparent = true;
        Loaded += (_, _) => Listen(true);
        Unloaded += (_, _) => Listen(false);
    }

    public CarDashboard? Dashboard
    {
        get => _dashboard;
        set
        {
            Listen(false);
            _dashboard = value;
            Listen(IsLoaded);
        }
    }

    protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
    {
        double width = double.IsInfinity(widthConstraint) ? 320 : widthConstraint;
        base.MeasureOverride(width, width * BoardHeight / BoardWidth);
        return DesiredSize = new Size(width, width * BoardHeight / BoardWidth);
    }

    private void Listen(bool listen)
    {
        if (_dashboard is not null)
        {
            _dashboard.Changed -= Invalidate;
            if (listen)
            {
                _dashboard.Changed += Invalidate;
                Invalidate();
            }
        }
    }

    void IDrawable.Draw(ICanvas canvas, RectF area)
    {
        if (_dashboard?.Preview() is not { } frame || area.Width <= 0)
        {
            return;
        }
        canvas.SaveState();
        canvas.Scale(area.Width / BoardWidth, area.Width / BoardWidth);
        var colors = _dashboard.IsDark(radio: true) ? Palette.Dark : Palette.Light;
        var board = new RectF(0, 0, BoardWidth, BoardHeight);
        var places = DashboardDrawing.Draw(canvas, board, board, RectF.Zero, frame, tabs: [], unit: 1, colors);
        DashboardDrawing.DrawNeedles(canvas, places.Gauges, frame, [.. frame.Gauges.Select(g => g.Value)], colors);
        canvas.RestoreState();
    }
}
