using Memoria.FF8.Assets;

namespace Memoria.FF8.Mods.Tests;

public sealed class EnemyOpcodeReviewTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ff8-enemy-ai-").FullName;

    [Fact]
    public void ReusesBothOutcomesAndRetriesIncompleteOrDamagedEntries()
    {
        EnemyOpcodeReview review = new(root, "en", root);
        string clean = new('A', 64);
        string affected = new('B', 64);
        EnemyOpcodeReview.Match hit = new("c0m042.dat", "Probe", 1, 2);
        Assert.Throws<InvalidDataException>(() => review.GetOrScan(clean, () => throw new InvalidDataException()));
        Assert.Null(review.GetOrScan(clean, () => null));
        Assert.Equal(hit, review.GetOrScan(affected, () => hit));
        Assert.Null(review.GetOrScan(clean, UnexpectedScan));
        EnemyOpcodeReview restarted = new(root, "en", root);
        Assert.Null(restarted.GetOrScan(clean, UnexpectedScan));
        Assert.Equal(hit, restarted.GetOrScan(affected, UnexpectedScan));

        File.WriteAllText(Assert.Single(Directory.GetFiles(root)), "[{");
        Assert.Equal(hit, new EnemyOpcodeReview(root, "en", root).GetOrScan(affected, () => hit));

        static EnemyOpcodeReview.Match? UnexpectedScan() => throw new InvalidOperationException("The selected scripts have already been checked.");
    }

    [Fact]
    public void SelectionTracksArchiveMembersPriorityAndContentWithoutExtractingVerifiedArchives()
    {
        WriteBattleArchive(root);
        ModPackage parent = new("parent", "Parent", ModFormat.Junction, true, true, ModEffectiveStatus.Active, root)
        {
            JunctionArchiveSha256 = new('A', 64)
        };
        ModPackage overlay = parent with { Id = "overlay", JunctionArchiveSha256 = null };
        UnusedEnemyOpcode check = new(new string('F', 64), 34);
        EnemyOpcodeReview review = new(root, "en", root);
        const string path = "direct/battle/c0m042.dat.chunk.8";
        ModFile member = FromArchive("A", 1);
        ModFile loose = new(overlay.Id, ModFormat.Junction, path, 1, () => Script(0));
        Assert.True(JunctionEncodedResources.IsEnemyFile(member));
        Assert.False(JunctionEncodedResources.IsEnemyFile(new(overlay.Id, ModFormat.Junction, "direct/main/kernel.bin", 1, () => [])));
        string initial = Key(parent, member, loose);
        Assert.Equal(initial, Key(parent, FromArchive("A", 42), loose));
        Assert.NotEqual(initial, Key(parent, FromArchive("B", 1), loose));
        Assert.NotEqual(initial, Key(parent, loose, member));
        Assert.NotEqual(initial, Key(parent with { JunctionArchiveSha256 = new('B', 64) }, member, loose));
        Assert.NotEqual(initial, Key(parent, member, new ModFile(overlay.Id, ModFormat.Junction, path, 1, () => Script(34))));
        string battle = Path.Combine(root, "Data", "lang-en", "battle.fs");
        DateTime modified = File.GetLastWriteTimeUtc(battle);
        byte[] replacement = File.ReadAllBytes(battle);
        replacement[^1]++;
        File.WriteAllBytes(battle, replacement);
        File.SetLastWriteTimeUtc(battle, modified);
        review = new(root, "en", root);
        Assert.NotEqual(initial, Key(parent, member, loose));

        ModFile FromArchive(string folder, long revision) => new(parent.Id, ModFormat.Junction, path, revision, () => throw new InvalidOperationException("Unexpected extraction.")) { JunctionMember = folder + "/" + path };
        string Key(ModPackage owner, params ModFile[] files) => review.SelectionKey(root, check, owner, new(1, [owner, overlay], files));
    }

    [Fact]
    public void IgnoresShadowedAndUnselectedArchiveMembers()
    {
        ModFile full = Candidate("parent", "battle/c0m042.dat");
        ModFile localized = Candidate("parent", "direct/lang-en/battle/c0m042.dat.chunk.8");
        ModFile neutral = Candidate("parent", "battle/c0m042.dat.chunk.8");
        ModFile wrongLanguage = Candidate("parent", "direct/lang-fr/battle/c0m042.dat.chunk.7");
        ModFile shadowed = Candidate("other", "battle/c0m042.dat.chunk.7");
        ModFile lower = Candidate("other", "battle/c0m042.dat");
        ModFile[] selected = JunctionEncodedResources.SelectEnemyFiles([full, neutral, localized, wrongLanguage, shadowed, lower], "en");
        Assert.Equal([full, localized], selected);

        static ModFile Candidate(string id, string path) => new(id, ModFormat.Junction, path, 1, () => throw new InvalidOperationException("Unexpected extraction."));
    }

    internal static void WriteBattleArchive(string root)
    {
        string directory = Directory.CreateDirectory(Path.Combine(root, "Data", "lang-en")).FullName;
        byte[][] sections = Enumerable.Range(0, 11).Select(_ => new byte[4]).ToArray();
        sections[6] = new byte[380];
        NativeTextEncoding.Create("en").GetBytes("Probe").CopyTo(sections[6], 0);
        sections[7] = Script(0);
        byte[] dat = JunctionBattleDatChunkTests.Dat(sections);
        File.WriteAllBytes(Path.Combine(directory, "battle.fs"), dat);
        File.WriteAllText(Path.Combine(directory, "battle.fl"), "c:\\ff8\\data\\eng\\battle\\c0m042.dat\r\n");
        using BinaryWriter writer = new(File.Create(Path.Combine(directory, "battle.fi")));
        writer.Write(dat.Length);
        writer.Write(0);
        writer.Write(0);
    }

    internal static byte[] Script(byte opcode)
    {
        using MemoryStream data = new();
        using BinaryWriter writer = new(data);
        foreach (int value in new[] { 3, 16, 44, 44, 20, 21, 25, 26, 27 })
        {
            writer.Write(value);
        }
        writer.Write(new byte[] { 0, 1, 34, opcode, 0, 0, 0, 0 });
        return data.ToArray();
    }

    public void Dispose()
    {
        Directory.Delete(root, true);
    }
}
