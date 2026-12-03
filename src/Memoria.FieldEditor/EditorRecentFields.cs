using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Memoria.FieldEditor;

internal sealed class EditorRecentFields(string root)
{
    private const int Capacity = 8;

    public IReadOnlyList<int> Load(string installation)
    {
        string path = HistoryPath(installation);
        try
        {
            return File.Exists(path) ? (JsonSerializer.Deserialize<int[]>(File.ReadAllBytes(path)) ?? []).Distinct().Take(Capacity).ToArray() : [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public void Record(string installation, int field)
    {
        int[] updated = [field, .. Load(installation).Where(id => id != field).Take(Capacity - 1)];
        EditorFile.Write(HistoryPath(installation), JsonSerializer.SerializeToUtf8Bytes(updated), overwrite: true);
    }

    private string HistoryPath(string installation)
    {
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installation));
        if (OperatingSystem.IsWindows())
        {
            path = path.ToUpperInvariant();
        }
        string identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
        return Path.Combine(root, "field-editor", "recent-fields", identity + ".json");
    }
}
