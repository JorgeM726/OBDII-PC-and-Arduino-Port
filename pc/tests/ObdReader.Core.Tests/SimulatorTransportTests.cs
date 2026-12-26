using System.Diagnostics;
using System.Text;
using ObdReader.Core.Elm;
using ObdReader.Core.Transports;

namespace ObdReader.Core.Tests;

public class SimulatorTransportTests
{
    [Fact]
    public async Task Response_delay_is_respected_and_does_not_change_the_answer()
    {
        await using var elm = new Elm327Connection(new SimulatorTransport { ResponseDelay = TimeSpan.FromMilliseconds(80) });
        await elm.OpenAsync();
        await elm.SendAsync("ATE0");
        var watch = Stopwatch.StartNew();
        Assert.Equal(["ELM327 v1.5"], await elm.SendAsync("ATI"));
        Assert.True(watch.ElapsedMilliseconds >= 75, $"Contestó en {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Read_returns_zero_while_the_answer_is_not_ready()
    {
        await using var transport = new SimulatorTransport { ResponseDelay = TimeSpan.FromSeconds(30) };
        await transport.OpenAsync();
        await transport.WriteAsync(Encoding.ASCII.GetBytes("ATI\r"));
        Assert.Equal(0, await transport.ReadAsync(new byte[64]));
    }

    [Fact]
    public async Task Waiting_for_a_slow_answer_can_be_cancelled()
    {
        await using var elm = new Elm327Connection(new SimulatorTransport { ResponseDelay = TimeSpan.FromSeconds(30) });
        await elm.OpenAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => elm.SendAsync("ATI", TimeSpan.FromSeconds(60), cts.Token));
    }
}
