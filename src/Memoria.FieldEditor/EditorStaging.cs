namespace Memoria.FieldEditor;

internal static class EditorStaging
{
    private const string StagingPrefix = "memoria-field-editor-draft-";

    public static string Create() => Directory.CreateTempSubdirectory(StagingPrefix).FullName;

    public static void Remove(string path)
    {
        string resolved = Path.GetFullPath(path);
        string temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(Path.GetDirectoryName(resolved), temp, comparison) && Path.GetFileName(resolved).StartsWith(StagingPrefix, StringComparison.Ordinal) && Directory.Exists(resolved))
        {
            EditorFile.RequireRegularDirectory(resolved);
            Directory.Delete(resolved, recursive: true);
        }
    }
}
