namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7PcExecutableImageTests
{
    [Theory]
    [InlineData("ff7")]
    [InlineData("ff7/workingdir")]
    [InlineData("ff7/workingdir/data")]
    [InlineData("ff7/resources")]
    [InlineData("ff7/resources/ff7_1.02")]
    public void InstalledSubdirectoryResolvesTheSameRuntimeProfile(string subdirectory)
    {
        string? installed = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(installed), "Select original FFVII resources for the executable-image check.");
        Ff7Installation expected = Ff7Installation.Discover(installed!);
        Assert.SkipUnless(expected.Profile == Ff7InstallationProfile.CurrentDigital, "This subdirectory contract applies to the current digital layout.");
        Ff7Installation actual = Ff7Installation.Discover(Path.Combine(expected.RootDirectory, subdirectory) + Path.DirectorySeparatorChar);

        Assert.Equal(expected.RootDirectory, actual.RootDirectory);
        Assert.Equal(expected.DataDirectory, actual.DataDirectory);
        Assert.Equal(expected.Resources, actual.Resources);
        Assert.Equal(Ff7InstallationLayout.SteamWorkingDirectory, actual.Layout);
        Assert.Equal(Ff7PcExecutableData.LoadForPlay(expected).InitialField, Ff7PcExecutableData.LoadForPlay(actual).InitialField);
    }

    [Theory]
    [InlineData("en", "flevel.lgp", "menu_us.lgp", "world_us.lgp")]
    [InlineData("fr", "fflevel.lgp", "menu_fr.lgp", "world_fr.lgp")]
    [InlineData("de", "gflevel.lgp", "menu_gm.lgp", "world_gm.lgp")]
    [InlineData("es", "sflevel.lgp", "menu_sp.lgp", "world_sp.lgp")]
    [InlineData("ja", "jfleve.lgp", "menu_ja.lgp", "world_ja.lgp")]
    public void InstalledResourceLanguageResolvesItsArchivesAndSharedNativeProfile(string language, string field, string menu, string world)
    {
        string? installed = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(installed), "Select original FFVII resources for the executable-image check.");
        Assert.SkipWhen(Ff7Installation.Discover(installed!).Profile == Ff7InstallationProfile.Steam2013English && language != "en", "Steam 2013 supports English only.");
        Assert.Contains(language, Ff7Installation.AvailableLanguages(installed!));
        Ff7Installation actual = Ff7Installation.Discover(installed!, language);

        Assert.Equal(language, actual.Language);
        Assert.Equal(field, Path.GetFileName(actual.GetRequired(Ff7ResourceRole.FieldArchive).Path));
        Assert.Equal(menu, Path.GetFileName(actual.GetRequired(Ff7ResourceRole.MenuArchive).Path));
        Assert.Equal(world, Path.GetFileName(actual.GetRequired(Ff7ResourceRole.WorldArchive).Path));
        Assert.Equal(Path.Combine(actual.DataDirectory, $"lang-{language}", "kernel", "kernel2.bin"), actual.GetRequired(Ff7ResourceRole.Kernel2).Path);
        Assert.Equal(116, Ff7PcExecutableData.LoadForPlay(actual).InitialField);
    }

    [Fact]
    public void ArchivesAloneDoNotMakeAnInstallationPlayable()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-ff7-profile-");
        try
        {
            string field = Directory.CreateDirectory(Path.Combine(temporary.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            File.WriteAllBytes(Path.Combine(temporary.FullName, "ff7_en.exe"), []);

            Ff7Installation installation = Ff7Installation.Discover(temporary.FullName);
            Assert.Equal(Ff7InstallationLayout.ClassicPc, installation.Layout);
            InvalidDataException failure = Assert.Throws<InvalidDataException>(() => Ff7PcExecutableData.Load(installation));
            Assert.Contains("ff7_en.exe", failure.Message);
            Assert.Contains("3837340", failure.Message);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Fact]
    public void Steam2013ProfileIsExplicitAndRejectsUnverifiedImagesAndOtherLanguages()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-ff7-steam-profile-");
        try
        {
            string field = Directory.CreateDirectory(Path.Combine(temporary.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "gflevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(temporary.FullName, "ff7_en.exe"), [0x4D, 0x5A]);
            string kernel = Directory.CreateDirectory(Path.Combine(temporary.FullName, "data", "lang-en", "kernel")).FullName;
            File.WriteAllBytes(Path.Combine(kernel, "KERNEL.BIN"), []);
            File.WriteAllBytes(Path.Combine(kernel, "WINDOW.BIN"), []);
            string world = Directory.CreateDirectory(Path.Combine(temporary.FullName, "data", "wm")).FullName;
            File.WriteAllBytes(Path.Combine(world, "WM0.MAP"), []);
            File.WriteAllBytes(Path.Combine(world, "WM2.MAP"), []);
            File.WriteAllBytes(Path.Combine(world, "WM3.MAP"), []);


            Ff7Installation installation = Ff7Installation.Discover(temporary.FullName);
            Assert.Equal(Ff7InstallationProfile.Steam2013English, installation.Profile);
            Assert.Equal(Ff7InstallationLayout.ClassicPc, installation.Layout);
            Assert.True(installation.HasDigitalDiscMedia);
            Assert.Equal("KERNEL.BIN", Path.GetFileName(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
            Assert.Equal("WINDOW.BIN", Path.GetFileName(installation.GetRequired(Ff7ResourceRole.Window).Path));
            Assert.Equal("WM0.MAP", Path.GetFileName(installation.GetRequired(Ff7ResourceRole.WorldMap0).Path));
            Assert.Equal("WM2.MAP", Path.GetFileName(installation.GetRequired(Ff7ResourceRole.WorldMap2).Path));
            Assert.Equal("WM3.MAP", Path.GetFileName(installation.GetRequired(Ff7ResourceRole.WorldMap3).Path));
            Assert.Empty(Ff7Installation.AvailableLanguages(temporary.FullName));
            Assert.Throws<NotSupportedException>(() => Ff7Installation.Discover(temporary.FullName, "de"));
            Assert.Contains("content hash is unsupported", Assert.Throws<InvalidDataException>(() => Ff7PcExecutableData.LoadForPlay(installation)).Message);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DigitalMusicRequiresTheCompleteOggDirectory(bool current)
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-ff7-digital-music-");
        try
        {
            string data = current ? Path.Combine(temporary.FullName, "ff7", "workingdir", "data") : Path.Combine(temporary.FullName, "data");
            string field = Directory.CreateDirectory(Path.Combine(data, "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            if (!current)
            {
                File.WriteAllBytes(Path.Combine(temporary.FullName, "ff7_en.exe"), []);
            }
            Directory.CreateDirectory(Path.Combine(data, "music"));
            Assert.Throws<InvalidDataException>(() => Ff7Installation.Discover(temporary.FullName).GetRequired(Ff7ResourceRole.Music));
            string music = Directory.CreateDirectory(Path.Combine(data, "music_ogg")).FullName;
            Assert.Equal(music, Ff7Installation.Discover(temporary.FullName).GetRequired(Ff7ResourceRole.Music).Path);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Fact]
    public void InstalledSteam2013UsesVerifiedEnglishTablesAndRejectsOtherLanguages()
    {
        string? installed = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(installed), "Select original FFVII resources for the executable-image check.");
        Ff7Installation installation = Ff7Installation.Discover(installed!, null);
        Assert.SkipUnless(installation.Profile == Ff7InstallationProfile.Steam2013English, "This check requires English Steam 2013.");

        Assert.Equal(["en"], Ff7Installation.AvailableLanguages(installed!));
        Assert.Equal("en", installation.Language);
        Assert.Equal(Ff7InstallationLayout.ClassicPc, installation.Layout);
        Assert.Equal(Path.Combine(installation.DataDirectory, "lang-en", "kernel", "kernel2.bin"), installation.GetRequired(Ff7ResourceRole.Kernel2).Path);
        Ff7PcExecutableData native = Ff7PcExecutableData.LoadForPlay(installation);
        Assert.Equal(116, native.InitialField);
        Assert.Equal(512, native.NativeSinCos.Count);
        Assert.NotEmpty(native.MovieFiles);
        foreach (string language in new[] { "fr", "de", "es", "ja" })
        {
            Assert.Throws<NotSupportedException>(() => Ff7Installation.Discover(installed!, language));
        }
    }

    [Fact]
    public void InstalledSteam2013ImageCannotAdmitWrongLayoutsOrIncompleteLocaleResources()
    {
        string? installed = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(installed), "Select original FFVII resources for the executable-image check.");
        Ff7Installation installation = Ff7Installation.Discover(installed!);
        Assert.SkipUnless(installation.Profile == Ff7InstallationProfile.Steam2013English, "This check requires English Steam 2013.");
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-ff7-steam-image-");
        try
        {
            string imagePath = Path.Combine(temporary.FullName, "ff7_en.exe");
            File.Copy(Path.Combine(installation.RootDirectory, "ff7_en.exe"), imagePath);
            string field = Directory.CreateDirectory(Path.Combine(temporary.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            string kernel = Directory.CreateDirectory(Path.Combine(temporary.FullName, "data", "kernel")).FullName;
            File.WriteAllBytes(Path.Combine(kernel, "kernel.bin"), []);
            File.WriteAllBytes(Path.Combine(kernel, "kernel2.bin"), []);
            Ff7Installation incomplete = Ff7Installation.Discover(temporary.FullName);
            Assert.Throws<InvalidDataException>(() => incomplete.GetRequired(Ff7ResourceRole.Kernel2));
            Assert.Contains(nameof(Ff7ResourceRole.Kernel2), Assert.Throws<InvalidDataException>(() => Ff7PcExecutableData.LoadForPlay(incomplete)).Message);

            string workingDirectory = Directory.CreateDirectory(Path.Combine(temporary.FullName, "ff7", "workingdir")).FullName;
            Directory.Move(Path.Combine(temporary.FullName, "data"), Path.Combine(workingDirectory, "data"));
            string module = Path.Combine(temporary.FullName, "ff7", "resources", "ff7_1.02", "ff7_en");
            Directory.CreateDirectory(Path.GetDirectoryName(module)!);
            File.Copy(imagePath, module);
            Ff7Installation wrongProfile = Ff7Installation.Discover(temporary.FullName);
            Assert.Equal(Ff7InstallationProfile.CurrentDigital, wrongProfile.Profile);
            Assert.Contains("content hash is unsupported", Assert.Throws<InvalidDataException>(() => Ff7PcExecutableData.Load(wrongProfile)).Message);

            Directory.Move(Path.Combine(workingDirectory, "data"), Path.Combine(temporary.FullName, "data"));
            byte[] altered = File.ReadAllBytes(imagePath);
            altered[^1] ^= 1;
            File.WriteAllBytes(imagePath, altered);
            Assert.Contains("content hash is unsupported", Assert.Throws<InvalidDataException>(() => Ff7PcExecutableData.Load(Ff7Installation.Discover(temporary.FullName))).Message);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task VerifiedImageIsSharedByConcurrentReadersAndSurvivesReplacingItsSource()
    {
        string? installed = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(installed), "Select original FFVII resources for the executable-image check.");
        Assert.SkipUnless(Ff7Installation.Discover(installed!).Profile == Ff7InstallationProfile.CurrentDigital, "This image-cache fixture uses the current digital module.");
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-ff7-image-");
        try
        {
            string path = Path.Combine("ff7", "resources", "ff7_1.02", "ff7_en");
            string imagePath = Path.Combine(temporary.FullName, path);
            Directory.CreateDirectory(Path.GetDirectoryName(imagePath)!);
            File.Copy(Path.Combine(installed, path), imagePath);
            string field = Directory.CreateDirectory(Path.Combine(temporary.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);

            Ff7Installation classic = Ff7Installation.Discover(temporary.FullName);
            Assert.Contains("ff7/workingdir/data", Assert.Throws<InvalidDataException>(() => Ff7PcExecutableData.LoadForPlay(classic)).Message);

            string workingDirectory = Directory.CreateDirectory(Path.Combine(temporary.FullName, "ff7", "workingdir")).FullName;
            Directory.Move(Path.Combine(temporary.FullName, "data"), Path.Combine(workingDirectory, "data"));
            Ff7Installation profile = Ff7Installation.Discover(temporary.FullName);
            InvalidDataException incomplete = Assert.Throws<InvalidDataException>(() => Ff7PcExecutableData.LoadForPlay(profile));
            Assert.Contains(nameof(Ff7ResourceRole.WorldMap0), incomplete.Message);
            Assert.Contains(nameof(Ff7ResourceRole.SoundData), incomplete.Message);
            Assert.Contains("Finish installing", incomplete.Message);

            static Ff7BattlePlacement Placement(Ff7Installation installation) => Ff7PcExecutableData.LoadBattlePlacement(installation).Party(0, 3, 0, 0, false);

            CancellationToken stop = TestContext.Current.CancellationToken;
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<Ff7BattlePlacement> placement = Task.Run(async () =>
            {
                await release.Task.WaitAsync(stop);
                return Placement(profile);
            }, stop);
            Task<IReadOnlyList<short[]>> jumps = Task.Run(async () =>
            {
                await release.Task.WaitAsync(stop);
                return Ff7PcExecutableData.LoadBattleJumpDeltas(profile);
            }, stop);
            release.SetResult();
            await Task.WhenAll(placement, jumps);
            Ff7BattlePlacement expectedPlacement = await placement;
            IReadOnlyList<short[]> firstJumps = await jumps;
            short expectedJump = firstJumps[0][0];
            firstJumps[0][0] ^= 1;
            Assert.Equal(expectedJump, Ff7PcExecutableData.LoadBattleJumpDeltas(profile)[0][0]);

            // A new profile must validate its own image even when an existing profile has pinned the old bytes.
            byte[] altered = File.ReadAllBytes(imagePath);
            altered[^1] ^= 1;
            File.WriteAllBytes(imagePath, altered);
            Assert.Contains("content hash is unsupported", Assert.Throws<InvalidDataException>(() => Placement(Ff7Installation.Discover(temporary.FullName))).Message);
            File.WriteAllBytes(imagePath, [0x4D, 0x5A]);
            Assert.Contains("content hash is unsupported", Assert.Throws<InvalidDataException>(() => Placement(Ff7Installation.Discover(temporary.FullName))).Message);
            File.Delete(imagePath);
            Assert.Contains("no supported native execution-data profile", Assert.Throws<InvalidDataException>(() => Placement(Ff7Installation.Discover(temporary.FullName))).Message);

            Assert.Equal(expectedPlacement, Placement(profile));
            Assert.Equal(expectedJump, Ff7PcExecutableData.LoadBattleJumpDeltas(profile)[0][0]);
            Assert.NotEmpty(Ff7PcExecutableData.LoadBattleLimits(profile));
            Assert.NotEmpty(Ff7PcExecutableData.LoadBeatRushReel(profile));
            Assert.NotEmpty(Ff7PcExecutableData.LoadBattleActorModelResources(profile).PlayerHurtActions);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }
}
