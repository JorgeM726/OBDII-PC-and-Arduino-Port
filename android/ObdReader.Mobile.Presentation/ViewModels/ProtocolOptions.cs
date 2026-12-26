using System.Globalization;
using ObdReader.Core.Elm;
using ObdReader.Core.Obd;

namespace ObdReader.Mobile.Presentation.ViewModels;

public sealed record ProtocolOption(int Number, string Name)
{
    // Lo que leen los lectores de pantalla.
    public override string ToString() => Name;
}

/// <summary>
/// Opciones de "Protocolo del vehículo", con los mismos números que la app de PC:
/// 0–9 = protocolos estándar; −1 = búsqueda profunda; 100+i = forzar la variante i (spec §3b).
/// </summary>
public static class ProtocolOptions
{
    public const int DeepSearch = -1;
    public const int VariantBase = 100;

    public static IReadOnlyList<ProtocolOption> All { get; } =
    [
        .. ObdProtocols.All.Select(p => new ProtocolOption(p.Number, $"{p.Number}) {p.Name}")),
        new ProtocolOption(DeepSearch, $"Búsqueda profunda: estándar + {ObdProtocols.Variants.Count} variantes K-line/CAN (hasta ~3 min)"),
        .. ObdProtocols.Variants.Select((v, i) => new ProtocolOption(VariantBase + i, $"Variante: {v.Name}  [{v.Id}]")),
    ];

    /// <summary>El protocolo dicho en pocas palabras, para la tarjeta de Conexión.</summary>
    public static string ShortName(int protocol) => protocol switch
    {
        1 => "J1850 PWM",
        2 => "J1850 VPW",
        3 => "ISO 9141-2 (K-line)",
        4 => "KWP lento (K-line)",
        5 => "KWP rápido (K-line)",
        6 => "CAN 11 bits, 500k",
        7 => "CAN 29 bits, 500k",
        8 => "CAN 11 bits, 250k",
        9 => "CAN 29 bits, 250k",
        _ => ObdProtocols.GetName(protocol),
    };

    /// <summary>Texto para guardarla. Las variantes van por su id: su posición en la lista puede cambiar.</summary>
    public static string ToKey(this ProtocolOption option) => option.Number switch
    {
        DeepSearch => "deep",
        >= VariantBase => ObdProtocols.Variants[option.Number - VariantBase].Id,
        _ => option.Number.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>La opción guardada, o Automático si ya no existe.</summary>
    public static ProtocolOption FromKey(string? key) => All.FirstOrDefault(o => o.ToKey() == key) ?? All[0];

    /// <summary>La opción que corresponde a unas opciones de conexión.</summary>
    public static ProtocolOption FromOptions(ConnectOptions options) =>
        FromKey(options.VariantId ?? (options.DeepSearch ? "deep" : options.Protocol.ToString(CultureInfo.InvariantCulture)));

    public static ConnectOptions ToConnectOptions(this ProtocolOption option) => option.Number switch
    {
        DeepSearch => new ConnectOptions(DeepSearch: true),
        >= VariantBase => new ConnectOptions(VariantId: ObdProtocols.Variants[option.Number - VariantBase].Id),
        _ => new ConnectOptions(option.Number),
    };
}
