using System.Text.Json;

namespace EvilForest.FieldScripts;

public sealed record FieldEntity(string? Name)
{
    public int? ScriptLabel { get; init; }
    public int? NativeGroupId { get; init; }
    public string? Kind { get; init; }
}

public sealed record FieldResource(int Id, string? Name);

public sealed record FieldModel
{
    public string? Name { get; init; }
    public string? Resource { get; init; }
    public IReadOnlyList<string?> Animations { get; init; } = [];
    public IReadOnlyList<int?> AnimationFrameCounts { get; init; } = [];
}

/// <summary>Names are editor annotations. The scripts retain their native identifiers.</summary>
public sealed record FieldHints
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public int? Id { get; init; }
    public string? Name { get; init; }
    public IReadOnlyList<FieldEntity> Entities { get; init; } = [];
    public string? DisplayName { get; init; }
    public IReadOnlyList<FieldResource> Places { get; init; } = [];
    public IReadOnlyList<FieldResource> MusicReferences { get; init; } = [];
    public IReadOnlyList<string?> ScriptNames { get; init; } = [];
    public IReadOnlyList<string?> Texts { get; init; } = [];
    public IReadOnlyList<FieldModel> Models { get; init; } = [];
    public IReadOnlyList<string?> Music { get; init; } = [];
    public FieldCatalog? Catalog { get; init; }

    public string? Lookup(string category, int id)
    {
        IReadOnlyList<FieldResource>? local = category switch
        {
            "music" => MusicReferences,
            "places" => Places,
            _ => null
        };
        return local?.FirstOrDefault(resource => resource.Id == id)?.Name ?? Catalog?.Lookup(category, id);
    }

    public static FieldHints Read(Stream? field, FieldCatalog catalog)
    {
        if (field == null)
        {
            return new FieldHints { Catalog = catalog };
        }

        FieldHints hints = JsonSerializer.Deserialize<FieldHints>(field, JsonOptions) ?? throw new InvalidDataException("Expected a field metadata object.");
        return hints with { Catalog = catalog };
    }
}
