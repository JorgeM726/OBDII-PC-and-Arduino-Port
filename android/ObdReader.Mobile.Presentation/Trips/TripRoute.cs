namespace ObdReader.Mobile.Presentation.Trips;

/// <param name="X">De 0 (oeste) a 1, dentro de un cuadrado.</param>
/// <param name="Y">De 0 (norte) a 1.</param>
/// <param name="Band">Qué tan rápido iba al llegar: índice de <see cref="TripRoute.Bands"/>.</param>
/// <param name="StartsLine">Hubo un hueco antes: no se une con el anterior.</param>
public sealed record MapPoint(double X, double Y, int Band, bool StartsLine);

public sealed record MapMark(double X, double Y, bool IsBraking);

/// <summary>La ruta lista para dibujarse sobre una cuadrícula, sin mapa de fondo.</summary>
/// <param name="GridSize">Cuánto mide cada cuadro, en la misma unidad que X e Y.</param>
/// <param name="GridText">"500 m".</param>
/// <param name="Kilometers">Lo que mide el trazo: una segunda opinión para la distancia del viaje.</param>
public sealed record TripMap(IReadOnlyList<MapPoint> Points, IReadOnlyList<MapMark> Marks, double GridSize, string GridText, double Kilometers);

public static class TripRoute
{
    /// <summary>Hasta qué velocidad llega cada color, en km/h.</summary>
    public static readonly double[] Bands = [20, 50, 80, double.PositiveInfinity];

    private const double MetersPerDegree = 111_195;
    private const int MaxGap = 30;
    private static readonly double[] Grids = [50, 100, 200, 500, 1000, 2000, 5000, 10_000, 20_000, 50_000, 100_000];

    public static double Meters(RoutePoint a, RoutePoint b)
    {
        double east = (b.Longitude - a.Longitude) * Math.Cos((a.Latitude + b.Latitude) / 2 * Math.PI / 180), north = b.Latitude - a.Latitude;
        return Math.Sqrt(east * east + north * north) * MetersPerDegree;
    }

    /// <param name="samples">Para la velocidad: la de la camioneta es más pareja que la del GPS.</param>
    /// <returns>null si no hay ruta que dibujar.</returns>
    public static TripMap? Build(IReadOnlyList<RoutePoint> points, IReadOnlyList<TripSample> samples, IReadOnlyList<TripEvent> events)
    {
        if (points.Count < 2)
        {
            return null;
        }
        double south = points.Min(p => p.Latitude), north = points.Max(p => p.Latitude), west = points.Min(p => p.Longitude), east = points.Max(p => p.Longitude);
        double narrow = Math.Cos((south + north) / 2 * Math.PI / 180);
        double height = (north - south) * MetersPerDegree, width = (east - west) * narrow * MetersPerDegree;
        double side = Math.Max(Math.Max(width, height), 100) * 1.12;  // un margen alrededor
        double X(double longitude) => 0.5 + (longitude - (west + east) / 2) * narrow * MetersPerDegree / side;
        double Y(double latitude) => 0.5 - (latitude - (south + north) / 2) * MetersPerDegree / side;

        var line = new List<MapPoint>();
        int at = 0;
        foreach (var (point, i) in points.Select((p, i) => (p, i)))
        {
            while (at + 1 < samples.Count && samples[at + 1].Second <= point.Second)
            {
                at++;
            }
            double speed = samples.Count > 0 && Math.Abs(samples[at].Second - point.Second) <= 5 ? samples[at].Speed : point.Speed ?? 0;
            line.Add(new MapPoint(X(point.Longitude), Y(point.Latitude), Array.FindIndex(Bands, b => speed < b), i == 0 || Gap(points[i - 1], point)));
        }
        var marks = new List<MapMark>();
        foreach (var item in events)
        {
            if (Locate(points, item.Second) is { } place)
            {
                marks.Add(new MapMark(X(place.Longitude), Y(place.Latitude), item.IsBraking));
            }
        }
        double grid = Grids.FirstOrDefault(g => side / g <= 6, Grids[^1]);
        return new TripMap(line, marks, grid / side, grid < 1000 ? $"{grid:0} m" : $"{grid / 1000:0} km",
            points.Zip(points.Skip(1), Meters).Sum() / 1000);
    }

    // Detenido no se guardan puntos: mucho tiempo casi en el mismo lugar no es un hueco.
    private static bool Gap(RoutePoint a, RoutePoint b) => b.Second - a.Second > MaxGap && Meters(a, b) > 60;

    /// <summary>Dónde estaba en ese segundo, entre los dos puntos vecinos. null si no hay ninguno cerca.</summary>
    private static (double Latitude, double Longitude)? Locate(IReadOnlyList<RoutePoint> points, int second)
    {
        int next = points.TakeWhile(p => p.Second < second).Count();
        var (before, after) = (next > 0 ? points[next - 1] : null, next < points.Count ? points[next] : null);
        if (before is not null && after is not null && !Gap(before, after))
        {
            double part = (second - before.Second) / (double)Math.Max(1, after.Second - before.Second);
            return (before.Latitude + (after.Latitude - before.Latitude) * part, before.Longitude + (after.Longitude - before.Longitude) * part);
        }
        var near = new[] { before, after }.OfType<RoutePoint>().MinBy(p => Math.Abs(p.Second - second));
        return near is not null && Math.Abs(near.Second - second) <= 10 ? (near.Latitude, near.Longitude) : null;
    }
}
