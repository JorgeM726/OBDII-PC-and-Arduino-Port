namespace ObdReader.Mobile.Presentation.Vehicles;

/// <summary>Cómo se muestra un PID: nombre corto, unidad y conversión desde la unidad del núcleo.</summary>
/// <param name="ChartSpan">
/// Lo mínimo que abarca su mini gráfica de abajo arriba, en la unidad que se muestra: un cambio de 0.1 V no debe parecer una caída.
/// 0 = no lleva gráfica.
/// </param>
public sealed record PidLabel(string Name, string Unit, int Decimals = 0, double Factor = 1, double ChartSpan = 0);

/// <summary>Un reloj de aguja, de 0 a <paramref name="Max"/>.</summary>
/// <param name="LabelEvery">Cada cuánto va un número en la escala.</param>
/// <param name="Minor">Rayas entre un número y el siguiente.</param>
/// <param name="LabelDivisor">Lo que se escribe en la escala es el valor dividido entre esto (1000 en las RPM).</param>
/// <param name="Scale">Aclaración dentro del reloj, por ejemplo "× 1000".</param>
public sealed record GaugeSpec(int Pid, string Name, string Unit, double Max, double LabelEvery, int Minor, double LabelDivisor = 1, string Scale = "");

/// <summary>Lo que el vehículo no reporta y la app calcula (spec §10).</summary>
public enum Computed
{
    Consumption,
    Gear,
    OutputShaft,
    Distance,
    TripTime,
    AverageSpeed,
    MaxSpeed,
    FuelUsed,
    IdleTime,
    MaxRpm,
    MaxCoolant,
    TripAverage,
    TripCost,
}

/// <summary>Una tarjeta con un dato: un PID, o algo calculado. Con <paramref name="Note"/>, explica por qué todavía no lo muestra.</summary>
public sealed record CardSpec(int Pid, string Note = "", Computed? Computed = null)
{
    public CardSpec(Computed computed) : this(0, string.Empty, computed)
    {
    }
}

/// <summary>Una vista de En vivo. <paramref name="IsTrip"/>: arriba va el resumen del viaje en lugar de los relojes.</summary>
public sealed record LiveViewSpec(string Name, IReadOnlyList<GaugeSpec> Gauges, IReadOnlyList<CardSpec> Cards, bool IsTrip = false);
