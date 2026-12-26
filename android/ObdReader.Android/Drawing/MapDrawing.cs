using ObdReader.Mobile.Presentation.Trips;

namespace ObdReader.Mobile.Drawing;

/// <summary>La ruta sobre una cuadrícula, con el norte arriba. Sin mapa de fondo: pedirlo le diría a un servidor por dónde anda el usuario.</summary>
internal static class MapDrawing
{
    private const float LabelSize = 13, Legend = 26;

    // Un solo tono: más rápido, más contraste con el fondo.
    private static readonly Color[] OnDark = [Color.FromArgb("#8F5128"), Color.FromArgb("#C96A22"), Color.FromArgb("#FF8B33"), Color.FromArgb("#FFD0A3")];
    private static readonly Color[] OnLight = [Color.FromArgb("#E89A5C"), Color.FromArgb("#D2600F"), Color.FromArgb("#9C4000"), Color.FromArgb("#5C2600")];

    /// <summary>Cuánto alto necesita para ese ancho.</summary>
    public static double HeightFor(double width) => width + Legend;

    public static void Draw(ICanvas canvas, RectF area, TripMap map, Palette colors)
    {
        canvas.Antialias = true;
        var speeds = colors == Palette.Dark ? OnDark : OnLight;
        float side = Math.Min(area.Width, area.Height - Legend);
        var plot = new RectF(area.X + (area.Width - side) / 2, area.Y, side, side);
        PointF At(double x, double y) => new((float)(plot.X + x * side), (float)(plot.Y + y * side));

        canvas.SaveState();
        canvas.ClipRectangle(plot);
        canvas.StrokeSize = 1;
        canvas.StrokeColor = colors.Line;
        for (double line = 0.5 % map.GridSize; line <= 1; line += map.GridSize)
        {
            canvas.DrawLine(At(line, 0), At(line, 1));
            canvas.DrawLine(At(0, line), At(1, line));
        }
        canvas.StrokeSize = 4;
        canvas.StrokeLineCap = LineCap.Round;
        var from = map.Points[0];
        for (int i = 1; i < map.Points.Count; i++)
        {
            var to = map.Points[i];
            if (to.StartsLine)
            {
                from = to;
                continue;
            }
            // Un viaje de horas tiene miles de puntos: lo que no llega a verse no se dibuja.
            bool last = i == map.Points.Count - 1 || map.Points[i + 1].StartsLine || map.Points[i + 1].Band != to.Band;
            if (last || Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y) >= 1.5 / side)
            {
                canvas.StrokeColor = speeds[to.Band];
                canvas.DrawLine(At(from.X, from.Y), At(to.X, to.Y));
                from = to;
            }
        }
        // Inicio hueco y fin lleno.
        var (start, end) = (At(map.Points[0].X, map.Points[0].Y), At(map.Points[^1].X, map.Points[^1].Y));
        canvas.StrokeSize = 3;
        canvas.StrokeColor = canvas.FillColor = colors.Text;
        canvas.FillCircle(end, 7);
        canvas.FillColor = colors.Card;
        canvas.FillCircle(start, 6);
        canvas.DrawCircle(start, 6);
        foreach (var mark in map.Marks)
        {
            DrawMark(canvas, At(mark.X, mark.Y), mark.IsBraking, colors);
        }
        canvas.RestoreState();

        float x = area.X, y = area.Bottom - Legend / 2 + 3;
        string[] names = ["0–20", "20–50", "50–80", "80+ km/h"];
        for (int i = 0; i < names.Length; i++)
        {
            canvas.FillColor = speeds[i];
            canvas.FillRoundedRectangle(x, y - 3, 16, 6, 3);
            TextDrawing.Draw(canvas, names[i], TextDrawing.Words, LabelSize, colors.Hint, x + 21, y);
            x += 21 + TextDrawing.Width(names[i], TextDrawing.Words, LabelSize) + 14;
        }
    }

    /// <summary>Triángulo hacia abajo y rojo: frenazo. Hacia arriba: acelerón. Con borde, para que se vea sobre la línea.</summary>
    public static void DrawMark(ICanvas canvas, PointF at, bool braking, Palette colors)
    {
        float size = 7, tip = braking ? size : -size;
        var shape = new PathF();
        shape.MoveTo(at.X - size, at.Y - tip * 0.7f);
        shape.LineTo(at.X + size, at.Y - tip * 0.7f);
        shape.LineTo(at.X, at.Y + tip);
        shape.Close();
        canvas.FillColor = braking ? colors.Fault : colors.Text;
        canvas.FillPath(shape);
        canvas.StrokeSize = 1.5f;
        canvas.StrokeColor = colors.Card;
        canvas.DrawPath(shape);
    }
}
