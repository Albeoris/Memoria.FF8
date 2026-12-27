using System.Diagnostics;
using Memoria.FF8.Platform;
using Memoria.FF8;
using Memoria.FF8.Resources;

namespace Memoria.Launcher;

internal sealed record GameInstallation(string Directory, string Release)
{
    public GamePlatformContext ResolvePlatformContext(bool localOnly = false) => GamePlatformContextResolver.Resolve(Directory, localOnly);

    public override string ToString() => $"{Release} · {Directory}";
}

internal static class GameInstallationSelection
{
    internal static ProcessStartInfo CreateFieldEditorStartInfo(string packageDirectory, string gameDirectory, GraphicsBackend? graphicsBackend, string? resourceLanguage, string? modelSourceDirectory, string? mediaToolsDirectory, string? uiLanguage, HostPlatform? hostPlatform = null)
    {
        HostPlatform platform = hostPlatform ?? HostPlatforms.Current;
        ProcessStartInfo game = CreateStartInfo(packageDirectory, gameDirectory, mediaToolsDirectory: mediaToolsDirectory, graphicsBackend: graphicsBackend, hostPlatform: platform, resourceLanguage: resourceLanguage, modelSourceDirectory: modelSourceDirectory, redirectOutput: false);
        string packagedEditor = Path.Combine(packageDirectory, DistributionPaths.FieldEditorPath(platform.RuntimeIdentifier()).Replace('/', Path.DirectorySeparatorChar));
        string editor = File.Exists(packagedEditor) ? packagedEditor : FieldEditorDevelopmentInstall.FindEditor(packageDirectory, platform) ?? packagedEditor;
        string engine = File.Exists(game.FileName) ? game.FileName : FieldEditorDevelopmentInstall.FindEngine(packageDirectory, platform, graphicsBackend) ?? game.FileName;
        ProcessStartInfo result = new(editor) { WorkingDirectory = Path.GetDirectoryName(editor)!, UseShellExecute = false, CreateNoWindow = true };
        result.Environment[ApplicationInstallation.ModPackageDirectoryVariable] = game.Environment[ApplicationInstallation.ModPackageDirectoryVariable];
        result.ArgumentList.Add("--engine");
        result.ArgumentList.Add(engine);
        foreach (string value in game.ArgumentList)
        {
            result.ArgumentList.Add(value);
        }
        if (!string.IsNullOrWhiteSpace(uiLanguage))
        {
            result.ArgumentList.Add("--ui-language");
            result.ArgumentList.Add(uiLanguage);
        }
        return result;
    }

    public static IReadOnlyList<GameInstallation> Order(string? lastGameDirectory, IEnumerable<GameInstallation> discovered)
    {
        List<GameInstallation> result = [];
        HashSet<string> seen = new(LauncherCapabilities.PathComparer);
        if (Normalize(lastGameDirectory) is string previous)
        {
            result.Add(new GameInstallation(previous, Ui.Get("Core.LastUsed")));
            seen.Add(previous);
        }
        foreach (GameInstallation installation in discovered)
        {
            if (Normalize(installation.Directory) is string path && seen.Add(path))
            {
                result.Add(installation with { Directory = path });
            }
        }
        return result;
    }

    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        try
        {
            string fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'))));
            return System.IO.Directory.Exists(fullPath) ? fullPath : null;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    public static string? ValidateForEngine(string path)
    {
        if (Normalize(path) is null)
        {
            return Ui.Get("Core.ChooseFf8Folder");
        }
        if (ResolveEdition(path) == GameDataEdition.Remastered)
        {
            foreach (string relative in new[] { "main.zzz", "other.zzz", "FFVIII_EFIGS.dll" })
            {
                if (!File.Exists(Path.Combine(path, relative)))
                {
                    return Ui.Get("Core.RemasteredMissing", relative);
                }
            }
            return null;
        }
        if (!File.Exists(Path.Combine(path, "FF8_EN.exe")))
        {
            return Ui.Get("Core.Ff8FilesRequired");
        }
        foreach (string archive in new[] { "main", "menu", "field", "battle", "world", "magic" })
        {
            foreach (string extension in new[] { ".fs", ".fi", ".fl" })
            {
                string relative = Path.Combine("Data", "lang-en", archive + extension);
                if (!File.Exists(Path.Combine(path, relative)))
                {
                    return Ui.Get("Core.ClassicMissing", relative);
                }
            }
        }
        return null;
    }

    internal static GameDataEdition ResolveEdition(string path)
    {
        return File.Exists(Path.Combine(path, "main.zzz")) || File.Exists(Path.Combine(path, "other.zzz")) || File.Exists(Path.Combine(path, "FFVIII_EN.exe.dat")) ? GameDataEdition.Remastered : GameDataEdition.Classic;
    }

    public static ProcessStartInfo CreateStartInfo(string packageDirectory, string? gameDirectory, bool achievementsLocalOnly = false, string? mediaToolsDirectory = null, Memoria.FF8.Platform.GraphicsBackend? graphicsBackend = null, Memoria.FF8.Platform.HostPlatform? hostPlatform = null, string? configurationDirectory = null, string? resourceLanguage = null, string? modelSourceDirectory = null, bool redirectOutput = true, string? ff7GameDirectory = null, bool ff7Debug = false, bool openModManager = false, string? ff7ResourceLanguage = null, string? ff9GameDirectory = null, string? ff9ResourceLanguage = null)
    {
        if (!ff7Debug)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(gameDirectory);
        }
        if (ff7Debug && string.IsNullOrWhiteSpace(ff7GameDirectory))
        {
            throw new ArgumentException("Select a FINAL FANTASY VII installation before starting its debug title.", nameof(ff7GameDirectory));
        }
        ProcessStartInfo result = CreateHostStartInfo(packageDirectory, hostPlatform, redirectOutput);
        if (!string.IsNullOrWhiteSpace(gameDirectory))
        {
            result.ArgumentList.Add("--game-dir");
            result.ArgumentList.Add(Path.GetFullPath(gameDirectory));
        }
        else
        {
            result.Environment.Remove("MEMORIA_FF8_GAME_DIR");
            result.Environment.Remove("FF8_GAME_DIRECTORY");
        }
        AddWorld(result, "ff9", ff9GameDirectory, ff9ResourceLanguage);
        result.Environment.Remove("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(ff7GameDirectory))
        {
            result.ArgumentList.Add("--ff7-game-dir");
            result.ArgumentList.Add(Path.GetFullPath(ff7GameDirectory));
            if (!string.IsNullOrWhiteSpace(ff7ResourceLanguage))
            {
                result.ArgumentList.Add("--ff7-resource-language");
                result.ArgumentList.Add(ff7ResourceLanguage);
            }
        }
        if (ff7Debug)
        {
            result.ArgumentList.Add("--ff7-debug");
        }
        if (openModManager)
        {
            result.ArgumentList.Add("--open-mod-manager");
        }
        result.Environment.Remove("MEMORIA_FF8_MODEL_SOURCE_DIR");
        if (!string.IsNullOrWhiteSpace(gameDirectory) && !string.IsNullOrWhiteSpace(modelSourceDirectory))
        {
            result.ArgumentList.Add("--model-source-dir");
            result.ArgumentList.Add(Path.GetFullPath(modelSourceDirectory));
        }
        result.Environment[ApplicationInstallation.ModPackageDirectoryVariable] = Path.GetFullPath(packageDirectory);
        if (configurationDirectory is not null)
        {
            result.ArgumentList.Add("--settings-dir");
            result.ArgumentList.Add(Path.GetFullPath(configurationDirectory));
        }
        AddPresentationArguments(result, mediaToolsDirectory, graphicsBackend);
        if (!string.IsNullOrWhiteSpace(gameDirectory) && GameResourceLanguages.Normalize(resourceLanguage) is string language)
        {
            result.ArgumentList.Add("--resource-language");
            result.ArgumentList.Add(language);
        }
        if (achievementsLocalOnly)
        {
            result.ArgumentList.Add("--achievements-local-only");
        }
        return result;
    }

    internal static ProcessStartInfo CreateFf9StartInfo(string packageDirectory, Ff9Launch launch, string? mediaToolsDirectory, GraphicsBackend? graphicsBackend, bool redirectOutput = true, string? ff7GameDirectory = null, string? ff7ResourceLanguage = null, string? ff8GameDirectory = null, string? resourceLanguage = null, bool achievementsLocalOnly = false)
    {
        ProcessStartInfo result = CreateHostStartInfo(packageDirectory, null, redirectOutput);
        result.ArgumentList.Add("--ff9");
        result.ArgumentList.Add("--game-dir");
        result.ArgumentList.Add(Path.GetFullPath(launch.Directory));
        result.ArgumentList.Add("--language");
        result.ArgumentList.Add(launch.Language);
        AddWorld(result, "ff7", ff7GameDirectory, ff7ResourceLanguage);
        AddWorld(result, "ff8", ff8GameDirectory, resourceLanguage);
        if (achievementsLocalOnly)
        {
            result.ArgumentList.Add("--achievements-local-only");
        }
        if (launch.ResumePath is not null)
        {
            string path = Path.GetFullPath(launch.ResumePath);
            if (LauncherCapabilities.PathComparer.Equals(path, ApplicationPaths.Current.Ff9QuickSave))
            {
                result.ArgumentList.Add("--continue");
            }
            else
            {
                result.ArgumentList.Add("--resume");
                result.ArgumentList.Add(path);
            }
        }
        AddPresentationArguments(result, mediaToolsDirectory, graphicsBackend);
        return result;
    }

    private static void AddWorld(ProcessStartInfo result, string game, string? directory, string? language)
    {
        result.Environment.Remove($"MEMORIA_{game.ToUpperInvariant()}_GAME_DIR");
        if (game == "ff8")
        {
            result.Environment.Remove("FF8_GAME_DIRECTORY");
        }
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }
        result.ArgumentList.Add($"--{game}-game-dir");
        result.ArgumentList.Add(Path.GetFullPath(directory));
        if (!string.IsNullOrWhiteSpace(language))
        {
            result.ArgumentList.Add(game == "ff8" ? "--resource-language" : $"--{game}-resource-language");
            result.ArgumentList.Add(language);
        }
    }

    private static ProcessStartInfo CreateHostStartInfo(string packageDirectory, HostPlatform? hostPlatform, bool redirectOutput)
    {
        HostPlatform platform = hostPlatform ?? HostPlatforms.Current;
        string dataDirectory = Path.Combine(packageDirectory, "Data");
        return new ProcessStartInfo(Path.Combine(dataDirectory, platform.ExecutableName("Memoria.FF8")))
        {
            WorkingDirectory = dataDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = redirectOutput,
            RedirectStandardError = redirectOutput,
            StandardOutputEncoding = redirectOutput ? System.Text.Encoding.UTF8 : null,
            StandardErrorEncoding = redirectOutput ? System.Text.Encoding.UTF8 : null
        };
    }

    private static void AddPresentationArguments(ProcessStartInfo result, string? mediaToolsDirectory, GraphicsBackend? graphicsBackend)
    {
        result.ArgumentList.Add("--media-tools");
        result.ArgumentList.Add(MediaToolsInstallation.ResolveDirectory(mediaToolsDirectory));
        if (graphicsBackend is GraphicsBackend backend)
        {
            result.ArgumentList.Add("--graphics-backend");
            result.ArgumentList.Add(backend.ToString());
        }
    }
}
