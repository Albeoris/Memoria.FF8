using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed class EditorModDescriptions
{
    public static readonly string[] Languages = ["en", "de", "fr", "es", "it", "ja", "ru"];

    private readonly EditorMod package;
    private readonly string path;
    private readonly string? revision;
    private readonly JsonObject descriptor;

    public EditorModDescriptions(EditorMod package)
    {
        this.package = package;
        path = Path.Combine(package.Directory, NativeModDescriptor.FileName);
        EditorFile.RequireRegularFile(path);
        byte[] content = File.ReadAllBytes(path);
        revision = EditorFile.Revision(content);
        descriptor = JsonNode.Parse(content) as JsonObject ?? throw new InvalidDataException("The mod descriptor must be an object.");
        if (descriptor["id"]?.GetValue<string>() != package.Id || descriptor["description"] is not JsonObject)
        {
            throw new InvalidDataException("The descriptor must name the selected mod and contain descriptions.");
        }
    }

    public string Value(string language)
    {
        JsonObject descriptions = (JsonObject)descriptor["description"]!;
        return (descriptions[language] ?? (language == "ja" ? descriptions["jp"] : null))?.GetValue<string>() ?? "";
    }

    public byte[] Prepare(IReadOnlyDictionary<string, string> translations)
    {
        if (!translations.TryGetValue("en", out string? english) || string.IsNullOrWhiteSpace(english))
        {
            throw new InvalidDataException("Enter an English description.");
        }
        JsonObject updated = (JsonObject)descriptor.DeepClone();
        JsonObject descriptions = (JsonObject)updated["description"]!;
        foreach (string language in Languages)
        {
            if (!translations.TryGetValue(language, out string? value))
            {
                continue;
            }
            if (value.Any(character => char.IsControl(character) && character is not ('\n' or '\r' or '\t')))
            {
                throw new InvalidDataException($"Invalid control character in '{language}' description.");
            }
            string key = language == "ja" && descriptions.ContainsKey("jp") ? "jp" : language;
            if (string.IsNullOrWhiteSpace(value))
            {
                descriptions.Remove(key);
            }
            else
            {
                descriptions[key] = value.Trim();
            }
        }
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(updated, new JsonSerializerOptions { WriteIndented = true });
        return content.Length <= 64 * 1024 ? content : throw new InvalidDataException("The mod descriptor exceeds 64 KiB.");
    }

    public void Save(byte[] content) => EditorFile.Commit(package, new EditorFileUpdate(path, revision, content));
}
