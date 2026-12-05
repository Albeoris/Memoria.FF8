using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Platform;

/// <summary>Shared backend preference in the existing UI settings document. Other settings are preserved.</summary>
public static class GraphicsBackendPreferences
{
    private static readonly JsonSerializerOptions SettingsJson = new() { WriteIndented = true };

    public static string DefaultPath => Path.Combine(Environment.GetEnvironmentVariable("MEMORIA_FF8_SETTINGS_DIRECTORY") ?? ApplicationPaths.Current.Configuration, "ui-settings.json");

    public static GraphicsBackend Read(string path)
    {
        return Read(path, out _);
    }

    public static GraphicsBackend Read(string path, out bool migrated)
    {
        return Read(path, direct3D12Runtime: null, out migrated);
    }

    internal static GraphicsBackend Read(string path, bool? direct3D12Runtime, out bool migrated)
    {
        JsonObject? root = LoadDocument(path, out migrated, direct3D12Runtime);
        if (root is null || !root.TryGetPropertyValue("Graphics", out JsonNode? graphics))
        {
            return GraphicsBackend.Auto;
        }
        if (graphics is not JsonObject settings)
        {
            throw new JsonException("Graphics preferences must be an object.");
        }
        return settings.TryGetPropertyValue("Backend", out JsonNode? backend) ? backend.Deserialize<GraphicsBackend>() : GraphicsBackend.Auto;
    }

    public static void Write(string path, GraphicsBackend backend)
    {
        if (!Enum.IsDefined(backend))
        {
            throw new ArgumentOutOfRangeException(nameof(backend));
        }
        WithWriteLock(path, () =>
        {
            JsonObject root = ReadDocument(path) ?? new JsonObject();
            if (root["Graphics"] is not JsonObject graphics)
            {
                graphics = new JsonObject();
                root["Graphics"] = graphics;
            }
            graphics["Backend"] = backend.ToString();
            WriteDocument(path, root);
        });
    }

    internal static JsonObject? LoadDocument(string path, out bool migrated, bool? direct3D12Runtime = null)
    {
        JsonObject? root = ReadDocument(path);
        bool replaced = false;
        if (GetLegacyGraphics(root) is not null)
        {
            WithWriteLock(path, () =>
            {
                root = ReadDocument(path);
                if (GetLegacyGraphics(root) is JsonObject graphics)
                {
                    bool compatible = direct3D12Runtime ?? GraphicsBackendSelection.HasDirect3D12Runtime(HostPlatforms.Current);
                    graphics["Backend"] = (compatible ? GraphicsBackend.Direct3D12 : GraphicsBackend.Vulkan).ToString();
                    WriteDocument(path, root!, flushToDisk: true);
                    replaced = true;
                }
            });
        }
        migrated = replaced;
        return root;
    }

    internal static void SaveDocument(string path, byte[] document)
    {
        WithWriteLock(path, () => AtomicFile.WriteAllBytes(path, document));
    }

    private static JsonObject? GetLegacyGraphics(JsonObject? root)
    {
        if (root?["Graphics"] is not JsonObject graphics || graphics["Backend"] is not JsonValue backend)
        {
            return null;
        }
        if (backend.TryGetValue<string>(out string? name))
        {
            if (name.Trim().Equals("Direct3D11", StringComparison.OrdinalIgnoreCase) || int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ordinal) && ordinal == 1)
            {
                return graphics;
            }
        }
        else if (backend.TryGetValue<int>(out int ordinal) && ordinal == 1)
        {
            return graphics;
        }
        return null;
    }

    private static JsonObject? ReadDocument(string path)
    {
        return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new JsonException("UI preferences must be an object.") : null;
    }

    private static void WriteDocument(string path, JsonObject root, bool flushToDisk = false)
    {
        AtomicFile.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(root, SettingsJson), flushToDisk);
    }

    private static void WithWriteLock(string path, Action action)
    {
        string fullPath = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows())
        {
            fullPath = fullPath.ToUpperInvariant();
        }
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath)));
        using Mutex mutex = new(false, "Memoria.FF8.UiPreferences." + key);
        try
        {
            mutex.WaitOne();
        }
        catch (AbandonedMutexException)
        {
            // The previous writer exited. Atomic replacement leaves a complete document to read again.
        }
        try
        {
            action();
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }
}
