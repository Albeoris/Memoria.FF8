using System.Text;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeStockIdentityResourcesTests
{
    [Fact]
    public void HigherPriorityOwnsTheContestedSlotAndTheOtherDomainsCompose()
    {
        NativeStockIdentityResources first = Read("""{"schemaVersion":1,"items":{"slots":{"18":"first/new-item"}}}""");
        NativeStockIdentityResources second = Read("""{"schemaVersion":1,"items":{"slots":{"18":"second/other","20":"second/independent"}},"spells":{"slots":{"18":"second/magic"}}}""");
        NativeStockIdentityResources result = NativeStockIdentityResources.ReadDocument(NativeStockIdentityResources.Compose([first, second]));
        Assert.Equal("first/new-item", result.Items!.Slots[18]);
        Assert.Equal("second/independent", result.Items.Slots[20]);
        Assert.Equal("second/magic", result.Spells!.Slots[18]);
    }

    [Theory]
    [InlineData("""{"schemaVersion":1,"spells":{"slots":{"64":"owner/spell"}}}""")]
    [InlineData("""{"schemaVersion":1,"items":{"slots":{"0":"owner/item"}}}""")]
    [InlineData("""{"schemaVersion":1,"items":{"slots":{"1":"owner/item","2":"owner/item"}}}""")]
    [InlineData("""{"schemaVersion":1,"items":{"slots":{"1":"unscoped"}}}""")]
    public void InvalidIdentitiesFailAtAdmission(string document)
    {
        Assert.Throws<InvalidDataException>(() => Read(document));
    }

    private static NativeStockIdentityResources Read(string document) => NativeStockIdentityResources.ReadDocument(Encoding.UTF8.GetBytes(document));
}
