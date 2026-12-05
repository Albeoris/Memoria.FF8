using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEdenCompleteArchiveSourceTests
{
    [Fact]
    public void Complete_archive_pages_follow_independent_original_transfers_and_copy_records()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = assets.ReadBattleEffectBinding(206);
        ImmutableArray<NativeBattleEffectInitializerAsset> initializers = NativeBattleEffectInitializerPolicy.Assets(binding);
        Assert.Equal(24, NativeBattlePcTextureUploadSource.EdenCompleteArchivePages(binding).Count());

        Assert.Equal(23, NativeBattlePcTextureUploadSource.EdenCompleteArchivePages(WithWord(0x0710, 0x8000)).Count());
        Assert.Equal(15, NativeBattlePcTextureUploadSource.EdenCompleteArchivePages(WithWord(0x06D2, 0x9806)).Count());
        Assert.Equal(18, NativeBattlePcTextureUploadSource.EdenCompleteArchivePages(WithWord(0x1338, 0x80B6)).Count());
        Assert.Equal(23, NativeBattlePcTextureUploadSource.EdenCompleteArchivePages(WithWord(0x08A8, 45)).Count());
        Assert.Empty(NativeBattlePcTextureUploadSource.EdenCompleteArchivePages(binding with { Effect = 205 }));

        NativeBattleEffectBinding WithWord(int offset, ushort value)
        {
            byte[] data = initializers[0].Data.ToArray();
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);
            return binding with { InitializerAssets = initializers.SetItem(0, initializers[0] with { Data = data.ToImmutableArray() }) };
        }
    }

    [Fact]
    public void Entry_border_and_first_animated_page_own_the_same_original_six_phases()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = assets.ReadBattleEffectBinding(206);
        ImmutableArray<byte> edge = new byte[128].ToImmutableArray();
        Assert.Equal(18, NativeBattlePcTextureUploadSource.EdenOpeningPages(binding, edge).Count);
    }
}
