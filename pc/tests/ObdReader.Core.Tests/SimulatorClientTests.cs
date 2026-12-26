using ObdReader.Core.Obd;
using ObdReader.Core.Simulation;
using ObdReader.Core.Transports;

namespace ObdReader.Core.Tests;

public class SimulatorClientTests
{
    private static async Task<(ObdClient Client, Elm327Simulator Sim)> ConnectAsync(Action<Elm327Simulator>? setup = null, int protocol = 0)
    {
        var sim = new Elm327Simulator();
        setup?.Invoke(sim);
        var client = new ObdClient(new SimulatorTransport(sim));
        await client.ConnectAsync(protocol);
        return (client, sim);
    }

    [Fact]
    public async Task Auto_detects_can_11_bit()
    {
        var (client, sim) = await ConnectAsync();
        Assert.Equal(6, client.ProtocolNumber);
        Assert.False(sim.Echo);
        Assert.True(sim.Headers);
        Assert.Contains("ELM327", client.AdapterVersion);
    }

    [Fact]
    public async Task Falls_back_to_manual_search_when_atsp0_fails()
    {
        var (client, _) = await ConnectAsync(sim => sim.AutoSearchFails = true);
        Assert.Equal(6, client.ProtocolNumber);
    }

    [Fact]
    public async Task Wrong_forced_protocol_throws()
    {
        await Assert.ThrowsAsync<ObdException>(() => ConnectAsync(protocol: 3));
    }

    [Fact]
    public async Task Reads_confirmed_pending_and_permanent_codes()
    {
        var (client, _) = await ConnectAsync();
        var dtcs = await client.ReadDtcsAsync();
        Assert.Contains(dtcs, d => d is { Code: "P0301", Kind: DtcKind.Confirmed, Ecu: "7E8" });
        Assert.Contains(dtcs, d => d is { Code: "P0420", Kind: DtcKind.Confirmed });
        Assert.Contains(dtcs, d => d is { Code: "P0171", Kind: DtcKind.Pending });
        Assert.Contains(dtcs, d => d is { Code: "P0420", Kind: DtcKind.Permanent });
        Assert.Equal(4, dtcs.Count);
    }

    [Fact]
    public async Task Clearing_codes_keeps_only_permanent()
    {
        var (client, _) = await ConnectAsync();
        Assert.True(await client.ClearDtcsAsync());
        var dtcs = await client.ReadDtcsAsync();
        var remaining = Assert.Single(dtcs);
        Assert.Equal(DtcKind.Permanent, remaining.Kind);
        var status = await client.ReadMonitorStatusAsync();
        Assert.False(status!.MilOn);
    }

    [Fact]
    public async Task Reads_vin_over_multi_frame()
    {
        var (client, sim) = await ConnectAsync();
        Assert.Equal(sim.Vin, await client.ReadVinAsync());
    }

    [Fact]
    public async Task Supported_pids_span_multiple_ranges_and_values_decode()
    {
        var (client, _) = await ConnectAsync();
        var pids = await client.GetSupportedPidsAsync();
        Assert.Contains(0x0C, pids);
        Assert.Contains(0x42, pids);
        Assert.Contains(0x5C, pids);

        var rpm = Assert.Single(await client.ReadPidAsync(0x0C));
        Assert.InRange(rpm.Value!.Value, 400, 1300);
        var coolant = Assert.Single(await client.ReadPidAsync(0x05));
        Assert.Equal(88, coolant.Value);
    }

    [Fact]
    public async Task Monitor_status_prefers_ecu_with_mil()
    {
        var (client, _) = await ConnectAsync();
        var status = await client.ReadMonitorStatusAsync();
        Assert.NotNull(status);
        Assert.Equal("7E8", status.Ecu);
        Assert.True(status.MilOn);
        Assert.Equal(2, status.DtcCount);
    }

    [Fact]
    public async Task Freeze_frame_contains_trigger_code_and_snapshot()
    {
        var (client, _) = await ConnectAsync();
        var ff = await client.ReadFreezeFrameAsync();
        Assert.NotNull(ff);
        Assert.Equal("P0301", ff.DtcCode);
        Assert.Equal(2450, ff.Readings.Single(r => r.Pid == 0x0C).Value);
        Assert.Equal(64, ff.Readings.Single(r => r.Pid == 0x0D).Value);
    }

    // ------------------------------------------------------------ búsqueda profunda (spec §3b)

    private static async Task<(ObdClient Client, Elm327Simulator Sim)> ConnectAsync(Action<Elm327Simulator> setup, ConnectOptions options)
    {
        var sim = new Elm327Simulator();
        setup(sim);
        var client = new ObdClient(new SimulatorTransport(sim));
        await client.ConnectAsync(options);
        return (client, sim);
    }

    private static void KLineCarNeedingPhysicalHeader(Elm327Simulator sim)
    {
        sim.CarProtocol = 5;
        sim.RequiredHeader = "8110F1";
    }

    [Fact]
    public async Task Kline_car_with_physical_header_fails_without_deep_search()
    {
        var ex = await Assert.ThrowsAsync<ObdException>(() => ConnectAsync(KLineCarNeedingPhysicalHeader, new ConnectOptions()));
        Assert.Contains("Búsqueda profunda", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Deep_search_finds_kline_physical_header_and_reads_everything()
    {
        var (client, sim) = await ConnectAsync(KLineCarNeedingPhysicalHeader, new ConnectOptions(DeepSearch: true));
        Assert.Equal("kwp-fast-8110f1", client.ActiveVariant?.Id);
        Assert.Equal(5, client.ProtocolNumber);
        Assert.Equal("8110F1", sim.Header);

        var dtcs = await client.ReadDtcsAsync();
        Assert.Contains(dtcs, d => d is { Code: "P0301", Kind: DtcKind.Confirmed, Ecu: "10" });
        Assert.Contains(dtcs, d => d is { Code: "P0171", Kind: DtcKind.Pending });
        Assert.Equal(4, dtcs.Count);
        Assert.Equal(sim.Vin, await client.ReadVinAsync());
        Assert.Equal(88, Assert.Single(await client.ReadPidAsync(0x05)).Value);
    }

    [Fact]
    public async Task Deep_search_finds_can_ecu_that_ignores_broadcast()
    {
        var (client, _) = await ConnectAsync(sim => sim.RequiredHeader = "7E0", new ConnectOptions(DeepSearch: true));
        Assert.Equal("can11-500-7e0", client.ActiveVariant?.Id);
        var dtcs = await client.ReadDtcsAsync();
        Assert.Contains(dtcs, d => d is { Code: "P0420", Kind: DtcKind.Confirmed, Ecu: "7E8" });
    }

    [Fact]
    public async Task Forced_variant_connects_directly()
    {
        var (client, _) = await ConnectAsync(KLineCarNeedingPhysicalHeader, new ConnectOptions(VariantId: "kwp-fast-8110f1"));
        Assert.Equal("kwp-fast-8110f1", client.ActiveVariant?.Id);
        Assert.Equal(5, client.ProtocolNumber);
    }

    [Fact]
    public async Task Wrong_forced_variant_throws()
    {
        await Assert.ThrowsAsync<ObdException>(() => ConnectAsync(KLineCarNeedingPhysicalHeader, new ConnectOptions(VariantId: "iso-96")));
    }

    [Fact]
    public async Task No_data_returns_empty_instead_of_throwing()
    {
        var (client, _) = await ConnectAsync();
        Assert.Empty(await client.ReadPidAsync(0x99));
    }
}
