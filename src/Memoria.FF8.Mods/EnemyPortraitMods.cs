namespace Memoria.FF8.Mods;

/// <summary>
/// Optional enemy portraits for the battle turn order. A native Memoria package supplies
/// <c>battle/portraits/c0mNNN.png</c>, where NNN is the original three-digit monster model (the same
/// number as <c>c0mNNN.dat</c>). The highest-priority active package wins.
/// </summary>
public static class EnemyPortraitMods
{
    public const string Directory = "battle/portraits/";
    public const int MaximumModelId = 999;

    public static string PathFor(int modelId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(modelId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(modelId, MaximumModelId);
        return $"{Directory}c0m{modelId:000}.png";
    }

    public static bool IsInput(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!path.StartsWith(Directory, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        ReadOnlySpan<char> name = path.AsSpan(Directory.Length);
        return name.Length == "c0m000.png".Length &&
            name.StartsWith("c0m", StringComparison.OrdinalIgnoreCase) &&
            char.IsAsciiDigit(name[3]) && char.IsAsciiDigit(name[4]) && char.IsAsciiDigit(name[5]) &&
            name.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Packages that supply at least one portrait, so a portrait-only package counts as usable.</summary>
    public static IEnumerable<string> PackageIds(ModCatalogSnapshot catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return catalog.Files.Where(file => file.Format == ModFormat.Memoria && IsInput(file.RelativePath)).Select(file => file.PackageId).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    public static ModFile? Find(ModCatalogSnapshot catalog, int modelId)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return modelId is < 0 or > MaximumModelId ? null : catalog.FindAll(ModFormat.Memoria, PathFor(modelId)).FirstOrDefault();
    }
}
