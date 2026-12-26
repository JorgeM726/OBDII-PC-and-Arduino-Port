namespace ObdReader.Core.Obd;

/// <summary>
/// Extracción de resultados a partir de mensajes ya parseados. Lógica pura, sin E/S,
/// para que se pueda verificar con los vectores compartidos (spec/test-vectors).
/// </summary>
public static class ObdDecoders
{
    /// <summary>Códigos de una respuesta a 03 / 07 / 0A (spec §7).</summary>
    public static List<Dtc> ExtractDtcs(IEnumerable<ObdMessage> messages, byte service, DtcKind kind, bool isCan)
    {
        var result = new List<Dtc>();
        foreach (var group in messages.Where(m => m.Payload.Length >= 1 && m.Payload[0] == service + 0x40).GroupBy(m => m.Ecu))
        {
            // CAN: 4X <cantidad> <pares…>. J1850/KWP: cada línea es 4X <pares…> (rellenada con 00 00).
            int skip = isCan || group.Key.Length == 0 ? 2 : 1;
            var bytes = group.SelectMany(m => m.Payload.Skip(skip)).ToList();
            for (int i = 0; i + 1 < bytes.Count; i += 2)
            {
                if (bytes[i] == 0 && bytes[i + 1] == 0)
                {
                    continue;
                }
                string code = DtcDecoder.Decode(bytes[i], bytes[i + 1]);
                result.Add(new Dtc(code, kind, group.Key, DtcDescriptions.Describe(code)));
            }
        }
        return result.DistinctBy(d => (d.Code, d.Ecu)).ToList();
    }

    /// <summary>VIN de una respuesta a 0902 (spec §8).</summary>
    public static string? ExtractVin(IEnumerable<ObdMessage> messages, bool isCan)
    {
        foreach (var group in messages.Where(m => m.Payload.Length >= 3 && m.Payload[0] == 0x49 && m.Payload[1] == 0x02).GroupBy(m => m.Ecu))
        {
            IEnumerable<byte> data = isCan
                ? group.SelectMany(m => m.Payload.Skip(3))
                : group.OrderBy(m => m.Payload[2]).SelectMany(m => m.Payload.Skip(3));
            string vin = new string(data.Where(b => b is >= 0x20 and < 0x7F).Select(b => (char)b).ToArray()).Trim();
            if (vin.Length >= 17)
            {
                return vin[^17..];
            }
            if (vin.Length > 0)
            {
                return vin;
            }
        }
        return null;
    }
}
