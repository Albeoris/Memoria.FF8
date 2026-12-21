using System.Text.Json;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed class EditorQuestIndex
{
    private sealed record Entry(EditorFieldRevision Revision, EditorQuest Quest);

    private sealed record Draft((long Script, long Presentation) Version, EditorQuest Quest);
    private Dictionary<EditorDocument, Draft> memory = [];
    private Dictionary<string, Entry> disk = new(StringComparer.OrdinalIgnoreCase);

    public EditorQuest[] Read(EditorMod? package, IReadOnlyList<EditorDocument> drafts, CancellationToken token)
    {
        if (package is null)
        {
            disk.Clear();
            return WithDrafts(drafts);
        }
        using var lease = package.Acquire(writer: false);
        EditorPackageSnapshot.RequireCurrent(package, drafts.Where(item => item.Mod is not null).Select(item => item.SourceRevision));
        HashSet<string> opened = new(drafts.Select(item => item.Field.Name), StringComparer.OrdinalIgnoreCase);
        Dictionary<string, Entry> next = new(StringComparer.OrdinalIgnoreCase);
        foreach (string directory in new[] { "field-scripts", "fields" })
        {
            string root = Path.Combine(package.Directory, directory);
            if (!Directory.Exists(root))
            {
                continue;
            }
            EditorFile.RequireRegularDirectory(root);
            foreach (string file in Directory.EnumerateFiles(root, "*.json").Order(StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                string name = Path.GetFileNameWithoutExtension(file);
                if (opened.Add(name))
                {
                    next.Add(name, ReadField(package, name));
                }
            }
        }
        disk = next;
        return WithDrafts(drafts);
    }

    // Child forms can open more fields and change their declarations while the parent remains open.
    public EditorQuest[] WithDrafts(IEnumerable<EditorDocument> drafts)
    {
        Dictionary<string, EditorQuest> result = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<EditorDocument, Draft> current = [];
        foreach (EditorDocument draft in drafts.Distinct())
        {
            if (!memory.TryGetValue(draft, out Draft? entry) || entry.Version != draft.Version)
            {
                entry = new(draft.Version, new(draft.Patch, draft.Presentation.Actors));
            }
            current.Add(draft, entry);
            result.TryAdd(draft.Field.Name, entry.Quest);
        }
        memory = current;
        foreach ((string name, Entry entry) in disk)
        {
            result.TryAdd(name, entry.Quest);
        }
        return result.Values.ToArray();
    }

    private Entry ReadField(EditorMod package, string name)
    {
        string scriptPath = package.DocumentPath(name);
        string presentationPath = Path.Combine(package.Directory, "fields", name + ".json");
        byte[]? script = Read(scriptPath);
        byte[]? presentation = Read(presentationPath);
        if (script is null && presentation is null)
        {
            throw new IOException($"The files for {name} disappeared while reading the package.");
        }
        EditorFieldRevision revision = new(name, EditorFile.Revision(script), EditorFile.Revision(presentation));
        if (disk.TryGetValue(name, out Entry? entry) && entry.Revision == revision)
        {
            return entry;
        }

        FieldScenePatch? scene = presentation is null ? null : JsonSerializer.Deserialize<FieldScenePatch>(presentation, FieldScriptMods.JsonOptions) ?? throw new InvalidDataException($"Empty presentation: {presentationPath}");
        FieldScriptPatch patch = script is null
            ? new() { SchemaVersion = 1, FieldId = scene!.FieldId, FieldName = scene.FieldName }
            : JsonSerializer.Deserialize<FieldScriptPatch>(script, FieldScriptMods.JsonOptions) ?? throw new InvalidDataException($"Empty field script: {scriptPath}");
        if (!string.Equals(patch.FieldName, name, StringComparison.OrdinalIgnoreCase) || scene is not null && (scene.FieldId != patch.FieldId || !string.Equals(scene.FieldName, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException($"Field files disagree about the identity of {name}.");
        }
        return new(revision, new(patch, scene?.Actors ?? []));

        static byte[]? Read(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }
            EditorFile.RequireRegularDirectory(Path.GetDirectoryName(path)!);
            EditorFile.RequireRegularFile(path);
            return File.ReadAllBytes(path);
        }
    }
}
