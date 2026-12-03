using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal static class FieldEditorDevelopmentInstall
{
    internal static string? FindEditor(string launcherDirectory, HostPlatform platform) => Find("Memoria.FieldEditor", "Memoria.FieldEditor", "MEMORIA_FF8_FIELD_EDITOR_PATH", launcherDirectory, platform, null);

    internal static string? FindEngine(string launcherDirectory, HostPlatform platform, GraphicsBackend? backend) => Find("Memoria.FF8.App", "Memoria.FF8", "MEMORIA_FF8_APP_PATH", launcherDirectory, platform, backend);

    private static string? Find(string project, string executable, string variable, string launcherDirectory, HostPlatform platform, GraphicsBackend? backend)
    {
        string? configured = Environment.GetEnvironmentVariable(variable);
        if (Path.IsPathFullyQualified(configured ?? "") && File.Exists(configured))
        {
            return configured;
        }
        string name = platform.ExecutableName(executable);
        DirectoryInfo entry = new(Path.GetFullPath(launcherDirectory));
        string configuration = Ancestors(entry).FirstOrDefault(directory => directory.Name.Equals("debug", StringComparison.OrdinalIgnoreCase) || directory.Name.Equals("release", StringComparison.OrdinalIgnoreCase))?.Name ?? "Release";
        DirectoryInfo? artifactProject = Ancestors(entry).FirstOrDefault(directory => directory.Name == "Memoria.Launcher" && directory.Parent?.Name == "bin");
        if (artifactProject?.Parent is { } bin)
        {
            string candidate = Path.Combine(bin.FullName, project, configuration.ToLowerInvariant(), name);
            if (Compatible(candidate, backend))
            {
                return candidate;
            }
        }
        DirectoryInfo? product = Ancestors(entry).FirstOrDefault(directory => File.Exists(Path.Combine(directory.FullName, "Memoria.FF8.Distribution.slnx")));
        if (product is null)
        {
            return null;
        }
        GraphicsBackend selection = backend is null or GraphicsBackend.Auto ? platform == HostPlatform.Windows ? GraphicsBackend.Direct3D11 : GraphicsBackend.Vulkan : backend.Value;
        string output = Path.Combine(product.FullName, "src", project, "bin", selection.ToString(), configuration);
        if (!Directory.Exists(output))
        {
            return null;
        }
        return Directory.EnumerateDirectories(output, "net10.0*").OrderBy(path => path, StringComparer.Ordinal).Select(path => Path.Combine(path, name)).FirstOrDefault(candidate => Compatible(candidate, backend));
    }

    private static bool Compatible(string candidate, GraphicsBackend? backend)
    {
        if (!File.Exists(candidate))
        {
            return false;
        }
        string library = backend switch
        {
            GraphicsBackend.Direct3D11 => "MonoGame.Framework.WindowsDX/",
            GraphicsBackend.Direct3D12 => "MonoGame.Runtime.Windows.DX12/",
            GraphicsBackend.Vulkan => "MonoGame.Runtime.",
            _ => ""
        };
        string manifest = candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.ChangeExtension(candidate, ".deps.json") : candidate + ".deps.json";
        if (library.Length == 0)
        {
            return true;
        }
        if (!File.Exists(manifest))
        {
            return false;
        }
        string dependencies = File.ReadAllText(manifest);
        return backend == GraphicsBackend.Vulkan ? dependencies.Contains(".Vulkan/", StringComparison.Ordinal) : dependencies.Contains(library, StringComparison.Ordinal);
    }

    private static IEnumerable<DirectoryInfo> Ancestors(DirectoryInfo start)
    {
        for (DirectoryInfo? directory = start; directory is not null; directory = directory.Parent)
        {
            yield return directory;
        }
    }
}
