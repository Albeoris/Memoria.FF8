using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEdenLaterScrollSourceTests
{
    [Fact]
    public void LaterScrollsFollowTheirOriginalSourceSitesAndRejectIndependentChangedOwners()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = assets.ReadBattleEffectBinding(206);
        ImmutableArray<NativeBattleEffectInitializerAsset> initializers = NativeBattleEffectInitializerPolicy.Assets(binding);
        Assert.Equal(160, NativeBattlePcTextureUploadSource.EdenLaterScrollPages(binding).Count());

        Assert.Equal(96, NativeBattlePcTextureUploadSource.EdenLaterScrollPages(WithWord(0x0798, 0xBC06)).Count());
        Assert.Equal(96, NativeBattlePcTextureUploadSource.EdenLaterScrollPages(WithWord(0x2B9A, 0)).Count());
        Assert.Equal(128, NativeBattlePcTextureUploadSource.EdenLaterScrollPages(WithWord(0x07D2, 0)).Count());
        Assert.Empty(NativeBattlePcTextureUploadSource.EdenLaterScrollPages(binding with { Effect = 205 }));

        NativeBattleEffectBinding WithWord(int offset, ushort value)
        {
            byte[] data = initializers[0].Data.ToArray();
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);
            return binding with { InitializerAssets = initializers.SetItem(0, initializers[0] with { Data = data.ToImmutableArray() }) };
        }
    }
}
