using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorPresentationDocument
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private readonly int fieldId;
    private readonly string fieldName;
    private string? loadedRevision;
    private JsonObject? saved;
    private JsonObject? draft;

    public EditorPresentationDocument(int fieldId, string fieldName, EditorMod? mod)
    {
        if (fieldId is < 0 or > ushort.MaxValue || string.IsNullOrEmpty(fieldName) || fieldName.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            throw new ArgumentException("Supply a valid installed field ID and resource name.");
        }
        this.fieldId = fieldId;
        this.fieldName = fieldName;
        if (mod is not null && File.Exists(PathIn(mod.Directory)))
        {
            string path = PathIn(mod.Directory);
            EditorFile.RequireRegularFile(path);
            byte[] content = File.ReadAllBytes(path);
            loadedRevision = Convert.ToHexString(SHA256.HashData(content));
            draft = JsonNode.Parse(content) as JsonObject ?? throw new InvalidDataException("The selected package's field presentation must be a JSON object.");
            CheckDocument(draft);
        }
        saved = Snapshot();
    }

    public bool IsDirty => !JsonNode.DeepEquals(saved, draft);

    public IReadOnlyList<FieldActorPatch> Actors => ReadActors(draft).Select(ReadActor).ToArray();

    public FieldActorPatch? Actor(int objectId) => ReadActors(draft).FirstOrDefault(actor => ReadObjectId(actor) == objectId) is { } actor ? ReadActor(actor) : null;

    public JsonObject? Snapshot() => (JsonObject?)draft?.DeepClone();

    public void Restore(JsonObject? snapshot)
    {
        draft = (JsonObject?)snapshot?.DeepClone();
    }

    public bool SetActor(int objectId, FieldActorPatch? patch)
    {
        JsonObject? previous = ReadActors(draft).FirstOrDefault(actor => ReadObjectId(actor) == objectId);
        if (patch is null && previous is null || patch is not null && previous is not null && ReadActor(previous) == patch)
        {
            return false;
        }
        if (patch is not null)
        {
            ValidateActor(objectId, patch);
        }
        JsonObject next = Snapshot() ?? new() { ["schemaVersion"] = 1, ["fieldId"] = fieldId, ["fieldName"] = fieldName };
        JsonArray actors = next["actors"] as JsonArray ?? new();
        int index = previous is null ? -1 : ReadActors(next).ToList().FindIndex(actor => ReadObjectId(actor) == objectId);
        if (patch is not null)
        {
            JsonObject updated = (JsonObject?)previous?.DeepClone() ?? new();
            JsonObject known = JsonSerializer.SerializeToNode(patch, JsonOptions)!.AsObject();
            foreach (string key in new[] { "objectId", "model", "battleEnemyId", "scale", "animationId", "direction", "when", "whenVariable" })
            {
                if (known[key] is { } property)
                {
                    updated[key] = property.DeepClone();
                }
                else
                {
                    updated.Remove(key);
                }
            }
            if (index >= 0)
            {
                actors[index] = updated;
            }
            else
            {
                actors.Add(updated);
            }
            if (actors.Parent is null)
            {
                next["actors"] = actors;
            }
        }
        else
        {
            actors.RemoveAt(index);
            if (actors.Count == 0)
            {
                next.Remove("actors");
            }
        }
        draft = HasChanges(next) ? next : null;
        return true;
    }

    public bool MergeFrom(EditorPresentationDocument source)
    {
        IReadOnlyList<FieldActorPatch> incoming = source.Actors;
        foreach (FieldActorPatch patch in incoming)
        {
            ValidateActor(patch.ObjectId, patch);
            if (Actor(patch.ObjectId) is { } current && current != patch)
            {
                throw new InvalidDataException($"The target already changes field {fieldName}, object {patch.ObjectId}'s presentation.");
            }
        }
        foreach (FieldBackgroundPatch patch in source.Backgrounds)
        {
            if (Background(patch) is { } current && current != patch)
            {
                throw new InvalidDataException($"The target already changes field {fieldName}, layer {patch.Layer}, module {patch.ModuleId}, state {patch.State}.");
            }
        }
        bool changed = false;
        foreach (FieldActorPatch patch in incoming)
        {
            changed |= SetActor(patch.ObjectId, patch);
        }
        foreach (FieldBackgroundPatch patch in source.Backgrounds)
        {
            changed |= SetBackground(patch, patch.Visible);
        }
        return changed;
    }

    public void CheckAttach(EditorMod target)
    {
        if (File.Exists(PathIn(target.Directory)))
        {
            throw new IOException("Merge the draft before attaching a package with a presentation for this field.");
        }
    }

    public void CheckSource(EditorMod target)
    {
        if (!StringComparer.Ordinal.Equals(loadedRevision, EditorFile.ReadRevision(PathIn(target.Directory))))
        {
            throw new IOException("The field presentation changed on disk. Reopen the package before saving.");
        }
    }

    public EditorFileUpdate? PrepareSave(EditorMod target)
    {
        CheckSource(target);
        return IsDirty ? new(PathIn(target.Directory), loadedRevision, Content()) : null;
    }

    public void AcceptSave(EditorFileUpdate update)
    {
        loadedRevision = update.Content is { } content ? Convert.ToHexString(SHA256.HashData(content)) : null;
        saved = Snapshot();
    }

    public void WriteToStage(string stagedPackage)
    {
        if (IsDirty)
        {
            Write(stagedPackage);
        }
    }

    private void Write(string package)
    {
        string path = PathIn(package);
        if (Content() is not { } content)
        {
            if (File.Exists(path))
            {
                EditorFile.RequireRegularDirectory(Path.GetDirectoryName(path)!);
                EditorFile.RequireRegularFile(path);
                File.Delete(path);
            }
            return;
        }
        EditorFile.Write(path, content, overwrite: true);
    }

    private byte[]? Content() => draft is null ? null : JsonSerializer.SerializeToUtf8Bytes(draft, JsonOptions);

    private string PathIn(string package) => Path.Combine(package, "fields", fieldName + ".json");

    private void CheckDocument(JsonObject body)
    {
        if (body["schemaVersion"]?.GetValue<int>() != 1 || body["fieldId"]?.GetValue<int>() != fieldId || !string.Equals(body["fieldName"]?.GetValue<string>(), fieldName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The presentation does not identify this installed field or supported schema.");
        }
        HashSet<int> ids = [];
        foreach (JsonObject actor in ReadActors(body))
        {
            FieldActorPatch patch = ReadActor(actor);
            ValidateActor(patch.ObjectId, patch);
            if (!ids.Add(patch.ObjectId))
            {
                throw new InvalidDataException($"Field {fieldName} repeats presentation for object {patch.ObjectId}.");
            }
        }
        HashSet<FieldBackgroundPatch> selectors = [];
        foreach (FieldBackgroundPatch background in ReadBackgrounds(body).Select(ReadBackground))
        {
            ValidateBackground(background);
            if (!selectors.Add(background with { Visible = false }))
            {
                throw new InvalidDataException($"Field {fieldName} repeats a background selector.");
            }
        }
    }

    private static bool HasChanges(JsonObject body) => body["actors"] is JsonArray { Count: > 0 } || body["backgrounds"] is JsonArray { Count: > 0 } || body["movement"] is not null || body.Any(property => property.Key is not ("schemaVersion" or "fieldId" or "fieldName" or "actors" or "backgrounds" or "movement"));

    private static IEnumerable<JsonObject> ReadActors(JsonObject? body)
    {
        if (body?["actors"] is not { } value)
        {
            return [];
        }
        if (value is not JsonArray actors)
        {
            throw new InvalidDataException("Field presentation actors must be an array.");
        }
        return actors.Select(actor => actor as JsonObject ?? throw new InvalidDataException("A field presentation actor must be a JSON object."));
    }

    private static int ReadObjectId(JsonObject actor) => actor["objectId"]?.GetValue<int>() ?? throw new InvalidDataException("A field presentation actor requires an object ID.");

    private static FieldActorPatch ReadActor(JsonObject actor) => actor.Deserialize<FieldActorPatch>(JsonOptions) ?? throw new InvalidDataException("A field presentation actor requires a model.");

    private static void ValidateActor(int objectId, FieldActorPatch patch)
    {
        if (objectId is < 0 or > ushort.MaxValue || objectId != patch.ObjectId || patch.Model is null || patch.Model.FieldId is < 0 or > ushort.MaxValue || patch.Model.ModelId is < 0 or > ushort.MaxValue || patch.AnimationId is < 0 or > ushort.MaxValue || patch.BattleEnemyId is < 0 or > 999 || !float.IsFinite(patch.Scale) || patch.Scale is <= 0 or > 256 || patch.Direction is float direction && (!float.IsFinite(direction) || direction is < 0 or >= 256) || patch.When is { } background && (background.ModuleId is < 0 or >= 255 || background.State is < 0 or > 255) || patch.WhenVariable is { } variable && !FieldScriptVariableState.ValidName(variable.Name))
        {
            throw new InvalidDataException("Choose a valid model, animation, positive scale up to 256, and optional package-variable name.");
        }
    }
}
