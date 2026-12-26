namespace ObdReader.Core.Elm;

/// <summary>Familia de bus, que determina cómo se interpretan las cabeceras de cada línea.</summary>
public enum ProtocolFamily
{
    Unknown,

    /// <summary>SAE J1850 PWM/VPW: cabecera de 3 bytes + datos + checksum.</summary>
    J1850,

    /// <summary>ISO 9141-2 / ISO 14230-4 (KWP2000): cabecera de 3 bytes + datos + checksum.</summary>
    IsoKwp,

    /// <summary>ISO 15765-4 CAN con identificadores de 11 bits (p. ej. 7E8).</summary>
    Can11,

    /// <summary>ISO 15765-4 CAN con identificadores de 29 bits (p. ej. 18 DA F1 10).</summary>
    Can29,
}

public sealed record ObdProtocol(int Number, string Name);

/// <summary>
/// Variante para la búsqueda profunda (spec §3b): protocolo base + comandos AT extra
/// (velocidad, dirección de despertar, cabecera física…). Tabla generada desde spec/protocol-variants.csv.
/// </summary>
public sealed record ProtocolVariant(string Id, int BaseProtocol, IReadOnlyList<string> Commands, string Name)
{
    /// <summary>Secuencia completa que se envía: ATSP&lt;base&gt; y luego los comandos.</summary>
    public IReadOnlyList<string> Sequence => [$"ATSP{BaseProtocol:X}", .. Commands];
}

/// <summary>Protocolos nativos del ELM327 (comando ATSPx).</summary>
public static class ObdProtocols
{
    public static IReadOnlyList<ObdProtocol> All { get; } =
    [
        new(0, "Automático"),
        new(1, "SAE J1850 PWM (41.6 kbaud)"),
        new(2, "SAE J1850 VPW (10.4 kbaud)"),
        new(3, "ISO 9141-2 (5 baud init, 10.4 kbaud)"),
        new(4, "ISO 14230-4 KWP (5 baud init, 10.4 kbaud)"),
        new(5, "ISO 14230-4 KWP (fast init, 10.4 kbaud)"),
        new(6, "ISO 15765-4 CAN (11 bit ID, 500 kbaud)"),
        new(7, "ISO 15765-4 CAN (29 bit ID, 500 kbaud)"),
        new(8, "ISO 15765-4 CAN (11 bit ID, 250 kbaud)"),
        new(9, "ISO 15765-4 CAN (29 bit ID, 250 kbaud)"),
    ];

    /// <summary>
    /// Orden de búsqueda cuando ATSP0 (automático del chip) no encuentra nada:
    /// primero CAN (todo vehículo desde ~2008), luego KWP/ISO (asiáticos y europeos 2000-2008)
    /// y al final J1850 (Ford/GM antiguos).
    /// </summary>
    public static IReadOnlyList<int> SearchOrder { get; } = [6, 8, 7, 9, 5, 4, 3, 2, 1];

    public static string GetName(int number) =>
        All.FirstOrDefault(p => p.Number == number)?.Name ?? $"Protocolo {number}";

    /// <summary>Variantes de la búsqueda profunda, en el orden en que se prueban.</summary>
    public static IReadOnlyList<ProtocolVariant> Variants => Obd.SpecTables.ProtocolVariants;

    public static ProtocolVariant? FindVariant(string id) =>
        Variants.FirstOrDefault(v => string.Equals(v.Id, id, StringComparison.OrdinalIgnoreCase));

    public static ProtocolFamily GetFamily(int number) => number switch
    {
        1 or 2 => ProtocolFamily.J1850,
        3 or 4 or 5 => ProtocolFamily.IsoKwp,
        6 or 8 => ProtocolFamily.Can11,
        7 or 9 => ProtocolFamily.Can29,
        _ => ProtocolFamily.Unknown,
    };

    /// <summary>Interpreta la respuesta de ATDPN: "A6" (automático, eligió 6) o "6".</summary>
    public static int ParseDpn(string? response)
    {
        if (string.IsNullOrWhiteSpace(response))
        {
            return 0;
        }
        string t = response.Trim().ToUpperInvariant();
        if (t == "A" || t == "A0")
        {
            return 0;
        }
        char last = t[^1];
        return Uri.IsHexDigit(last) ? Convert.ToInt32(last.ToString(), 16) : 0;
    }
}
