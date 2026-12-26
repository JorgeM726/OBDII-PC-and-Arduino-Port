using ObdReader.Core.Elm;
using ObdReader.Core.Obd;

namespace ObdReader.Core.Tests;

public class DecodingTests
{
    [Theory]
    [InlineData(0x01, 0x33, "P0133")]
    [InlineData(0x03, 0x01, "P0301")]
    [InlineData(0x04, 0x20, "P0420")]
    [InlineData(0xC1, 0x00, "U0100")]
    [InlineData(0x41, 0x23, "C0123")]
    [InlineData(0x92, 0x34, "B1234")]
    [InlineData(0x2A, 0xBC, "P2ABC")]
    public void Dtc_decode_and_encode_round_trip(byte a, byte b, string expected)
    {
        Assert.Equal(expected, DtcDecoder.Decode(a, b));
        Assert.Equal((a, b), DtcDecoder.Encode(expected));
    }

    [Fact]
    public void Dtc_category_is_used_when_no_description_exists()
    {
        Assert.Contains("encendido", DtcDescriptions.Describe("P0399"));
        Assert.Contains("fabricante", DtcDescriptions.Describe("P1234"));
        Assert.Equal("Falla de combustión en el cilindro 1", DtcDescriptions.Describe("P0301"));
    }

    [Fact]
    public void Rpm_speed_and_coolant_formulas()
    {
        Assert.Equal(1726, PidDefinitions.Decode("7E8", 0x0C, [0x1A, 0xF8]).Value);
        Assert.Equal(64, PidDefinitions.Decode("7E8", 0x0D, [0x40]).Value);
        Assert.Equal(83, PidDefinitions.Decode("7E8", 0x05, [0x7B]).Value);
        Assert.Equal(12.5, PidDefinitions.Decode("7E8", 0x42, [0x30, 0xD4]).Value);
    }

    [Fact]
    public void Incomplete_pid_data_does_not_throw()
    {
        var reading = PidDefinitions.Decode("7E8", 0x0C, [0x1A]);
        Assert.Null(reading.Value);
        Assert.Contains("incompleta", reading.Display);
    }

    [Fact]
    public void Monitor_status_parses_mil_count_and_monitors()
    {
        var status = MonitorStatus.Parse("7E8", [0x82, 0x07, 0x65, 0x04]);
        Assert.True(status.MilOn);
        Assert.Equal(2, status.DtcCount);
        Assert.False(status.CompressionIgnition);
        var evap = status.Monitors.Single(m => m.Name.Contains("EVAP"));
        Assert.True(evap.Available);
        Assert.False(evap.Complete);
        Assert.True(status.Monitors.Single(m => m.Name == "Catalizador").Complete);
    }

    [Theory]
    [InlineData("A6", 6)]
    [InlineData("6", 6)]
    [InlineData("A3", 3)]
    [InlineData("A0", 0)]
    [InlineData("", 0)]
    public void Dpn_parsing(string response, int expected) => Assert.Equal(expected, ObdProtocols.ParseDpn(response));
}

public class ResponseParserTests
{
    [Fact]
    public void Can11_single_frame_with_padding()
    {
        var msgs = ResponseParser.Parse(["7E8 04 41 0C 1A F8 55 55 55", "7E9 06 41 00 80 00 00 01 55"], ProtocolFamily.Can11);
        Assert.Equal(2, msgs.Count);
        Assert.Equal("7E8", msgs[0].Ecu);
        Assert.Equal("410C1AF8", msgs[0].PayloadHex);
        Assert.Equal("7E9", msgs[1].Ecu);
    }

    [Fact]
    public void Can11_without_spaces()
    {
        var msgs = ResponseParser.Parse(["7E804410C1AF8555555"], ProtocolFamily.Can11);
        Assert.Equal("410C1AF8", Assert.Single(msgs).PayloadHex);
    }

    [Fact]
    public void Can11_multi_frame_vin_is_reassembled()
    {
        string[] lines =
        [
            "7E8 10 14 49 02 01 31 47 31",
            "7E8 21 4A 43 35 34 34 34 52",
            "7E8 22 37 32 35 32 33 36 37",
        ];
        var msg = Assert.Single(ResponseParser.Parse(lines, ProtocolFamily.Can11));
        Assert.Equal(0x14, msg.Payload.Length);
        Assert.Equal("1G1JC5444R7252367", System.Text.Encoding.ASCII.GetString(msg.Payload[3..]));
    }

    [Fact]
    public void Can29_frame_uses_full_header_as_ecu()
    {
        var msg = Assert.Single(ResponseParser.Parse(["18 DA F1 10 03 41 0D 32"], ProtocolFamily.Can29));
        Assert.Equal("18DAF110", msg.Ecu);
        Assert.Equal("410D32", msg.PayloadHex);
    }

    [Fact]
    public void Kwp_line_strips_header_and_checksum()
    {
        var msg = Assert.Single(ResponseParser.Parse(["83 F1 11 41 0D 32 C5"], ProtocolFamily.IsoKwp));
        Assert.Equal("11", msg.Ecu);
        Assert.Equal("410D32", msg.PayloadHex);
    }

    [Fact]
    public void Non_hex_lines_are_ignored()
    {
        var msgs = ResponseParser.Parse(["NO DATA", "OK", "7E8 03 41 0D 32"], ProtocolFamily.Can11);
        Assert.Single(msgs);
    }

    [Fact]
    public void Echo_and_searching_are_removed()
    {
        var lines = Elm327Connection.CleanResponse("0100\r\nSEARCHING...\r\n7E8 06 41 00 BE 3F A8 13\r\n\r\n", "0100");
        Assert.Equal(["7E8 06 41 00 BE 3F A8 13"], lines);
    }

    [Fact]
    public void Bus_init_prefix_is_removed()
    {
        var lines = Elm327Connection.CleanResponse("BUS INIT: ...OK\r48 6B 10 41 00 BE 3F A8 13 C4\r\r", "0100");
        Assert.Equal(["48 6B 10 41 00 BE 3F A8 13 C4"], lines);
    }
}
