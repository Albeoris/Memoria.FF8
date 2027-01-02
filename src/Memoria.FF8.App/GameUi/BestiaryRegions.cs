using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Memoria.FF8.Mods;

namespace Memoria.FF8.GameUi;

/// <summary>A part of the world and the enemies (by battle model number) met there. One enemy can belong to several regions.</summary>
/// <param name="Name">The English name; translations use <c>bestiary.region.&lt;id&gt;</c>.</param>
internal sealed record BestiaryRegion(string Id, string Name, int[] Models)
{
    /// <summary>The region shows as ??? until the loaded save reaches this disc or one of its enemies has been met. Zero means always shown.</summary>
    public int UnlockDisc { get; init; }
}

internal static class BestiaryRegions
{
    internal const string All = "all";
    internal const string Other = "other";
}

/// <summary>
/// The Bestiary's FFVIII data: its regions, their unlock rules and the enemies Devour cannot take. It comes from the
/// bundled Bestiary package, so the Bestiary exists only while that package is active.
/// </summary>
internal sealed class BestiaryRules
{
    // A package with a mod.json descriptor is identified as Memoria/ plus the descriptor id.
    internal const string DescriptorId = "memoria-bestiary";
    internal const string PackageId = "Memoria/" + DescriptorId;
    internal const string DocumentPath = "bestiary/rules.json";
    private const int MaximumSize = 64 * 1024;
    private const int MaximumModel = 999;
    private const int HighestDisc = 4;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private BestiaryRules(BestiaryRegion[] regions, FrozenSet<int> notDevourable)
    {
        Regions = regions;
        NotDevourable = notDevourable;
    }

    public IReadOnlyList<BestiaryRegion> Regions { get; }

    /// <summary>
    /// Bosses, story battles and helpers Devour cannot take, by battle model. Their files may still name an effect, so the
    /// Bestiary leaves Devour out for them rather than show an effect no one can get or hold back their star.
    /// </summary>
    public IReadOnlySet<int> NotDevourable { get; }

    private sealed record Document(int SchemaVersion, int[] NotDevourable, RegionDocument[] Regions);

    private sealed record RegionDocument(string Id, string Name, int[] Models, int UnlockDisc = 0);

    /// <summary>The rules of the active bundled Bestiary package, or null when it is off, missing or invalid.</summary>
    internal static BestiaryRules? FromCatalog(ModCatalogSnapshot catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!catalog.Packages.Any(package => package.IsBundled && package.Status == ModEffectiveStatus.Active && package.Id.Equals(PackageId, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }
        ModFile? file = catalog.FindAll(ModFormat.Memoria, DocumentPath).FirstOrDefault(file => file.PackageId.Equals(PackageId, StringComparison.OrdinalIgnoreCase));
        if (file is null)
        {
            Console.Error.WriteLine($"bestiary unavailable: {PackageId} has no {DocumentPath}.");
            return null;
        }
        try
        {
            if (file.ContentStamp is { Length: > MaximumSize })
            {
                throw new InvalidDataException("The Bestiary rules document exceeds 64 KiB.");
            }
            return Parse(file.ReadBytes());
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"bestiary unavailable: {DocumentPath}: {exception.Message}");
            return null;
        }
    }

    internal static BestiaryRules Parse(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length > MaximumSize)
        {
            throw new InvalidDataException("The Bestiary rules document exceeds 64 KiB.");
        }
        Document document = JsonSerializer.Deserialize<Document>(bytes, Json) ?? throw new InvalidDataException("The Bestiary rules document is empty.");
        if (document.SchemaVersion != 1)
        {
            throw new InvalidDataException("The Bestiary rules document requires schemaVersion 1.");
        }
        if (document.NotDevourable.Any(model => model is < 0 or > MaximumModel))
        {
            throw new InvalidDataException($"notDevourable lists battle models from 0 through {MaximumModel}.");
        }
        HashSet<string> ids = new(StringComparer.Ordinal);
        List<BestiaryRegion> regions = [];
        foreach (RegionDocument region in document.Regions)
        {
            if (region is null || !IsSlug(region.Id) || region.Id is BestiaryRegions.All or BestiaryRegions.Other || !ids.Add(region.Id))
            {
                throw new InvalidDataException("Each Bestiary region needs a unique lowercase slug ID other than 'all' and 'other'.");
            }
            if (string.IsNullOrWhiteSpace(region.Name) || region.Name.Any(char.IsControl))
            {
                throw new InvalidDataException($"Region '{region.Id}' needs a single-line name.");
            }
            if (region.Models.Length == 0 || region.Models.Any(model => model is < 0 or > MaximumModel) || region.Models.Distinct().Count() != region.Models.Length)
            {
                throw new InvalidDataException($"Region '{region.Id}' needs distinct battle models from 0 through {MaximumModel}.");
            }
            if (region.UnlockDisc is < 0 or > HighestDisc)
            {
                throw new InvalidDataException($"Region '{region.Id}' has an unlockDisc outside 0 through {HighestDisc}.");
            }
            regions.Add(new(region.Id, region.Name, [.. region.Models]) { UnlockDisc = region.UnlockDisc });
        }
        return new([.. regions], document.NotDevourable.ToFrozenSet());
    }

    private static bool IsSlug(string? id) => id is { Length: > 0 and <= 80 } && Regex.IsMatch(id, @"\A[a-z0-9]+(-[a-z0-9]+)*\z", RegexOptions.CultureInvariant);
}
