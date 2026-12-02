using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record PostActionHpCostMods(ImmutableArray<PostActionHpCost> Costs, IReadOnlySet<string> PackageIds)
{
    public const string PayloadPath = "gameplay/post-action-hp-costs.json";
    internal const string InvalidDocument = "Memoria.InvalidPostActionHpCosts";
    private const int MaximumDocumentBytes = 32 * 1024;
    private static readonly JsonSerializerOptions DocumentOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    public static bool TryPrepare(ModCatalogSnapshot catalog, out PostActionHpCostMods result, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (catalog.PreparedPostActionHpCostMods is { } prepared)
        {
            result = prepared;
            diagnostics = [];
            return true;
        }
        Dictionary<string, ModPackage> active = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<(byte Command, ushort ActionId), (PostActionHpCost Rule, string Owner)> costs = [];
        List<ModDiagnostic> errors = [];
        foreach (ModFile file in catalog.Files.Where(IsCostFile))
        {
            if (!active.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }
            try
            {
                if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                {
                    throw new InvalidDataException("Post-action HP cost rules require a native mod descriptor.");
                }
                if (file.AbsolutePath is { } physical && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != physical)
                {
                    throw new InvalidDataException("Post-action HP cost rules must be inside their mod directory.");
                }
                foreach (PostActionHpCost rule in Read(file))
                {
                    if (!costs.TryAdd((rule.Command, rule.ActionId), (rule, file.PackageId)))
                    {
                        string previous = costs[(rule.Command, rule.ActionId)].Owner;
                        errors.Add(new("Memoria.ConflictingPostActionHpCosts", $"Post-action HP costs in '{previous}' and '{file.PackageId}' both own action {rule.Command}/{rule.ActionId}.", file.PackageId, file.RelativePath));
                    }
                }
                owners.Add(file.PackageId);
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                errors.Add(new(InvalidDocument, exception.Message, file.PackageId, file.RelativePath));
            }
        }
        diagnostics = errors.AsReadOnly();
        result = errors.Count == 0 ? new(costs.Values.Select(value => value.Rule).OrderBy(rule => rule.Command).ThenBy(rule => rule.ActionId).ToImmutableArray(), owners)
            : new([], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return errors.Count == 0;
    }

    private static bool IsCostFile(ModFile file)
    {
        return file.Format == ModFormat.Memoria && (file.CompatibilityContract == CompatibilityPackages.PostActionHpCostContract ||
            file.CompatibilityContract is null && file.RelativePath.Equals(PayloadPath, StringComparison.OrdinalIgnoreCase));
    }

    private static ImmutableArray<PostActionHpCost> Read(ModFile file)
    {
        if (file.ContentStamp is { Length: > MaximumDocumentBytes })
        {
            throw new InvalidDataException("The post-action HP cost document exceeds its size limit.");
        }
        byte[] bytes = file.ReadBytes();
        if (bytes.Length > MaximumDocumentBytes)
        {
            throw new InvalidDataException("The post-action HP cost document exceeds its size limit.");
        }
        Document? document = JsonSerializer.Deserialize<Document>(bytes, DocumentOptions);
        if (document?.SchemaVersion != 1 || document.Costs.IsDefaultOrEmpty || document.Costs.Length > 64 ||
            document.Costs.Any(rule => rule is null) || document.Costs.Select(rule => (rule.Command, rule.ActionId)).Distinct().Count() != document.Costs.Length)
        {
            throw new InvalidDataException("Post-action HP costs require schemaVersion 1 and distinct native command and action IDs.");
        }
        foreach (PostActionHpCost rule in document.Costs)
        {
            rule.Validate();
        }
        return document.Costs;
    }

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] ImmutableArray<PostActionHpCost> Costs);
}
