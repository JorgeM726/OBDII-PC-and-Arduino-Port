using System.Text;
using ObdReader.Core.Elm;
using ObdReader.Core.Obd;
using ObdReader.Core.Simulation;
using ObdReader.Core.Transports;

namespace ObdReader.Core.Tests;

/// <summary>Modo de solo lectura (spec §2b): lo que de verdad se escribe en el transporte.</summary>
public class ReadOnlyTests
{
    /// <summary>Anota cada escritura: es lo que saldría hacia el adaptador.</summary>
    private sealed class RecordingTransport(SimulatorTransport inner) : IObdTransport
    {
        public List<string> Written { get; } = [];
        public string Description => inner.Description;
        public bool IsOpen => inner.IsOpen;
        public Task OpenAsync(CancellationToken ct = default) => inner.OpenAsync(ct);
        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public Task<byte[]> TakePendingInputAsync(CancellationToken ct = default) => inner.TakePendingInputAsync(ct);
        public ValueTask DisposeAsync() => inner.DisposeAsync();

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            Written.Add(Encoding.ASCII.GetString(data.Span));
            return inner.WriteAsync(data, ct);
        }
    }

    private static readonly Elm327Simulator HardKLine = new() { CarProtocol = 5, RequiredHeader = "8110F1" };

    [Fact]
    public async Task Connecting_and_reading_everything_works_and_sends_only_read_commands()
    {
        var transport = new RecordingTransport(new SimulatorTransport());
        await using var client = new ObdClient(transport, readOnly: true);
        await client.ConnectAsync();
        Assert.Equal(4, (await client.ReadDtcsAsync()).Count);
        Assert.NotNull(await client.ReadVinAsync());
        Assert.NotNull(await client.ReadMonitorStatusAsync());
        Assert.NotNull(await client.ReadFreezeFrameAsync());
        Assert.NotEmpty(await client.ReadBatteryVoltageAsync());
        foreach (int pid in await client.GetSupportedPidsAsync())
        {
            await client.ReadPidAsync(pid);
        }

        Assert.True(transport.Written.Count > 40);
        AssertOnlyReads(transport.Written);
    }

    /// <summary>Al conectar, configuración y sondas; después, solo consultas. Y nunca se consulta sin ATCAF1 tras un reinicio.</summary>
    private static void AssertOnlyReads(List<string> written)
    {
        bool formatted = false;
        int connected = written.IndexOf("ATDP\r");
        for (int i = 0; i < written.Count; i++)
        {
            string command = written[i][..^1];
            Assert.EndsWith("\r", written[i]);
            Assert.True(i < connected ? ReadOnlyCommands.IsAllowedWhileConnecting(command) : ReadOnlyCommands.IsAllowed(command), command);
            formatted = command switch { "ATZ" or "ATD" => false, "ATCAF1" => true, _ => formatted };
            Assert.True(formatted || command.StartsWith("AT"), $"{command} sin ATCAF1");
        }
    }

    [Fact]
    public async Task Deep_search_works_in_read_only_mode()
    {
        var transport = new RecordingTransport(new SimulatorTransport(HardKLine));
        await using var client = new ObdClient(transport, readOnly: true);
        await client.ConnectAsync(new ConnectOptions(DeepSearch: true));
        Assert.Equal("kwp-fast-8110f1", client.ActiveVariant?.Id);
        AssertOnlyReads(transport.Written);
    }

    [Fact]
    public void Every_variant_of_the_deep_search_is_allowed() =>
        Assert.All(ObdProtocols.Variants.SelectMany(v => v.Sequence), c => Assert.True(ReadOnlyCommands.IsAllowedWhileConnecting(c) && !ReadOnlyCommands.IsAllowed(c), c));

    [Fact]
    public async Task Clearing_codes_is_rejected_and_nothing_reaches_the_adapter()
    {
        var simulator = new Elm327Simulator();
        var transport = new RecordingTransport(new SimulatorTransport(simulator));
        await using var client = new ObdClient(transport, readOnly: true);
        await client.ConnectAsync();
        var log = new List<(TrafficDirection Direction, string Text)>();
        client.Elm.Traffic += (direction, text) => log.Add((direction, text));
        int before = transport.Written.Count;

        var error = await Assert.ThrowsAsync<ReadOnlyException>(() => client.ClearDtcsAsync());
        Assert.Equal("04", error.Command);
        Assert.Equal(before, transport.Written.Count);
        Assert.Equal(2, simulator.ConfirmedDtcs.Count);
        Assert.Equal((TrafficDirection.Info, "BLOQUEADO (solo lectura), no se envió: 04"), Assert.Single(log));

        Assert.Equal(4, (await client.ReadDtcsAsync()).Count);  // la conexión sigue sirviendo
    }

    [Theory]
    [InlineData("0100\r04")]
    [InlineData("\r04")]
    [InlineData("")]
    [InlineData("ATCAF0")]
    [InlineData("ATSH7E0")]
    [InlineData("0100|04")]
    [InlineData("2EF19000")]
    public async Task Raw_commands_are_checked_too(string command)
    {
        var transport = new RecordingTransport(new SimulatorTransport());
        await using var elm = new Elm327Connection(transport) { ReadOnly = true };
        await elm.OpenAsync();
        await Assert.ThrowsAsync<ReadOnlyException>(() => elm.SendAsync(command));
        Assert.Empty(transport.Written);
    }

    [Fact]
    public async Task Without_read_only_mode_nothing_changes()
    {
        await using var client = new ObdClient(new SimulatorTransport());
        await client.ConnectAsync();
        Assert.True(await client.ClearDtcsAsync());
    }
}
