using System.Globalization;
using System.Text.Json.Serialization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal enum JunctionMenuLayout
{
    Dashboard,
    Classic
}

internal enum SaveLoadMenuLayout
{
    // Keep the serialized values used by existing UI preferences.
    Memoria = 0,
    ClassicFull = 1,
    ClassicSlots = 2
}

internal readonly record struct ClassicSaveSlotColors(string Autosave, string QuickSave)
{
    internal const string DefaultAutosave = "#6E2525";
    internal const string DefaultQuickSave = "#29465F";

    internal static ClassicSaveSlotColors Default => new(DefaultAutosave, DefaultQuickSave);

    internal string? ColorFor(int slot) => PlayerSaveStore.GetAutoSaveKind(slot).HasValue ? Autosave : slot <= 0 ? QuickSave : null;
}

internal sealed record UiAppearancePreset(string Id, string Name, UiAppearanceStyle Style);

internal sealed record UiAppearanceLibrary(UiAppearancePreset[] Presets)
{
    public bool Equals(UiAppearanceLibrary? other) => other is not null && Presets.AsSpan().SequenceEqual(other.Presets);

    public override int GetHashCode()
    {
        HashCode hash = new();
        foreach (UiAppearancePreset preset in Presets)
        {
            hash.Add(preset);
        }
        return hash.ToHashCode();
    }
}

internal sealed partial record UiPreferences
{
    internal const string GraphiteId = "graphite";
    internal const string JunctionLayoutSetting = "Appearance Junction layout";
    internal const string SaveLoadLayoutSetting = "Appearance Save/Load layout";
    internal const string AutosaveSlotColorSetting = "Appearance autosave slot color";
    internal const string QuickSaveSlotColorSetting = "Appearance quick save slot color";
    internal const int MaximumAppearanceNameLength = 48;
    private static readonly UiAppearancePreset[] BuiltInAppearancePresets = [new(GraphiteId, "Graphite", UiAppearanceStyle.Graphite), new("midnight", "Midnight", UiAppearanceStyle.Midnight), new("slate-blue", "Slate Blue", UiAppearanceStyle.SlateBlue)];

    public string SelectedAppearancePresetId { get; init; } = GraphiteId;
    public UiAppearanceLibrary AppearanceLibrary { get; init; } = new([]);
    public UiAppearanceStyle? AppearanceDraft { get; init; }
    public JunctionMenuLayout CustomJunctionLayout { get; init; } = JunctionMenuLayout.Dashboard;
    public SaveLoadMenuLayout CustomSaveLoadLayout { get; init; } = SaveLoadMenuLayout.Memoria;
    public string AutosaveSlotColor { get; init; } = ClassicSaveSlotColors.DefaultAutosave;
    public string QuickSaveSlotColor { get; init; } = ClassicSaveSlotColors.DefaultQuickSave;

    [JsonIgnore]
    public SaveLoadMenuLayout SaveLoadLayout => MenuPresentation == MenuPresentation.Vector ? SaveLoadMenuLayout.Memoria : CustomSaveLoadLayout;

    [JsonIgnore]
    internal ClassicSaveSlotColors SaveSlotColors => new(AutosaveSlotColor, QuickSaveSlotColor);

    [JsonIgnore]
    internal UiAppearancePreset[] SavedAppearancePresets => AppearanceLibrary.Presets;

    [JsonIgnore]
    internal IReadOnlyList<UiAppearancePreset> PackageAppearancePresets { get; init; } = [];

    [JsonIgnore]
    public IEnumerable<UiAppearancePreset> AvailableAppearancePresets => BuiltInAppearancePresets.Concat(PackageAppearancePresets).Concat(SavedAppearancePresets);

    [JsonIgnore]
    public UiAppearanceStyle ActiveAppearanceStyle => AppearanceDraft ?? FindAppearancePreset(SelectedAppearancePresetId)?.Style ?? UiAppearanceStyle.Graphite;

    internal static bool IsAppearanceSetting(string key) => key == "UI presentation" || key.StartsWith("Appearance ", StringComparison.Ordinal);

    private UiAppearancePreset? FindAppearancePreset(string id)
    {
        foreach (UiAppearancePreset preset in BuiltInAppearancePresets)
        {
            if (preset.Id == id)
            {
                return preset;
            }
        }
        for (int index = 0; index < PackageAppearancePresets.Count; index++)
        {
            if (PackageAppearancePresets[index].Id == id)
            {
                return PackageAppearancePresets[index];
            }
        }
        foreach (UiAppearancePreset preset in SavedAppearancePresets)
        {
            if (preset.Id == id)
            {
                return preset;
            }
        }
        return null;
    }

    private UiPreferences WithAppearanceSetting(string key, string value)
    {
        if (key == JunctionLayoutSetting)
        {
            return value switch
            {
                "Dashboard" => this with { CustomJunctionLayout = JunctionMenuLayout.Dashboard },
                "Classic" => this with { CustomJunctionLayout = JunctionMenuLayout.Classic },
                _ => throw new ArgumentException("Junction layout requires Dashboard or Classic.")
            };
        }
        if (key == SaveLoadLayoutSetting)
        {
            return value switch
            {
                nameof(SaveLoadMenuLayout.Memoria) => this with { CustomSaveLoadLayout = SaveLoadMenuLayout.Memoria },
                nameof(SaveLoadMenuLayout.ClassicSlots) => this with { CustomSaveLoadLayout = SaveLoadMenuLayout.ClassicSlots },
                nameof(SaveLoadMenuLayout.ClassicFull) => this with { CustomSaveLoadLayout = SaveLoadMenuLayout.ClassicFull },
                _ => throw new ArgumentException("Save/Load layout requires Memoria, Classic (slots), or Classic (full).")
            };
        }
        if (key is AutosaveSlotColorSetting or QuickSaveSlotColorSetting)
        {
            if (!UiAppearanceStyle.TryParseColor(value, out _))
            {
                throw new ArgumentException("Save slot color requires an RGB hex value.");
            }
            string color = value.ToUpperInvariant();
            return key == AutosaveSlotColorSetting ? this with { AutosaveSlotColor = color } : this with { QuickSaveSlotColor = color };
        }
        if (key == "Appearance preset")
        {
            UiAppearancePreset preset = FindAppearancePreset(value) ?? throw new ArgumentException("The selected appearance preset is unavailable.");
            return this with { MenuPresentation = MenuPresentation.Classic, SelectedAppearancePresetId = preset.Id, AppearanceDraft = null };
        }
        if (key == "Appearance save as")
        {
            string name = value.Trim();
            if (!ValidAppearanceName(name) || AvailableAppearancePresets.Any(preset => string.Equals(name, preset.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("Choose a unique preset name of 1 to 48 characters.");
            }
            UiAppearancePreset saved = new("user:" + Guid.NewGuid().ToString("N"), name, ActiveAppearanceStyle);
            return this with { MenuPresentation = MenuPresentation.Classic, SelectedAppearancePresetId = saved.Id, AppearanceLibrary = new([.. SavedAppearancePresets, saved]), AppearanceDraft = null };
        }

        UiAppearanceStyle style = ActiveAppearanceStyle;
        UiAppearanceStyle updated = key switch
        {
            "Appearance window color" when UiAppearanceStyle.TryParseColor(value, out _) => style with { WindowColor = value.ToUpperInvariant() },
            "Appearance focus color" when UiAppearanceStyle.TryParseColor(value, out _) => style with { FocusColor = value.ToUpperInvariant() },
            "Appearance texture" when ValidAppearanceTexture(value) => style with { Texture = value },
            "Appearance border" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int width) && width is >= 1 and <= 3 => style with { BorderThickness = width },
            "Appearance spacing" when value is "Compact" or "Comfortable" => style with { ComfortableRows = value == "Comfortable" },
            "Appearance navigation" when value is "Left" or "Right" => style with { NavigationLeft = value == "Left" },
            _ => throw new ArgumentException($"Unsupported appearance choice '{key}': '{value}'.")
        };
        return this with { MenuPresentation = MenuPresentation.Classic, AppearanceDraft = updated == FindAppearancePreset(SelectedAppearancePresetId)?.Style ? null : updated };
    }

    private static bool ValidAppearanceName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= MaximumAppearanceNameLength && !name.Any(char.IsControl);
    private static bool ValidAppearanceTexture(string? texture) => texture is "Smooth" or "Fine grain" or "Brushed";
    private static bool ValidAppearanceStyle(UiAppearanceStyle? style) => style is { BorderThickness: >= 1 and <= 3 } && UiAppearanceStyle.TryParseColor(style.WindowColor, out _) && UiAppearanceStyle.TryParseColor(style.FocusColor, out _) && ValidAppearanceTexture(style.Texture);

    private void ValidateAppearance()
    {
        if (!Enum.IsDefined(CustomJunctionLayout) || !Enum.IsDefined(CustomSaveLoadLayout) || !UiAppearanceStyle.TryParseColor(AutosaveSlotColor, out _) || !UiAppearanceStyle.TryParseColor(QuickSaveSlotColor, out _) || string.IsNullOrWhiteSpace(SelectedAppearancePresetId) || AppearanceLibrary?.Presets is null || AppearanceDraft is not null && !ValidAppearanceStyle(AppearanceDraft))
        {
            throw new InvalidDataException("Invalid custom appearance preferences.");
        }
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (UiAppearancePreset preset in SavedAppearancePresets)
        {
            if (preset is null || preset.Id is null || !preset.Id.StartsWith("user:", StringComparison.Ordinal) || !ids.Add(preset.Id) || !ValidAppearanceName(preset.Name) || !ValidAppearanceStyle(preset.Style))
            {
                throw new InvalidDataException("Invalid saved appearance preset.");
            }
        }
    }
}
