using System.Collections.Immutable;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

internal static partial class NativeBattlePcTextureUploadSource
{
    internal const ushort BahamutEffect = 202;

    internal static IReadOnlyList<TextureSourceUpload> BahamutOpeningPages(NativeBattleEffectBinding binding)
    {
        NativeBattleCinematicProfile entry = NativeBattleCinematicProfile.ForEffect(BahamutEffect);
        if (binding.Effect != BahamutEffect || binding.Entry != entry.Entry || binding.Initializer != entry.Initializer || binding.CinematicResources is not { } resources)
        {
            return [];
        }

        // The opening full-page sample uses member 2. Member 1 and the first raw file complete the adjacent page.
        const int fullPageMember = 2;
        const int adjacentMember = 1;
        const int rawDestinationMember = 4;
        const int rawFileIndex = 2;
        ImmutableArray<NativeBattleEffectInitializerAsset> initial = NativeBattleEffectInitializerPolicy.Assets(binding);
        NativeBattleArchiveFile? raw = resources.Files.SingleOrDefault(file => file.FileId == entry.SourceBase + rawFileIndex);
        if (initial.Length != 2 || raw is null || resources.Source(rawDestinationMember, clut: false) != 127)
        {
            return [];
        }
        NativeBattleEffectTextureRectangle full = resources.Rectangle(fullPageMember, clut: false);
        NativeBattleEffectTextureRectangle adjacent = resources.Rectangle(adjacentMember, clut: false);
        NativeBattleEffectTextureRectangle rawDestination = resources.Rectangle(rawDestinationMember, clut: false);
        if (resources.BitsPerPixel(fullPageMember) != 8 || resources.BitsPerPixel(adjacentMember) != 8 || resources.BitsPerPixel(rawDestinationMember) != 8
            || full.Width != 128 || full.Height != 256 || adjacent.Width != 64 || adjacent.Height != 256 || rawDestination.Width != adjacent.Width || rawDestination.Height != adjacent.Height
            || (full.X & 63) != 0 || (full.Y & 255) != 0 || (adjacent.X & 63) != 0 || (adjacent.Y & 255) != 0
            || rawDestination.X != adjacent.X + adjacent.Width || rawDestination.Y != adjacent.Y || raw.Bytes.Length != 2 * rawDestination.Width * rawDestination.Height)
        {
            return [];
        }

        ImmutableArray<NativeBattleEffectHeapAllocation> files = initial.Select(file => new NativeBattleEffectHeapAllocation(file.Name, file.Data)).ToImmutableArray();
        NativeBattleEffectTextureState state = NativeBattleEffectTextureState.FromColdProcess();
        foreach (int member in new[] { fullPageMember, adjacentMember })
        {
            foreach (bool palette in new[] { false, true })
            {
                NativeBattleWater222UploadPlan plan = NativeBattleWater222TexturePair.Resolve(resources, files, member, palette);
                state = NativeBattleWater222TexturePair.Enqueue505DF0(state, files, plan);
            }
        }
        state = state.EnqueueRectangle505DF0(rawDestination, new(raw.Name, raw.Bytes), 0).Drain505D20().State;
        NativeBattleEffectTextureRectangle firstPalette = resources.Rectangle(fullPageMember, clut: true);
        NativeBattleEffectTextureRectangle secondPalette = resources.Rectangle(adjacentMember, clut: true);
        if (firstPalette.Width != 256 || firstPalette.Height != 1 || (firstPalette.X & 15) != 0 || secondPalette.Width != 256 || secondPalette.Height != 1 || (secondPalette.X & 15) != 0)
        {
            return [];
        }
        return [Create(state, Page(full), Clut(firstPalette), 0, 0, 256, 256, null)!, Create(state, Page(adjacent), Clut(secondPalette), 0, 0, 256, 256, null)!];

        static ushort Page(NativeBattleEffectTextureRectangle region) => checked((ushort)((region.X >> 6) | ((region.Y & 256) >> 4) | 128));
        static ushort Clut(NativeBattleEffectTextureRectangle region) => checked((ushort)((region.X >> 4) | (region.Y << 6)));
    }
}
