using Memoria.FF8.Platform;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9CommandTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ModDiscoveryUsesOnlyTheRequestedRootWhenIsolated(bool headless)
    {
        Ff9Command standard = Ff9Command.Parse(["--game-dir", "."], headless);
        Assert.False(standard.Options.IsolatedMods);
        Assert.Null(standard.Options.ModsDirectory);
        Assert.Null(standard.Options.ModLocations);
        Assert.Throws<ArgumentException>(() => Ff9Command.Parse(["--game-dir", ".", "--isolated-mods"], headless));
        Assert.Throws<ArgumentException>(() => Ff9Command.Parse(["--game-dir", ".", "--mods-dir"], headless));

        string relative = Path.Combine("profile", "..", "selected");
        string root = Path.GetFullPath(relative);
        Ff9Command isolated = Ff9Command.Parse(["--game-dir", ".", "--isolated-mods", "--mods-dir", relative], headless);
        Assert.True(isolated.Options.IsolatedMods);
        Assert.Equal(root, isolated.Options.ModsDirectory);
        ModDirectories locations = Assert.IsType<ModDirectories>(isolated.Options.ModLocations);
        Assert.Equal(root, Assert.Single(locations.Discovery));
        Assert.Equal(root, locations.Primary);
        Assert.Equal(root, locations.Preferences);
        Assert.Equal(root, locations.LegacyDefault);
    }

    [Fact]
    public void ExplicitResumeProtectsItsInputWhileContinueUsesTheQuickSlot()
    {
        string quick = ApplicationPaths.Current.Ff9QuickSave;
        Assert.Throws<ArgumentException>(() => Ff9Command.Parse(["--game-dir", ".", "--resume", quick], false));
        Assert.Throws<ArgumentException>(() => Ff9Command.Parse(["--game-dir", ".", "--resume", "original.ffsave", "--output", Path.Combine("sub", "..", "original.ffsave")], false));
        Assert.Throws<ArgumentException>(() => Ff9Command.Parse(["--game-dir", ".", "--resume", "original.ffsave", "--continue"], false));
        Ff9Command resume = Ff9Command.Parse(["--game-dir", ".", "--continue"], false);
        Assert.False(resume.ShowTitle);
        Assert.Equal(quick, resume.Resume);
        Assert.Null(resume.Options.Ff9ResumePath);
        using Ff9GameStart start = Ff9Command.CreateStart(resume.Options);
        Assert.Equal(quick, start.SavePath);
    }

    [Fact]
    public void InstalledStoryReachesTheEndingAndRemainsCompleteAfterResume()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.Is64BitProcess && Directory.Exists(path), "Select installed FFIX resources and the x64 effect plugin.");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_STORY") == "1", "Enable the full story playthrough.");
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        string[] original = ["--game-dir", path, "--mods-dir", directory.FullName, "--isolated-mods"];
        string ending = Path.Combine(directory.FullName, "ending.sav");
        string resumed = Path.Combine(directory.FullName, "resumed.sav");
        try
        {
            Assert.Equal(0, Ff9Command.Play([.. original, "--language", "US", "--max-steps", "2500000", "--output", ending], headless: true));
            byte[] saved = File.ReadAllBytes(ending);
            using (Ff9Resources resources = new(path, "US"))
            {
                Ff9Session session = Ff9Session.Restore(resources, saved, retainEffectGraphics: false);
                Assert.True(session.GameCompleted, $"Stopped at tick {session.Progress.Ticks} on field {session.Field.Id}, frame {session.State.Frame}.");
                Assert.True(session.Finished);
                Assert.False(session.GameOver);
                Assert.Null(session.Battle);
                Assert.Null(session.State.Movie);
            }
            Assert.Equal(0, Ff9Command.Play([.. original, "--resume", ending, "--max-steps", "1", "--output", resumed], headless: true));
            Assert.Equal(saved, File.ReadAllBytes(resumed));
        }
        finally
        {
            File.Delete(ending);
            File.Delete(resumed);
            directory.Delete();
        }
    }

    [Fact]
    public void BackgroundResumeRetainsTheSavedScriptLanguageAndAdvancesTheSameSession()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        string[] selection = ["--game-dir", path, "--mods-dir", directory.FullName, "--isolated-mods"];
        string first = Path.Combine(directory.FullName, "start.sav");
        string second = Path.Combine(directory.FullName, "next.sav");
        try
        {
            Assert.Equal(0, Ff9Command.Play([.. selection, "--language", "fr", "--max-steps", "12", "--output", first], headless: true));
            byte[] original = File.ReadAllBytes(first);
            Assert.Equal(0, Ff9Command.Play([.. selection, "--resume", first, "--max-steps", "7", "--output", second], headless: true));
            Assert.Equal(original, File.ReadAllBytes(first));

            using Ff9Resources resources = new(path, "FR");
            Ff9Session session = Ff9Session.Restore(resources, File.ReadAllBytes(second));
            Assert.Equal(19, session.Progress.Ticks);
            Assert.Throws<InvalidDataException>(() => Ff9Command.Play([.. selection, "--resume", first, "--language", "US", "--max-steps", "1"], headless: true));
            Assert.Throws<ArgumentException>(() => Ff9Command.Play([.. selection, "--resume", first, "--output", first, "--max-steps", "1"], headless: true));
            Assert.Equal(original, File.ReadAllBytes(first));
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
            directory.Delete();
        }
    }
}
