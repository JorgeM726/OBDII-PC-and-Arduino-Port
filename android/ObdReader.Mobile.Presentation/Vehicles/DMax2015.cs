using ObdReader.Core.Calc;

namespace ObdReader.Mobile.Presentation.Vehicles;

/// <summary>
/// Todo lo que está hecho a la medida de la Isuzu D-Max 2015 (2.5 L diésel, caja manual de 5), medido en
/// docs/compatibility.md. Va junto y como datos para que algún día se puedan agregar otros vehículos (docs/ROADMAP.md G6).
/// </summary>
public static class DMax2015
{
    private static readonly HashSet<int> Supported =
    [
        0x01, 0x02, 0x04, 0x05, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x1C, 0x1E, 0x1F, 0x21, 0x23, 0x2C, 0x2D, 0x30, 0x31, 0x33,
        0x3C, 0x3E, 0x42, 0x49, 0x4A, 0x4C, 0x4D,
    ];

    /// <summary>Contesta siempre lo mismo (medido con la camioneta estacionada, con el motor apagado y encendido).</summary>
    private static readonly HashSet<int> Constant = [0x11, 0x1E, 0x21, 0x2C, 0x2D, 0x30, 0x31, 0x3C, 0x3E, 0x4C, 0x4D];

    /// <summary>
    /// No van en la lista mientras el usuario no los marque: los de estado ya se ven en Códigos y Vehículo, 4A es el segundo
    /// sensor del mismo pedal que 49, y al turbo (0B) le falta confirmar la escala.
    /// </summary>
    private static readonly HashSet<int> Elsewhere = [0x01, 0x02, 0x0B, 0x1C, 0x4A];

    private static readonly GaugeSpec Rpm = new(0x0C, "RPM del motor", "rpm", Max: 5000, LabelEvery: 1000, Minor: 4, LabelDivisor: 1000, Scale: "× 1000");
    private static readonly GaugeSpec Speed = new(0x0D, "Velocidad", "km/h", Max: 180, LabelEvery: 30, Minor: 3);
    private static readonly GaugeSpec Load = new(0x04, "Carga del motor", "% de carga", Max: 100, LabelEvery: 20, Minor: 4);

    public static IReadOnlyList<LiveViewSpec> Views { get; } =
    [
        new("Manejo", [Rpm, Speed], [new(Computed.Consumption), new(Computed.Gear), new(0x05), new(0x04), new(Computed.Distance), new(Computed.TripTime)]),
        new("Motor", [Rpm, Load], [new(0x23), new(0x10), new(0x0F), new(0x42), new(Computed.OutputShaft), new(0x0B, "Falta confirmar su escala con carga")]),
        new("Viaje", [],
        [
            new(Computed.Distance), new(Computed.TripTime), new(Computed.AverageSpeed), new(Computed.MaxSpeed),
            new(Computed.FuelUsed), new(Computed.IdleTime), new(Computed.MaxRpm), new(Computed.MaxCoolant),
        ], IsTrip: true),
    ];

    public static IReadOnlyDictionary<int, PidLabel> Labels { get; } = new Dictionary<int, PidLabel>
    {
        [0x04] = new("Carga del motor", "%", ChartSpan: 50),
        [0x05] = new("Refrigerante", "°C", ChartSpan: 20),
        [0x0B] = new("Turbo", "kPa"),
        [0x0C] = new("RPM del motor", "rpm"),
        [0x0D] = new("Velocidad", "km/h"),
        [0x0E] = new("Avance de inyección", "°", Decimals: 1),
        [0x0F] = new("Aire de admisión", "°C", ChartSpan: 20),
        [0x10] = new("Flujo de aire", "g/s", Decimals: 1, ChartSpan: 30),
        [0x1F] = new("Tiempo encendido", "min", Factor: 1 / 60.0),
        [0x23] = new("Riel de combustible", "MPa", Decimals: 1, Factor: 0.001, ChartSpan: 50),
        [0x33] = new("Presión barométrica", "kPa"),
        [0x42] = new("Voltaje", "V", Decimals: 1, ChartSpan: 2),
        [0x49] = new("Pedal", "%", ChartSpan: 50),
    };

    /// <summary>Lo mismo para el consumo, en km por galón.</summary>
    public const double ConsumptionChartSpan = 40;

    /// <summary>Los relojes del tablero del auto.</summary>
    public static IReadOnlyList<GaugeSpec> CarGauges { get; } = [Rpm, Speed];

    /// <summary>
    /// Las vistas de En vivo, en el auto: sin las tarjetas que todavía no se pueden mostrar, y con el resumen del viaje como dos tarjetas más.
    /// </summary>
    public static IReadOnlyList<LiveViewSpec> CarViews { get; } =
    [
        .. Views.Select(v => v with
        {
            Cards = [.. v.IsTrip ? [new(Computed.TripAverage), new(Computed.TripCost)] : Array.Empty<CardSpec>(), .. v.Cards.Where(c => c.Note.Length == 0)],
        }),
    ];

    /// <summary>Lo que se puede poner en una tarjeta del auto. Los primeros seis son los que trae.</summary>
    public static IReadOnlyList<CardSpec> CarCards { get; } =
    [
        new(Computed.Consumption), new(Computed.Gear), new(0x05), new(0x23), new(0x42), new(Computed.Distance),
        new(Computed.TripCost), new(Computed.TripAverage), new(0x04), new(0x10), new(0x0F), new(0x49), new(0x0E), new(0x33), new(Computed.OutputShaft), new(Computed.TripTime),
        new(Computed.AverageSpeed), new(Computed.MaxSpeed), new(Computed.FuelUsed), new(Computed.IdleTime), new(Computed.MaxRpm), new(Computed.MaxCoolant),
    ];

    /// <summary>Litros del tanque, 20.1 galones: confirmado por el usuario para la suya. Otras versiones traen 69 (ROADMAP C3).</summary>
    public const double TankLiters = 76;

    /// <summary>
    /// Caja manual de 5 (MUA) del motor 2.5: relaciones de las fichas de Isuzu (docs/ROADMAP.md C3). El rango cubre los diferenciales
    /// (3.583 y 4.100) y las llantas de fábrica, y un velocímetro que marque de más.
    /// </summary>
    public static GearboxSpec Gearbox { get; } = new([4.008, 2.301, 1.427, 1.000, 0.745], MinDirect: 26, MaxDirect: 33);

    /// <summary>Combustible por inyección a plena carga del 2.5, en mm³, calculado con el torque y el consumo específico publicados.</summary>
    public const double FullLoadMm3 = 74;

    /// <summary>Con el 3.0 (88 mm³), cuánto más se estima antes del primer llenado. Después manda la calibración.</summary>
    public const double ThreeLitersFactor = 88 / FullLoadMm3;

    /// <summary>
    /// ¿Es esta camioneta? Se reconoce por los parámetros que soporta: no hace falta leer el VIN. Vale una lista incompleta (el adaptador
    /// a veces contesta a medias) mientras no traiga nada ajeno: los autos de gasolina dan además 03, 06 y 07.
    /// </summary>
    public static bool Matches(IReadOnlySet<int> supported) =>
        supported.IsSubsetOf(Supported) && supported.Contains(0x04) && supported.Contains(0x0C) && supported.Contains(0x0D);

    public static bool IsConstant(int pid) => Constant.Contains(pid);

    public static bool IsUseful(int pid) => !Constant.Contains(pid) && !Elsewhere.Contains(pid);
}
