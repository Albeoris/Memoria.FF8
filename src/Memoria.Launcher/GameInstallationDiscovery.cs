using Memoria.FF8.Platform;
using System.Security;
using Albeoris.Games.SteamLibrary;
using Memoria.FF8.Resources;
using Microsoft.Win32;

namespace Memoria.Launcher;

internal enum LauncherGame
{
    Ff8,
    Ff7,
    Ff9
}

internal static class GameInstallationDiscovery
{
    public static IReadOnlyList<GameInstallation> Find(Action<string> report, CancellationToken cancellationToken = default, LauncherGame game = LauncherGame.Ff8)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] roots = OperatingSystem.IsMacOS()
                ? [Path.Combine(home, "Library", "Application Support", "Steam")]
                : [Path.Combine(home, ".steam", "steam"), Path.Combine(home, ".local", "share", "Steam"), Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam")];
            return FindSteamInstallations(roots, report, cancellationToken, game);
        }
        // Same release IDs and classic registry locations as the FF8 Toolset installation sources.
        (RegistryHive Hive, string Key)[] classicLocations =
        [
            (RegistryHive.LocalMachine, @"SOFTWARE\Square Soft, Inc\FINAL FANTASY VIII.00"),
            (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Square Soft, Inc\FINAL FANTASY VIII.00"),
            (RegistryHive.CurrentUser, @"VirtualStore\Machine\SOFTWARE\Square Soft, Inc\FINAL FANTASY VIII.00"),
            (RegistryHive.CurrentUser, @"VirtualStore\Machine\SOFTWARE\Wow6432Node\Square Soft, Inc\FINAL FANTASY VIII.00"),
            (RegistryHive.ClassesRoot, @"VirtualStore\MACHINE\SOFTWARE\Wow6432Node\Square Soft, Inc\FINAL FANTASY VIII.00"),
            (RegistryHive.CurrentUser, @"Software\Classes\VirtualStore\MACHINE\SOFTWARE\Wow6432Node\Square Soft, Inc\FINAL FANTASY VIII.00")
        ];

        List<GameInstallation> result = [];
        foreach ((RegistryHive hive, string path) in game != LauncherGame.Ff8 ? [] : classicLocations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
                using RegistryKey? key = baseKey.OpenSubKey(path);
                if (key?.GetValue("AppPath") is string directory)
                {
                    result.Add(new GameInstallation(directory, "PC (2000)"));
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or SecurityException or UnauthorizedAccessException)
            {
                report(Ui.Get("Core.InspectClassicError", exception.Message));
            }
        }
        try
        {
            SteamLibraryAccessor? steam = SteamLibraryAccessor.FindInstalled();
            if (steam is not null)
            {
                AddSteamInstallations(steam, result, report, cancellationToken, game);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or SecurityException or UnauthorizedAccessException or FormatException or InvalidOperationException)
        {
            report(Ui.Get("Core.InspectSteamError", exception.Message));
        }
        if (game != LauncherGame.Ff8)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return GameInstallationSelection.Order(null, result);
        }
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using RegistryKey? key = baseKey.OpenSubKey(@"SOFTWARE\GOG.com\Games\1086370078");
            if (key?.GetValue("gameID") is string productId && productId == "1086370078" && key.GetValue("path") is string directory && GameInstallationSelection.Normalize(directory) is string normalized)
            {
                GamePlatformContext context = GamePlatformContextResolver.Resolve(normalized);
                if (context.Provider == GameDistributionProvider.Gog && context.ProductId == productId)
                {
                    result.Add(new GameInstallation(normalized, "GOG Remastered (2019)"));
                }
                else
                {
                    report(Ui.Get("Core.GogMetadataError"));
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or SecurityException or UnauthorizedAccessException)
        {
            report(Ui.Get("Core.InspectGogError", exception.Message));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    internal static IReadOnlyList<GameInstallation> FindSteamInstallations(IEnumerable<string> roots, Action<string> report, CancellationToken cancellationToken = default, LauncherGame game = LauncherGame.Ff8)
    {
        List<GameInstallation> result = [];
        foreach (string root in roots.Distinct(LauncherCapabilities.PathComparer))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(root))
            {
                continue;
            }
            try
            {
                SteamLibraryAccessor steam = new(root);
                AddSteamInstallations(steam, result, report, cancellationToken, game);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or SecurityException or UnauthorizedAccessException or FormatException or InvalidOperationException)
            {
                report(Ui.Get("Core.InspectSteamLibraryError", exception.Message));
            }
        }
        return GameInstallationSelection.Order(null, result);
    }

    private static void AddSteamInstallations(SteamLibraryAccessor steam, List<GameInstallation> result, Action<string> report, CancellationToken cancellationToken, LauncherGame game)
    {
        (uint AppId, string Release)[] releases = game switch
        {
            LauncherGame.Ff8 => [(39150u, "Steam (2013)"), (1026680u, "Steam Remastered (2019)")],
            LauncherGame.Ff7 => GameStorefrontProduct.Ff7Steam.Select(product => (product.SteamAppId, product.DisplayLabel)).ToArray(),
            LauncherGame.Ff9 => [(377840u, "Steam (2016)")],
            _ => throw new ArgumentOutOfRangeException(nameof(game))
        };
        foreach ((uint appId, string release) in releases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var application = steam.FindApplicationById(appId);
                if (application is not null && Directory.Exists(application.InstallationDirectoryPath))
                {
                    result.Add(new GameInstallation(application.InstallationDirectoryPath, release));
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or SecurityException or UnauthorizedAccessException or FormatException or InvalidOperationException)
            {
                report(Ui.Get("Core.InspectReleaseError", release, exception.Message));
            }
        }
    }
}
