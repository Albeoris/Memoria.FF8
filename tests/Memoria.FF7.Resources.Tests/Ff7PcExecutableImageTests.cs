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
            Assert.Contains("ff7/resources/ff7_1.02/ff7_en", failure.Message);
            Assert.Contains("3837340", failure.Message);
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
