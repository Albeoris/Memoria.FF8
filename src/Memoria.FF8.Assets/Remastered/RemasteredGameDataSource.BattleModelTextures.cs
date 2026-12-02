using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Resources;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Memoria.FF8.Assets.Remastered;

public sealed partial class RemasteredGameDataSource
{
    private readonly ConditionalWeakTable<ResourceContent, IReadOnlySet<int>> authoredBattleTextures = new();

    internal byte[] SelectBattleModelBytes(ResourceKey key, byte[] selected)
    {
        string file = Path.GetFileName(key.Path);
        if (key.Path != "battle/" + file || file.Length != 10 || !file.StartsWith("c0m", StringComparison.Ordinal) || !file.EndsWith(".dat", StringComparison.Ordinal) ||
            !NativeBattleTextureSelection.TryReadTerminalTextureExtent(selected, out int start, out int extent) || selected.Length - start >= extent)
        {
            return selected;
        }

        lock (archiveGate)
        {
            string localized = $"data/lang-{language}/battle";
            string stem = Contains(localized + ".fl") ? localized : "data/battle";
            if (!TripletExtensions.Any(extension => looseData.ContainsKey(stem + extension)) ||
                !TripletExtensions.All(extension => FindStockFile(stem + extension) is not null))
            {
                return selected;
            }
            using IFlArchive installed = OpenTriplet(stem, path => FindStockFile(path)!.OpenRead());
            IFlArchiveEntry? donor = GameArchiveCache.FindEntry(installed, file);
            if (donor is null)
            {
                return selected;
            }
            return NativeBattleTextureSelection.UseCompleteOriginalImage(selected, start, extent, GameArchiveCache.ReadEntry(donor), requireMatchingPrefix: true, out _) ?? selected;
        }
    }

    private bool UseAuthoredBattleTexture(TextureBuildContext context)
    {
        const string prefix = "texture/";
        if (context.Layout != "classic-battle" || context.EncodedSource is not { } selected || NativeDataResourceFiles.Classify(selected.Key) != NativeDataResourceKind.Enemy ||
            !context.Key.Subresource.StartsWith(prefix, StringComparison.Ordinal) || !int.TryParse(context.Key.Subresource.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int ordinal))
        {
            return false;
        }
        ResourceContent? installed = Find(selected.Key);
        if (ReferenceEquals(selected, installed))
        {
            return false;
        }
        if (installed is null)
        {
            return true;
        }
        return authoredBattleTextures.GetValue(selected, input =>
        {
            using Stream authored = input.OpenRead();
            using Stream original = installed.OpenRead();
            return NativeBattleTextureSelection.FindChangedImages(Read(authored), SelectBattleModelBytes(selected.Key, Read(original)));
        }).Contains(ordinal);
    }
}
