using Memoria.FF8;

namespace Memoria.FieldEditor;

internal sealed record EditorFieldRevision(string Name, string? Script, string? Presentation)
{
    public IEnumerable<string> ChangedFiles(EditorMod target)
    {
        string script = target.DocumentPath(Name);
        if (EditorFile.ReadRevision(script) != Script)
        {
            yield return Path.GetRelativePath(target.Directory, script);
        }
        string presentation = EditorPresentationDocument.PathIn(target.Directory, Name);
        if (EditorFile.ReadRevision(presentation) != Presentation)
        {
            yield return Path.GetRelativePath(target.Directory, presentation);
        }
    }
}

internal static class EditorPackageSnapshot
{
    public static void Save(EditorMod target, IReadOnlyList<EditorDocument> fields)
    {
        RequireOwnership(target, fields);
        Action? accept = Apply(target, fields, fields, compileAll: false);
        accept?.Invoke();
    }

    public static (EditorMod Copy, int SavedFields) Copy(EditorMod source, string modsRoot, IReadOnlyList<EditorDocument> open, bool includeDrafts)
    {
        RequireOwnership(source, open);
        EditorDocument[] drafts = includeDrafts ? open.Where(field => field.IsDirty).ToArray() : [];
        Action? accept = null;
        EditorMod copy = source.CopyTo(modsRoot, staged => accept = Apply(staged, open, drafts, compileAll: false));
        // Publishing the directory can still fail after writing every staged file.
        accept?.Invoke();
        return (copy, drafts.Length);
    }

    public static string ModsDirectory(string root) => Path.Combine(root, "Mods");

    public static string Stage(EditorMod? source, IReadOnlyList<EditorDocument> open)
    {
        RequireOwnership(source, open, allowUnattached: true);
        string root = EditorStaging.Create();
        try
        {
            string mods = ModsDirectory(root);
            EditorMod staged = source is null
                ? EditorMod.Create(mods, "editor-draft", "Field editor draft")
                : source.CopyTreeTo(source.CopyDestination(mods));
            EditorDocument[] fields = open.Select(item => source is not null && item.Mod is null ? item.MergeInto(staged) : item).ToArray();
            // The test copy never accepts changes back into the live documents.
            Apply(staged, fields, fields, compileAll: true);
            string settings = Path.Combine(staged.Directory, "mod.ini");
            string[] retained = File.Exists(settings) ? File.ReadAllLines(settings).Where(line => !line.Contains('=') || !line[..line.IndexOf('=')].Trim().Equals("enabled", StringComparison.OrdinalIgnoreCase)).ToArray() : [];
            File.WriteAllLines(settings, ["enabled = 1", .. retained]);
            return root;
        }
        catch
        {
            EditorStaging.Remove(root);
            throw;
        }
    }

    public static IReadOnlyList<(EditorDocument Previous, EditorDocument Next)> ReloadChanged(EditorMod source, IReadOnlyList<EditorDocument> clean)
    {
        RequireOwnership(source, clean);
        if (clean.Any(field => field.IsDirty))
        {
            throw new InvalidOperationException("Only clean fields can be reloaded.");
        }
        using ModDirectoryResourceLease lease = source.Acquire(writer: false);
        return clean.Where(field => field.SourceRevision.ChangedFiles(source).Any()).Select(field => (field, new EditorDocument(field.Field, source))).ToArray();
    }

    private static void RequireOwnership(EditorMod? source, IReadOnlyList<EditorDocument> fields, bool allowUnattached = false)
    {
        if (fields.Any(field => field.Mod != source && !(allowUnattached && field.Mod is null)) || fields.Select(field => field.Field.Id).Distinct().Count() != fields.Count)
        {
            throw new InvalidOperationException("Select distinct fields belonging to the same package.");
        }
    }

    private static Action? Apply(EditorMod target, IReadOnlyList<EditorDocument> open, IReadOnlyList<EditorDocument> drafts, bool compileAll)
    {
        EditorFieldRevision[] revisions = open.Select(field => field.SourceRevision).ToArray();
        List<EditorFileUpdate> updates = [];
        Action? accept = null;
        foreach (EditorDocument field in drafts)
        {
            accept += field.PrepareSave(target, updates, compileAll);
        }
        EditorFile.Commit(target, updates, CheckRevisions);
        return accept;

        void CheckRevisions() => RequireCurrent(target, revisions);
    }

    public static void RequireCurrent(EditorMod target, IEnumerable<EditorFieldRevision> revisions)
    {
        string[] conflicts = revisions.SelectMany(revision => revision.ChangedFiles(target)).ToArray();
        if (conflicts.Length != 0)
        {
            throw new IOException($"Files changed on disk: {string.Join(", ", conflicts)}. Choose Reload clean fields for unedited fields. For edited fields, preserve your drafts and reconcile the changes before reopening the package.");
        }
    }
}
