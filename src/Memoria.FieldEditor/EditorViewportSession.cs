using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal enum EditorPreviewSource
{
    Original,
    Project,
    Transfer
}

internal sealed class EditorViewportSession : IAsyncDisposable
{
    private readonly string? stagedRoot;
    private readonly EditorDocument owner;
    private readonly EditorMod? package;
    private readonly string installation;

    private EditorViewportSession(FieldEditorPlayHost host, string? stagedRoot, EditorDocument owner, FieldEditorPlayStart start)
    {
        Host = host;
        this.stagedRoot = stagedRoot;
        this.owner = owner;
        package = owner.Mod;
        installation = start.GameDirectory;
        Playing = !start.IsAuthoringPreview;
    }

    public FieldEditorPlayHost Host { get; }
    public bool Playing { get; }
    public bool IsStaged => stagedRoot is not null;

    public bool Matches(EditorDocumentSet project, string? gameDirectory)
    {
        return owner == project.Current && package == project.Package && installation == gameDirectory && !project.UsesAlternateResource;
    }

    public static async Task<EditorViewportSession> StartAsync(FieldEditorPlayStart start, EditorDocument owner, EditorDocumentSet project, EditorPreviewSource source, IProgress<FieldEditorLoadStage>? progress, CancellationToken token)
    {
        EditorDocument[] open = project.Fields.Values.ToArray();
        EditorMod? mod = project.Package;
        string? root = null;
        try
        {
            if (source == EditorPreviewSource.Original)
            {
                root = EditorStaging.Create();
                Directory.CreateDirectory(EditorPackageSnapshot.ModsDirectory(root));
            }
            else if (mod is not null || open.Any(item => item.IsDirty || item.HasPayload) || source == EditorPreviewSource.Transfer)
            {
                root = await Task.Run(() => EditorPackageSnapshot.Stage(mod, open), token);
            }
            if (root is not null)
            {
                start = start with { ModsDirectory = EditorPackageSnapshot.ModsDirectory(root) };
            }
            FieldEditorPlayHost host = await Task.Run(() => FieldEditorPlayHost.StartAsync(start, progress, token), token);
            return new(host, root, owner, start);
        }
        catch
        {
            if (root is not null)
            {
                EditorStaging.Remove(root);
            }
            throw;
        }
    }

    public async Task<(FieldEditorScene Scene, string? LayoutReason)> InspectAsync(string timeout, CancellationToken token)
    {
        for (int attempt = 0; attempt < 75; attempt++)
        {
            FieldEditorPlayStatus status = await Host.GetStatusAsync(token);
            if (status.Error is { Length: > 0 } error)
            {
                throw new InvalidDataException(error);
            }
            // Some authored fields stay dark after entry. Inspect them once structurally ready.
            if (status.ReadyForInitialPreview || attempt == 74 && status.CanInspect)
            {
                return (await Host.PauseAndInspectAsync(token), status.SourceLayoutReason);
            }
            await Task.Delay(80, token);
        }
        throw new TimeoutException(timeout);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Host.DisposeAsync();
        }
        finally
        {
            if (stagedRoot is not null)
            {
                await Task.Run(() => EditorStaging.Remove(stagedRoot));
            }
        }
    }
}
