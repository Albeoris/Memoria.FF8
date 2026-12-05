using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEdenSecondScrollSourceTests
{
    [Fact]
    public void SecondScrollUsesTheInitialRawFileEvenWhenTheLaterBankUsesTheSameRectangle()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = assets.ReadBattleEffectBinding(206);
        NativeBattleCinematicProfile entry = NativeBattleCinematicProfile.ForEffect(binding.Effect);
        NativeBattleCinematicResources resources = Assert.IsType<NativeBattleCinematicResources>(binding.CinematicResources);
        ImmutableArray<NativeBattleEffectInitializerAsset> initializers = NativeBattleEffectInitializerPolicy.Assets(binding);
        NativeBattleEffectTextureRectangle rectangle = resources.Rectangle(55, clut: false);
        Assert.Equal(new(576, 256, 64, 256), rectangle);
        Assert.Equal(rectangle, resources.Rectangle(71, clut: false));

        NativeBattleEffectHeapAllocation[] slots = new NativeBattleEffectHeapAllocation[entry.LastSource - entry.SourceBase + 1];
        foreach (NativeBattleArchiveFile file in resources.Files)
        {
            if (file.FileId >= entry.SourceBase + initializers.Length && file.FileId <= entry.LastSource)
            {
                slots[file.FileId - entry.SourceBase] = new(file.Name, file.Bytes);
            }
        }
        for (int index = 0; index < initializers.Length; index++)
        {
            slots[index] = new(initializers[index].Name, initializers[index].Data);
        }
        ImmutableArray<NativeBattleEffectHeapAllocation> files = slots.ToImmutableArray();
        NativeBattleWater222UploadPlan palette = NativeBattleWater222TexturePair.Resolve(resources, files, 28, clut: true);
        NativeBattleEffectTextureState expectedState = NativeBattleEffectTextureState.FromColdProcess().EnqueueRectangle505DF0(rectangle, files[14], 0);
        expectedState = NativeBattleWater222TexturePair.Enqueue505DF0(expectedState, files, palette).Drain505D20().State;
        TextureSourceUpload expected = Assert.IsType<TextureSourceUpload>(NativeBattlePcTextureUploadSource.Create(expectedState, 696, 16276, 128, 0, 128, 256, null));
        TextureSourceUpload[] actual = NativeBattlePcTextureUploadSource.EdenSecondScrollPages(binding).ToArray();
        Assert.Equal(128, actual.Length);
        byte[] expectedRight = expected.ReadPixels(static pixels => pixels.ToArray());
        Assert.True(actual[0].ReadPixels(pixels => RightHalfMatches(pixels, expectedRight)));
        Assert.True(actual[^1].ReadPixels(pixels => RightHalfMatches(pixels, expectedRight)));

        Assert.Empty(NativeBattlePcTextureUploadSource.EdenSecondScrollPages(WithWord(0x06EA, 0x8E06)));
        Assert.Empty(NativeBattlePcTextureUploadSource.EdenSecondScrollPages(WithWord(0x06EE, 71)));

        NativeBattleEffectBinding WithWord(int offset, ushort value)
        {
            byte[] data = initializers[0].Data.ToArray();
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);
            return binding with { InitializerAssets = initializers.SetItem(0, initializers[0] with { Data = data.ToImmutableArray() }) };
        }

        static bool RightHalfMatches(ReadOnlySpan<byte> page, ReadOnlySpan<byte> right)
        {
            const int halfRow = 128 * 4;
            for (int row = 0; row < 256; row++)
            {
                if (!page.Slice(row * 2 * halfRow + halfRow, halfRow).SequenceEqual(right.Slice(row * halfRow, halfRow)))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
