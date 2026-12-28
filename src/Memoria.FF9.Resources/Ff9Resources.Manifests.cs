using System.Text;
using System.Text.Json;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private IReadOnlyDictionary<string, string[]>? animationFolders;
    private IReadOnlyDictionary<string, string>? interfaceText;
    private IReadOnlyDictionary<string, string>? defaultInterfaceText;

    private string LocalizedWidgetText(string key)
    {
        if (InterfaceText.TryGetValue(key, out string? value))
        {
            return value;
        }

        // The installed localization table has sparse rows with only the default column.
        defaultInterfaceText ??= GameManifest.LocalizedStrings(Manifest("text/localization"), "US");
        return defaultInterfaceText[key];
    }

    public IReadOnlyDictionary<string, string[]> AnimationFolders => animationFolders ??= GameManifest.AnimationFolders(Manifest("animations/animationfoldermapping"));
    public IReadOnlyDictionary<string, string> InterfaceText => interfaceText ??= GameManifest.LocalizedStrings(Manifest("text/localization"), Language);

    public IReadOnlyDictionary<int, FieldMapEntry> ReadFieldMapList() => GameManifest.Fields(Manifest("fieldmap/maplist"));

    public IReadOnlyDictionary<int, string> ReadBattleMapList(bool alternate = false)
    {
        return GameManifest.Battles(Manifest(alternate ? "battlemap/aaaabattlemaplist" : "battlemap/battlemaplist"));
    }

    public int[] ReadBattleMessageList()
    {
        string locale = Language == "UK" ? "US" : Language;
        return GameManifest.BattleMessages(EmbeddedBytes($"text/{locale}/battle/file.list"));
    }

    public string[] ReadModelList() => GameManifest.Lines(Manifest("modeldebug/models"));
    public string ReadTitleWarning() => Encoding.UTF8.GetString(EmbeddedBytes($"text/{Language}/title/warning"));
    public string ReadCredits() => Encoding.UTF8.GetString(Manifest("text/staffcredits_steam"));
    public string ReadLicenseText() => Encoding.UTF8.GetString(Manifest("text/license_steam"));

    public IReadOnlyDictionary<int, string> ReadSaveIconMap()
    {
        return JsonSerializer.Deserialize<Dictionary<int, string>>(Manifest("aaaasavedgames/iconpathmap")) ?? throw new InvalidDataException("Missing save icon map.");
    }

    /// <summary>Read the supplied field preview settings as data. They are separate from the active game configuration.</summary>
    public JsonElement ReadFieldPreviewSettings()
    {
        using JsonDocument document = JsonDocument.Parse(Manifest("fieldmap/settingutils"), new JsonDocumentOptions { AllowTrailingCommas = true });
        return document.RootElement.GetProperty("FieldMapSettings").Clone();
    }

    private byte[] Manifest(string key) => EmbeddedBytes($"manifest/{key}.txt");

    private byte[] EmbeddedBytes(string key)
    {
        return ReadBytes(Archive(Path.Combine(data, "resources.assets")), $"embeddedasset/{key}");
    }
}
