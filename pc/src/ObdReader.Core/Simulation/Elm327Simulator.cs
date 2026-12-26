using System.Diagnostics;
using System.Globalization;
using System.Text;
using ObdReader.Core.Obd;

namespace ObdReader.Core.Simulation;

/// <summary>
/// Emulador sencillo de un ELM327 conectado a un auto con bus CAN de 11 bits (protocolo 6):
/// una ECU de motor (7E8) y una de transmisión (7E9). Respeta eco, cabeceras, espacios y
/// saltos de línea, y arma tramas ISO-TP igual que un adaptador real.
/// Sirve para pruebas automáticas y para probar la interfaz sin hardware.
/// </summary>
public sealed class Elm327Simulator
{
    private static readonly int[] EnginePids =
        [0x01, 0x03, 0x04, 0x05, 0x06, 0x07, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x13, 0x1C, 0x1F, 0x21, 0x2F, 0x31, 0x33, 0x42, 0x46, 0x51, 0x5C];

    private static readonly int[] TransmissionPids = [0x01];

    private static readonly int[] FreezeFramePids = [0x02, 0x04, 0x05, 0x0C, 0x0D, 0x11];

    private readonly StringBuilder _input = new();
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private string _lastCommand = string.Empty;

    public bool Echo { get; private set; } = true;

    public bool Linefeeds { get; private set; } = true;

    public bool Spaces { get; private set; } = true;

    public bool Headers { get; private set; }

    /// <summary>Valor actual de ATSP (0 = automático).</summary>
    public int SelectedProtocol { get; private set; }

    public int? DetectedProtocol { get; private set; }

    /// <summary>Protocolo que "habla" el auto simulado. Solo se emula CAN de 11 bits (6 u 8).</summary>
    public int CarProtocol { get; set; } = 6;

    /// <summary>Simula un clon cuya búsqueda automática (ATSP0) siempre falla.</summary>
    public bool AutoSearchFails { get; set; }

    /// <summary>
    /// Si no es null, la ECU solo responde cuando la cabecera (ATSH) es exactamente esta: "8110F1" simula una ECU
    /// de K-line que exige direccionamiento físico; "7E0" una ECU CAN que ignora la petición funcional 7DF.
    /// Se usa para probar la búsqueda profunda (spec §3b). Con K-line, CarProtocol debe ser 3, 4 o 5.
    /// </summary>
    public string? RequiredHeader { get; set; }

    public string? Header { get; private set; }

    public string IsoBaud { get; private set; } = "10";

    public string InitAddress { get; private set; } = "33";

    private bool _busInitialized;

    private bool IsKLine => CarProtocol is >= 3 and <= 5;

    public List<string> ConfirmedDtcs { get; } = ["P0301", "P0420"];

    public List<string> PendingDtcs { get; } = ["P0171"];

    public List<string> PermanentDtcs { get; } = ["P0420"];

    public string? FreezeFrameDtc { get; set; } = "P0301";

    public string Vin { get; set; } = "1SIMOBD2PC0000001";

    /// <summary>Tiempo del vehículo simulado. Las pruebas lo reemplazan para no esperar.</summary>
    public Func<TimeSpan> Clock { get; set; }

    /// <summary>Un solo módulo, con los PIDs y el manejo de una pickup diésel.</summary>
    public bool IsDieselTruck { get; private init; }

    public Elm327Simulator()
    {
        Clock = () => _stopwatch.Elapsed;
    }

    /// <summary>Se comporta como la Isuzu D-Max 2015 (docs/compatibility.md): ver <see cref="DieselTruckSimulation"/>.</summary>
    public static Elm327Simulator DieselTruck()
    {
        var truck = new Elm327Simulator { IsDieselTruck = true, FreezeFrameDtc = null, Vin = "SIMDIESEL0000001" };
        truck.ConfirmedDtcs.Clear();
        truck.PendingDtcs.Clear();
        truck.PermanentDtcs.Clear();
        return truck;
    }

    private int[] SupportedEnginePids => IsDieselTruck ? DieselTruckSimulation.Pids : EnginePids;

    /// <summary>Recibe bytes del "puerto" y devuelve lo que contestaría el adaptador.</summary>
    public byte[] Receive(ReadOnlySpan<byte> data)
    {
        var output = new StringBuilder();
        foreach (byte b in data)
        {
            char ch = (char)b;
            if (ch == '\r')
            {
                output.Append(Process(_input.ToString()));
                _input.Clear();
            }
            else if (ch != '\n')
            {
                _input.Append(ch);
            }
        }
        return Encoding.ASCII.GetBytes(output.ToString());
    }

    private string Process(string rawCommand)
    {
        string command = rawCommand.Replace(" ", string.Empty).Trim().ToUpperInvariant();
        if (command.Length == 0)
        {
            command = _lastCommand; // Un CR vacío repite el último comando, como el ELM real.
        }
        else
        {
            _lastCommand = command;
        }

        string eol = Linefeeds ? "\r\n" : "\r";
        var sb = new StringBuilder();
        if (Echo)
        {
            sb.Append(rawCommand).Append(eol);
        }
        IEnumerable<string> lines = command.StartsWith("AT", StringComparison.Ordinal)
            ? HandleAt(command[2..])
            : HandleObd(command);
        foreach (string line in lines)
        {
            sb.Append(line).Append(eol);
        }
        sb.Append(eol).Append('>');
        return sb.ToString();
    }

    private void Reset()
    {
        Echo = true;
        Linefeeds = true;
        Spaces = true;
        Headers = false;
        SelectedProtocol = 0;
        DetectedProtocol = null;
        Header = null;
        IsoBaud = "10";
        InitAddress = "33";
        _busInitialized = false;
    }

    private IEnumerable<string> HandleAt(string at)
    {
        switch (at)
        {
            case "Z":
            case "WS":
                Reset();
                return [string.Empty, "ELM327 v1.5"];
            case "I":
                return ["ELM327 v1.5"];
            case "@1":
                return ["OBDII to RS232 Interpreter"];
            case "E0": Echo = false; return ["OK"];
            case "E1": Echo = true; return ["OK"];
            case "L0": Linefeeds = false; return ["OK"];
            case "L1": Linefeeds = true; return ["OK"];
            case "S0": Spaces = false; return ["OK"];
            case "S1": Spaces = true; return ["OK"];
            case "H0": Headers = false; return ["OK"];
            case "H1": Headers = true; return ["OK"];
            case "D":
                Reset();
                return ["OK"];
            case "PC":
                _busInitialized = false;
                return ["OK"];
            case "RV":
                double volts = 12.4 + 0.2 * Math.Sin(Clock().TotalSeconds);
                return [volts.ToString("0.0", CultureInfo.InvariantCulture) + "V"];
            case "DPN":
                if (DetectedProtocol is int p)
                {
                    return [(SelectedProtocol == 0 ? "A" : string.Empty) + p.ToString("X")];
                }
                return [SelectedProtocol == 0 ? "A0" : SelectedProtocol.ToString("X")];
            case "DP":
                string name = (DetectedProtocol ?? CarProtocol) switch
                {
                    3 => "ISO 9141-2",
                    4 => "ISO 14230-4 (KWP 5BAUD)",
                    5 => "ISO 14230-4 (KWP FAST)",
                    8 => "ISO 15765-4 (CAN 11/250)",
                    _ => "ISO 15765-4 (CAN 11/500)",
                };
                return [(SelectedProtocol == 0 ? "AUTO, " : string.Empty) + name];
        }

        if (at.StartsWith("SH", StringComparison.Ordinal))
        {
            Header = at[2..];
            return ["OK"];
        }
        if (at.StartsWith("IB", StringComparison.Ordinal))
        {
            IsoBaud = at[2..];
            return ["OK"];
        }
        if (at.StartsWith("IIA", StringComparison.Ordinal))
        {
            InitAddress = at[3..];
            return ["OK"];
        }

        if (at.StartsWith("SP", StringComparison.Ordinal) || at.StartsWith("TP", StringComparison.Ordinal))
        {
            string value = at[2..];
            if (value.StartsWith('A'))
            {
                value = value[1..];
            }
            if (value.Length == 1 && int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int protocol) && protocol <= 0xC)
            {
                SelectedProtocol = protocol;
                DetectedProtocol = null;
                _busInitialized = false;
                return ["OK"];
            }
            return ["?"];
        }

        string[] acceptedPrefixes = ["AT", "ST", "CRA", "FC", "CAF", "M", "AL", "WM", "CP"];
        return acceptedPrefixes.Any(prefix => at.StartsWith(prefix, StringComparison.Ordinal)) ? ["OK"] : ["?"];
    }

    private IEnumerable<string> HandleObd(string command)
    {
        if (command.Length % 2 != 0 || !command.All(Uri.IsHexDigit))
        {
            return ["?"];
        }

        var lines = new List<string>();
        bool headerOk = RequiredHeader is null || string.Equals(Header, RequiredHeader, StringComparison.OrdinalIgnoreCase);
        if (SelectedProtocol == 0)
        {
            // La búsqueda automática usa direccionamiento funcional: una ECU que exige cabecera física no contesta.
            if (AutoSearchFails || RequiredHeader is not null)
            {
                return ["SEARCHING...", "UNABLE TO CONNECT"];
            }
            if (DetectedProtocol is null)
            {
                lines.Add("SEARCHING...");
                DetectedProtocol = CarProtocol;
            }
        }
        else if (SelectedProtocol != CarProtocol || !headerOk)
        {
            if (SelectedProtocol is >= 3 and <= 5)
            {
                return ["BUS INIT: ...ERROR"];
            }
            return [SelectedProtocol == CarProtocol ? "NO DATA" : "UNABLE TO CONNECT"];
        }
        else
        {
            DetectedProtocol = CarProtocol;
        }
        if (IsKLine && !_busInitialized)
        {
            lines.Add("BUS INIT: ...OK");
            _busInitialized = true;
        }

        var responses = BuildResponses(Convert.FromHexString(command));
        if (IsKLine || RequiredHeader is not null || IsDieselTruck)
        {
            // Direccionamiento físico, K-line o un auto con un solo módulo OBD: solo contesta el motor.
            responses = responses.Where(r => r.Header == "7E8").ToList();
        }
        if (responses.Count == 0)
        {
            lines.Add("NO DATA");
            return lines;
        }
        foreach (var (header, payload) in responses)
        {
            lines.AddRange(IsKLine ? FormatKwp(payload) : FormatCan(header, payload));
        }
        return lines;
    }

    private List<(string Header, byte[] Payload)> BuildResponses(byte[] request)
    {
        var list = new List<(string, byte[])>();
        byte service = request[0];
        switch (service)
        {
            case 0x01 when request.Length >= 2:
                if (EngineMode01(request[1]) is { } engine)
                {
                    list.Add(("7E8", Concat([0x41, request[1]], engine)));
                }
                if (TransmissionMode01(request[1]) is { } transmission)
                {
                    list.Add(("7E9", Concat([0x41, request[1]], transmission)));
                }
                break;

            case 0x02 when request.Length >= 3:
                if (FreezeFrame(request[1]) is { } freeze)
                {
                    list.Add(("7E8", Concat([0x42, request[1], request[2]], freeze)));
                }
                break;

            case 0x03:
                list.Add(("7E8", DtcPayload(0x43, ConfirmedDtcs)));
                list.Add(("7E9", [0x43, 0x00]));
                break;

            case 0x07:
                list.Add(("7E8", DtcPayload(0x47, PendingDtcs)));
                list.Add(("7E9", [0x47, 0x00]));
                break;

            case 0x0A:
                list.Add(("7E8", DtcPayload(0x4A, PermanentDtcs)));
                list.Add(("7E9", [0x4A, 0x00]));
                break;

            case 0x04:
                ConfirmedDtcs.Clear();
                PendingDtcs.Clear();
                FreezeFrameDtc = null;
                list.Add(("7E8", [0x44]));
                list.Add(("7E9", [0x44]));
                break;

            case 0x09 when request.Length >= 2:
                if (request[1] == 0x00)
                {
                    list.Add(("7E8", [0x49, 0x00, 0x40, 0x00, 0x00, 0x00]));
                }
                else if (request[1] == 0x02)
                {
                    list.Add(("7E8", Concat([0x49, 0x02, 0x01], Encoding.ASCII.GetBytes(Vin))));
                }
                break;
        }
        return list;
    }

    private byte[]? EngineMode01(byte pid)
    {
        if (pid % 0x20 == 0)
        {
            return SupportBitmap(SupportedEnginePids, pid);
        }
        if (!SupportedEnginePids.Contains(pid))
        {
            return null;
        }
        double t = Clock().TotalSeconds;
        if (IsDieselTruck)
        {
            return TruckMode01(pid, t);
        }
        double rpm = 850 + 350 * Math.Sin(t / 2);
        double speed = Math.Max(0, 40 + 40 * Math.Sin(t / 7));
        int confirmed = ConfirmedDtcs.Count;
        return pid switch
        {
            // MIL encendida si hay códigos; monitores: catalizador, EVAP, O2 y calentador; EVAP incompleto.
            0x01 => [(byte)((confirmed > 0 ? 0x80 : 0x00) | confirmed), 0x07, 0x65, 0x04],
            0x03 => [0x02, 0x00],
            0x04 => [Pct(25 + 10 * Math.Sin(t))],
            0x05 => [Temp(88)],
            0x06 => [(byte)(128 + 3)],
            0x07 => [(byte)(128 - 2)],
            0x0B => [35],
            0x0C => Word(rpm * 4),
            0x0D => [(byte)speed],
            0x0E => [(byte)((12 + 64) * 2)],
            0x0F => [Temp(31)],
            0x10 => Word((3.5 + rpm / 400) * 100),
            0x11 => [Pct(16 + 5 * Math.Sin(t))],
            0x13 => [0x03],
            0x1C => [0x03],
            0x1F => Word(t),
            0x21 => Word(120),
            0x2F => [Pct(62)],
            0x31 => Word(3400),
            0x33 => [77],
            0x42 => Word(14100),
            0x46 => [Temp(24)],
            0x51 => [0x01],
            0x5C => [Temp(95)],
            _ => null,
        };
    }

    /// <summary>Los que en la D-Max contestan siempre lo mismo, con esos mismos valores.</summary>
    private static byte[]? TruckMode01(byte pid, double t)
    {
        var (speed, rpm, load) = DieselTruckSimulation.At(t);
        return pid switch
        {
            0x01 => [0x00, 0x00, 0x00, 0x00],
            0x02 => [0x00, 0x00],
            0x04 => [Pct(load)],
            0x05 => [Temp(Math.Min(86, 40 + t / 3))],
            0x0B => [33],
            0x0C => Word(rpm * 4),
            0x0D => [(byte)Math.Round(speed)],
            0x0E => [(byte)((2.5 + 64) * 2)],
            0x0F => [Temp(31)],
            0x10 => Word(rpm / 46 * 100),
            0x11 => [0xFF],
            0x1C => [0x05],
            0x1E => [0x00],
            0x1F => Word(t),
            0x21 => [0x00, 0x00],
            0x23 => Word((30000 + load * 700) / 10),
            0x2C => [0x00],
            0x2D => [0x00],
            0x30 => [0xFF],
            0x31 => [0xFF, 0xFF],
            0x33 => [85],
            0x3C => [0x01, 0x90],
            0x3E => [0x01, 0x90],
            0x42 => Word(14200),
            0x49 => [Pct(load / 2)],
            0x4A => [Pct(load / 2)],
            0x4C => [0xDE],
            0x4D => [0x00, 0x00],
            _ => null,
        };
    }

    private static byte[]? TransmissionMode01(byte pid)
    {
        if (pid % 0x20 == 0)
        {
            return SupportBitmap(TransmissionPids, pid);
        }
        return pid == 0x01 ? [0x00, 0x00, 0x00, 0x00] : null;
    }

    private byte[]? FreezeFrame(byte pid)
    {
        if (pid % 0x20 == 0)
        {
            return SupportBitmap(FreezeFramePids, pid);
        }
        return pid switch
        {
            0x02 when FreezeFrameDtc is null => [0x00, 0x00],
            0x02 => EncodeDtc(FreezeFrameDtc!),
            0x04 => [Pct(78)],
            0x05 => [Temp(92)],
            0x0C => Word(2450 * 4),
            0x0D => [64],
            0x11 => [Pct(41)],
            _ => null,
        };
    }

    private static byte[]? SupportBitmap(int[] pids, int basePid)
    {
        if (basePid > 0 && !pids.Any(p => p > basePid))
        {
            return null;
        }
        var bits = new byte[4];
        foreach (int p in pids)
        {
            int offset = p - basePid - 1;
            if (offset is >= 0 and < 32)
            {
                bits[offset / 8] |= (byte)(0x80 >> (offset % 8));
            }
        }
        if (pids.Any(p => p > basePid + 0x20))
        {
            bits[3] |= 0x01;
        }
        return bits;
    }

    private static byte[] DtcPayload(byte responseService, List<string> codes)
    {
        var payload = new List<byte> { responseService, (byte)codes.Count };
        foreach (string code in codes)
        {
            payload.AddRange(EncodeDtc(code));
        }
        return payload.ToArray();
    }

    private static byte[] EncodeDtc(string code)
    {
        var (a, b) = DtcDecoder.Encode(code);
        return [a, b];
    }

    private IEnumerable<string> FormatCan(string header, byte[] payload)
    {
        var frames = new List<byte[]>();
        if (payload.Length <= 7)
        {
            var frame = Padded();
            frame[0] = (byte)payload.Length;
            payload.CopyTo(frame, 1);
            frames.Add(frame);
        }
        else
        {
            var first = Padded();
            first[0] = (byte)(0x10 | (payload.Length >> 8));
            first[1] = (byte)(payload.Length & 0xFF);
            Array.Copy(payload, 0, first, 2, 6);
            frames.Add(first);
            int index = 6;
            int sequence = 1;
            while (index < payload.Length)
            {
                var consecutive = Padded();
                consecutive[0] = (byte)(0x20 | (sequence & 0x0F));
                int count = Math.Min(7, payload.Length - index);
                Array.Copy(payload, index, consecutive, 1, count);
                frames.Add(consecutive);
                index += count;
                sequence++;
            }
        }

        if (Headers)
        {
            return frames.Select(f => header + (Spaces ? " " : string.Empty) + Hex(f));
        }
        if (frames.Count == 1)
        {
            return [Hex(payload)];
        }
        // Sin cabeceras, el ELM muestra la longitud y luego líneas numeradas "0:", "1:", …
        var lines = new List<string> { payload.Length.ToString("X3") };
        lines.Add("0: " + Hex(payload[..6]));
        for (int i = 6, n = 1; i < payload.Length; i += 7, n++)
        {
            lines.Add($"{n % 16:X}: " + Hex(payload[i..Math.Min(i + 7, payload.Length)]));
        }
        return lines;

        static byte[] Padded()
        {
            var f = new byte[8];
            Array.Fill(f, (byte)0x55);
            return f;
        }
    }

    /// <summary>
    /// Formato K-line (ISO 9141 / KWP): cabecera 8L F1 10 + datos + checksum. Los códigos van de 3 en 3 por línea
    /// (sin byte de cantidad) y el VIN en 5 líneas de 4 bytes, como en un vehículo real.
    /// </summary>
    private IEnumerable<string> FormatKwp(byte[] payload)
    {
        var messages = new List<byte[]>();
        byte service = payload[0];
        if (service is 0x43 or 0x47 or 0x4A)
        {
            byte[] codes = payload.Skip(2).ToArray();
            int lineCount = Math.Max(1, (codes.Length + 5) / 6);
            for (int i = 0; i < lineCount; i++)
            {
                var data = new byte[7];
                data[0] = service;
                for (int j = 0; j < 6 && i * 6 + j < codes.Length; j++)
                {
                    data[1 + j] = codes[i * 6 + j];
                }
                messages.Add(data);
            }
        }
        else if (service == 0x49 && payload.Length > 3 && payload[1] == 0x02)
        {
            byte[] vin = [0x00, 0x00, 0x00, .. payload.Skip(3)];
            for (int i = 0; i * 4 < vin.Length; i++)
            {
                messages.Add([0x49, 0x02, (byte)(i + 1), .. vin.Skip(i * 4).Take(4)]);
            }
        }
        else
        {
            messages.Add(payload);
        }

        foreach (byte[] data in messages)
        {
            if (!Headers)
            {
                yield return Hex(data);
                continue;
            }
            var frame = new List<byte> { (byte)(0x80 | data.Length), 0xF1, 0x10 };
            frame.AddRange(data);
            frame.Add((byte)(frame.Sum(b => b) & 0xFF));
            yield return Hex(frame.ToArray());
        }
    }

    private string Hex(byte[] bytes) =>
        Spaces ? string.Join(" ", bytes.Select(b => b.ToString("X2"))) : Convert.ToHexString(bytes);

    private static byte[] Concat(byte[] head, byte[] tail) => [.. head, .. tail];

    private static byte Pct(double percent) => (byte)Math.Clamp(Math.Round(percent * 255 / 100), 0, 255);

    private static byte Temp(double celsius) => (byte)Math.Clamp(celsius + 40, 0, 255);

    private static byte[] Word(double value)
    {
        int v = (int)Math.Clamp(Math.Round(value), 0, 65535);
        return [(byte)(v >> 8), (byte)(v & 0xFF)];
    }
}
