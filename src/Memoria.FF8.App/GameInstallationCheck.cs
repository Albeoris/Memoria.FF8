using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class GameSetupException(string message, Exception? inner = null, string? menuMessage = null) : InvalidOperationException(message, inner)
{
    internal string MenuMessage { get; } = menuMessage ?? message;
}

internal static class GameInstallationCheck
{
    internal static (Ff7Installation Installation, Ff7PcExecutableData Native) OpenFf7(LaunchOptions options, SeventhHeavenMount mount)
    {
        string help = RecompLauncherEnvironment.IsActive
            ? "In Easy Setup, choose the Final Fantasy VII installation folder for your edition."
            : "Select your Final Fantasy VII installation in the launcher or pass --ff7-game-dir.";
        if (!Directory.Exists(options.Ff7GameDirectory))
        {
            throw new GameSetupException(help);
        }
        try
        {
            Ff7Installation installation = mount.Open(options);
            return (installation, Ff7PcExecutableData.LoadForPlay(installation));
        }
        catch (Exception exception) when (IsInstallationError(exception))
        {
            throw new GameSetupException($"{help}\n\n{exception.Message}", exception);
        }
    }

    internal static void CheckFf7Save(LaunchOptions options, CombinedSessionSave saved)
    {
        if (saved.Ff8Payload is { Length: > 0 } || saved.Ff8GuestsInFf7.Length > 0)
        {
            RequireFf8(options, "This save needs Final Fantasy VIII.");
        }
    }

    internal static string RequireFf8(LaunchOptions options, string reason)
    {
        string location = RecompLauncherEnvironment.IsActive ? "Easy Setup" : "the launcher";
        string menuMessage = $"{reason} Set its folder in {location} and restart.";
        string help = RecompLauncherEnvironment.IsActive
            ? "Select the English Final Fantasy VIII folder in RecompLauncher’s Easy Setup and restart."
            : "Select the English Final Fantasy VIII folder in the launcher or pass --game-dir and restart.";
        if (!Directory.Exists(options.GameDirectory))
        {
            throw new GameSetupException($"{reason} {help}", menuMessage: menuMessage);
        }
        try
        {
            using IResourceSource source = GameDataSourceFactory.Open(options.GameDirectory, null, options.ResourceLanguage);
            ResourceService resources = new(source, options.ResourceLanguage);
            _ = GameDataResources.RequireNativeRuntimeProfile(resources);
            if (source.Find(new ResourceKey("field/mapdata/maplist")) is null || source.Find(new ResourceKey("menu/icon.tex")) is null)
            {
                throw new InvalidDataException("The selected Final Fantasy VIII installation is missing field or menu data.");
            }
            return options.GameDirectory;
        }
        catch (Exception exception) when (IsInstallationError(exception))
        {
            throw new GameSetupException($"{reason} {help}\n\n{exception.Message}", exception, menuMessage);
        }
    }

    internal static bool IsInstallationError(Exception exception)
    {
        return exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or NotImplementedException or ArgumentException;
    }
}
