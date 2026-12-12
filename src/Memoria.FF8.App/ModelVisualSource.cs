using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;

namespace Memoria.FF8;

internal sealed record ModelVisualSource(string Target, string Source, ModelVisualMapping Mapping, bool PackageAsset = false)
{
    internal static bool IsUnidentifiedGeometry(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length < 20)
        {
            return false;
        }
        int size = BinaryPrimitives.ReadInt32LittleEndian(bytes.Span[12..]);
        if (size < 0 || size > bytes.Length - 20)
        {
            throw new InvalidDataException("Invalid GLB JSON chunk size.");
        }
        using JsonDocument document = JsonDocument.Parse(bytes.Slice(20, size), new JsonDocumentOptions { MaxDepth = 128 });
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("asset", out JsonElement asset) || HasDestination(asset) || !root.TryGetProperty("nodes", out JsonElement nodes))
        {
            return false;
        }
        bool hasMesh = false;
        foreach (JsonElement node in nodes.EnumerateArray())
        {
            if (HasDestination(node))
            {
                return false;
            }
            hasMesh |= node.TryGetProperty("mesh", out _);
        }
        return hasMesh;

        static bool HasDestination(JsonElement element) => element.TryGetProperty("extras", out JsonElement extras) && extras.ValueKind == JsonValueKind.Object && (extras.TryGetProperty("memoria_import", out _) || extras.TryGetProperty("memoria_ff8", out _));
    }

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
