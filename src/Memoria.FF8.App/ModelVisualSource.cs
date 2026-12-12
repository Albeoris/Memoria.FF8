using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;

namespace Memoria.FF8;

internal sealed record ModelVisualSource(string Target, string Source, ModelVisualMapping Mapping, bool PackageAsset = false)
{

    private static string FilePath(GlobalSettingsPaths settings, string target)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target)));
        return Path.Combine(settings.DirectoryPath, "model-sources", key + ".json");
    }

    private static string SourceKey(string target, string source)
    {
        string path = Path.GetFullPath(source);
        return target + "\n" + (OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path);
    }

    internal static ModelVisualSource? Read(GlobalSettingsPaths settings, string target, string? sourcePath = null)
    {
        try
        {
            string key = sourcePath is null ? target : SourceKey(target, sourcePath);
            ModelVisualSource? source = JsonSerializer.Deserialize<ModelVisualSource>(File.ReadAllBytes(FilePath(settings, key)));
            return source?.Target == target && Path.IsPathFullyQualified(source.Source) && source.Mapping is not null ? source : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    internal static void Save(GlobalSettingsPaths settings, string target, string source, ModelVisualMapping mapping, bool packageAsset = false)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new ModelVisualSource(target, Path.GetFullPath(source), mapping, packageAsset));
        AtomicFile.WriteAllBytes(FilePath(settings, SourceKey(target, source)), bytes);
        AtomicFile.WriteAllBytes(FilePath(settings, target), bytes);
    }
}
