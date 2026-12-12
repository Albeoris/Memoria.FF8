using System.Text;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class ClassicGameDataSourceConcurrencyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CachedArchiveContentsProvideIndependentOverlappingStreams(bool remastered)
    {
        using Corpus corpus = new();
        corpus.Write("main", ("sysfnt.tdw", [1, 2, 3]), ("namedic.bin", [4, 5, 6]));
        using IResourceSource source = corpus.Open(remastered);
        ResourceContent font = Assert.IsType<ResourceContent>(source.Find(new("main/sysfnt.tdw")));
        ResourceContent dictionary = Assert.IsType<ResourceContent>(source.Find(new("main/namedic.bin")));
        using Stream first = font.OpenRead();
        Assert.Equal(1, first.ReadByte());
        using Stream second = dictionary.OpenRead();
        using Stream repeated = font.OpenRead();
        Assert.Equal(new byte[] { 4, 5, 6 }, ReadRemaining(second));
        Assert.Equal(new byte[] { 1, 2, 3 }, ReadRemaining(repeated));
        Assert.Equal(new byte[] { 2, 3 }, ReadRemaining(first));
    }

    [Fact]
    public void NestedPrefixReadCanOverlapAnOuterArchiveContentStream()
    {
        using Corpus corpus = new();
        ArchiveData nested = Archive(("room.inf", [7, 8, 9, 10]));
        corpus.Write("field", ("other.bin", [1, 2, 3]), ("room.fl", nested.Fl), ("room.fi", nested.Fi), ("room.fs", nested.Fs));
        using ClassicGameDataSource source = new(corpus.Root);
        using Stream other = Assert.IsType<ResourceContent>(source.Find(new("field/other.bin"))).OpenRead();
        Assert.Equal(1, other.ReadByte());
        ResourcePrefix prefix = Assert.IsType<ResourcePrefix>(source.ReadPrefix(new("field/room/room.inf"), 2));
        Assert.Equal(new byte[] { 7, 8 }, prefix.Bytes);
        Assert.Equal(4, prefix.Length);
        Assert.Equal(new byte[] { 2, 3 }, ReadRemaining(other));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullArchiveReadsTransferOneDetachedBufferWithoutStaging(bool remastered)
    {
        using Corpus corpus = new();
        corpus.Write("main", ("namedic.bin", [4, 5, 6]));
        using IResourceSource source = corpus.Open(remastered);
        ResourceService resources = new(source);
        ResourceKey key = new("main/namedic.bin");
        ResourceContent selected = resources.Get(key);
        using Stream retained = selected.OpenRead();
        List<(int Site, long Bytes)> staging = [];
        using (ResourceTrafficTelemetry.BeginScope((site, bytes) => staging.Add((site, bytes))))
        {
            byte[] first = resources.Read(key, out string? provenance);
            Assert.Equal(selected.Provenance, provenance);
            first[2] = 77;
            Assert.Equal(new byte[] { 4, 5, 6 }, resources.Read(key));
        }
        Assert.Empty(staging);
        Assert.Equal(new byte[] { 4, 5, 6 }, ReadRemaining(retained));
        ResourceService replacementResources = new(source);
        replacementResources.Prepare(null, encodedResources: [new EncodedResource(key, "bin", 1, "test-replacement", [9, 8])]).Commit();
        byte[] replacement = replacementResources.Read(key, out string? replacementProvenance);
        Assert.Equal("test-replacement", replacementProvenance);
        replacement[1] = 77;
        Assert.Equal(new byte[] { 9, 8 }, replacementResources.Read(key));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenContentSnapshotSurvivesSourceDisposalButNewOpensAreRejected(bool remastered)
    {
        using Corpus corpus = new();
        corpus.Write("main", ("namedic.bin", [4, 5, 6]));
        using IResourceSource source = corpus.Open(remastered);
        ResourceContent content = Assert.IsType<ResourceContent>(source.Find(new("main/namedic.bin")));
        using Stream stream = content.OpenRead();
        Assert.Equal(4, stream.ReadByte());
        source.Dispose();
        Assert.Equal(new byte[] { 5, 6 }, ReadRemaining(stream));
        Assert.Throws<ObjectDisposedException>(() => content.OpenRead());
        string archivePath = remastered ? Path.Combine(corpus.Root, "main.zzz") : Path.Combine(corpus.Root, "Data", "lang-en", "main.fs");
        using FileStream exclusive = new(archivePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParallelReadersResolveAndReadTheSameArchiveWithoutCrossingPayloads(bool remastered)
    {
        using Corpus corpus = new();
        byte[] font = Enumerable.Repeat((byte)17, 65536).ToArray();
        byte[] dictionary = Enumerable.Repeat((byte)39, 32768).ToArray();
        corpus.Write("main", ("sysfnt.tdw", font), ("namedic.bin", dictionary));
        using IResourceSource source = corpus.Open(remastered);
        using Barrier start = new(8);
        Task[] readers = Enumerable.Range(0, 8).Select(index => Task.Run(() =>
        {
            Assert.True(start.SignalAndWait(TimeSpan.FromSeconds(20)));
            ResourceService resources = new(source);
            for (int iteration = 0; iteration < 20; iteration++)
            {
                bool readFont = (index + iteration) % 2 == 0;
                Assert.Equal(readFont ? font : dictionary, resources.Read(new(readFont ? "main/sysfnt.tdw" : "main/namedic.bin")));
            }
        })).ToArray();
        await Task.WhenAll(readers);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedContentReopensAfterPressureWhileExistingSnapshotStaysIndependent(bool remastered)
    {
        using Corpus corpus = new();
        List<(string, byte[])> members = [];
        for (int room = 0; room < 8; room++)
        {
            byte[] program = [(byte)room, 41, 61];
            ArchiveData nested = remastered ? Archive(($"room{room}_fr.jsm", program), ($"room{room}.jsm", [255])) : Archive(($"room{room}.jsm", program));
            members.Add(($"room{room}.fl", nested.Fl));
            members.Add(($"room{room}.fi", nested.Fi));
            members.Add(($"room{room}.fs", nested.Fs));
        }
        corpus.Write("field", members.ToArray());
        using IResourceSource source = corpus.Open(remastered, "fr");
        var authoring = (ITextureAuthoringResourceSource)source;
        if (source is ClassicGameDataSource classic)
        {
            classic.ConfigureTextureAuthoringCache();
        }
        else
        {
            ((RemasteredGameDataSource)source).ConfigureTextureAuthoringCache();
        }
        ResourceContent original = Assert.IsType<ResourceContent>(source.Find(new("field/room0/room0.jsm")));
        using Stream first = original.OpenRead();
        Assert.Equal(0, first.ReadByte());
        ResourceContent[] others = Enumerable.Range(1, 7).Select(room => Assert.IsType<ResourceContent>(source.Find(new($"field/room{room}/room{room}.jsm")))).ToArray();
        foreach (int room in Enumerable.Range(1, 7))
        {
            Assert.NotEmpty(((IGameArchiveMetadata)source).ListMemberPaths($"field/room{room}"));
        }
        Assert.Equal(4, authoring.RetainedTextureAuthoringArchiveCount);
        authoring.ReleaseTextureAuthoringArchives();
        Assert.Equal(0, authoring.RetainedTextureAuthoringArchiveCount);
        Task[] readers = others.Select((content, index) => Task.Run(() =>
        {
            using Stream stream = content.OpenRead();
            Assert.Equal(new byte[] { (byte)(index + 1), 41, 61 }, ReadRemaining(stream));
        })).ToArray();
        await Task.WhenAll(readers);
        using Stream reopened = original.OpenRead();
        Assert.Equal(new byte[] { 0, 41, 61 }, ReadRemaining(reopened));
        Assert.Equal(new byte[] { 41, 61 }, ReadRemaining(first));
        Assert.Equal(remastered ? 0 : 4, authoring.RetainedTextureAuthoringArchiveCount);
    }

    [Fact]
    public void NestedByteBudgetEvictsBeforeTheArchiveCountLimit()
    {
        using Corpus corpus = new();
        byte[] padding = new byte[33 * 1024 * 1024];
        ArchiveData first = Archive(("first.bin", [11]), ("padding", padding));
        ArchiveData second = Archive(("second.bin", [22]), ("padding", padding));
        corpus.Write("field", ("first.fl", first.Fl), ("first.fi", first.Fi), ("first.fs", first.Fs), ("second.fl", second.Fl), ("second.fi", second.Fi), ("second.fs", second.Fs));
        using ClassicGameDataSource source = new(corpus.Root);
        ResourceContent initial = Assert.IsType<ResourceContent>(source.Find(new("field/first/first.bin")));
        using Stream held = initial.OpenRead();
        ResourceContent next = Assert.IsType<ResourceContent>(source.Find(new("field/second/second.bin")));
        using Stream current = next.OpenRead();

        var pressure = source.ArchiveCacheUsage;
        Assert.Equal(1, pressure.Count);
        Assert.Equal(second.Fl.LongLength + second.Fi.LongLength + second.Fs.LongLength, pressure.Bytes);
        Assert.Equal(2, pressure.Opens);
        Assert.Equal(22, current.ReadByte());
        Assert.Equal(11, held.ReadByte());
        using Stream reopened = initial.OpenRead();
        Assert.Equal(11, reopened.ReadByte());
        Assert.Equal(3, source.ArchiveCacheUsage.Opens);
    }

    private static byte[] ReadRemaining(Stream stream)
    {
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static ArchiveData Archive(params (string Name, byte[] Bytes)[] entries)
    {
        using MemoryStream listing = new();
        using MemoryStream index = new();
        using MemoryStream content = new();
        using BinaryWriter writer = new(index, Encoding.ASCII, true);
        foreach ((string name, byte[] bytes) in entries)
        {
            listing.Write(Encoding.ASCII.GetBytes("c:\\ff8\\data\\" + name.Replace('/', '\\') + "\r\n"));
            writer.Write((uint)bytes.Length);
            writer.Write((uint)content.Position);
            writer.Write(0);
            content.Write(bytes);
        }
        return new(listing.ToArray(), index.ToArray(), content.ToArray());
    }

    private sealed record ArchiveData(byte[] Fl, byte[] Fi, byte[] Fs);

    private sealed class Corpus : IDisposable
    {
        private readonly List<(string Name, byte[] Bytes)> mounted = [];
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "ff8-stream-tests-" + Guid.NewGuid().ToString("N"));

        public Corpus()
        {
            Directory.CreateDirectory(Path.Combine(Root, "Data", "lang-en"));
        }

        public void Write(string family, params (string Name, byte[] Bytes)[] entries)
        {
            ArchiveData archive = Archive(entries);
            string stem = Path.Combine(Root, "Data", "lang-en", family);
            File.WriteAllBytes(stem + ".fl", archive.Fl);
            File.WriteAllBytes(stem + ".fi", archive.Fi);
            File.WriteAllBytes(stem + ".fs", archive.Fs);
            mounted.Add(($"data/lang-en/{family}.fl", archive.Fl));
            mounted.Add(($"data/lang-en/{family}.fi", archive.Fi));
            mounted.Add(($"data/lang-en/{family}.fs", archive.Fs));
        }

        public IResourceSource Open(bool remastered, string language = "en")
        {
            if (!remastered)
            {
                return new ClassicGameDataSource(Root);
            }
            WriteMounted("main.zzz", mounted.Select(entry => (entry.Name.Replace("lang-en", $"lang-{language}"), entry.Bytes)).ToArray());
            WriteMounted("other.zzz", []);
            return new RemasteredGameDataSource(Root, language);
        }

        private void WriteMounted(string name, IReadOnlyList<(string Name, byte[] Bytes)> entries)
        {
            using FileStream file = File.Create(Path.Combine(Root, name));
            using BinaryWriter writer = new(file, Encoding.UTF8, true);
            writer.Write((uint)entries.Count);
            ulong offset = (ulong)(4 + entries.Sum(entry => 16 + Encoding.UTF8.GetByteCount(entry.Name)));
            foreach ((string path, byte[] bytes) in entries)
            {
                byte[] encoded = Encoding.UTF8.GetBytes(path);
                writer.Write((uint)encoded.Length);
                writer.Write(encoded);
                writer.Write(offset);
                writer.Write((uint)bytes.Length);
                offset += (uint)bytes.Length;
            }
            foreach ((string _, byte[] bytes) in entries)
            {
                writer.Write(bytes);
            }
        }

        public void Dispose()
        {
            Directory.Delete(Root, true);
        }
    }
}
