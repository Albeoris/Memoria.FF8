namespace Memoria.FieldEditor;

internal sealed record EditorTestStart(int FieldId, EditorTestProfile? Profile, string? SnapshotPath, string? ContentLanguage);

internal sealed class EditorTestSession
{
    private sealed record TestInputs(int FieldId, EditorTestProfile? Profile, IReadOnlySet<EditorDependency> Needs);

    private EditorTestStart? lastStart;
    private TestInputs? approvedInputs;
    private string? baselineRoot;

    public EditorTestStart? Repeat(int field) => lastStart?.FieldId == field ? lastStart : null;

    public void Remember(EditorTestStart start) => lastStart = start;

    public bool Approved(int field, EditorTestProfile? profile, IEnumerable<EditorDependency> missing)
    {
        return approvedInputs is { } approval && approval.FieldId == field && approval.Profile == profile && approval.Needs.IsSupersetOf(missing);
    }

    public void Approve(int field, EditorTestProfile? profile, IEnumerable<EditorDependency> missing)
    {
        approvedInputs = new(field, profile, missing.ToHashSet());
    }

    public Task ResetAsync()
    {
        approvedInputs = null;
        return ClearStartAsync();
    }

    private async Task ClearStartAsync()
    {
        lastStart = null;
        if (baselineRoot is { } previous)
        {
            await Task.Run(() => EditorStaging.Remove(previous));
            baselineRoot = null;
        }
    }

    public async Task<EditorTestStart> CaptureAsync(int field, EditorTestProfile? profile, string? contentLanguage, CancellationToken token)
    {
        await ClearStartAsync();
        if (profile?.SnapshotPath is not { } snapshot)
        {
            return new(field, profile, null, contentLanguage);
        }
        baselineRoot = EditorStaging.Create();
        string copy = Path.Combine(baselineRoot, Path.GetFileName(snapshot));
        try
        {
            await Task.Run(() => File.Copy(snapshot, copy), token);
            return new(field, profile, copy, contentLanguage);
        }
        catch
        {
            await ClearStartAsync();
            throw;
        }
    }
}
