using ObdReader.Mobile.Presentation.Vehicles;

namespace ObdReader.Mobile.Drawing;

/// <summary>El dibujo de un reloj de tablero: escala de 270 grados, aguja y el número debajo.</summary>
internal static class GaugeDrawing
{
    // Se dibuja sobre 200 × 234 y se escala al tamaño real.
    public const float DesignWidth = 200;
    public const float DesignHeight = 234;
    private const float Center = 100;
    private const float StartAngle = 135;
    private const float Sweep = 270;

    /// <param name="stale">El dato no se está actualizando: el reloj se ve gris.</param>
    public static void Draw(ICanvas canvas, RectF area, GaugeSpec spec, double needle, string shown, bool stale, Palette colors)
    {
        DrawDial(canvas, area, spec, shown, stale, colors);
        DrawNeedle(canvas, area, spec, needle, stale, colors);
    }

    /// <summary>Todo menos lo que se mueve entre una lectura y otra.</summary>
    public static void DrawDial(ICanvas canvas, RectF area, GaugeSpec spec, string shown, bool stale, Palette colors)
    {
        canvas.SaveState();
        Place(canvas, area);

        var (text, hint) = (colors.Text, colors.Hint);
        var live = stale ? hint : colors.Accent;
        DrawArc(canvas, 1, stale ? colors.Track : colors.Arc);

        // Rayas y números.
        double step = spec.LabelEvery / spec.Minor;
        int steps = (int)Math.Round(spec.Max / step);
        for (int i = 0; i <= steps; i++)
        {
            bool major = i % spec.Minor == 0;
            canvas.StrokeColor = major ? live : hint;
            canvas.StrokeSize = major ? 3.4f : 1.6f;
            canvas.DrawLine(On(83, i * step / spec.Max), On(major ? 72 : 77, i * step / spec.Max));
        }
        for (double value = 0; value <= spec.Max + step / 2; value += spec.LabelEvery)
        {
            Write(canvas, (value / spec.LabelDivisor).ToString("0"), On(58, value / spec.Max), 17, text);
        }
        if (spec.Scale.Length > 0)
        {
            Write(canvas, spec.Scale, new PointF(Center, 136), 15, hint);
        }

        // El número y su unidad.
        Write(canvas, shown, new PointF(Center, 189), 48, stale ? hint : text);
        Write(canvas, spec.Unit, new PointF(Center, 222), 18, stale ? hint : colors.Unit);
        canvas.RestoreState();
    }

    /// <summary>La aguja y lo recorrido del arco.</summary>
    public static void DrawNeedle(ICanvas canvas, RectF area, GaugeSpec spec, double needle, bool stale, Palette colors)
    {
        canvas.SaveState();
        Place(canvas, area);
        var live = stale ? colors.Hint : colors.Accent;
        double fraction = Math.Clamp(needle / spec.Max, 0, 1);
        if (fraction > 0)
        {
            DrawArc(canvas, fraction, live);
        }
        var tip = On(43, fraction);
        var tail = On(-14, fraction);
        double angle = Angle(fraction);
        var side = new PointF((float)(-Math.Sin(angle) * 5), (float)(Math.Cos(angle) * 5));
        var hand = new PathF();
        hand.MoveTo(tail.X + side.X, tail.Y + side.Y);
        hand.LineTo(tip);
        hand.LineTo(tail.X - side.X, tail.Y - side.Y);
        hand.Close();
        canvas.FillColor = live;
        canvas.FillPath(hand);
        canvas.FillCircle(Center, Center, 10);
        canvas.FillColor = colors.Card;
        canvas.FillCircle(Center, Center, 3.5f);
        canvas.RestoreState();
    }

    /// <summary>Lleva el dibujo de 200 × 234 al centro de esa área.</summary>
    private static void Place(ICanvas canvas, RectF area)
    {
        float scale = Math.Min(area.Width / DesignWidth, area.Height / DesignHeight);
        canvas.Translate(area.X + (area.Width - DesignWidth * scale) / 2, area.Y + (area.Height - DesignHeight * scale) / 2);
        canvas.Scale(scale, scale);
        canvas.Antialias = true;
    }

    private static double Angle(double fraction) => (StartAngle + Sweep * fraction) * Math.PI / 180;

    /// <summary>Un punto a esa distancia del centro y a esa altura de la escala (0 a 1).</summary>
    private static PointF On(double radius, double fraction) =>
        new((float)(Center + radius * Math.Cos(Angle(fraction))), (float)(Center + radius * Math.Sin(Angle(fraction))));

    private static void DrawArc(ICanvas canvas, double fraction, Color color)
    {
        const float Radius = 92;
        canvas.StrokeSize = 7;
        canvas.StrokeLineCap = LineCap.Butt;
        canvas.StrokeColor = color;
        // El lienzo cuenta los ángulos al revés que el reloj, desde la derecha.
        float end = (float)(360 - StartAngle - Sweep * fraction);
        canvas.DrawArc(Center - Radius, Center - Radius, Radius * 2, Radius * 2, 360 - StartAngle, end < 0 ? end + 360 : end, clockwise: true, closed: false);
    }

    private static void Write(ICanvas canvas, string text, PointF middle, float size, Color color) =>
        TextDrawing.Draw(canvas, text, TextDrawing.Numbers, size, color, middle.X, middle.Y, centered: true);
}
