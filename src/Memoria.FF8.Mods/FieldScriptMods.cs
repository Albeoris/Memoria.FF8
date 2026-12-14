using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record FieldScriptAction
{
    public string? Opcode { get; init; }
    public int? Parameter { get; init; }
    public string? Label { get; init; }
    public string? Target { get; init; }
    public int? BranchHighByte { get; init; }
    public FieldScriptVariableRef? Read { get; init; }
    public FieldScriptVariableRef? Write { get; init; }
    public string? Text { get; init; }
    public FieldScriptCall? Call { get; init; }
}

public sealed record FieldScriptEdit
{
    public string? Title { get; init; }
    public string? AuthoringSource { get; init; }
    public required int ScriptPointer { get; init; }
    public required int Operation { get; init; }
    public IReadOnlyList<uint> Expect { get; init; } = [];
    public uint? Anchor { get; init; }
    public required IReadOnlyList<FieldScriptAction> Actions { get; init; }
}

public sealed record FieldScriptVariant
{
    public string? ProgramSha256 { get; init; }
    public IReadOnlyList<string> ProgramSha256s { get; init; } = [];
    public IReadOnlyList<string> Languages { get; init; } = [];
    public required IReadOnlyList<FieldScriptEdit> Edits { get; init; }
}

public sealed record FieldScriptPatch
{
    public required int SchemaVersion { get; init; }
    public required int FieldId { get; init; }
    public required string FieldName { get; init; }
    public string? BaseProgramSha256 { get; init; }
    public IReadOnlyList<string> Languages { get; init; } = [];
    public IReadOnlyList<FieldScriptEdit> Edits { get; init; } = [];
    public IReadOnlyList<FieldScriptVariant> Variants { get; init; } = [];
    public IReadOnlyList<FieldScriptVariableDeclaration> Variables { get; init; } = [];
    public IReadOnlyList<FieldScriptActor> Actors { get; init; } = [];
    public Dictionary<string, Dictionary<string, string>> Dialogue { get; init; } = new(StringComparer.Ordinal);
}

public sealed record OwnedFieldScriptPatch(string PackageId, string RelativePath, FieldScriptPatch Patch)
{
    public string SourceProvenance { get; init; } = $"{PackageId}:{RelativePath}";
}

public static class FieldScriptMods
{
    internal const string Contract = "native-field-script-v1";
    private const int MaximumDocumentBytes = 2 * 1024 * 1024;

    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    public static bool IsDocumentPath(string path) => path.StartsWith("field-scripts/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    public static bool IsFieldScript(ModFile file) => file.Format == ModFormat.Memoria && (file.CompatibilityContract == Contract || IsDocumentPath(file.RelativePath));

    public static bool TryPrepare(ModCatalogSnapshot catalog, out IReadOnlyList<OwnedFieldScriptPatch> patches, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        List<OwnedFieldScriptPatch> documents = [];
        List<ModDiagnostic> errors = [];
        foreach (ModFile file in catalog.Files.Where(IsFieldScript))
        {
            try
            {
                string path = file.RelativePath;
                NativeModDescriptor descriptor;
                if (file.CompatibilityContract == Contract)
                {
                    descriptor = file.CompatibilityDescriptor ?? throw new InvalidDataException("A compatible field script requires its verified companion descriptor.");
                    string prefix = $"compatibility/{descriptor.Id}/";
                    if (!path.StartsWith(prefix, StringComparison.Ordinal) || !IsDocumentPath(path[prefix.Length..]))
                    {
                        throw new InvalidDataException("A compatible field script requires its verified field-scripts path.");
                    }
                    path = path[prefix.Length..];
                }
                else if (catalog.Packages.FirstOrDefault(package => package.Id == file.PackageId)?.Descriptor is not NativeModDescriptor native || native.RuntimePackageId != file.PackageId)
                {
                    throw new InvalidDataException("Field scripts require the stable native package identity in mod.json.");
                }
                else
                {
                    descriptor = native;
                }
                byte[] bytes = file.ReadBytes();
                if (bytes.Length > MaximumDocumentBytes)
                {
                    throw new InvalidDataException("Field-script document exceeds the size limit.");
                }
                FieldScriptPatch patch = JsonSerializer.Deserialize<FieldScriptPatch>(bytes, JsonOptions) ?? throw new InvalidDataException("Expected a field-script document.");
                var owner = new OwnedFieldScriptPatch(descriptor.RuntimePackageId, path, patch) { SourceProvenance = $"{file.PackageId}:{file.RelativePath}" };
                Validate(owner);
                documents.Add(owner);
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                errors.Add(new("Memoria.InvalidFieldScript", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        patches = documents.AsReadOnly();
        diagnostics = errors.AsReadOnly();
        return errors.Count == 0;
    }

    internal static void Validate(OwnedFieldScriptPatch owner)
    {
        FieldScriptPatch patch = owner.Patch;
        if (!FieldScriptVariableState.TryGetPackage(owner.PackageId, out _))
        {
            throw new InvalidDataException("Expected a stable native Memoria package ID.");
        }
        if (patch.SchemaVersion != 1 || patch.FieldId is < 0 or > ushort.MaxValue || patch.FieldName is not { Length: > 0 and <= 64 }
            || patch.FieldName.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_')
            || !owner.RelativePath.Equals($"field-scripts/{patch.FieldName}.json", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("A field-script document needs schemaVersion 1 and matching field ID/name at field-scripts/<fieldName>.json.");
        }
        if (!ValidLanguages(patch.Languages) || !ValidHash(patch.BaseProgramSha256) || patch.Edits is null || patch.Variants is null || patch.Variants.Count > 64 || patch.Variants.Any(variant => variant is null || !ValidVariantHashes(variant) || !ValidLanguages(variant.Languages) || variant.Edits is null)
            || patch.Variants.Count > 0 && (patch.Edits.Count > 0 || patch.BaseProgramSha256 is not null))
        {
            throw new InvalidDataException("Provide edits with optional baseProgramSha256 or one or more fingerprinted variants.");
        }
        if (patch.Variables is null || patch.Variables.Count > 4096 || patch.Variables.Any(variable => variable is null || !FieldScriptVariableState.ValidName(variable.Name) || !Enum.IsDefined(variable.Scope))
            || patch.Variables.Select(variable => (variable.Scope, variable.Name)).Distinct().Count() != patch.Variables.Count)
        {
            throw new InvalidDataException("Variable declarations require distinct names within each scope.");
        }
        foreach (FieldScriptVariableDeclaration variable in patch.Variables)
        {
            variable.ValidateStates();
        }
        if (patch.Dialogue is null || patch.Dialogue.Count > 4096 || patch.Dialogue.Any(pair => !ValidKey(pair.Key) || pair.Value is not { Count: > 0 and <= 64 } || pair.Value.Any(translation => !ValidLanguage(translation.Key) || translation.Value is not { Length: > 0 and <= 16384 })))
        {
            throw new InvalidDataException("Dialogue uses named nonempty records with language-specific text.");
        }
        ValidateActors(patch);
        if (patch.Actors.Count == 0 && patch.Variables.Count == 0 && patch.Dialogue.Count == 0 && patch.Edits.Count == 0 && patch.Variants.All(variant => variant.Edits.Count == 0))
        {
            throw new InvalidDataException("A field script must contain an edit, actor, variable declaration or authored message.");
        }
        foreach (IReadOnlyList<FieldScriptEdit> edits in patch.Variants.Select(variant => variant.Edits).Append(patch.Edits))
        {
            if (edits.Count > 4096 || edits.Any(edit => edit is null || edit.Title is { Length: > 128 } || edit.AuthoringSource is { Length: > 65536 } || edit.Expect is null || edit.Actions is null || edit.Expect.Count > 4096 || edit.Actions.Count > 4096 || edit.Actions.Any(action => action is null) || edit.Expect.Count == 0 && (edit.Anchor is null || edit.Actions.Count == 0)))
            {
                throw new InvalidDataException("Each field-script edit requires an expected span or a verified insertion anchor.");
            }
        }
    }

    private static void ValidateActors(FieldScriptPatch patch)
    {
        if (patch.Actors is null || patch.Actors.Count > 255 || patch.Actors.Any(actor => actor is null || !FieldScriptVariableState.ValidName(actor.Name))
            || patch.Actors.Select(actor => actor.Name).Distinct(StringComparer.Ordinal).Count() != patch.Actors.Count)
        {
            throw new InvalidDataException("Field actors require distinct stable names within a package.");
        }
        foreach (FieldScriptActor actor in patch.Actors)
        {
            if (actor.DisplayName is { Length: > 128 })
            {
                throw new InvalidDataException($"Actor '{actor.Name}' has an invalid display name.");
            }
            if (actor.ScriptOnly)
            {
                if (actor.Model is not null || actor.Placement is not null || actor.Visibility is not null)
                {
                    throw new InvalidDataException($"Script-only actor '{actor.Name}' cannot initialize a model, placement or visibility.");
                }
            }
            else if (actor.Model is not { FieldId: null or >= 0 and <= ushort.MaxValue, ModelId: >= 0 and < ushort.MaxValue, IdleAnimation: >= 0 and <= byte.MaxValue, WalkAnimation: >= 0 and <= byte.MaxValue, RunAnimation: >= 0 and <= byte.MaxValue }
                || actor.Placement is not { Triangle: >= 0 and < ushort.MaxValue, X: >= short.MinValue and <= short.MaxValue, Y: >= short.MinValue and <= short.MaxValue, Z: >= short.MinValue and <= short.MaxValue, Direction: >= 0 and <= byte.MaxValue })
            {
                throw new InvalidDataException($"Actor '{actor.Name}' requires a native model, clips, and a valid walkmesh placement.");
            }
            if (actor.Visibility is { } visibility && (visibility.StoryMinimum is < 0 or > ushort.MaxValue || visibility.StoryMaximum is < 0 or > ushort.MaxValue || visibility.StoryMinimum > visibility.StoryMaximum
                || visibility.PartyMember is < 0 or >= byte.MaxValue || visibility.Variable is string variable && !patch.Variables.Any(entry => entry.Scope == FieldScriptVariableScope.Global && entry.Name == variable)))
            {
                throw new InvalidDataException($"Actor '{actor.Name}' has an invalid visibility bound or undeclared global variable.");
            }
            if (actor.Handlers is null || actor.Handlers.Count > 128 || actor.Handlers.Count(handler => handler?.Event is null) > 124
                || actor.Handlers.Any(handler => handler is null || !FieldScriptVariableState.ValidName(handler.Name) || handler.Event is FieldScriptActorEvent @event && !Enum.IsDefined(@event)
                    || handler.AuthoringSource is { Length: > 65536 } || handler.Actions is null || handler.Actions.Count > 4096 || handler.Actions.Any(action => action is null))
                || actor.Handlers.Select(handler => handler.Name).Distinct(StringComparer.Ordinal).Count() != actor.Handlers.Count
                || actor.Handlers.Where(handler => handler.Event.HasValue).Select(handler => handler.Event).Distinct().Count() != actor.Handlers.Count(handler => handler.Event.HasValue))
            {
                throw new InvalidDataException($"Actor '{actor.Name}' requires distinct named handlers and at most one handler per native event.");
            }
        }
    }

    public static bool MatchesVariant(FieldScriptVariant variant, string hash, string language) =>
        (string.Equals(variant.ProgramSha256, hash, StringComparison.OrdinalIgnoreCase) || variant.ProgramSha256s.Contains(hash, StringComparer.OrdinalIgnoreCase)) && MatchesLanguage(variant.Languages, language);

    internal static bool MatchesLanguage(IReadOnlyCollection<string> languages, string language) => languages.Count == 0 || languages.Any(candidate => string.Equals(CanonicalLanguage(candidate), CanonicalLanguage(language), StringComparison.OrdinalIgnoreCase));

    private static string CanonicalLanguage(string language) => language.Equals("jp", StringComparison.OrdinalIgnoreCase) ? "ja" : language;

    private static bool ValidKey(string? value) => value is { Length: > 0 and <= 80 } && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    private static bool ValidVariantHashes(FieldScriptVariant variant) =>
        variant.ProgramSha256s is { Count: <= 64 } && (variant.ProgramSha256 is not null ? ValidHash(variant.ProgramSha256) && variant.ProgramSha256s.Count == 0
            : variant.ProgramSha256s.Count > 0 && variant.ProgramSha256s.All(hash => hash is not null && ValidHash(hash)) && variant.ProgramSha256s.Distinct(StringComparer.OrdinalIgnoreCase).Count() == variant.ProgramSha256s.Count);

    private static bool ValidHash(string? value) => value is null || value.Length == 64 && value.All(Uri.IsHexDigit);

    private static bool ValidLanguages(IReadOnlyCollection<string>? languages) => languages is { Count: <= 64 } && languages.All(ValidLanguage) && languages.Distinct(StringComparer.OrdinalIgnoreCase).Count() == languages.Count;

    private static bool ValidLanguage(string? language) => language is { Length: >= 2 and <= 15 } && language.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');

    private static JsonSerializerOptions CreateJsonOptions()
    {
        JsonSerializerOptions options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = true
        };
        options.Converters.Add(new JsonStringEnumConverter<FieldScriptVariableScope>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<FieldScriptActorEvent>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }
}
