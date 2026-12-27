namespace ObdReader.Mobile.Presentation.Upkeep;

/// <summary>Cómo se maneja la camioneta. En estas condiciones el manual pide revisar más seguido.</summary>
[Flags]
public enum Roads
{
    None = 0,
    ShortTrips = 1,
    Rough = 2,
    Dust = 4,
    Cold = 8,
}

public enum UpkeepKind
{
    Inspect,
    Replace,
    Lubricate,
    Tighten,
    Drain,
    Rotate,
}

/// <param name="When">Basta con una. Las que van juntas (con |) deben cumplirse las dos.</param>
public sealed record SevereInterval(double Kilometers, params Roads[] When)
{
    public bool Applies(Roads roads) => When.Any(w => roads.HasFlag(w));
}

/// <summary>Qué se le hace a una parte y cada cuánto.</summary>
/// <param name="Kilometers">null si no va por kilómetros, o si solo se pide en condiciones severas.</param>
/// <param name="Cue">Cuándo toca, si no es por km ni por tiempo: "Cuando se encienda su luz en el tablero".</param>
public sealed record UpkeepTask(UpkeepKind Kind, double? Kilometers = null, int? Months = null, SevereInterval? Severe = null, bool Only4x4 = false, string Cue = "")
{
    /// <summary>Cada cuántos km toca con ese manejo. Las condiciones severas solo lo acortan; el tiempo no cambia, porque el manual no lo dice.</summary>
    public double? KilometersOn(Roads roads) => Severe?.Applies(roads) == true ? Math.Min(Severe.Kilometers, Kilometers ?? double.MaxValue) : Kilometers;

    public bool IsNeeded(bool is4x4, Roads roads) => (is4x4 || !Only4x4) && (KilometersOn(roads) is not null || Months is not null || Cue.Length > 0);
}

/// <summary>Una parte de la camioneta que se revisa.</summary>
/// <param name="Key">Con lo que se guarda: no debe cambiar.</param>
/// <param name="About">Qué es y qué se busca.</param>
public sealed record UpkeepItem(string Key, string Group, string Name, string About, params UpkeepTask[] Tasks)
{
    /// <summary>Cómo hacerlo, paso a paso. Vacío si es trabajo de taller.</summary>
    public IReadOnlyList<string> Steps { get; init; } = [];

    /// <summary>De qué cuidarse.</summary>
    public string Care { get; init; } = string.Empty;

    /// <summary>"6-20". Vacío si el manual no lo explica.</summary>
    public string Pages { get; init; } = string.Empty;

    /// <summary>Con lo que se guarda cada vez que se hace.</summary>
    public string KeyOf(UpkeepTask task) => $"{Key}.{task.Kind}";
}
