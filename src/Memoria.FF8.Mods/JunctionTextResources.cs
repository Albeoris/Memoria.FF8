using System.Collections.Immutable;
using Albeoris.Games.FF8.Msd;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

/// <summary>Prepares selected executable text tables in effective package order.</summary>
public static class JunctionTextResources
{
    public static bool TryPrepare(ModCatalogSnapshot catalog, out IReadOnlyList<StaticTextResource> resources, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        Dictionary<ResourceKey, StaticTextResource> selected = [];
        List<ModDiagnostic> failures = [];
        foreach (ModFile file in catalog.Files.Where(file => file.Format == ModFormat.Junction))
        {
            try
            {
                string? table = JunctionTextLayer.TextPath(file);
                ResourceKey? address = table is "card_names.msd" or "card_texts.msd" or "battle_scans.msd" or "draw_point.msd" or "card_locations.msd" or "new_game_names.msd"
                    ? StaticTextResource.Address("exe/" + table)
                    : StaticTextResource.Address(file.RelativePath);
                if (address is not ResourceKey key || selected.ContainsKey(key))
                {
                    continue;
                }
                string language = catalog.Packages.FirstOrDefault(package => package.Id == file.PackageId)?.JunctionMetadata?.TextLanguage ?? "en";
                var encoding = NativeTextEncoding.Create(language);
                ImmutableArray<string> texts = table is null
                    ? MsdFile.Read(file.ReadBytes(), encoding).Texts.Select(WithoutTerminator).ToImmutableArray()
                    : JunctionTextLayer.ReadPairs(file).Select(pair => WithoutTerminator(encoding.GetString([.. pair.Translation, 0]))).ToImmutableArray();
                int? requiredCount = key == StaticTextResource.CardNames ? 110 : key == StaticTextResource.DrawPointMessages ? 9 : key == StaticTextResource.CardTexts ? 29 : null;
                if (texts.IsEmpty || requiredCount is int count && texts.Length != count || key == StaticTextResource.NewGameNames && texts.Length % 21 != 0 || key == StaticTextResource.BattleScans && texts.Length is < NativeBattleScanTextResources.OriginalDescriptionCount or > NativeBattleScanTextResources.MaximumDescriptionCount)
                {
                    throw new InvalidDataException("Static text table is empty or differs from its required identity count.");
                }
                selected.Add(key, new StaticTextResource(key, texts, file.PackageId, file.RelativePath));
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException or FormatException)
            {
                failures.Add(new("Junction.InvalidTextResource", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        resources = selected.Values.ToArray();
        diagnostics = failures;
        return failures.Count == 0;
    }

    private static string WithoutTerminator(string text)
    {
        int end = text.IndexOf("{End}", StringComparison.Ordinal);
        int speedEnd = text.IndexOf("{Speed 0}", StringComparison.Ordinal);
        if (speedEnd >= 0 && (end < 0 || speedEnd < end))
        {
            end = speedEnd;
        }
        return end < 0 ? text : text[..end];
    }
}
