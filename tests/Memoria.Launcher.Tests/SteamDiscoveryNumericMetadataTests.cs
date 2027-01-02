using System.Text;
using Albeoris.Games.SteamLibrary;
using Albeoris.Games.SteamLibrary.Abstractions.Models;

namespace Memoria.Launcher.Tests;

public sealed class SteamDiscoveryNumericMetadataTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "Memoria.SteamDiscovery.Tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("-1")]
    [InlineData("18446744073709551616")]
    [InlineData("unknown")]
    public void InvalidOptionalFolderNumbersDoNotHideEitherGame(string value)
    {
        string secondary = Path.Combine(root, "Secondary");
        string ff8 = WriteInstallation(secondary, 1026680, "FF8 Remastered");
        string ff7 = WriteInstallation(secondary, 3837340, "FF7");
        string steamApps = Path.Combine(root, "steamapps");
        Directory.CreateDirectory(steamApps);
        File.WriteAllText(Path.Combine(steamApps, "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
                "0"
                {
                    "path" "{{EscapePath(root)}}"
                    "contentid" "{{value}}"
                    "totalsize" "{{value}}"
                    "update_clean_bytes_tally" "{{value}}"
                    "time_last_update_verified" "9223372036854775808"
                }
                "1"
                {
                    "path" "{{EscapePath(secondary)}}"
                    "contentid" "18446744073709551615"
                    "apps"
                    {
                        "1026680" "0xFFFFFFFFFFFFFFFF"
                        "3837340" "1"
                    }
                }
            }
            """);

        IReadOnlyList<SteamLibraryFolder> folders = new SteamLibraryAccessor(root).ReadLibraryFolders();
        Assert.Null(folders[0].ContentId);
        Assert.Null(folders[0].TotalSize);
        Assert.Null(folders[0].UpdateCleanBytesTally);
        Assert.Null(folders[0].LastUpdateVerifiedUnixTime);
        Assert.Equal(ulong.MaxValue, folders[1].ContentId);
        Assert.Equal(ulong.MaxValue, folders[1].Applications[1026680]);

        List<string> reports = [];
        Assert.Equal(ff8, Assert.Single(GameInstallationDiscovery.FindSteamInstallations([root], reports.Add, TestContext.Current.CancellationToken)).Directory);
        Assert.Equal(ff7, Assert.Single(GameInstallationDiscovery.FindSteamInstallations([root], reports.Add, TestContext.Current.CancellationToken, LauncherGame.Ff7)).Directory);
        Assert.Empty(reports);
    }

    [Fact]
    public void InvalidApplicationSizeDoesNotHideItsInstallation()
    {
        string game = WriteInstallation(root, 39150, "FF8");
        File.WriteAllText(Path.Combine(root, "steamapps", "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
                "0"
                {
                    "path" "{{EscapePath(root)}}"
                    "apps"
                    {
                        "4294967296" "123"
                        "39150" "-1"
                    }
                }
            }
            """);

        var steam = new SteamLibraryAccessor(root);
        SteamLibraryFolder folder = Assert.Single(steam.ReadLibraryFolders());
        Assert.Equal(new KeyValuePair<uint, ulong>(39150, 0), Assert.Single(folder.Applications));
        Assert.Equal(game, Assert.Single(steam.EnumerateInstalledApplications()).InstallationDirectoryPath);
        List<string> reports = [];
        Assert.Equal(game, Assert.Single(GameInstallationDiscovery.FindSteamInstallations([root], reports.Add, TestContext.Current.CancellationToken)).Directory);
        Assert.Empty(reports);
    }

    [Fact]
    public void InvalidManifestMetadataDoesNotHideTheApplication()
    {
        using MemoryStream input = OpenText("""
            "AppState"
            {
                "appid" "39150"
                "Universe" "1"
                "name" "FF8"
                "installdir" "FF8"
                "StateFlags" "4"
                "LastOwner" "-1"
                "LastPlayed" "-9223372036854775809"
                "AllowOtherDownloadsWhileRunning" "-1"
                "SizeOnDisk" { "unexpected" "value" }
                "BytesDownloaded" "18446744073709551615"
                "BytesToStage" "1.5"
                "InstalledDepots"
                {
                    "1" { "manifest" "18446744073709551616" "size" "12" }
                    "2" { "manifest" "18446744073709551615" "size" "13" }
                }
            }
            """);

        SteamAppManifest manifest = SteamAppManifestParser.Parse(input);
        Assert.Equal(39150u, manifest.Main.AppId);
        Assert.Equal(SteamAppState.FullyInstalled, manifest.Main.State);
        Assert.Null(manifest.Update.LastOwnerId);
        Assert.Null(manifest.Update.LastPlayedUnixTime);
        Assert.Equal(-1L, manifest.Update.AllowOtherDownloadsWhileRunning);
        Assert.Null(manifest.Storage.SizeOnDisk);
        Assert.Equal(ulong.MaxValue, manifest.Storage.BytesDownloaded);
        Assert.Null(manifest.Storage.BytesToStage);
        Assert.Equal(ulong.MaxValue, Assert.Single(manifest.Update.InstalledDepots).Value.ManifestId);
    }

    [Theory]
    [InlineData("4294967296", "1", "appid")]
    [InlineData("39150", "18446744073709551616", "Universe")]
    public void RequiredManifestNumbersReportInvalidData(string appId, string universe, string field)
    {
        using MemoryStream input = OpenText($$"""
            "AppState"
            {
                "appid" "{{appId}}"
                "Universe" "{{universe}}"
                "name" "FF8"
                "installdir" "FF8"
            }
            """);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => SteamAppManifestParser.Parse(input));
        Assert.Contains(field, error.Message, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string WriteInstallation(string library, uint appId, string name)
    {
        string steamApps = Path.Combine(library, "steamapps");
        string game = Path.Combine(steamApps, "common", name);
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(steamApps, $"appmanifest_{appId}.acf"), $$"""
            "AppState"
            {
                "appid" "{{appId}}"
                "Universe" "1"
                "name" "{{name}}"
                "installdir" "{{name}}"
            }
            """);
        return game;
    }

    private static string EscapePath(string path)
    {
        return path.Replace("\\", "\\\\");
    }

    private static MemoryStream OpenText(string text)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(text));
    }
}
