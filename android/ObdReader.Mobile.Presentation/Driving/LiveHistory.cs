using System.Globalization;
using ObdReader.Mobile.Presentation.Vehicles;

namespace ObdReader.Mobile.Presentation.Driving;

/// <summary>De qué es un dato: un PID, o algo calculado.</summary>
public readonly record struct LiveKey(int Pid, Computed? Computed = null)
{
    public static LiveKey Of(CardSpec card) => new(card.Computed is null ? card.Pid : -1, card.Computed);

    public static implicit operator LiveKey(int pid) => new(pid);

    public static implicit operator LiveKey(Computed computed) => new(-1, computed);

    /// <summary>Para guardarlo: "05" o "Consumption".</summary>
    public override string ToString() => Computed?.ToString() ?? Pid.ToString("X2", CultureInfo.InvariantCulture);

    public static LiveKey? Parse(string text) =>
        text.Length == 2 && int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int pid) ? new LiveKey(pid)
        : Enum.TryParse(text, out Computed computed) && Enum.IsDefined(computed) ? new LiveKey(-1, computed)
        : null;
}

/// <param name="Age">Hace cuántos segundos se leyó.</param>
/// <param name="StartsLine">Antes de este punto hubo un hueco: no se une con el anterior.</param>
public readonly record struct HistoryPoint(double Age, double Value, bool StartsLine);

/// <summary>Los últimos minutos de cada dato, para las mini gráficas. Solo en memoria.</summary>
public sealed class LiveHistory
{
    public const double WindowSeconds = 180;

    /// <summary>Más tiempo que esto sin leer es un hueco. En Todos, un mismo dato puede tardar 7 segundos en repetirse.</summary>
    public const double MaxGapSeconds = 15;

    private readonly Dictionary<LiveKey, List<(double Time, double Value, bool StartsLine)>> _series = [];
    private readonly HashSet<LiveKey> _broken = [];

    public void Add(LiveKey key, double time, double value)
    {
        if (!_series.TryGetValue(key, out var points))
        {
            _series[key] = points = [];
        }
        bool starts = points.Count == 0 || _broken.Remove(key) || time - points[^1].Time > MaxGapSeconds;
        points.Add((time, value, starts));
        points.RemoveAll(p => time - p.Time > WindowSeconds);
    }

    /// <summary>No contestó, o no aplica en este momento: la línea se corta aquí.</summary>
    public void Break(LiveKey key) => _broken.Add(key);

    public void Clear()
    {
        _series.Clear();
        _broken.Clear();
    }

    public IReadOnlyList<HistoryPoint> Get(LiveKey key, double now) => _series.TryGetValue(key, out var points)
        ? [.. points.Where(p => now - p.Time <= WindowSeconds).Select(p => new HistoryPoint(now - p.Time, p.Value, p.StartsLine))]
        : [];
}
