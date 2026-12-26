using System.Text;
using ObdReader.Core.Elm;
using ObdReader.Core.Transports;

namespace ObdReader.Core.Tests;

/// <summary>
/// Nunca se escribe mientras el adaptador atiende otro comando (spec §2), y se nota si se reinició. Los mismos casos que
/// testResync en arduino/ObdReader/tests/host/test_main.cpp.
/// </summary>
public class ResyncTests
{
    /// <summary>
    /// Pierde caracteres como un adaptador real: si le llega algo mientras atiende un comando, descarta el primer carácter,
    /// contesta "STOPPED" e interpreta el resto como un comando nuevo.
    /// </summary>
    private sealed class BusyAdapter : IObdTransport
    {
        private readonly StringBuilder _out = new();
        private long _busySince;
        private bool _busy;

        /// <summary>Quedó atendiendo algo de una conexión anterior.</summary>
        public bool StartsBusy { init => _busy = value; }

        /// <summary>Lo que el adaptador entendió, que puede no ser lo que se envió.</summary>
        public List<string> Understood { get; } = [];

        /// <summary>No contesta a este comando hasta que lo interrumpen.</summary>
        public string? SlowCommand { get; set; }

        /// <summary>Si no es null, sí contesta al comando lento, pero 300 ms tarde.</summary>
        public string? LateAnswer { get; set; }

        /// <summary>Reemplaza la próxima respuesta.</summary>
        public string? NextAnswer { get; set; }

        /// <summary>Reemplaza la respuesta siguiente a esa.</summary>
        public string? AnswerAfterNext { get; set; }

        /// <summary>Ya no contesta a nada.</summary>
        public bool Dead { get; set; }

        public string Description => "adaptador ocupado";
        public bool IsOpen => true;
        public Task OpenAsync(CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            string text = Encoding.ASCII.GetString(data.Span);
            if (_busy)
            {
                _busy = false;
                _out.Append("STOPPED\r\r>");
                text = text[1..];
            }
            string command = text[..text.IndexOf('\r')];
            Understood.Add(command);
            if (Dead)
            {
                return Task.CompletedTask;
            }
            if (command == SlowCommand)
            {
                _busy = true;
                _busySince = Environment.TickCount64;
                return Task.CompletedTask;
            }
            _out.Append(NextAnswer ?? "OK\r\r>");
            (NextAnswer, AnswerAfterNext) = (AnswerAfterNext, null);
            return Task.CompletedTask;
        }

        public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_busy && LateAnswer is not null && Environment.TickCount64 - _busySince > 300)
            {
                _busy = false;
                _out.Append(LateAnswer);
            }
            if (_out.Length == 0 || Dead)
            {
                await Task.Delay(5, ct);
                return 0;
            }
            // Una respuesta por lectura, y con una pausa: así llegan por Bluetooth.
            await Task.Delay(15, ct);
            int length = _out.ToString().IndexOf('>') + 1;
            int n = Encoding.ASCII.GetBytes(_out.ToString(0, length), buffer.Span);
            _out.Remove(0, length);
            return n;
        }

        public Task<byte[]> TakePendingInputAsync(CancellationToken ct = default)
        {
            byte[] pending = Encoding.ASCII.GetBytes(_out.ToString());
            _out.Clear();
            return Task.FromResult(pending);
        }

        /// <summary>Manda algo sin que nadie se lo pida.</summary>
        public void Announce(string text) => _out.Append(text);
    }

    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);

    private static Elm327Connection Connect(BusyAdapter adapter, bool readOnly = false) =>
        new(adapter) { ReadOnly = readOnly, LateAnswerWait = TimeSpan.FromMilliseconds(500), ResyncTimeout = TimeSpan.FromMilliseconds(500) };

    [Fact]
    public async Task After_a_timeout_the_next_request_never_arrives_cut()
    {
        var adapter = new BusyAdapter { SlowCommand = "0111" };
        await using var elm = Connect(adapter);
        await Assert.ThrowsAsync<ElmTimeoutException>(() => elm.SendAsync("0111", Short));
        adapter.SlowCommand = null;
        Assert.Equal(["OK"], await elm.SendAsync("0146"));

        // Sin esperar, el adaptador entendería "146": otro servicio.
        Assert.Equal(["0111", "TI", "0146"], adapter.Understood);
    }

    [Fact]
    public async Task After_a_cancellation_too()
    {
        var adapter = new BusyAdapter { SlowCommand = "0111" };
        await using var elm = Connect(adapter);
        using var cts = new CancellationTokenSource(Short);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => elm.SendAsync("0111", ct: cts.Token));
        await elm.SendAsync("0104");
        Assert.Equal(["0111", "TI", "0104"], adapter.Understood);
    }

    [Fact]
    public async Task A_late_answer_is_not_taken_as_the_answer_to_the_next_command()
    {
        var adapter = new BusyAdapter { SlowCommand = "0111", LateAnswer = "7E8 03 41 11 34\r\r>" };
        await using var elm = Connect(adapter);
        var log = new List<string>();
        elm.Traffic += (_, text) => log.Add(text);
        await Assert.ThrowsAsync<ElmTimeoutException>(() => elm.SendAsync("0111", Short));
        adapter.NextAnswer = "7E8 03 41 46 40\r\r>";
        Assert.Equal(["7E8 03 41 46 40"], await elm.SendAsync("0146"));
        Assert.Equal(["0111", "0146"], adapter.Understood);
        Assert.DoesNotContain(log, l => l.Contains("41 11 34"));  // podría ser el VIN: no se anota fuera de lugar
    }

    [Fact]
    public async Task Reconnecting_while_it_was_busy_does_not_mix_the_answers()
    {
        var adapter = new BusyAdapter { StartsBusy = true, NextAnswer = "?\r\r>" };
        await using var elm = Connect(adapter);
        Assert.Equal(["STOPPED"], await elm.SendSetupAsync("ATZ"));
        adapter.NextAnswer = "\r\rELM327 v1.5\r\r>";
        Assert.Equal(["ELM327 v1.5"], await elm.SendSetupAsync("ATZ"));
        Assert.Equal(["TZ", "ATZ"], adapter.Understood);
    }

    [Theory]
    [InlineData("LV RESET\r\r>")]
    [InlineData("\r\rELM327 v1.5\r\r>")]
    public async Task A_restart_announced_late_is_not_missed(string notice)
    {
        var adapter = new BusyAdapter { SlowCommand = "0111", LateAnswer = notice };
        await using var elm = Connect(adapter);
        await Assert.ThrowsAsync<ElmTimeoutException>(() => elm.SendAsync("0111", Short));
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("0104"));
        Assert.Equal(["0111"], adapter.Understood);
    }

    [Fact]
    public async Task A_restart_confused_with_the_answer_to_ATI_is_noticed_by_the_echo()
    {
        var adapter = new BusyAdapter();
        await using var elm = Connect(adapter);
        await elm.SendAsync("0100");
        adapter.SlowCommand = "0111";
        await Assert.ThrowsAsync<ElmTimeoutException>(() => elm.SendAsync("0111", Short));
        adapter.NextAnswer = "\r\rELM327 v1.5\r\r>";      // se reinició: el saludo parece la respuesta a ATI
        adapter.AnswerAfterNext = "ATRV\r12.1V\r\r>";     // pero el eco volvió
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("0104"));
        Assert.Equal(["0100", "0111", "TI", "ATRV"], adapter.Understood);
    }

    [Fact]
    public async Task Without_a_restart_the_extra_question_changes_nothing()
    {
        var adapter = new BusyAdapter();
        await using var elm = Connect(adapter);
        await elm.SendAsync("0100");
        adapter.SlowCommand = "0111";
        await Assert.ThrowsAsync<ElmTimeoutException>(() => elm.SendAsync("0111", Short));
        Assert.Equal(["OK"], await elm.SendAsync("0104"));
        Assert.Equal(["0100", "0111", "TI", "ATRV", "0104"], adapter.Understood);
    }

    [Fact]
    public async Task If_the_adapter_does_not_come_back_nothing_else_is_sent()
    {
        var adapter = new BusyAdapter { Dead = true };
        await using var elm = Connect(adapter);
        await Assert.ThrowsAsync<ElmTimeoutException>(() => elm.SendAsync("0111", Short));
        await Assert.ThrowsAsync<ElmTimeoutException>(() => elm.SendAsync("0146"));
        Assert.Equal(["0111", "ATI"], adapter.Understood);
    }

    [Theory]
    [InlineData("LV RESET\r\r>")]
    [InlineData("\r\rELM327 v1.5\r\r>")]
    public async Task After_the_adapter_restarts_the_vehicle_is_not_asked_until_reconnecting(string notice)
    {
        var adapter = new BusyAdapter { NextAnswer = notice };
        await using var elm = Connect(adapter);
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("010C"));
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("0104"));
        Assert.Equal(["010C"], adapter.Understood);

        await elm.SendAsync("ATRV");
        await elm.SendAsync("ATZ");
        await elm.SendAsync("010C");
        Assert.Equal(["010C", "ATRV", "ATZ", "010C"], adapter.Understood);
    }

    [Theory]
    [InlineData("LV RESET\r\r>")]
    [InlineData("\r\rELM327 v1.5\r\r>")]
    public async Task A_restart_while_idle_is_noticed_before_asking_the_vehicle(string notice)
    {
        var adapter = new BusyAdapter();
        await using var elm = Connect(adapter);
        await elm.SendAsync("0100");
        adapter.Announce(notice);  // se dio marcha y nadie estaba leyendo
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("0104"));
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("0104"));
        Assert.Equal(["0100"], adapter.Understood);

        adapter.Announce(notice);
        await elm.SendAsync("ATZ");  // es justo lo que lo resuelve: no se rechaza
        await elm.SendAsync("0104");
        Assert.Equal(["0100", "ATZ", "0104"], adapter.Understood);
    }

    [Fact]
    public async Task A_reset_that_was_never_sent_does_not_allow_asking_the_vehicle()
    {
        var adapter = new BusyAdapter { NextAnswer = "LV RESET\r\r>" };
        await using var elm = Connect(adapter);
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("010C"));
        adapter.Dead = true;
        await Assert.ThrowsAsync<ElmTimeoutException>(() => elm.SendAsync("ATRV", Short));
        await Assert.ThrowsAsync<ElmTimeoutException>(() => elm.SendAsync("ATZ"));
        adapter.Dead = false;
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("0104"));
        Assert.Equal(["010C", "ATRV", "ATI"], adapter.Understood);
    }

    [Fact]
    public async Task A_reset_blocked_by_read_only_mode_does_not_allow_it_either()
    {
        var adapter = new BusyAdapter { NextAnswer = "LV RESET\r\r>" };
        await using var elm = Connect(adapter, readOnly: true);
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("010C"));
        await Assert.ThrowsAsync<ReadOnlyException>(() => elm.SendAsync("ATZ"));
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("0104"));
        Assert.Equal(["010C"], adapter.Understood);
    }

    /// <summary>Escritos a mano en la terminal de la PC, encienden el eco sin que haya un reinicio inesperado.</summary>
    [Theory]
    [InlineData("ATZ")]
    [InlineData("ATD")]
    [InlineData("ATWS")]
    [InlineData("ATE1")]
    public async Task Turning_the_echo_on_by_hand_is_not_a_restart(string command)
    {
        await using var elm = new Elm327Connection(new SimulatorTransport());
        await elm.OpenAsync();
        await elm.SendAsync("ATE0");
        await elm.SendAsync("0100");
        await elm.SendAsync(command);
        Assert.NotEmpty(await elm.SendAsync("0100"));
        await elm.SendAsync("010C");
    }

    [Fact]
    public async Task If_the_echo_comes_back_the_adapter_restarted_while_idle()
    {
        var adapter = new BusyAdapter();
        await using var elm = Connect(adapter);
        await elm.SendSetupAsync("ATE0");
        await elm.SendAsync("0100");
        adapter.NextAnswer = "01\00C\r41 0C 1A F8\r\r>";  // con un byte nulo en medio, como hacen algunos clones
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("010C"));
        await Assert.ThrowsAsync<AdapterResetException>(() => elm.SendAsync("0104"));
    }

    [Fact]
    public async Task An_adapter_that_ignores_ATE0_is_not_mistaken_for_a_restart()
    {
        var adapter = new BusyAdapter();
        await using var elm = Connect(adapter);
        foreach (string command in new[] { "ATE0", "0100", "010C" })
        {
            adapter.NextAnswer = $"{command}\rOK\r\r>";
            Assert.Equal(["OK"], command == "ATE0" ? await elm.SendSetupAsync(command) : await elm.SendAsync(command));
        }
    }

    [Fact]
    public async Task A_late_greeting_while_connecting_is_not_a_restart()
    {
        var adapter = new BusyAdapter { NextAnswer = "ELM327 v1.5\r\rOK\r\r>" };
        await using var elm = Connect(adapter);
        Assert.Equal(["ELM327 v1.5", "OK"], await elm.SendSetupAsync("ATE0"));
        await elm.SendAsync("0100");
    }
}
