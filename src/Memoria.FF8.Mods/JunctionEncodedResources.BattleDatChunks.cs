using System.Buffers.Binary;
using System.Globalization;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public static partial class JunctionEncodedResources
{
    private sealed record BattleDatChunk(ResourceKey Key, int Section, string? Language);

    private static BattleDatChunk? ParseBattleDatChunk(string relativePath)
    {
        string path = relativePath.Replace('\\', '/').ToLowerInvariant();
        if (path.StartsWith("direct/", StringComparison.Ordinal))
        {
            path = path[7..];
        }
        string? language = null;
        if (path.StartsWith("lang-", StringComparison.Ordinal))
        {
            int slash = path.IndexOf('/');
            if (slash < 0 || GameResourceLanguages.Normalize(path[5..slash]) is not string normalized)
            {
                return null;
            }
            language = normalized;
            path = path[(slash + 1)..];
        }
        int marker = path.LastIndexOf(".dat.chunk.", StringComparison.Ordinal);
        if (marker < 0 || !path.StartsWith("battle/", StringComparison.Ordinal) || Address(path[..(marker + 4)], previewBattleWeapons: true) is not ResourceKey key)
        {
            return null;
        }
        string ordinal = path[(marker + 11)..];
        int section = int.TryParse(ordinal, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0
            && ordinal == number.ToString(CultureInfo.InvariantCulture) ? number : 0;
        return new(key, section, language);
    }

    private sealed record BattleDatSelection(ResourceKey Key, ModFile? Full, (ModFile File, BattleDatChunk? Chunk)[] Applied);

    internal static bool IsEnemyFile(ModFile file)
    {
        return file.Format == ModFormat.Junction && file.RelativePath.Contains("c0m", StringComparison.OrdinalIgnoreCase)
            && (Address(file.RelativePath) ?? ParseBattleDatChunk(file.RelativePath)?.Key) is { } key && NativeDataResourceFiles.Classify(key) == NativeDataResourceKind.Enemy;
    }

    internal static ModFile[] SelectEnemyFiles(ModFile[] files, string language)
    {
        Dictionary<ResourceKey, ModFile> models = SelectFullModels(files);
        HashSet<ModFile> winners = models.Values.ToHashSet();
        foreach (BattleDatSelection selection in SelectBattleDatChunks(files, GameResourceLanguages.Normalize(language) ?? "en", models))
        {
            winners.UnionWith(selection.Applied.Select(item => item.File));
        }
        return files.Where(winners.Contains).ToArray();
    }

    private static Dictionary<ResourceKey, ModFile> SelectFullModels(ModFile[] files)
    {
        return files.Select(file => (File: file, Key: Address(file.RelativePath, previewBattleWeapons: true)))
            .Where(item => item.Key is ResourceKey key && key.Path.StartsWith("battle/", StringComparison.Ordinal))
            .DistinctBy(item => item.Key!.Value).ToDictionary(item => item.Key!.Value, item => item.File);
    }

    private static IEnumerable<BattleDatSelection> SelectBattleDatChunks(ModFile[] files, string targetLanguage, Dictionary<ResourceKey, ModFile>? fullModels = null)
    {
        var groups = files.Select(file => (File: file, Chunk: ParseBattleDatChunk(file.RelativePath)))
            .Where(item => item.Chunk is not null && (item.Chunk.Language is null or "en" || item.Chunk.Language == targetLanguage))
            .GroupBy(item => item.Chunk!.Key).ToArray();
        if (groups.Length == 0)
        {
            yield break;
        }
        Dictionary<string, int> priority = files.Select(file => file.PackageId).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select((id, rank) => (id, rank)).ToDictionary(item => item.id, item => item.rank, StringComparer.OrdinalIgnoreCase);
        fullModels ??= SelectFullModels(files);
        foreach (var group in groups)
        {
            ResourceKey key = group.Key;
            ModFile? full = fullModels.GetValueOrDefault(key);
            var applied = group.Where(item => full is null || priority[item.File.PackageId] <= priority[full.PackageId])
                .OrderBy(item => priority[item.File.PackageId]).ThenByDescending(item => item.Chunk!.Language == targetLanguage).ThenBy(item => item.Chunk!.Language is not null)
                .DistinctBy(item => item.Chunk!.Section).ToArray();
            if (applied.Length == 0 && (full is null || Address(full.RelativePath) is not null))
            {
                continue;
            }
            yield return new(key, full, applied);
        }
    }

    private static void PrepareBattleDatChunks(ModCatalogSnapshot catalog, IResourceSource installed, string? language, Dictionary<ResourceKey, EncodedResource> selected, HashSet<ResourceKey> encountered, List<ModDiagnostic> failures)
    {
        string targetLanguage = GameResourceLanguages.Normalize(language) ?? installed.Descriptor.Language;
        ModFile[] files = catalog.Files.Where(file => file.Format == ModFormat.Junction).ToArray();
        foreach (var (key, full, applied) in SelectBattleDatChunks(files, targetLanguage))
        {
            encountered.Add(key);
            ModFile owner = applied.Length == 0 ? full! : applied[0].File;
            ModFile failureOwner = full ?? owner;
            try
            {
                byte[] original;
                if (full is not null)
                {
                    original = full.ReadBytes();
                }
                else
                {
                    ResourceContent baseContent = installed.Find(key) ?? throw new InvalidDataException($"The installed game has no base DAT for {key}.");
                    using Stream input = baseContent.OpenRead();
                    using MemoryStream bytes = new();
                    input.CopyTo(bytes);
                    original = bytes.ToArray();
                }
                int first = NativeBattleDatDirectory.Section(original, 0);
                if (applied.Length == 0)
                {
                    // A winning full weapon must also mask the lower section contributions.
                    selected.Add(key, new EncodedResource(key, "dat", owner.Revision, $"{owner.PackageId}:{owner.RelativePath}", original));
                    continue;
                }
                int count = BinaryPrimitives.ReadInt32LittleEndian(original);
                if (NativeDataResourceFiles.Classify(key) == NativeDataResourceKind.Enemy
                    ? count != 11 || !int.TryParse(key.Path.AsSpan(10, 3), NumberStyles.None, CultureInfo.InvariantCulture, out int enemy) || enemy > 143
                    : first != (count + 2) * sizeof(int))
                {
                    throw new InvalidDataException($"The selected base for {key} does not have a supported battle DAT chunk layout.");
                }
                int[] offsets = Enumerable.Range(0, count + 1).Select(index => NativeBattleDatDirectory.Section(original, index)).ToArray();
                ReadOnlyMemory<byte> baseBytes = original;
                ReadOnlyMemory<byte>[] sections = offsets.Zip(offsets.Skip(1), (start, end) => baseBytes[start..end]).ToArray();
                foreach (var (file, chunk) in applied)
                {
                    failureOwner = file;
                    if (chunk!.Section < 1 || chunk.Section > count)
                    {
                        throw new InvalidDataException($"The section number for {key} must be 1 through {count}.");
                    }
                    sections[chunk.Section - 1] = file.ReadBytes();
                }
                int total = checked(first + sections.Sum(section => section.Length));
                byte[] composed = new byte[total];
                original.AsSpan(0, first).CopyTo(composed);
                int offset = first;
                for (int section = 0; section < count; section++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(composed.AsSpan((section + 1) * sizeof(int)), offset);
                    sections[section].Span.CopyTo(composed.AsSpan(offset));
                    offset += sections[section].Length;
                }
                BinaryPrimitives.WriteInt32LittleEndian(composed.AsSpan((count + 1) * sizeof(int)), offset);
                long revision = Math.Max(full?.Revision ?? 0, applied.Max(item => item.File.Revision));
                selected.Add(key, new EncodedResource(key, "dat", revision, $"{owner.PackageId}:{owner.RelativePath}", composed));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException or UnauthorizedAccessException)
            {
                failures.Add(new("Junction.InvalidEncodedResource", exception.Message, failureOwner.PackageId, failureOwner.RelativePath));
            }
        }
    }
}
