using System.Collections.Immutable;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class SirenAtlasSelectionTests
{
    private static readonly ImmutableArray<RemasteredBattleImageRecord> Table = [new("mag094", 94, 0, 2, 0, 0, 0, 0, 0), new("mag094", 94, 1, 1, 0, 0, 0, 0, 0)];

    [Theory]
    [InlineData("mag094.tim", 448, 192, 256, 0x97)]
    [InlineData("mag094_b.1t0", 384, 64, 256, 0x96)]
    [InlineData("mag094_b.1t1", 640, 64, 256, 0x9A)]
    [InlineData("mag094_b.1t2", 704, 64, 256, 0x9B)]
    [InlineData("mag094_b.1t3", 768, 64, 128, 0x9C)]
    public void StageAndWaterUploadsKeepTheirOwnIndexedMaterial(string owner, int x, int widthWords, int height, int page)
    {
        NativeBattleTextureRegistration registration = Registration(owner, x, widthWords, height);
        Assert.Null(RemasteredBattleGfAtlasAddressing.Create(Table, [registration], (ushort)page, 0, 0, 128, height));
    }

    [Theory]
    [InlineData("MAG094_B.1T4", 832, 256, 0x9D, 0, 2)]
    [InlineData("MAG094_B.1T5", 768, 128, 0x9C, 2, 1)]
    public void BodyAndWingUseTheNativeFileSelector(string owner, int x, int height, int page, int firstImage, int count)
    {
        NativeBattleTextureRegistration registration = Registration(owner, x, 64, height);
        TextureSourceAtlasAddress address = Assert.IsType<TextureSourceAtlasAddress>(RemasteredBattleGfAtlasAddressing.Create(Table, [registration], (ushort)page, 0, 0, 128, height));
        Assert.Equal(("mag094", firstImage, count), (address.Name, address.FirstImage, address.ImageCount));
        Assert.Equal(128, address.SplitRowWidth);
    }

    private static NativeBattleTextureRegistration Registration(string owner, int x, int widthWords, int height) => new(new(owner, 0, NativeBattleTextureRole.Pixels, 8, widthWords, height) { Domain = NativeBattleTextureDomain.Battle, Kind = NativeBattleTextureSourceKind.Tim }, x, 256, widthWords, height, []);

    [Fact]
    public void WingDoesNotReplaceTheOtherHalfOfItsPhysicalPage()
    {
        NativeBattleTextureRegistration registration = Registration("mag094_b.1t5", 768, 64, 128);
        Assert.Null(RemasteredBattleGfAtlasAddressing.Create(Table, [registration], 0x9C, 0, 128, 128, 128));
        Assert.Null(RemasteredBattleGfAtlasAddressing.Create(Table, [registration], 0x9C, 0, 0, 256, 256, sample: new(0, 0.75f)));
        Assert.NotNull(RemasteredBattleGfAtlasAddressing.Create(Table, [registration], 0x9C, 0, 0, 256, 256, sample: new(0, 0.25f)));
    }
}
