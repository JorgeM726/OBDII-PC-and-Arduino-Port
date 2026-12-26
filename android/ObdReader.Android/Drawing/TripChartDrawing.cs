using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Drawing;

/// <summary>Una gráfica del viaje completo: una línea en el tiempo, o una barra por tramo recorrido.</summary>
internal static class TripChartDrawing
{
    private const float LabelSize = 13, LabelsBelow = 20;

    public static void Draw(ICanvas canvas, RectF area, TripChart chart, Palette colors)
    {
        canvas.Antialias = true;
        string top = chart.Top.ToString("0"), bottom = chart.Bottom.ToString("0");
        float left = Math.Max(TextDrawing.Width(top, TextDrawing.Words, LabelSize), TextDrawing.Width(bottom, TextDrawing.Words, LabelSize)) + 8;
        var plot = new RectF(area.X + left, area.Y + LabelSize / 2, area.Width - left - 4, area.Height - LabelsBelow - LabelSize / 2);

        canvas.StrokeSize = 1;
        canvas.StrokeColor = colors.Line;
        foreach (float y in new[] { plot.Top, plot.Center.Y, plot.Bottom })
        {
            canvas.DrawLine(plot.Left, y, plot.Right, y);
        }
        TextDrawing.Draw(canvas, top, TextDrawing.Words, LabelSize, colors.Hint, area.X, plot.Top);
        TextDrawing.Draw(canvas, bottom, TextDrawing.Words, LabelSize, colors.Hint, area.X, plot.Bottom);
        float below = area.Bottom - LabelsBelow / 2 + 2;
        TextDrawing.Draw(canvas, chart.From, TextDrawing.Words, LabelSize, colors.Hint, plot.Left, below);
        TextDrawing.Draw(canvas, chart.To, TextDrawing.Words, LabelSize, colors.Hint, plot.Right - TextDrawing.Width(chart.To, TextDrawing.Words, LabelSize), below);

        float Y(double value) => (float)(plot.Bottom - Math.Clamp((value - chart.Bottom) / (chart.Top - chart.Bottom), 0, 1) * plot.Height);
        if (chart.HasBars)
        {
            canvas.FillColor = colors.Accent;
            float step = plot.Width / chart.Bars.Count, width = Math.Min(step * 0.72f, 34);
            for (int i = 0; i < chart.Bars.Count; i++)
            {
                float y = Math.Min(Y(chart.Bars[i]), plot.Bottom - 2);
                canvas.FillRoundedRectangle(plot.Left + i * step + (step - width) / 2, y, width, plot.Bottom - y, Math.Min(4, width / 3));
            }
            return;
        }
        canvas.StrokeColor = canvas.FillColor = colors.Accent;
        canvas.StrokeSize = 2;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.StrokeLineCap = LineCap.Round;
        var path = new PathF();
        for (int i = 0; i < chart.Points.Count; i++)
        {
            var point = chart.Points[i];
            var at = new PointF((float)(plot.Left + point.X * plot.Width), Y(point.Value));
            if (!point.StartsLine)
            {
                path.LineTo(at);
                continue;
            }
            path.MoveTo(at);
            if (i == chart.Points.Count - 1 || chart.Points[i + 1].StartsLine)
            {
                canvas.FillCircle(at, 1.5f);  // un punto solo, entre dos huecos
            }
        }
        canvas.DrawPath(path);
        foreach (var mark in chart.Marks)
        {
            MapDrawing.DrawMark(canvas, new PointF((float)(plot.Left + mark.X * plot.Width), Y(mark.Value)), mark.IsBraking, colors);
        }
    }
}
