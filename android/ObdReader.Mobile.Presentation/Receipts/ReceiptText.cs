namespace ObdReader.Mobile.Presentation.Receipts;

/// <summary>Un punto de la foto, en píxeles.</summary>
public readonly record struct PhotoPoint(double X, double Y);

/// <summary>Un trozo de texto leído en la foto.</summary>
/// <param name="Corners">Sus cuatro esquinas, desde la de arriba a la izquierda y en el sentido del reloj.</param>
public sealed record TextPiece(string Text, IReadOnlyList<PhotoPoint> Corners)
{
    internal PhotoPoint Center => new(Corners.Average(c => c.X), Corners.Average(c => c.Y));
}

/// <summary>Una parte de la foto, de 0 a 1 en cada sentido.</summary>
public sealed record PhotoArea(double Left, double Top, double Right, double Bottom)
{
    public double Share => (Right - Left) * (Bottom - Top);
}

/// <summary>Lo que se leyó en una foto, o en la parte que se pidió.</summary>
public sealed record PhotoText(IReadOnlyList<TextPiece> Pieces, double Width, double Height)
{
    /// <summary>El lector recorta trozos sueltos. Aquí vuelven a ser renglones, siguiendo la inclinación del papel.</summary>
    /// <param name="turns">Cuartos de vuelta que hay que darle a la foto para que el papel quede derecho.</param>
    public IReadOnlyList<string> Rows(int turns = 0)
    {
        var pieces = Pieces.Where(p => p.Text.Trim().Length > 0).Select(p => (p.Text, Corners: p.Corners.Select(c => Turn(c, turns)).ToList())).ToList();
        if (pieces.Count == 0)
        {
            return [];
        }
        // El borde más largo de cada trozo va a lo largo del texto. Manda la mitad de los trozos: uno mal recortado no inclina a los demás.
        var tilts = pieces.Select(p => Tilt(p.Corners)).OfType<double>().Order().ToList();
        double tilt = tilts.Count == 0 ? 0 : tilts[tilts.Count / 2];
        var (cos, sin) = (Math.Cos(-tilt), Math.Sin(-tilt));
        var straight = pieces.Select(p =>
        {
            var ys = p.Corners.Select(c => c.X * sin + c.Y * cos).ToList();
            return (p.Text, X: p.Corners.Average(c => c.X * cos - c.Y * sin), Y: ys.Average(), Height: ys.Max() - ys.Min());
        });
        var rows = new List<List<(string Text, double X, double Y, double Height)>>();
        foreach (var piece in straight.OrderBy(p => p.Y))
        {
            if (rows.LastOrDefault() is { } row && piece.Y - row.Average(p => p.Y) < 0.5 * Math.Min(piece.Height, row.Average(p => p.Height)))
            {
                row.Add(piece);
            }
            else
            {
                rows.Add([piece]);
            }
        }
        return [.. rows.Select(row => string.Join("  ", row.OrderBy(p => p.X).Select(p => p.Text.Trim())))];
    }

    /// <summary>Dónde está el papel, con un margen. null si no hay texto.</summary>
    public PhotoArea? TextArea()
    {
        var corners = Pieces.SelectMany(p => p.Corners).ToList();
        const double Margin = 0.02;
        return corners.Count == 0 ? null : new PhotoArea(
            Math.Max(0, corners.Min(c => c.X) / Width - Margin), Math.Max(0, corners.Min(c => c.Y) / Height - Margin),
            Math.Min(1, corners.Max(c => c.X) / Width + Margin), Math.Min(1, corners.Max(c => c.Y) / Height + Margin));
    }

    private static PhotoPoint Turn(PhotoPoint p, int turns) => turns switch
    {
        1 => new(-p.Y, p.X),
        2 => new(-p.X, -p.Y),
        3 => new(p.Y, -p.X),
        _ => p,
    };

    private static double? Tilt(IReadOnlyList<PhotoPoint> corners)
    {
        var (a, b) = Enumerable.Range(0, corners.Count).Select(i => (corners[i], corners[(i + 1) % corners.Count])).MaxBy(e => Length(e.Item1, e.Item2));
        var (dx, dy) = b.X < a.X ? (a.X - b.X, a.Y - b.Y) : (b.X - a.X, b.Y - a.Y);
        return Math.Abs(dy) < dx ? Math.Atan2(dy, dx) : null;  // de pie: es texto de lado, y no dice cuánto se inclina el renglón
    }

    private static double Length(PhotoPoint a, PhotoPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
