using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEdenCompoundSourceTests
{
    [Fact]
    public void CompoundScrollsFollowCoupledNativeClocksAndRejectChangedSources()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = assets.ReadBattleEffectBinding(206);
        ImmutableArray<NativeBattleEffectInitializerAsset> initializers = NativeBattleEffectInitializerPolicy.Assets(binding);

        Assert.Equal(202, NativeBattlePcTextureUploadSource.EdenCompoundPages(binding).Count());
        Assert.Equal(90, NativeBattlePcTextureUploadSource.EdenCompoundPages(WithWord(0x0A6E, 0x3209)).Count());
        Assert.Equal(90, NativeBattlePcTextureUploadSource.EdenCompoundPages(WithWord(0x2AD4, 0x7E09)).Count());
        Assert.Equal(90, NativeBattlePcTextureUploadSource.EdenCompoundPages(WithWord(0x2AD2, 0x0400)).Count());
        Assert.Equal(90, NativeBattlePcTextureUploadSource.EdenCompoundPages(WithWord(0x03C0, 0x0040)).Count());
        Assert.Equal(112, NativeBattlePcTextureUploadSource.EdenCompoundPages(WithWord(0x387C, 0x0400)).Count());
        Assert.Equal(112, NativeBattlePcTextureUploadSource.EdenCompoundPages(WithWord(0x0400, 0x0400)).Count());
        Assert.Equal(112, NativeBattlePcTextureUploadSource.EdenCompoundPages(WithWord(0x07D2, 0)).Count());
        Assert.Empty(NativeBattlePcTextureUploadSource.EdenCompoundPages(binding with { Effect = 205 }));

        NativeBattleEffectBinding WithWord(int offset, ushort value)
        {
            byte[] data = initializers[0].Data.ToArray();
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);
            return binding with { InitializerAssets = initializers.SetItem(0, initializers[0] with { Data = data.ToImmutableArray() }) };
        }
    }
}
