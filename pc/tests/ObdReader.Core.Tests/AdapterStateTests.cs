using System.Text;
using ObdReader.Core.Obd;
using ObdReader.Core.Transports;

namespace ObdReader.Core.Tests;

/// <summary>
/// El adaptador puede llegar configurado por otra app, y sus respuestas pueden venir dañadas. Los mismos casos que
/// testAdapterState en arduino/ObdReader/tests/host/test_main.cpp.
/// </summary>
public class AdapterStateTests
{
    /// <summary>El simulador, salvo para los comandos cuya respuesta decide la prueba.</summary>
    private sealed class ScriptedTransport(Func<string, int, string?> answer) : IObdTransport
    {
        private readonly SimulatorTransport _inner = new();
        private readonly Dictionary<string, int> _times = [];
        private readonly Queue<byte> _scripted = new();

        public List<string> Sent { get; } = [];
        public string Description => "guion";
        public bool IsOpen => true;
        public Task OpenAsync(CancellationToken ct = default) => _inner.OpenAsync(ct);
        public ValueTask DisposeAsync() => _inner.DisposeAsync();

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            string command = Encoding.ASCII.GetString(data.Span).TrimEnd('\r');
            Sent.Add(command);
            int time = _times[command] = _times.GetValueOrDefault(command) + 1;
            if (answer(command, time) is not { } text)
            {
                return _inner.WriteAsync(data, ct);
            }
            foreach (byte b in Encoding.ASCII.GetBytes(text + "\r\r>"))
            {
                _scripted.Enqueue(b);
            }
            return Task.CompletedTask;
        }

        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            int n = 0;
            while (n < buffer.Length && _scripted.TryDequeue(out byte b))
            {
                buffer.Span[n++] = b;
                if (b == '>')
                {
                    break;  // una respuesta por lectura
                }
            }
            return n > 0 ? Task.FromResult(n) : _inner.ReadAsync(buffer, ct);
        }

        public async Task<byte[]> TakePendingInputAsync(CancellationToken ct = default)
        {
            byte[] pending = [.. _scripted, .. await _inner.TakePendingInputAsync(ct)];
            _scripted.Clear();
            return pending;
        }
    }

    [Theory]
    [InlineData("?")]
    [InlineData("STOPPED")]
    public async Task If_the_first_reset_only_stopped_what_another_app_left_running_it_is_repeated(string first)
    {
        var transport = new ScriptedTransport((command, time) => command == "ATZ" && time == 1 ? first : null);
        await using var client = new ObdClient(transport);
        await client.ConnectAsync();
        Assert.Equal(["ATZ", "ATZ", "ATE0"], transport.Sent.Take(3));
        Assert.Equal(6, client.ProtocolNumber);
    }

    [Fact]
    public async Task If_the_reset_is_never_confirmed_the_defaults_are_restored()
    {
        var transport = new ScriptedTransport((command, _) => command == "ATZ" ? "?" : null);
        await using var client = new ObdClient(transport);
        await client.ConnectAsync();
        Assert.Equal(["ATZ", "ATZ", "ATD", "ATE0"], transport.Sent.Take(4));
    }

    [Fact]
    public async Task If_nothing_restores_the_adapter_the_vehicle_is_not_asked()
    {
        var transport = new ScriptedTransport((command, _) => command is "ATZ" or "ATD" ? "?" : null);
        await using var client = new ObdClient(transport);
        var error = await Assert.ThrowsAsync<ObdException>(() => client.ConnectAsync());
        Assert.StartsWith("El adaptador no se pudo reiniciar.", error.Message);
        Assert.Equal(["ATZ", "ATZ", "ATD"], transport.Sent);
    }

    [Fact]
    public async Task A_setup_command_that_was_interrupted_is_sent_again()
    {
        var transport = new ScriptedTransport((command, time) => command == "ATCAF1" && time == 1 ? "STOPPED" : null);
        await using var client = new ObdClient(transport);
        await client.ConnectAsync();
        Assert.Equal(2, transport.Sent.Count(c => c == "ATCAF1"));
        Assert.Empty(client.UnsupportedAtCommands);
    }

    [Fact]
    public async Task The_detected_protocol_is_confirmed_with_another_probe()
    {
        // La búsqueda contesta, pero ya con el protocolo elegido no: se sigue buscando uno por uno.
        var transport = new ScriptedTransport((command, time) => command == "0100" && time == 2 ? "NO DATA" : null);
        await using var client = new ObdClient(transport);
        await client.ConnectAsync();
        Assert.Contains("ATSP6", transport.Sent);
        Assert.Equal(6, client.ProtocolNumber);
    }

    [Fact]
    public async Task A_clone_that_greets_late_and_ignores_a_command_still_connects()
    {
        // Contesta al ATZ, saluda en la respuesta al primer ATE0 e ignora el segundo: el eco sigue encendido.
        var transport = new ScriptedTransport((command, time) => command != "ATE0" ? null : time == 1 ? "ELM327 v1.5" : "ATE0");
        await using var client = new ObdClient(transport, readOnly: true);
        await client.ConnectAsync();
        Assert.Equal(4, (await client.ReadDtcsAsync()).Count);
    }

    [Fact]
    public async Task A_greeting_that_arrives_before_asking_the_version_is_not_a_restart()
    {
        var transport = new ScriptedTransport((command, time) => command == "ATE0" && time == 2 ? "OK\r\r>\r\rELM327 v1.5" : null);
        await using var client = new ObdClient(transport, readOnly: true);
        await client.ConnectAsync();
        Assert.Equal(6, client.ProtocolNumber);
    }

    /// <summary>Lo que hizo la D-Max: "espera", silencio mientras prepara la respuesta, y luego el VIN.</summary>
    [Fact]
    public async Task When_the_ecu_asks_to_wait_the_answer_is_waited_for()
    {
        var transport = new ScriptedTransport((command, time) => (command, time) switch
        {
            ("0902", 1) => "7E8 03 7F 09 78",
            ("0902", 2) => "NO DATA",
            ("0902", 3) => "7E8 03 7F 09 21",
            _ => null,
        });
        await using var client = new ObdClient(transport, readOnly: true);
        await client.ConnectAsync();
        transport.Sent.Clear();
        Assert.Equal("1SIMOBD2PC0000001", await client.ReadVinAsync());
        Assert.Equal(["0902", "ATAT0", "ATSTFF", "0902", "0902", "0902", "ATST32", "ATAT1"], transport.Sent);
    }

    [Fact]
    public async Task If_the_ecu_never_answers_the_adapter_goes_back_to_normal()
    {
        var transport = new ScriptedTransport((command, _) => command == "0902" ? "7E8 03 7F 09 78" : null);
        await using var client = new ObdClient(transport, readOnly: true);
        await client.ConnectAsync();
        transport.Sent.Clear();
        Assert.Null(await client.ReadVinAsync());
        Assert.Equal(6, transport.Sent.Count(c => c == "0902"));
        Assert.Equal(["ATST32", "ATAT1"], transport.Sent.TakeLast(2));
        Assert.NotNull(await client.ReadMonitorStatusAsync());
    }

    [Fact]
    public async Task A_plain_refusal_is_not_asked_again()
    {
        var transport = new ScriptedTransport((command, _) => command == "0902" ? "7E8 03 7F 09 11" : null);
        await using var client = new ObdClient(transport);
        await client.ConnectAsync();
        Assert.Null(await client.ReadVinAsync());
        Assert.Single(transport.Sent, c => c == "0902");
    }

    [Fact]
    public async Task A_restart_while_connecting_stops_the_search()
    {
        var transport = new ScriptedTransport((command, _) => command == "0100" ? "LV RESET" : null);
        await using var client = new ObdClient(transport);
        await Assert.ThrowsAsync<Elm.AdapterResetException>(() => client.ConnectAsync(new ConnectOptions(DeepSearch: true)));
        Assert.Equal(1, transport.Sent.Count(c => c == "0100"));
        Assert.True(transport.Sent.Count < 15);
    }

    [Fact]
    public async Task A_restart_in_the_middle_of_the_freeze_frame_is_an_error_and_not_a_short_list()
    {
        var transport = new ScriptedTransport((command, _) => command == "020500" ? "LV RESET" : null);
        await using var client = new ObdClient(transport);
        await client.ConnectAsync();
        await Assert.ThrowsAsync<Elm.AdapterResetException>(() => client.ReadFreezeFrameAsync());
    }

    [Theory]
    [InlineData("7E8 06 43 02 03 01 04 20 <DATA ERROR")]
    [InlineData("7E8 06 43 02 03 <RX ERROR")]
    public async Task A_damaged_line_is_an_error_and_not_an_absence_of_codes(string line)
    {
        var transport = new ScriptedTransport((command, _) => command == "03" ? line : null);
        await using var client = new ObdClient(transport);
        await client.ConnectAsync();
        var error = await Assert.ThrowsAsync<ObdException>(() => client.ReadDtcsAsync());
        Assert.Equal($"Error del adaptador: {line[line.IndexOf('<')..]}", error.Message);  // sin los datos
    }
}
