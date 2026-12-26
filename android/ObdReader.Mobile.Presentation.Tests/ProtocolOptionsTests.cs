using ObdReader.Core.Elm;
using ObdReader.Core.Obd;
using ObdReader.Mobile.Presentation.ViewModels;

namespace ObdReader.Mobile.Presentation.Tests;

public class ProtocolOptionsTests
{
    [Fact]
    public void Lists_automatic_standard_deep_search_and_the_25_variants_in_order()
    {
        int[] expected = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, -1, .. Enumerable.Range(100, 25)];
        Assert.Equal(expected, ProtocolOptions.All.Select(p => p.Number));
        Assert.Equal("0) Automático", ProtocolOptions.All[0].Name);
        Assert.StartsWith("Búsqueda profunda: estándar + 25 variantes", ProtocolOptions.All[10].Name);
    }

    [Fact]
    public void Every_option_becomes_the_matching_connect_options()
    {
        foreach (var option in ProtocolOptions.All)
        {
            var expected = option.Number switch
            {
                -1 => new ConnectOptions(DeepSearch: true),
                >= 100 => new ConnectOptions(VariantId: ObdProtocols.Variants[option.Number - 100].Id),
                _ => new ConnectOptions(Protocol: option.Number),
            };
            Assert.Equal(expected, option.ToConnectOptions());
            if (option.Number >= 100)
            {
                Assert.Contains($"[{expected.VariantId}]", option.Name);
            }
        }
    }
}
