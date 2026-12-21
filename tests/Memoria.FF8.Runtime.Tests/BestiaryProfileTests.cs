using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class BestiaryProfileTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "Memoria-Bestiary-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void EachDefeatedEnemyCountsAndOtherFactsAreRecordedOnce()
    {
        BestiaryProfile profile = new();
        BestiaryBattleObservation battle = new()
        {
            Encountered = [28, 40],
            Scanned = [40],
            Defeated = [28, 28, 28],
            Mugged = [28],
            Draws = [new(28, 1), new(28, 4)]
        };

        Assert.True(profile.Record(battle));
        Assert.True(profile.Record(battle));

        BestiaryEnemyProgress biteBug = profile.Find(28)!;
        Assert.True(biteBug.Encountered);
        Assert.False(biteBug.Scanned);
        Assert.Equal(6, biteBug.Defeats);
        Assert.True(biteBug.Mugged);
        Assert.Equal([1, 4], biteBug.DrawnMagic);
        BestiaryEnemyProgress scanned = profile.Find(40)!;
        Assert.True(scanned is { Encountered: true, Scanned: true, Defeats: 0, Mugged: false });
        Assert.Empty(scanned.DrawnMagic);
    }

    [Fact]
    public void RepeatingKnownFactsReportsNoChange()
    {
        BestiaryProfile profile = new();
        BestiaryBattleObservation seen = new() { Encountered = [28], Scanned = [28], Mugged = [28], Draws = [new(28, 1)] };
        Assert.True(profile.Record(seen));
        Assert.False(profile.Record(seen));
        Assert.False(profile.Record(new()));
    }

    [Fact]
    public void ProgressWithoutAnEncounterStillCreatesTheEntry()
    {
        BestiaryProfile profile = new();
        Assert.True(profile.Record(new() { Defeated = [55] }));
        Assert.True(profile.Find(55) is { Encountered: true, Defeats: 1 });
        Assert.Null(profile.Find(28));
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(1000, 1)]
    [InlineData(28, 0)]
    [InlineData(28, 64)]
    public void InvalidModelsAndMagicAreRejected(int model, int magic)
    {
        BestiaryProfile profile = new();
        Assert.Throws<InvalidDataException>(() => profile.Record(new() { Draws = [new(model, magic)] }));
        Assert.Empty(profile.Enemies);
    }

    [Fact]
    public void CopyDoesNotShareProgress()
    {
        BestiaryProfile profile = new();
        profile.Record(new() { Defeated = [28], Draws = [new(28, 1)] });
        BestiaryProfile copy = profile.Copy();
        copy.Record(new() { Defeated = [28], Draws = [new(28, 2)] });
        Assert.Equal(1, profile.Find(28)!.Defeats);
        Assert.Equal([1], profile.Find(28)!.DrawnMagic);
        Assert.Equal(2, copy.Find(28)!.Defeats);
    }

    [Fact]
    public void RepositoryRoundTripsTheProfile()
    {
        string path = Path.Combine(root, "bestiary.json");
        BestiaryProfile profile = new();
        profile.Record(new() { Encountered = [28, 40], Scanned = [40], Defeated = [28, 28], Mugged = [28], Draws = [new(28, 1)] });
        using (FileBestiaryRepository repository = new(path))
        {
            Assert.Empty(repository.Load().Enemies);
            repository.Save(profile);
        }
        using (FileBestiaryRepository repository = new(path))
        {
            BestiaryProfile loaded = repository.Load();
            Assert.Equal([28, 40], loaded.Enemies.Keys);
            Assert.True(loaded.Find(28) is { Encountered: true, Scanned: false, Defeats: 2, Mugged: true });
            Assert.Equal([1], loaded.Find(28)!.DrawnMagic);
            Assert.True(loaded.Find(40) is { Scanned: true, Defeats: 0 });
        }
        Assert.False(File.Exists(path + ".pending"));
    }

    [Fact]
    public void RepositoryRejectsAnInvalidFile()
    {
        string path = Path.Combine(root, "bestiary.json");
        Directory.CreateDirectory(root);
        File.WriteAllText(path, """{"SchemaVersion":1,"Enemies":{"28":{"Defeats":-1}}}""");
        using FileBestiaryRepository repository = new(path);
        Assert.Throws<InvalidDataException>(() => repository.Load());
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
