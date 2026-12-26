using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9CommandTests
{
    [Fact]
    public void BackgroundResumeRetainsTheSavedScriptLanguageAndAdvancesTheSameSession()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        string first = Path.Combine(directory.FullName, "start.sav");
        string second = Path.Combine(directory.FullName, "next.sav");
        try
        {
            Assert.Equal(0, Ff9Command.Play(["--game-dir", path, "--language", "fr", "--max-steps", "12", "--output", first], headless: true));
            byte[] original = File.ReadAllBytes(first);
            Assert.Equal(0, Ff9Command.Play(["--game-dir", path, "--resume", first, "--max-steps", "7", "--output", second], headless: true));
            Assert.Equal(original, File.ReadAllBytes(first));

            using Ff9Resources resources = new(path, "FR");
            Ff9Session session = Ff9Session.Restore(resources, File.ReadAllBytes(second));
            Assert.Equal(19, session.Progress.Ticks);
            Assert.Throws<InvalidDataException>(() => Ff9Command.Play(["--game-dir", path, "--resume", first, "--language", "US", "--max-steps", "1"], headless: true));
            Assert.Throws<ArgumentException>(() => Ff9Command.Play(["--game-dir", path, "--resume", first, "--output", first, "--max-steps", "1"], headless: true));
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
