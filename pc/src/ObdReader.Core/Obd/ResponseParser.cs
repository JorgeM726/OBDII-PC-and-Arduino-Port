using ObdReader.Core.Elm;

namespace ObdReader.Core.Obd;

/// <summary>Mensaje OBD completo de una ECU: la carga útil empieza en el byte de servicio (p. ej. 0x41).</summary>
public sealed record ObdMessage(string Ecu, byte[] Payload)
{
    public string PayloadHex => Convert.ToHexString(Payload);
}

/// <summary>
/// Convierte las líneas de texto del ELM327 (con cabeceras activas, ATH1) en mensajes por ECU.
/// En CAN reensambla los mensajes ISO-TP de varias tramas (p. ej. el VIN).
/// </summary>
public static class ResponseParser
{
    public static bool IsHexLine(string line) =>
        line.Length > 0 && line.All(c => Uri.IsHexDigit(c) || c == ' ');

    public static List<ObdMessage> Parse(IEnumerable<string> lines, ProtocolFamily family)
    {
        var messages = new List<ObdMessage>();
        var pending = new Dictionary<string, IsoTpBuffer>();
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (!IsHexLine(line))
            {
                continue;
            }

            if (!TrySplit(line, family, out string ecu, out byte[] data))
            {
                // Respaldo: el adaptador ignoró ATH1 y mandó solo datos ("41 0C 1A F8").
                if (TryParseHeaderless(line, out byte[] bare))
                {
                    messages.Add(new ObdMessage(string.Empty, bare));
                }
                continue;
            }

            switch (family)
            {
                case ProtocolFamily.Can11:
                case ProtocolFamily.Can29:
                    HandleCanFrame(ecu, data, messages, pending);
                    break;
                case ProtocolFamily.J1850:
                case ProtocolFamily.IsoKwp:
                    // El último byte es el checksum de la trama.
                    if (data.Length >= 2)
                    {
                        messages.Add(new ObdMessage(ecu, data[..^1]));
                    }
                    break;
                default:
                    messages.Add(new ObdMessage(ecu, data));
                    break;
            }
        }
        return messages;
    }

    internal static bool TrySplit(string line, ProtocolFamily family, out string ecu, out byte[] data)
    {
        ecu = string.Empty;
        data = [];
        int headerChars = family switch
        {
            ProtocolFamily.Can11 => 3,
            ProtocolFamily.Can29 => 8,
            ProtocolFamily.J1850 or ProtocolFamily.IsoKwp => 6,
            _ => 0,
        };
        if (headerChars == 0)
        {
            return false;
        }

        bool spaced = line.Contains(' ');
        if (spaced)
        {
            string[] tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // En CAN 11 bits la cabecera es un token de 3 caracteres ("7E8"); el resto son bytes.
            if (family == ProtocolFamily.Can11 && tokens[0].Length != 3)
            {
                return false;
            }
            if (family != ProtocolFamily.Can11 && tokens.Any(t => t.Length != 2))
            {
                return false;
            }
        }

        string compact = line.Replace(" ", string.Empty);
        if (compact.Length < headerChars + 2)
        {
            return false;
        }
        string header = compact[..headerChars].ToUpperInvariant();
        string body = compact[headerChars..];
        if (body.Length % 2 != 0)
        {
            return false;
        }
        data = Convert.FromHexString(body);
        ecu = family switch
        {
            ProtocolFamily.Can11 => header,
            ProtocolFamily.Can29 => header,
            _ => header[4..], // J1850/KWP: el tercer byte de la cabecera es la dirección de la ECU que responde.
        };
        return true;
    }

    private static bool TryParseHeaderless(string line, out byte[] data)
    {
        data = [];
        string[] tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 2 || tokens.Any(t => t.Length != 2))
        {
            return false;
        }
        data = Convert.FromHexString(string.Concat(tokens));
        return true;
    }

    private sealed class IsoTpBuffer
    {
        public int Total { get; init; }

        public List<byte> Data { get; } = [];
    }

    private static void HandleCanFrame(string ecu, byte[] d, List<ObdMessage> messages, Dictionary<string, IsoTpBuffer> pending)
    {
        if (d.Length == 0)
        {
            return;
        }
        int frameType = d[0] >> 4;
        switch (frameType)
        {
            case 0: // Single Frame: el nibble bajo es la longitud.
                int length = Math.Min(d[0] & 0x0F, d.Length - 1);
                if (length > 0)
                {
                    messages.Add(new ObdMessage(ecu, d[1..(1 + length)]));
                }
                break;

            case 1: // First Frame: longitud total de 12 bits.
                if (d.Length < 3)
                {
                    return;
                }
                var buffer = new IsoTpBuffer { Total = ((d[0] & 0x0F) << 8) | d[1] };
                buffer.Data.AddRange(d[2..]);
                pending[ecu] = buffer;
                break;

            case 2: // Consecutive Frame.
                if (!pending.TryGetValue(ecu, out var b))
                {
                    return;
                }
                b.Data.AddRange(d[1..]);
                if (b.Data.Count >= b.Total)
                {
                    messages.Add(new ObdMessage(ecu, b.Data.GetRange(0, b.Total).ToArray()));
                    pending.Remove(ecu);
                }
                break;

            default: // 3 = Flow Control (lo maneja el ELM), se ignora.
                break;
        }
    }
}
