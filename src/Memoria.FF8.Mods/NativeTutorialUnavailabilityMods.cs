using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Mods;

public sealed record NativeTutorialUnavailability([property: JsonRequired] int Id, [property: JsonRequired] string InputSha256, [property: JsonRequired] string KernelSha256, [property: JsonRequired] IReadOnlyDictionary<string, string> Messages)
{
    internal (int Id, string InputSha256, string KernelSha256) Selector => (Id, InputSha256.ToUpperInvariant(), KernelSha256.ToUpperInvariant());

    public string Message(string? language)
    {
        if (language is not null && Messages.TryGetValue(language, out string? exact))
        {
            return exact;
        }
        int separator = language?.IndexOf('-') ?? -1;
        return separator > 0 && Messages.TryGetValue(language![..separator], out string? neutral) ? neutral : Messages["en"];
    }
}

public sealed record NativeTutorialUnavailabilityMods(IReadOnlyDictionary<(int Id, string InputSha256, string KernelSha256), NativeTutorialUnavailability> Lessons)
{
    public const string Contract = "native-tutorial-unavailability-v1";
    internal const string Path = "tables/tutorial-unavailability.json";
    private const int MaximumSize = 16384;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] NativeTutorialUnavailability[] Lessons);

    public static bool TryPrepare(ModCatalogSnapshot catalog, out NativeTutorialUnavailabilityMods mods, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (catalog.PreparedNativeTutorialUnavailability is { } prepared)
        {
            mods = prepared;
            diagnostics = [];
            return true;
        }
        var active = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        var lessons = new Dictionary<(int Id, string InputSha256, string KernelSha256), NativeTutorialUnavailability>();
        List<ModDiagnostic> errors = [];
        foreach (ModFile file in catalog.Files)
        {
            if (file.Format != ModFormat.Memoria || !(file.CompatibilityContract == Contract || file.CompatibilityContract is null && file.RelativePath.Equals(Path, StringComparison.OrdinalIgnoreCase)) ||
                !active.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }

            try
            {
                if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                {
                    throw new InvalidDataException("Tutorial unavailability requires a native mod descriptor.");
                }
                if (file.AbsolutePath is { } physical && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != physical)
                {
                    throw new InvalidDataException("Tutorial unavailability must be inside its mod directory.");
                }
                if (file.ContentStamp is { Length: > MaximumSize })
                {
                    throw new InvalidDataException("The tutorial unavailability document exceeds its size limit.");
                }
                byte[] bytes = file.ReadBytes();
                Document? document = bytes.Length <= MaximumSize ? JsonSerializer.Deserialize<Document>(bytes, Json) : null;
                if (document is not { SchemaVersion: 1, Lessons.Length: > 0 and <= 32 } ||
                    document.Lessons.Any(lesson => lesson is null || lesson.Id is < 0 or > 8 || !IsSha256(lesson.InputSha256) || !IsSha256(lesson.KernelSha256) || !ValidMessages(lesson.Messages)) ||
                    document.Lessons.Select(lesson => lesson.Selector).Distinct().Count() != document.Lessons.Length)
                {
                    throw new InvalidDataException("Tutorial unavailability requires distinct original lesson IDs, source hashes and localized messages with an English fallback.");
                }
                foreach (NativeTutorialUnavailability lesson in document.Lessons)
                {
                    lessons.TryAdd(lesson.Selector, lesson with { Messages = lesson.Messages.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase) });
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add(new("Memoria.InvalidNativeTutorialUnavailability", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        mods = new(lessons.ToFrozenDictionary());
        diagnostics = errors.AsReadOnly();
        return errors.Count == 0;
    }

    private static bool IsSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static bool ValidMessages(IReadOnlyDictionary<string, string>? messages)
    {
        return messages is { Count: > 0 and <= 32 } && messages.ContainsKey("en") &&
            messages.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == messages.Count &&
            messages.All(pair => pair.Key.Length is >= 2 and <= 35 && CultureInfo.GetCultureInfo(pair.Key).Name.Length > 0 &&
                !string.IsNullOrWhiteSpace(pair.Value) && pair.Value.Length <= 500 && !pair.Value.Any(char.IsControl));
    }
}
