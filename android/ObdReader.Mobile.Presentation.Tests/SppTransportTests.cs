using System.Diagnostics;
using System.Text;
using ObdReader.Core.Obd;
using ObdReader.Core.Transports;
using ObdReader.Mobile.Presentation.Transports;

namespace ObdReader.Mobile.Presentation.Tests;

/// <summary>El transporte Bluetooth contra enlaces falsos que se bloquean, fallan o se caen como los de verdad.</summary>
public class SppTransportTests
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>Enlace falso con un ELM327 simulado al otro lado. Conectar y leer bloquean hasta que se cierra.</summary>
    private sealed class FakeSocket : ISppSocket
    {
        private readonly SimulatorTransport _elm = new();
        private readonly ManualResetEventSlim _closed = new();

        public string? ConnectError { get; init; }
        public bool HangsOnConnect { get; init; }
        public bool HangsOnWrite { get; init; }
        public byte[]? OnlySends { get; init; }
        public List<int> WriteSizes { get; } = [];
        public bool IsClosed => _closed.IsSet;
        public Stream Input { get; }
        public Stream Output { get; }

        public FakeSocket()
        {
            Input = new BlockingStream(this);
            Output = new BlockingStream(this);
        }

        public void Connect()
        {
            if (HangsOnConnect)
            {
                _closed.Wait();
                throw new IOException("socket closed");
            }
            if (ConnectError is not null)
            {
                throw new IOException(ConnectError);
            }
        }

        public void Close() => _closed.Set();

        private sealed class BlockingStream(FakeSocket socket) : Stream
        {
            private int _sent;

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (socket.OnlySends is { } data)
                {
                    if (_sent < data.Length)
                    {
                        buffer[offset] = data[_sent++];
                        return 1;
                    }
                    return -1;  // así avisa Android que el otro lado se fue
                }
                while (!socket.IsClosed)
                {
                    int n = socket._elm.ReadAsync(buffer.AsMemory(offset, count)).GetAwaiter().GetResult();
                    if (n > 0)
                    {
                        return n;
                    }
                }
                throw new IOException("bt socket closed, read return: -1");
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (socket.HangsOnWrite)
                {
                    socket._closed.Wait();
                }
                if (socket.IsClosed)
                {
                    throw new IOException("Broken pipe");
                }
                socket.WriteSizes.Add(count);
                socket._elm.WriteAsync(buffer.AsMemory(offset, count)).GetAwaiter().GetResult();
            }

            public override void Flush()
            {
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }

    private static SppTransport Transport(TimeSpan timeout, params FakeSocket[] sockets) =>
        new("OBDII", [.. sockets.Select((s, i) => new SppMethod($"método {i + 1}", () => s))], timeout);

    private static async Task<string> ReadTextAsync(SppTransport transport, int length)
    {
        var text = new StringBuilder();
        var buffer = new byte[64];
        while (text.Length < length)
        {
            text.Append(Encoding.ASCII.GetString(buffer, 0, await transport.ReadAsync(buffer)));
        }
        return text.ToString();
    }

    [Fact]
    public async Task Reads_the_vehicle_through_the_link_in_small_writes()
    {
        var socket = new FakeSocket();
        var client = new ObdClient(Transport(Second, socket), readOnly: true);
        await using (client)
        {
            await client.ConnectAsync();
            Assert.Equal(4, (await client.ReadDtcsAsync()).Count);
            Assert.Equal("1SIMOBD2PC0000001", await client.ReadVinAsync());
            Assert.Equal("Bluetooth OBDII (método 1)", client.Elm.Transport.Description);
        }
        Assert.True(socket.IsClosed);
        Assert.All(socket.WriteSizes, size => Assert.InRange(size, 1, 20));
    }

    [Fact]
    public async Task Long_writes_are_split_in_blocks_of_20_bytes()
    {
        var socket = new FakeSocket();
        await using var transport = Transport(Second, socket);
        await transport.OpenAsync();
        await transport.WriteAsync(new byte[40]);
        Assert.Equal([20, 20], socket.WriteSizes);
    }

    [Fact]
    public async Task Tries_the_methods_in_order_and_closes_the_ones_that_fail()
    {
        var first = new FakeSocket { ConnectError = "read failed, socket might closed or timeout" };
        var second = new FakeSocket();
        var third = new FakeSocket();
        await using var transport = Transport(Second, first, second, third);
        await transport.OpenAsync();

        Assert.Equal("Bluetooth OBDII (método 2)", transport.Description);
        Assert.True(transport.IsOpen);
        Assert.True(first.IsClosed);
        Assert.False(second.IsClosed);
        Assert.False(third.IsClosed);
    }

    [Fact]
    public async Task A_method_the_phone_does_not_have_is_skipped()
    {
        var works = new FakeSocket();
        await using var transport = new SppTransport(
            "OBDII",
            [new SppMethod("reflexión", () => throw new MissingMethodException("createRfcommSocket")), new SppMethod("normal", () => works)],
            Second);
        await transport.OpenAsync();
        Assert.Equal("Bluetooth OBDII (normal)", transport.Description);
    }

    [Fact]
    public async Task If_nothing_works_the_error_says_what_to_check_and_what_failed()
    {
        var refused = new FakeSocket { ConnectError = "refused" };
        var silent = new FakeSocket { HangsOnConnect = true };
        await using var transport = Transport(TimeSpan.FromMilliseconds(100), refused, silent);
        var error = await Assert.ThrowsAsync<IOException>(() => transport.OpenAsync());

        Assert.StartsWith("No se pudo conectar con OBDII. Revisa que esté encendido", error.Message);
        Assert.EndsWith("no lo esté usando.", error.Message);
        Assert.Equal("Detalle: método 1: refused; método 2: sin respuesta", error.InnerException?.Message);
        Assert.True(refused.IsClosed && silent.IsClosed);
        Assert.False(transport.IsOpen);
    }

    [Fact]
    public async Task Cancelling_interrupts_the_connection_and_tries_nothing_else()
    {
        var silent = new FakeSocket { HangsOnConnect = true };
        int others = 0;
        await using var transport = new SppTransport(
            "OBDII",
            [new SppMethod("1", () => silent), new SppMethod("2", () => { others++; return new FakeSocket(); })],
            TimeSpan.FromSeconds(30));
        using var cts = new CancellationTokenSource(50);
        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transport.OpenAsync(cts.Token));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), $"Tardó {watch.Elapsed}");
        Assert.True(silent.IsClosed);
        Assert.Equal(0, others);
    }

    [Fact]
    public async Task When_the_link_drops_what_arrived_is_delivered_and_then_it_fails()
    {
        await using var transport = Transport(Second, new FakeSocket { OnlySends = "OK\r"u8.ToArray() });
        await transport.OpenAsync();
        Assert.Equal("OK\r", await ReadTextAsync(transport, 3));

        var error = await Assert.ThrowsAsync<IOException>(async () =>
        {
            for (int i = 0; i < 200; i++)
            {
                await transport.ReadAsync(new byte[16]);
            }
        });
        Assert.Equal("Bluetooth desconectado.", error.Message);
        Assert.False(transport.IsOpen);
        await Assert.ThrowsAsync<IOException>(() => transport.WriteAsync("ATI\r"u8.ToArray()));
    }

    [Fact]
    public async Task A_write_that_never_ends_counts_as_a_lost_link()
    {
        var socket = new FakeSocket { HangsOnWrite = true };
        await using var transport = new SppTransport("OBDII", [new SppMethod("1", () => socket)], Second) { WriteTimeout = TimeSpan.FromMilliseconds(80) };
        await transport.OpenAsync();
        await Assert.ThrowsAsync<IOException>(() => transport.WriteAsync("ATI\r"u8.ToArray()));
        Assert.False(transport.IsOpen);
        Assert.True(socket.IsClosed);
    }

    [Fact]
    public async Task Reading_without_data_returns_zero_soon()
    {
        await using var transport = Transport(Second, new FakeSocket());
        await transport.OpenAsync();
        var watch = Stopwatch.StartNew();
        Assert.Equal(0, await transport.ReadAsync(new byte[16]));
        Assert.True(watch.ElapsedMilliseconds < 500);
    }

    [Fact]
    public async Task Closing_twice_or_without_opening_is_harmless()
    {
        var socket = new FakeSocket();
        var transport = Transport(Second, socket);
        await transport.OpenAsync();
        await transport.DisposeAsync();
        await transport.DisposeAsync();
        Assert.True(socket.IsClosed);
        Assert.False(transport.IsOpen);
        await Transport(Second, new FakeSocket()).DisposeAsync();
    }
}
