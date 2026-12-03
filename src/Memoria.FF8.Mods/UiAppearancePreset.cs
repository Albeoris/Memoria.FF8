using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Mods;

public sealed record UiAppearancePreset(string Id, string DisplayName, string WindowColor, string FocusColor, string Texture, int BorderThickness, bool ComfortableRows, bool NavigationLeft);

internal static class UiAppearancePresetMods
{
    internal const string DocumentPath = "ui/appearance-presets.json";
    private const int MaximumSize = 64 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Document(int SchemaVersion, UiAppearancePreset[] Presets);

    internal static ModPreparationResult Prepare(ModCatalogSnapshot catalog)
    {
        List<UiAppearancePreset> presets = [];
        List<string> owners = [];
        List<ModDiagnostic> errors = [];
        foreach (ModFile file in catalog.FindAll(ModFormat.Memoria, DocumentPath))
        {
            ModPackage? package = catalog.Packages.FirstOrDefault(package => package.Id.Equals(file.PackageId, StringComparison.OrdinalIgnoreCase) && package.Status == ModEffectiveStatus.Active);
            if (package is null)
            {
                continue;
            }
            try
            {
                NativeModDescriptor descriptor = package.Descriptor ?? throw new InvalidDataException("Menu appearance presets require a root mod.json with a stable package ID.");
                if (file.ContentStamp is { Length: > MaximumSize })
                {
                    throw new InvalidDataException("Menu appearance preset document exceeds 64 KiB.");
                }
                byte[] bytes = file.ReadBytes();
                if (bytes.Length > MaximumSize)
                {
                    throw new InvalidDataException("Menu appearance preset document exceeds 64 KiB.");
                }
                Document? document = JsonSerializer.Deserialize<Document>(bytes, Json);
                if (document is not { SchemaVersion: 1, Presets.Length: > 0 })
                {
                    throw new InvalidDataException("Menu appearance presets require schema version 1 and at least one preset.");
                }
                HashSet<string> ids = new(StringComparer.Ordinal);
                foreach (UiAppearancePreset preset in document.Presets)
                {
                    if (preset is null || !NativeModDescriptor.IsId(preset.Id) || !ids.Add(preset.Id))
                    {
                        throw new InvalidDataException("Each menu appearance preset needs a unique lowercase slug ID.");
                    }
                    if (string.IsNullOrWhiteSpace(preset.DisplayName) || preset.DisplayName.Any(char.IsControl))
                    {
                        throw new InvalidDataException($"Preset '{preset.Id}' needs a single-line displayName.");
                    }
                    if (!IsColor(preset.WindowColor) || !IsColor(preset.FocusColor))
                    {
                        throw new InvalidDataException($"Preset '{preset.Id}' requires windowColor and focusColor in #RRGGBB format.");
                    }
                    if (preset.Texture is not ("Smooth" or "Fine grain" or "Brushed") || preset.BorderThickness is < 1 or > 3)
                    {
                        throw new InvalidDataException($"Preset '{preset.Id}' requires a Smooth, Fine grain or Brushed texture and a borderThickness from 1 through 3.");
                    }
                    presets.Add(preset with { Id = descriptor.Id + "/" + preset.Id });
                }
                owners.Add(file.PackageId);
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                errors.Add(new("Memoria.InvalidUiAppearancePreset", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        if (errors.Count != 0)
        {
            return ModPreparationResult.RejectPackagePayloads(errors.AsReadOnly());
        }
        catalog.UiAppearancePresets = presets.AsReadOnly();
        return new(true, owners.AsReadOnly());
    }

    private static bool IsColor(string color)
    {
        return color is { Length: 7 } && color[0] == '#' && color.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
    }
}
