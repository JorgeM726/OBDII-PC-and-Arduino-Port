using ObdReader.Core.Calc;
using ObdReader.Mobile.Presentation.Driving;
using ObdReader.Mobile.Presentation.Vehicles;

namespace ObdReader.Mobile.Drawing;

/// <summary>Dónde quedó lo que se mueve y lo que se toca.</summary>
/// <param name="More">El botón de la página siguiente. Vacío si solo hay una.</param>
internal sealed record DashboardPlaces(IReadOnlyList<RectF> Gauges, IReadOnlyList<RectF> Tabs, RectF Theme, RectF More);

/// <summary>El tablero completo, en horizontal, para la pantalla del auto. Todo grande: es para verlo de reojo.</summary>
internal static class DashboardDrawing
{
    /// <summary>Todo menos las agujas. Es lo caro de dibujar, y solo cambia cuando llega una lectura.</summary>
    /// <param name="content">Donde Android Auto no pone nada encima.</param>
    /// <param name="rail">La franja que queda libre junto a su botón, para las pestañas. Vacía si no la hay: entonces van abajo, en fila.</param>
    /// <param name="tabs">Vacía en la vista previa del teléfono, que no se toca.</param>
    /// <param name="unit">Píxeles por dp.</param>
    public static DashboardPlaces Draw(
        ICanvas canvas, RectF screen, RectF content, RectF rail, DashboardFrame frame, IReadOnlyList<string> tabs, float unit, Palette colors)
    {
        canvas.Antialias = true;
        canvas.FillColor = colors.Page;
        canvas.FillRectangle(screen);

        float gap = 10 * unit;
        var area = content.Inflate(-gap, -gap);
        IReadOnlyList<RectF> tabPlaces = [];
        var theme = RectF.Zero;
        if (tabs.Count > 0)
        {
            if (rail.IsEmpty)
            {
                float height = Math.Clamp(area.Height * 0.14f, 56 * unit, 76 * unit);
                rail = new RectF(area.X, area.Bottom - height, area.Width, height);
                area.Height -= height + gap;
            }
            (tabPlaces, theme) = DrawTabs(canvas, rail, frame, tabs, unit, colors);
        }
        if (frame.Message.Length > 0)
        {
            var banner = new RectF(area.X, area.Bottom - 48 * unit, area.Width, 48 * unit);
            DrawMessage(canvas, banner, frame, unit, colors);
            area.Height -= banner.Height + gap;
        }

        // El medidor va bajo los relojes, donde sobra alto. Sin relojes, o en una pantalla vertical, a todo lo ancho.
        float tankHeight = frame.Tank is null ? 0 : Math.Clamp(area.Height * 0.19f, 60 * unit, 90 * unit);
        bool isTall = area.Height > area.Width * 1.2f, isTankWide = frame.Gauges.Count == 0 || isTall;
        void DrawTankBelow(ref RectF above)
        {
            if (frame.Tank is { } tank)
            {
                DrawTank(canvas, new RectF(above.X, above.Bottom - tankHeight, above.Width, tankHeight), tank, unit, colors);
                above.Height -= tankHeight + gap;
            }
        }
        if (isTankWide)
        {
            DrawTankBelow(ref area);
        }

        if (frame.Gauges.Count == 0)
        {
            int across = area.Width < area.Height * 1.2f ? 2 : frame.Tiles.Count == 4 ? 2 : 3;
            return new([], tabPlaces, theme, DrawTiles(canvas, area, frame, Math.Min(across, frame.Tiles.Count), gap, unit, colors));
        }

        // Los relojes toman lo que su alto aprovecha; las tarjetas, el resto, sin quedar ni angostas ni enormes.
        int columns = frame.Tiles.Count == 0 ? 0 : frame.Tiles.Count <= 3 ? 1 : 2;
        float dialHeight = area.Height - (isTankWide || frame.Tank is null ? 0 : tankHeight + gap);
        float left = area.Width - 2 * dialHeight * GaugeDrawing.DesignWidth / GaugeDrawing.DesignHeight - 2 * gap;
        float tilesWidth = columns switch
        {
            0 => 0,
            1 => Math.Clamp(left, area.Width * 0.24f, area.Width * 0.34f),
            _ => Math.Clamp(left, area.Width * 0.41f, area.Width * 0.50f),
        };
        var gauges = new RectF(area.X, area.Y, area.Width - tilesWidth - (columns > 0 ? gap : 0), area.Height);
        var tiles = new RectF(area.Right - tilesWidth, area.Y, tilesWidth, area.Height);
        if (columns > 0 && isTall)
        {
            // Pantalla vertical, o el panel angosto de Android Auto: los relojes arriba y las tarjetas abajo.
            columns = 2;
            gauges = new RectF(area.X, area.Y, area.Width, Math.Min((area.Width - gap) / 2 * GaugeDrawing.DesignHeight / GaugeDrawing.DesignWidth, area.Height / 2));
            tiles = new RectF(area.X, gauges.Bottom + gap, area.Width, area.Bottom - gauges.Bottom - gap);
        }
        if (!isTankWide)
        {
            DrawTankBelow(ref gauges);
        }
        var places = PlaceGauges(gauges, frame.Gauges.Count, gap);
        for (int i = 0; i < places.Length; i++)
        {
            GaugeDrawing.DrawDial(canvas, places[i], frame.Gauges[i].Spec, frame.Gauges[i].Shown, frame.IsStale, colors);
        }
        return new(places, tabPlaces, theme, DrawTiles(canvas, tiles, frame, columns, gap, unit, colors));
    }

    /// <returns>Dónde quedó el botón de la página siguiente, o vacío si no hace falta.</returns>
    private static RectF DrawTiles(ICanvas canvas, RectF tiles, DashboardFrame frame, int columns, float gap, float unit, Palette colors)
    {
        if (columns == 0)
        {
            return RectF.Zero;
        }
        var more = RectF.Zero;
        if (frame.Pages > 1)
        {
            float tall = Math.Clamp(tiles.Height * 0.14f, 56 * unit, 76 * unit);
            more = new RectF(tiles.X, tiles.Bottom - tall, tiles.Width, tall);
            tiles.Height -= tall + gap;
            string text = $"Más datos ({frame.Page + 1} de {frame.Pages})";
            DrawButton(canvas, more, text, ButtonSize(text, more, unit), colors.Card, colors.Text, unit);
        }
        int rows = (frame.Tiles.Count + columns - 1) / columns;
        float width = (tiles.Width - gap * (columns - 1)) / columns, height = (tiles.Height - gap * (rows - 1)) / rows;
        for (int i = 0; i < frame.Tiles.Count; i++)
        {
            int row = i / columns, column = i % columns;
            // La última toma lo que sobre de su fila.
            float x = tiles.X + column * (width + gap), w = i == frame.Tiles.Count - 1 ? tiles.Right - x : width;
            DrawTile(canvas, new RectF(x, tiles.Y + row * (height + gap), w, height), frame.Tiles[i], width, frame.IsStale, unit, colors);
        }
        return more;
    }

    /// <summary>Las pestañas y, al final, el botón de los colores: en columna o en fila, según la franja.</summary>
    private static (IReadOnlyList<RectF> Tabs, RectF Theme) DrawTabs(ICanvas canvas, RectF rail, DashboardFrame frame, IReadOnlyList<string> tabs, float unit, Palette colors)
    {
        bool column = rail.Height > rail.Width;
        float gap = 6 * unit, length = column ? rail.Height : rail.Width;
        // El de los colores se usa poco: es el más chico.
        float last = Math.Min(64 * unit, length / (tabs.Count + 1)), each = (length - last - gap * tabs.Count) / tabs.Count;
        RectF Place(float start, float size) => column ? new(rail.X, rail.Y + start, rail.Width, size) : new(rail.X + start, rail.Y, size, rail.Height);
        RectF[] places = [.. tabs.Select((_, i) => Place(i * (each + gap), each))];
        float size = tabs.Min(t => ButtonSize(t, places[0], unit));
        for (int i = 0; i < places.Length; i++)
        {
            var (back, ink) = i == frame.View ? (colors.Accent, colors.OnAccent) : (colors.Card, colors.Text);
            DrawButton(canvas, places[i], tabs[i], size, back, ink, unit);
        }

        // Un círculo mitad claro y mitad oscuro.
        var theme = Place(length - last, last);
        DrawButton(canvas, theme, string.Empty, 0, colors.Card, colors.Text, unit);
        float radius = 11 * unit;
        var circle = new RectF(theme.Center.X - radius, theme.Center.Y - radius, radius * 2, radius * 2);
        canvas.StrokeColor = canvas.FillColor = colors.Text;
        canvas.StrokeSize = 2.4f * unit;
        canvas.DrawEllipse(circle);
        canvas.FillArc(circle, 90, 270, clockwise: true);
        return (places, theme);
    }

    private static float ButtonSize(string text, RectF area, float unit) => Fit(text, TextDrawing.Words, 19 * unit, area.Width - 16 * unit);

    private static void DrawButton(ICanvas canvas, RectF area, string text, float size, Color back, Color ink, float unit)
    {
        canvas.FillColor = back;
        canvas.FillRoundedRectangle(area, 12 * unit);
        if (text.Length > 0)
        {
            TextDrawing.Draw(canvas, text, TextDrawing.Words, size, ink, area.Center.X, area.Center.Y, centered: true);
        }
    }

    /// <param name="needles">Dónde va cada aguja: se mueven suaves entre una lectura y la siguiente.</param>
    public static void DrawNeedles(ICanvas canvas, IReadOnlyList<RectF> places, DashboardFrame frame, IReadOnlyList<double> needles, Palette colors)
    {
        for (int i = 0; i < places.Count; i++)
        {
            GaugeDrawing.DrawNeedle(canvas, places[i], frame.Gauges[i].Spec, needles[i], frame.IsStale, colors);
        }
    }

    /// <summary>Lado a lado o uno sobre otro, según cómo salgan más grandes.</summary>
    private static RectF[] PlaceGauges(RectF area, int count, float gap)
    {
        const float Ratio = GaugeDrawing.DesignHeight / GaugeDrawing.DesignWidth;
        float beside = Math.Min((area.Width - gap) / 2, area.Height / Ratio), stacked = Math.Min(area.Width, (area.Height - gap) / 2 / Ratio);
        return [.. Enumerable.Range(0, count).Select(i => beside >= stacked
            ? new RectF(area.X + i * (area.Width + gap) / 2, area.Y, (area.Width - gap) / 2, area.Height)
            : new RectF(area.X, area.Y + i * (area.Height + gap) / 2, area.Width, (area.Height - gap) / 2))];
    }

    /// <param name="width">El ancho de las demás: la que toma dos lugares lleva las letras del mismo tamaño.</param>
    private static void DrawTile(ICanvas canvas, RectF area, DashboardTile tile, float width, bool stale, float unit, Palette colors)
    {
        // El consumo va en naranja, como en el teléfono; gris si no se está leyendo. La marcha se pinta cuando conviene cambiarla.
        bool filled = tile.Key.Computed == Computed.Consumption;
        canvas.FillColor = tile.Shift == ShiftAdvice.Up ? colors.Online : tile.Shift == ShiftAdvice.Down ? colors.ShiftDown
            : !filled ? colors.Card : stale ? Palette.Dark.Hint : colors.Accent;
        canvas.FillRoundedRectangle(area, 12 * unit);
        var (name, value, small) = tile.Shift != ShiftAdvice.None ? (colors.OnShift, colors.OnShift, colors.OnShift)
            : filled ? (colors.OnAccent, colors.OnAccent, colors.OnAccent)
            : stale ? (colors.Hint, colors.Hint, colors.Hint) : (colors.Hint, colors.Text, colors.Unit);

        var inner = area.Inflate(-12 * unit, -8 * unit);
        bool advises = tile.Shift != ShiftAdvice.None;
        if (advises)
        {
            // La flecha, a la derecha y a toda la altura: se entiende sin leer.
            float tall = Math.Min(inner.Height * 0.86f, inner.Width * 0.42f), wide = tall * 0.92f;
            DrawArrow(canvas, new RectF(inner.Right - wide, inner.Center.Y - tall / 2, wide, tall), tile.Shift == ShiftAdvice.Up, colors.OnShift);
            inner.Width -= wide + 8 * unit;
        }
        float nameSize = Math.Clamp(inner.Height * 0.20f, 13 * unit, Math.Max(16 * unit, width * 0.055f)), nameHeight = nameSize * 1.2f;
        nameSize = Fit(tile.Name, TextDrawing.Words, nameSize, inner.Width);
        Write(canvas, tile.Name, TextDrawing.Words, nameSize, name, new RectF(inner.X, inner.Y, inner.Width, nameHeight));

        // Un número largo se achica: nunca se corta. En todas las tarjetas queda a la misma altura, lleven gráfica o no.
        float numberSize = Math.Clamp(inner.Height * 0.46f, 22 * unit, Math.Max(52 * unit, width * 0.22f)), numberHeight = numberSize * 1.1f;
        float space = 6 * unit, unitSize = Math.Max(12 * unit, numberSize * 0.42f), top = inner.Y + nameHeight, chartTop = top + numberHeight + 3 * unit;
        string aside = tile.Value.Unit;
        if (advises && inner.Bottom - chartTop >= 14 * unit)
        {
            // "sube a 5.ª" va debajo del número, donde otras llevan su gráfica: al lado no cabe con la flecha.
            float size = Fit(aside, TextDrawing.Words, Math.Min(unitSize, inner.Bottom - chartTop), inner.Width);
            Write(canvas, aside, TextDrawing.Words, size, small, new RectF(inner.X, chartTop - 2 * unit, inner.Width, size * 1.2f));
            aside = string.Empty;
        }
        float unitWidth = aside.Length == 0 ? 0 : TextDrawing.Width(aside, TextDrawing.Words, unitSize) + space;
        float numberWidth = TextDrawing.Width(tile.Value.Shown, TextDrawing.Numbers, numberSize);
        float shrink = Math.Min(1, inner.Width / Math.Max(1, numberWidth + unitWidth));
        Write(canvas, tile.Value.Shown, TextDrawing.Numbers, numberSize * shrink, value, new RectF(inner.X, top, inner.Width, numberHeight));
        var unitPlace = new RectF(inner.X + (numberWidth + space) * shrink, top + numberHeight * 0.12f, inner.Width, numberHeight);
        Write(canvas, aside, TextDrawing.Words, unitSize * shrink, small, unitPlace);

        if (tile.ChartSpan > 0 && inner.Bottom - chartTop > 8 * unit)
        {
            var line = filled ? colors.OnAccent : stale ? colors.Hint : colors.Accent;
            ChartDrawing.Draw(canvas, new RectF(inner.X, chartTop, inner.Width - 4 * unit, inner.Bottom - chartTop - 2 * unit), tile.History, tile.ChartSpan, line, 2.2f * unit);
        }
    }

    /// <summary>Una flecha llena que ocupa toda esa área.</summary>
    private static void DrawArrow(ICanvas canvas, RectF area, bool isUp, Color color)
    {
        float tip = isUp ? area.Top : area.Bottom, end = isUp ? area.Bottom : area.Top, neck = tip + (end - tip) * 0.52f;
        float middle = area.Center.X, stem = area.Width * 0.2f;
        var path = new PathF(middle, tip);
        foreach (var (x, y) in new[] { (area.Right, neck), (middle + stem, neck), (middle + stem, end), (middle - stem, end), (middle - stem, neck), (area.Left, neck) })
        {
            path.LineTo(x, y);
        }
        path.Close();
        canvas.FillColor = color;
        canvas.FillPath(path);
    }

    /// <summary>Lo que queda en el tanque: lo seguro, lleno; lo que puede que sí, más tenue. Es un cálculo, no la aguja.</summary>
    private static void DrawTank(ICanvas canvas, RectF area, TankGauge tank, float unit, Palette colors)
    {
        canvas.FillColor = colors.Card;
        canvas.FillRoundedRectangle(area, 12 * unit);
        var inner = area.Inflate(-14 * unit, -9 * unit);
        float thick = Math.Clamp(inner.Height * 0.26f, 10 * unit, 18 * unit);
        var bar = new RectF(inner.X, inner.Bottom - thick, inner.Width, thick);
        var level = tank.IsLow ? colors.Fault : colors.Accent;
        foreach (var (share, color) in new[] { (1.0, colors.Track), (tank.High, level.WithAlpha(0.45f)), (tank.Low, level) })
        {
            canvas.FillColor = color;
            canvas.FillRoundedRectangle(new RectF(bar.X, bar.Y, bar.Width * (float)Math.Clamp(share, 0, 1), thick), 3 * unit);
        }
        canvas.StrokeColor = colors.Card;
        canvas.StrokeSize = 2 * unit;
        for (int quarter = 1; quarter < 4; quarter++)
        {
            float x = bar.X + bar.Width * quarter / 4;
            canvas.DrawLine(x, bar.Y, x, bar.Bottom);
        }

        // Los galones a la izquierda y los km a la derecha, achicados a la vez si no caben.
        var row = new RectF(inner.X, inner.Y, inner.Width, inner.Height - thick - 5 * unit);
        float size = Math.Min(row.Height * 0.95f, 38 * unit), small = Math.Max(12 * unit, size * 0.52f), space = 6 * unit;
        (string Text, string Font, float Size, Color Color)[] left = [("Tanque", TextDrawing.Words, small, colors.Hint), (tank.Gallons, TextDrawing.Numbers, size, colors.Text), ("gal", TextDrawing.Words, small, colors.Unit)];
        (string Text, string Font, float Size, Color Color)[] right = tank.Range.Length > 0 ? [(tank.Range, TextDrawing.Numbers, size, colors.Text), ("km", TextDrawing.Words, small, colors.Unit)]
            : tank.IsLow ? [("Guíate por la aguja", TextDrawing.Words, small, colors.Text)] : [];
        float Width((string Text, string Font, float Size, Color Color)[] parts) => parts.Sum(p => TextDrawing.Width(p.Text, p.Font, p.Size) + space);
        float shrink = Math.Min(1, (row.Width - 10 * unit) / (Width(left) + Width(right)));
        void WriteParts((string Text, string Font, float Size, Color Color)[] parts, float x)
        {
            foreach (var (text, font, letter, color) in parts)
            {
                TextDrawing.Draw(canvas, text, font, letter * shrink, color, x, row.Center.Y + (size - letter) * 0.18f * shrink);
                x += (TextDrawing.Width(text, font, letter) + space) * shrink;
            }
        }
        WriteParts(left, row.X);
        WriteParts(right, row.Right - (Width(right) - space) * shrink);
    }

    private static void DrawMessage(ICanvas canvas, RectF area, DashboardFrame frame, float unit, Palette colors)
    {
        canvas.FillColor = frame.IsProblem ? colors.Fault : colors.Card;
        canvas.FillRoundedRectangle(area, 12 * unit);
        var color = frame.IsProblem ? Colors.White : colors.Text;
        var inner = area.Inflate(-14 * unit, 0);
        string text = frame.Message;
        float size = Fit(text, TextDrawing.Words, 18 * unit, inner.Width);
        int middle = Enumerable.Range(0, text.Length).Where(i => text[i] == ' ').DefaultIfEmpty(-1).MinBy(i => Math.Abs(i - text.Length / 2));
        if (size < 15 * unit && middle > 0)
        {
            // Uno largo va en dos líneas: en una quedaría ilegible.
            var (first, second) = (text[..middle], text[(middle + 1)..]);
            size = Math.Min(Fit(first, TextDrawing.Words, 18 * unit, inner.Width), Fit(second, TextDrawing.Words, 18 * unit, inner.Width));
            float half = inner.Height / 2, edge = 2 * unit;
            Write(canvas, first, TextDrawing.Words, size, color, new RectF(inner.X, inner.Y + edge, inner.Width, half - edge));
            Write(canvas, second, TextDrawing.Words, size, color, new RectF(inner.X, inner.Y + half, inner.Width, half - edge));
            return;
        }
        Write(canvas, text, TextDrawing.Words, size, color, inner);
    }

    /// <summary>El tamaño con que ese texto cabe en una línea.</summary>
    private static float Fit(string text, string font, float size, float width) => Math.Min(size, size * width / Math.Max(1, TextDrawing.Width(text, font, size)));

    private static void Write(ICanvas canvas, string text, string font, float size, Color color, RectF area) =>
        TextDrawing.Draw(canvas, text, font, size, color, area.X, area.Center.Y);
}
