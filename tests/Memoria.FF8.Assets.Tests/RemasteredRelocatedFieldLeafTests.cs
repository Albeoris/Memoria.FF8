using System.Buffers.Binary;
using System.Text;
using Albeoris.Games.FF8.FlArchives;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class RemasteredRelocatedFieldLeafTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData("snapshot")]
    [InlineData("prefix")]
    [InlineData("metadata")]
    [InlineData("color")]
    public void FirstMrtReadAndReopenAfterEvictionShareTheValidatedColorNormalization(string first)
    {
        using Corpus corpus = new();
        using (IFlArchive raw = FlArchive.Open(new MemoryStream(corpus.Room.Fl), new MemoryStream(corpus.Room.Fi), new MemoryStream(corpus.Room.Fs), false, FlArchiveRepresentation.Files))
        {
            InvalidDataException failure = Assert.Throws<InvalidDataException>(() => raw.Entries.Single(entry => entry.RelativePath == "room.mrt").OpenForRead());
            Assert.Contains("5. Desired: 8", failure.Message);
        }
        using RemasteredGameDataSource source = new(corpus.Directory);
        ResourceService resources = new(source);
        ResourceKey mrt = new("field/room/room.mrt");
        if (first == "prefix")
        {
            Assert.Equal(new byte[8], source.ReadPrefix(mrt, 8)!.Bytes);
        }
        else if (first == "metadata")
        {
            Assert.Equal("room.mrt", ((IGameArchiveMetadata)source).FindMemberPath("field/room", "room.mrt"));
        }
        else if (first == "color")
        {
            Assert.Equal("def\0\0"u8.ToArray(), resources.Read(new("field/room/room.pcb"))[..5]);
        }
        Assert.Equal(new byte[8], resources.Read(mrt));
        Assert.Equal(1, source.ArchiveCacheUsage.Opens);
        Assert.Equal("def\0\0"u8.ToArray(), resources.Read(new("field/room/room.pcb"))[..5]);
        ResourceContent selected = resources.Get(mrt);
        using Stream held = selected.OpenRead();
        for (int index = 0; index < 4; index++)
        {
            Assert.NotEmpty(((IGameArchiveMetadata)source).ListMemberPaths($"field/other{index}"));
        }
        Assert.Equal(5, source.ArchiveCacheUsage.Opens);
        Assert.Equal(new byte[8], resources.Read(mrt));
        Assert.Equal(6, source.ArchiveCacheUsage.Opens);
        source.Dispose();
        byte[] retained = new byte[8];
        held.ReadExactly(retained);
        Assert.Equal(new byte[8], retained);
        Assert.Equal((uint)5, BinaryPrimitives.ReadUInt32LittleEndian(corpus.Room.Fi.AsSpan(3 * 12 + 4)));
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData("marker")]
    [InlineData("locale")]
    [InlineData("overlap")]
    [InlineData("gap")]
    public void UnprovedLayoutsStillRejectTheOverlappingMrt(string invalid)
    {
        using Corpus corpus = new(invalid);
        using RemasteredGameDataSource source = new(corpus.Directory);
        ResourceService resources = new(source);
        Assert.Throws<InvalidDataException>(() => resources.Read(new("field/room/room.mrt")));
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void OrdinaryColdColorAndMrtReadsKeepTheStreamingLeafRoute()
    {
        using Corpus corpus = new("normal");
        using RemasteredGameDataSource source = new(corpus.Directory);
        ResourceService resources = new(source);
        Assert.Equal(new byte[8], resources.Read(new("field/room/room.mrt")));
        Assert.Equal("def\0\0"u8.ToArray(), resources.Read(new("field/room/room.pcb"))[..5]);
        Assert.Equal("def\0\0"u8.ToArray(), source.ReadPrefix(new("field/room/room.pcb"), 5)!.Bytes);
        Assert.Equal(0, source.ArchiveCacheUsage.Opens);
        Assert.Equal(0, source.ArchiveCacheUsage.ContentBytesRead);
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void LargeOrderedDisjointIndexSkipsListingAllocation()
    {
        byte[] metrics = new byte[20000 * 12];
        for (int row = 0; row < 20000; row++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(metrics.AsSpan(row * 12), 4);
            BinaryPrimitives.WriteUInt32LittleEndian(metrics.AsSpan(row * 12 + 4), (uint)(row * 4));
        }
        byte[] listing = Encoding.ASCII.GetBytes("not a field listing");
        Assert.False(RemasteredFieldArchiveMetrics.MayRequireRelocatedColors("room", listing, metrics, 80000));
        long start = GC.GetAllocatedBytesForCurrentThread();
        bool candidate = false;
        for (int repeat = 0; repeat < 8; repeat++)
        {
            candidate |= RemasteredFieldArchiveMetrics.MayRequireRelocatedColors("room", listing, metrics, 80000);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.False(candidate);
        Assert.True(allocated <= 1024, $"Disjoint index classification allocated {allocated} bytes.");
    }

    [Fact]
    public void InstalledMountedPanelReadsMrtBeforeAnyColorDiscovery()
    {
        string directory = TestResources.GameDirectory;
        string[] paths = new[] { ".fl", ".fi", ".fs" }.Select(extension => Path.Combine(directory, "DEMASTER_EXP", "data", "field" + extension)).ToArray();
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")) && paths.All(File.Exists), "Select installed Remastered external field archives.");
        using RemasteredGameDataSource source = new(directory);
        source.PrepareLooseData(paths.Select(path => new RemasteredLooseDataFile("data/" + Path.GetFileName(path), "selected-external-field", 1, () => File.OpenRead(path))));
        ResourceService resources = new(source);
        byte[] mrt = resources.Read(new("field/ewpanel1/ewpanel1.mrt"));
        Assert.Equal(new byte[8], mrt);
        byte[] colors = resources.Read(new("field/ewpanel1/ewpanel1.pcb"));
        Assert.Equal(16, colors.Length);
        Assert.Equal("def\0\0"u8.ToArray(), colors[..5]);
        Assert.Equal(mrt, source.ReadPrefix(new("field/ewpanel1/ewpanel1.mrt"), 8)!.Bytes);
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void ClassicDoesNotApplyRemasteredRepackingRules()
    {
        using Corpus corpus = new();
        using ClassicGameDataSource source = new(corpus.Directory);
        ResourceService resources = new(source);
        Assert.Throws<InvalidDataException>(() => resources.Read(new("field/room/room.mrt")));
    }

    private sealed class Corpus : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "Memoria.RelocatedFieldLeaf.Tests", Guid.NewGuid().ToString("N"));
        public (byte[] Fl, byte[] Fi, byte[] Fs) Room { get; }

        public Corpus(string? invalid = null)
        {
            System.IO.Directory.CreateDirectory(Directory);
            string[] names = ["room.mrt", "room_fr.msd", invalid == "locale" ? "room_english.msd" : "room_en.msd", "room.pcb", "room.pmd", "room.extra"];
            byte[] listing = Encoding.ASCII.GetBytes(string.Join("\r\n", names.Select(name => FlArchive.InternalPathPrefix + name)));
            byte[] metrics = new byte[names.Length * 12];
            byte[] content = new byte[36];
            Set(0, 8, 0);
            Set(1, 0, 5);
            Set(2, 4, 8);
            Set(3, 16, invalid == "normal" ? 12u : 5u);
            Set(4, 4, invalid == "gap" ? 29u : 28u);
            Set(5, invalid == "overlap" ? 1u : 0u, invalid == "overlap" ? 24u : 36u);
            if (invalid != "marker")
            {
                "def\0\0"u8.CopyTo(content.AsSpan(12));
            }
            Room = (listing, metrics, content);
            List<(string Name, byte[] Data)> parts = [("room.fl", listing), ("room.fi", metrics), ("room.fs", content)];
            for (int index = 0; index < 4; index++)
            {
                var other = Archive(($"other{index}.bin", new byte[] { 1 }));
                parts.Add(($"other{index}.fl", other.Fl));
                parts.Add(($"other{index}.fi", other.Fi));
                parts.Add(($"other{index}.fs", other.Fs));
            }
            var field = Archive(parts.ToArray());
            GameDataSourceLanguageTests.WriteZzz(Path.Combine(Directory, "main.zzz"), ("data/field.fl", field.Fl), ("data/field.fi", field.Fi), ("data/field.fs", field.Fs));
            GameDataSourceLanguageTests.WriteZzz(Path.Combine(Directory, "other.zzz"));
            string classic = Path.Combine(Directory, "Data", "lang-en");
            System.IO.Directory.CreateDirectory(classic);
            File.WriteAllBytes(Path.Combine(classic, "field.fl"), field.Fl);
            File.WriteAllBytes(Path.Combine(classic, "field.fi"), field.Fi);
            File.WriteAllBytes(Path.Combine(classic, "field.fs"), field.Fs);

            void Set(int row, uint size, uint offset)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(metrics.AsSpan(row * 12), size);
                BinaryPrimitives.WriteUInt32LittleEndian(metrics.AsSpan(row * 12 + 4), offset);
            }
        }

        public void Dispose() => System.IO.Directory.Delete(Directory, true);
    }

    private static (byte[] Fl, byte[] Fi, byte[] Fs) Archive(params (string Name, byte[] Data)[] entries)
    {
        using MemoryStream listing = new();
        using MemoryStream metrics = new();
        using MemoryStream content = new();
        using BinaryWriter writer = new(metrics, Encoding.ASCII, true);
        foreach ((string name, byte[] bytes) in entries)
        {
            listing.Write(Encoding.ASCII.GetBytes(FlArchive.InternalPathPrefix + name + "\r\n"));
            writer.Write((uint)bytes.Length);
            writer.Write((uint)content.Position);
            writer.Write(0);
            content.Write(bytes);
        }
        return (listing.ToArray(), metrics.ToArray(), content.ToArray());
    }
}
