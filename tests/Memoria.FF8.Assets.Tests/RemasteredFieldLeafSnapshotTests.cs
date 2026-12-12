using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Albeoris.Games.FF8.FlArchives;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class RemasteredFieldLeafSnapshotTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "Memoria.FieldLeaf.Tests", Guid.NewGuid().ToString("N"));

    public RemasteredFieldLeafSnapshotTests()
    {
        Directory.CreateDirectory(directory);
        WriteCorpus();
    }

    [Theory]
    [InlineData("en", 1)]
    [InlineData("fr", 2)]
    public void MetadataAndFirstSelectedStreamsDoNotMaterializeTheFieldContainer(string language, byte expected)
    {
        using RemasteredGameDataSource source = new(directory, language);
        ResourceService resources = new(source);
        ResourceKey program = new("field/room/room.jsm");
        ResourceKey walkmesh = new("field/room/room.id");
        ResourceContent selected = resources.Get(program);
        Assert.Equal("jsm", selected.Format);
        Assert.Equal(1, selected.Revision);
        Assert.Equal("remastered:field/room/room.jsm", selected.Provenance);
        Assert.EndsWith($"room_{language}.jsm", ((IGameArchiveMetadata)source).FindMemberPath("field/room", "room.jsm"));
        Assert.NotNull(resources.Get(walkmesh));
        Assert.Equal(0, source.ArchiveCacheUsage.Opens);
        Assert.Equal(0, source.ArchiveCacheUsage.ContentBytesRead);

        using Stream held = selected.OpenRead();
        Assert.Equal(new byte[] { 4, 5 }, resources.Read(walkmesh));
        Assert.Equal(0, source.ArchiveCacheUsage.Opens);
        source.Dispose();
        Assert.Equal(new byte[] { expected, 3 }, Read(held));
    }

    [Fact]
    public void EncodedModSelectionAndChangedMountKeepTheirExistingIdentityContracts()
    {
        using RemasteredGameDataSource source = new(directory);
        source.PrepareLooseData([]);
        ResourceService resources = new(source);
        ResourceKey program = new("field/room/room.jsm");
        resources.Prepare(null, encodedResources: [new(program, "replacement-jsm", 7, "selected-mod", [9, 8, 7])]).Commit();
        using GameAssets assets = new(directory, resources: resources);
        ResourceContent replacement = resources.Get(program);
        Assert.Equal("replacement-jsm", replacement.Format);
        Assert.Equal(7, replacement.Revision);
        Assert.Equal("selected-mod", replacement.Provenance);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(new byte[] { 9, 8, 7 })), assets.ReadFieldProgramHash(0));
        Assert.Equal(new byte[] { 9, 8, 7 }, resources.Read(program));
        Assert.Equal(0, source.ArchiveCacheUsage.Opens);

        ResourceContent installed = source.Find(program)!;
        using Stream held = installed.OpenRead();
        source.DiscardPreparedLooseData();
        ResourceContent current = source.Find(program)!;
        Assert.NotEqual(installed.Revision, current.Revision);
        Assert.Equal(installed.Format, current.Format);
        Assert.Equal(installed.Provenance, current.Provenance);
        Assert.Throws<IOException>(() => installed.OpenRead());
        Assert.Equal(new byte[] { 1, 3 }, Read(held));
        using Stream opened = current.OpenRead();
        Assert.Equal(new byte[] { 1, 3 }, Read(opened));
        Assert.Equal(0, source.ArchiveCacheUsage.Opens);
    }

    [Fact]
    public void DeeperNestedFieldKeysKeepTheGeneralArchiveContract()
    {
        using RemasteredGameDataSource source = new(directory);
        ResourceKey key = new("field/room/deeper/deeper.jsm");
        ResourceContent selected = source.Find(key)!;
        Assert.NotNull(selected);
        Assert.EndsWith("deeper_en.jsm", ((IGameArchiveMetadata)source).FindMemberPath("field/room/deeper", "deeper.jsm"));
        using Stream stream = selected.OpenRead();
        Assert.Equal(new byte[] { 6, 7 }, Read(stream));
    }

    [Fact]
    public void MalformedLeafBoundsFailWhenItsSelectedStreamIsOpened()
    {
        WriteCorpus(malformed: true);
        using RemasteredGameDataSource source = new(directory);
        ResourceContent selected = source.Find(new("field/room/room.jsm"))!;
        Assert.NotNull(selected);
        Assert.Equal(0, source.ArchiveCacheUsage.Opens);
        Assert.Throws<InvalidDataException>(() => selected.OpenRead());
    }

    [Theory]
    [InlineData("fl")]
    [InlineData("fi")]
    [InlineData("fs")]
    public void HeaderTripletsPreserveTheAuthoringSourceUnitLimit(string oversized)
    {
        Dictionary<string, Entry> entries = new()
        {
            ["room.fl"] = new("room.fl", []),
            ["room.fi"] = new("room.fi", []),
            ["room.fs"] = new("room.fs", [])
        };
        entries["room." + oversized].DeclaredSize = 256U * 1024 * 1024 + 1;
        Assert.Throws<InvalidDataException>(() => GameArchiveCache.OpenFieldHeader("room", name => entries[name], authoring: true));
        Assert.Equal(0, entries["room." + oversized].Opened);
    }

    [Fact]
    public void NonAuthoringHeaderDoesNotRequireTheStreamingContainerToFitAnArray()
    {
        Dictionary<string, Entry> entries = new()
        {
            ["room.fl"] = new("room.fl", []),
            ["room.fi"] = new("room.fi", []),
            ["room.fs"] = new("room.fs", []) { DeclaredSize = uint.MaxValue }
        };
        using IFlArchive header = GameArchiveCache.OpenFieldHeader("room", name => entries[name])!;
        Assert.NotNull(header);
        Assert.Empty(header.Entries);
        Assert.Equal(1, entries["room.fs"].Opened);
    }

    private void WriteCorpus(bool malformed = false)
    {
        var map = Archive(("maplist", "room\n"u8.ToArray()));
        var deeper = Archive(("deeper_en.jsm", new byte[] { 6, 7 }));
        var room = Archive(("room_en.jsm", new byte[] { 1, 3 }), ("room_fr.jsm", new byte[] { 2, 3 }), ("room.id", new byte[] { 4, 5 }), ("deeper.fl", deeper.Fl), ("deeper.fi", deeper.Fi), ("deeper.fs", deeper.Fs), ("unused.bin", new byte[1024 * 1024]));
        if (malformed)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(room.Fi, (uint)room.Fs.Length + 1);
        }
        var field = Archive(("mapdata.fl", map.Fl), ("mapdata.fi", map.Fi), ("mapdata.fs", map.Fs), ("room.fl", room.Fl), ("room.fi", room.Fi), ("room.fs", room.Fs));
        GameDataSourceLanguageTests.WriteZzz(Path.Combine(directory, "main.zzz"), ("data/field.fl", field.Fl), ("data/field.fi", field.Fi), ("data/field.fs", field.Fs));
        GameDataSourceLanguageTests.WriteZzz(Path.Combine(directory, "other.zzz"));
    }

    private static (byte[] Fl, byte[] Fi, byte[] Fs) Archive(params (string Name, byte[] Data)[] entries)
    {
        using MemoryStream listing = new();
        using MemoryStream metrics = new();
        using MemoryStream content = new();
        using BinaryWriter writer = new(metrics, Encoding.ASCII, true);
        foreach ((string name, byte[] data) in entries)
        {
            listing.Write(Encoding.ASCII.GetBytes(FlArchive.InternalPathPrefix + name + "\r\n"));
            writer.Write((uint)data.Length);
            writer.Write((uint)content.Position);
            writer.Write(0);
            content.Write(data);
        }
        return (listing.ToArray(), metrics.ToArray(), content.ToArray());
    }

    private static byte[] Read(Stream stream)
    {
        using MemoryStream data = new();
        stream.CopyTo(data);
        return data.ToArray();
    }

    public void Dispose()
    {
        Directory.Delete(directory, true);
    }

    private sealed class Entry(string path, byte[] data) : IFlArchiveEntry
    {
        public string RelativePath => path;
        public uint Offset => 0;
        public uint Size => DeclaredSize ?? (uint)data.Length;
        public uint? DeclaredSize { get; set; }
        public int Opened { get; private set; }

        public Stream OpenForRead()
        {
            Opened++;
            return new MemoryStream(data, false);
        }

        public Stream OpenForWrite(uint desiredSize)
        {
            throw new NotSupportedException();
        }
    }
}
