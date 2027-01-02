using System.Buffers.Binary;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Platform.Tests;

public sealed class PlatformTests
{
    [Theory]
    [InlineData(HostPlatform.Windows)]
    [InlineData(HostPlatform.Linux)]
    [InlineData(HostPlatform.MacOS)]
    public void RecompLauncherStorageKeepsWritablePathsUnderManagedData(HostPlatform platform)
    {
        string home = Path.GetFullPath("recomp fixture");
        string root = Path.Combine(home, "install", "recompdata");
        ApplicationPaths paths = ApplicationPaths.Resolve(platform, home, home, variable => variable == "RECOMPLAUNCHER_DATA" ? root : null);
        Assert.Equal(Path.Combine(root, "config", "launcher.json"), paths.LauncherSettings);
        Assert.Equal(Path.Combine(root, "saves"), paths.Saves);
        Assert.Equal(Path.Combine(root, "cache"), paths.Cache);
        Assert.Equal(Path.Combine(root, "logs"), paths.Logs);
        Assert.Equal(Path.Combine(root, "checkpoint.json"), paths.DefaultCheckpoint);
        LauncherSettings settings = new() { ModLocation = ModInstallationLocation.Game };
        ModDirectories mods = ApplicationInstallation.ResolveModDirectories(Path.Combine(home, "install"), Path.Combine(home, "game"), paths, settings, platform);
        Assert.Equal(Path.Combine(root, "Mods"), mods.Primary);
        Assert.Equal([mods.Primary], mods.Discovery);
        Assert.Equal(mods.Primary, mods.LegacyDefault);
        Assert.Equal(Path.Combine(paths.Configuration, "Mods"), mods.Preferences);
    }

    [Fact]
    public void RecompLauncherStorageRejectsARelativeDataDirectory()
    {
        string home = Path.GetFullPath("recomp fixture");
        Assert.Throws<ArgumentException>(() => ApplicationPaths.Resolve(HostPlatform.Linux, home, home, variable => variable == "RECOMPLAUNCHER_DATA" ? "relative/recompdata" : null));
    }

    [Fact]
    public void RecompLauncherInlineGameArgumentsSelectBothGamesAndKeepFf7StateRouting()
    {
        string ff8 = Path.GetFullPath("Final Fantasy VIII");
        string ff7 = Path.GetFullPath("Final Fantasy VII");
        string saved = Path.GetFullPath("combined save.ffsave");
        LaunchOptions ff8Options = LaunchOptions.Parse([$"--game-dir={ff8}", $"--game-dir={ff8}"]);
        Assert.Equal(ff8, ff8Options.GameDirectory);
        Assert.False(ff8Options.Ff7Debug);
        LaunchOptions ff7Options = LaunchOptions.Parse([$"--game-dir={ff8}", "--state", saved, $"--ff7-debug={ff7}"]);
        Assert.Equal(ff8, ff7Options.GameDirectory);
        Assert.Equal(ff7, ff7Options.Ff7GameDirectory);
        Assert.True(ff7Options.Ff7Debug);
        Assert.Equal(saved, ff7Options.CrossoverStatePath);
        Assert.Null(ff7Options.StatePath);
    }

    [Fact]
    public void RecompLauncherSteam2013Ff7TileOverridesTheSavedResourceLanguage()
    {
        DirectoryInfo settings = Directory.CreateTempSubdirectory("memoria-launch-");
        try
        {
            string ff8 = Path.GetFullPath("Final Fantasy VIII");
            string ff7 = Path.GetFullPath("Final Fantasy VII");
            string settingsPath = (ApplicationPaths.Current with { Configuration = settings.FullName }).LauncherSettings;
            new LauncherSettings { Ff7ResourceLanguage = "ja" }.Save(settingsPath);
            LaunchOptions options = LaunchOptions.Parse([$"--game-dir={ff8}", $"--ff7-debug={ff7}", "--ff7-resource-language=en", "--settings-dir", settings.FullName]);
            Assert.True(options.Ff7Debug);
            Assert.Equal(ff8, options.GameDirectory);
            Assert.Equal(ff7, options.Ff7GameDirectory);
            Assert.Equal("en", options.Ff7ResourceLanguage);
            Assert.Null(LaunchOptions.Parse(["--settings-dir", settings.FullName, "--ff7-resource-language=auto"]).Ff7ResourceLanguage);
        }
        finally
        {
            settings.Delete(true);
        }
    }

    [Fact]
    public void RecompLauncherInvalidInlineFf7LanguageUsesTheSameValidationAsASeparateValue()
    {
        ArgumentException separate = Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["--ff7-resource-language", "it"]));
        ArgumentException inline = Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["--ff7-resource-language=it"]));
        Assert.Equal(separate.Message, inline.Message);
    }

    [Fact]
    public void NativeLauncherPathResolvesOutsideTheGameBootstrapDirectory()
    {
        string root = Path.GetFullPath("Memoria install");
        Assert.Equal(Path.Combine(root, HostPlatforms.Current.ExecutableName("Memoria.Launcher")), ApplicationInstallation.CreateLauncherStartInfo(root).FileName);
        string bundle = Path.Combine(root, "Memoria.FF8.app");
        Assert.Equal(Path.Combine(bundle, "Contents", "MacOS", "Memoria.Launcher"), Path.GetFullPath(ApplicationInstallation.CreateLauncherStartInfo(bundle).FileName));
    }

    [Fact]
    public void WindowsStorageRetainsReleasedPaths()
    {
        string root = Path.GetTempPath();
        ApplicationPaths paths = ApplicationPaths.Resolve(HostPlatform.Windows, root, root, _ => null);
        Assert.Equal(Path.Combine(root, "Memoria", "FF8", "launcher.json"), paths.LauncherSettings);
        Assert.Equal(Path.Combine(root, "Memoria.FF8", "checkpoint.json"), paths.DefaultCheckpoint);
    }

    [Fact]
    public void LinuxXdgOverridesMustBeAbsoluteAndStorageRolesStaySeparate()
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "xdg"));
        ApplicationPaths paths = ApplicationPaths.Resolve(HostPlatform.Linux, root, root, name => name == "XDG_CONFIG_HOME" ? "relative" : name == "XDG_DATA_HOME" ? Path.Combine(root, "data") : null);
        Assert.Equal(Path.Combine(root, ".config", "Memoria", "FF8"), paths.Configuration);
        Assert.Equal(Path.Combine(root, "data", "Memoria", "FF8", "saves"), paths.Saves);
        Assert.NotEqual(paths.Cache, paths.Logs);
    }

    [Fact]
    public void MacUserDataIsOutsideApplicationBundle()
    {
        string root = Path.GetTempPath();
        ApplicationPaths paths = ApplicationPaths.Resolve(HostPlatform.MacOS, root, root, _ => null);
        Assert.Equal(Path.Combine(root, "Library", "Application Support", "Memoria", "FF8"), paths.Configuration);
        Assert.Equal(Path.Combine(root, "Library", "Caches", "Memoria", "FF8"), paths.Cache);
    }

    [Fact]
    public void ElfRejectsWrongBitnessArchitectureAndOperatingSystem()
    {
        byte[] image = new byte[64];
        "\u007fELF"u8.CopyTo(image);
        image[4] = 2;
        image[5] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(18), 62);
        NativeImage.RequireAbi(new MemoryStream(image), "linux-x64");
        Assert.Throws<BadImageFormatException>(() => NativeImage.RequireAbi(new MemoryStream(image), "osx-x64"));
        image[4] = 1;
        Assert.Throws<BadImageFormatException>(() => NativeImage.RequireAbi(new MemoryStream(image), "linux-x64"));
        image[4] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(18), 183);
        Assert.Throws<BadImageFormatException>(() => NativeImage.RequireAbi(new MemoryStream(image), "linux-x64"));
    }

    [Fact]
    public void MacUniversalRequiresActualContainedX64Slice()
    {
        byte[] image = new byte[96];
        BinaryPrimitives.WriteUInt32BigEndian(image, 0xcafebabe);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(8), 0x01000007);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(16), 64);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(20), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(64), 0xfeedfacf);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(68), 0x01000007);
        NativeImage.RequireAbi(new MemoryStream(image), "osx-x64");
        image[68] = 12;
        Assert.Throws<BadImageFormatException>(() => NativeImage.RequireAbi(new MemoryStream(image), "osx-x64"));
    }

    [Fact]
    public void MacArm64RequiresAnArm64SliceAndRejectsIntelOnlyImages()
    {
        byte[] thin = new byte[64];
        BinaryPrimitives.WriteUInt32LittleEndian(thin, 0xfeedfacf);
        BinaryPrimitives.WriteUInt32LittleEndian(thin.AsSpan(4), 0x0100000c);
        NativeImage.RequireAbi(new MemoryStream(thin), "osx-arm64");
        Assert.Throws<BadImageFormatException>(() => NativeImage.RequireAbi(new MemoryStream(thin), "osx-x64"));
        BinaryPrimitives.WriteUInt32LittleEndian(thin.AsSpan(4), 0x01000007);
        Assert.Throws<BadImageFormatException>(() => NativeImage.RequireAbi(new MemoryStream(thin), "osx-arm64"));

        byte[] universal = new byte[160];
        BinaryPrimitives.WriteUInt32BigEndian(universal, 0xcafebabe);
        BinaryPrimitives.WriteUInt32BigEndian(universal.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32BigEndian(universal.AsSpan(8), 0x01000007);
        BinaryPrimitives.WriteUInt32BigEndian(universal.AsSpan(16), 64);
        BinaryPrimitives.WriteUInt32BigEndian(universal.AsSpan(20), 32);
        BinaryPrimitives.WriteUInt32BigEndian(universal.AsSpan(28), 0x0100000c);
        BinaryPrimitives.WriteUInt32BigEndian(universal.AsSpan(36), 96);
        BinaryPrimitives.WriteUInt32BigEndian(universal.AsSpan(40), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(universal.AsSpan(64), 0xfeedfacf);
        BinaryPrimitives.WriteUInt32LittleEndian(universal.AsSpan(68), 0x01000007);
        BinaryPrimitives.WriteUInt32LittleEndian(universal.AsSpan(96), 0xfeedfacf);
        BinaryPrimitives.WriteUInt32LittleEndian(universal.AsSpan(100), 0x0100000c);
        NativeImage.RequireAbi(new MemoryStream(universal), "osx-x64");
        NativeImage.RequireAbi(new MemoryStream(universal), "osx-arm64");
        universal[100] = 7;
        Assert.Throws<BadImageFormatException>(() => NativeImage.RequireAbi(new MemoryStream(universal), "osx-arm64"));
    }

    [Fact]
    public void ManagedPortablePeIsNotANativeX86OrX64Dependency()
    {
        using FileStream assembly = File.OpenRead(typeof(PlatformTests).Assembly.Location);
        Assert.Throws<BadImageFormatException>(() => NativeImage.RequireAbi(assembly, "win-x64"));
    }

    [Fact]
    public void CurrentX64AppHostHasTheExpectedOperatingSystemAbi()
    {
        using FileStream host = File.OpenRead(Environment.ProcessPath!);
        NativeImage.RequireAbi(host, HostPlatforms.Current.RuntimeIdentifier());
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("sub/../../outside")]
    [InlineData("sub\\..\\outside")]
    public void DependencyDescriptorsRejectParentTraversal(string path)
    {
        Assert.Throws<InvalidDataException>(() => new NativeDependency("test", "win-x64", path).Resolve(Path.GetTempPath()));
    }
}
