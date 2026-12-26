using ObdReader.Mobile.Presentation.Driving;

namespace ObdReader.Mobile.Drawing;

/// <summary>La mini gráfica de una tarjeta: los últimos minutos, con lo más reciente a la derecha.</summary>
internal static class ChartDrawing
{
    /// <param name="span">Lo mínimo que abarca de abajo arriba: un cambio pequeño debe verse pequeño.</param>
    public static void Draw(ICanvas canvas, RectF area, IReadOnlyList<HistoryPoint> history, double span, Color line, float thickness)
    {
        if (history.Count == 0 || span <= 0)
        {
            return;
        }
        double low = history.Min(p => p.Value), high = history.Max(p => p.Value);
        double range = Math.Max(span, high - low), bottom = (low + high - range) / 2;
        PointF At(HistoryPoint p) => new(
            (float)(area.Right - p.Age / LiveHistory.WindowSeconds * area.Width),
            (float)(area.Bottom - (p.Value - bottom) / range * area.Height));

        canvas.SaveState();
        canvas.ClipRectangle(area.X, area.Y - thickness, area.Width + thickness, area.Height + 2 * thickness);
        canvas.StrokeColor = line;
        canvas.StrokeSize = thickness;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;
        var path = new PathF();
        foreach (var point in history)
        {
            if (point.StartsLine)
            {
                path.MoveTo(At(point));  // hubo un hueco: no se une con lo anterior
            }
            else
            {
                path.LineTo(At(point));
            }
        }
        canvas.DrawPath(path);
        canvas.RestoreState();
        canvas.FillColor = line;
        canvas.FillCircle(At(history[^1]), thickness * 1.3f);
    }
}
