using System.Security.Cryptography;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class FieldResourceHashCacheTests
{
    [Fact]
    public void TextureRebindingDoesNotReopenUnchangedProgramOrWalkmeshVersions()
    {
        using Source source = new();
        ResourceService resources = new(source);
        using GameAssets assets = new(Path.GetTempPath(), resources: resources);
        string program = assets.ReadFieldProgramHash(0);
        string walkmesh = assets.ReadFieldWalkmeshHash(0);
        long catalog = resources.CatalogGeneration;
        TextureKey key = new(new ResourceKey("field/sample/sample.mim"), "page0");
        PixelImage first = new(1, 1);
        PixelImage second = new(1, 1);
        _ = resources.GetTexture(new(key, source.Descriptor, 1, "test", 1, 1, () => first));
        long before = resources.Generation;
        _ = resources.GetTexture(new(key, source.Descriptor, 2, "test", 1, 1, () => second));
        Assert.True(resources.Generation > before);
        Assert.Equal(catalog, resources.CatalogGeneration);

        Assert.Equal(program, assets.ReadFieldProgramHash(0));
        Assert.Equal(walkmesh, assets.ReadFieldWalkmeshHash(0));
        Assert.Equal(1, source.Reads[Source.Program]);
        Assert.Equal(1, source.Reads[Source.Walkmesh]);
        Assert.All(source.Reads.Keys, path => Assert.DoesNotContain(".mim", path));
    }

    [Fact]
    public void NewOriginalResourceVersionInvalidatesOnlyItsDigestWithoutCatalogPublication()
    {
        using Source source = new();
        ResourceService resources = new(source);
        using GameAssets assets = new(Path.GetTempPath(), resources: resources);
        string before = assets.ReadFieldProgramHash(0);
        string walkmesh = assets.ReadFieldWalkmeshHash(0);
        source.Set(Source.Program, [9, 8, 7]);

        Assert.NotEqual(before, assets.ReadFieldProgramHash(0));
        Assert.Equal(Hash([9, 8, 7]), assets.ReadFieldProgramHash(0));
        Assert.Equal(walkmesh, assets.ReadFieldWalkmeshHash(0));
        Assert.Equal(2, source.Reads[Source.Program]);
        Assert.Equal(1, source.Reads[Source.Walkmesh]);
    }

    [Fact]
    public void SelectedEncodedVersionUsesItsDigestAndStillEnforcesConsumedResourceReloadBoundary()
    {
        using Source source = new();
        ResourceService resources = new(source);
        ResourceKey key = new(Source.Program);
        EncodedResource selected = new(key, "jsm", 1, "mounted", new byte[] { 4, 5, 6 });
        resources.Prepare(null, encodedResources: [selected]).Commit();
        using GameAssets assets = new(Path.GetTempPath(), resources: resources);

        Assert.Equal(Hash([4, 5, 6]), assets.ReadFieldProgramHash(0));
        resources.Prepare(null, encodedResources: [selected]).Commit();
        Assert.Equal(Hash([4, 5, 6]), assets.ReadFieldProgramHash(0));
        Assert.False(source.Reads.ContainsKey(Source.Program));
        Assert.Throws<ResourceReloadRequiredException>(() => resources.Prepare(null, encodedResources: [new EncodedResource(key, "jsm", 1, "mounted", new byte[] { 7, 8, 9 })]));
        Assert.Equal(Hash([4, 5, 6]), assets.ReadFieldProgramHash(0));

        ResourceService reopened = new(source);
        reopened.Prepare(null, encodedResources: [new EncodedResource(key, "jsm", 1, "mounted", new byte[] { 7, 8, 9 })]).Commit();
        using GameAssets next = new(Path.GetTempPath(), resources: reopened);
        Assert.Equal(Hash([7, 8, 9]), next.ReadFieldProgramHash(0));
    }

    [Fact]
    public void OpaqueOverrideRemainsUncachedAndKeepsOriginalLogicalPath()
    {
        using Source source = new();
        MutableOverride replacement = new();
        using GameAssets assets = new(Path.GetTempPath(), replacement, new ResourceService(source));
        Assert.Equal(Hash([4, 5]), assets.ReadFieldProgramHash(0));
        replacement.Bytes = [6, 7];
        Assert.Equal(Hash([6, 7]), assets.ReadFieldProgramHash(0));
        Assert.Equal(new[] { Source.Program, Source.Program }, replacement.Paths);
        Assert.False(source.Reads.ContainsKey(Source.Program));
    }

    [Fact]
    public void EffectiveProviderAndFormatRemainPartOfTheVersionIdentity()
    {
        using Source source = new();
        using GameAssets assets = new(Path.GetTempPath(), resources: new ResourceService(source));
        _ = assets.ReadFieldProgramHash(0);
        source.Set(Source.Program, [4, 5], selectedRevision: 2, provenance: "replacement-provider");
        Assert.Equal(Hash([4, 5]), assets.ReadFieldProgramHash(0));
        source.Set(Source.Program, [6, 7], selectedRevision: 2, provenance: "replacement-provider", format: "replacement-jsm");
        Assert.Equal(Hash([6, 7]), assets.ReadFieldProgramHash(0));
        Assert.Equal(3, source.Reads[Source.Program]);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private sealed class MutableOverride : IAssetOverrideSource
    {
        public byte[] Bytes { get; set; } = [4, 5];
        public List<string> Paths { get; } = [];

        public bool TryRead(string logicalPath, out byte[] content)
        {
            if (logicalPath == Source.Program)
            {
                Paths.Add(logicalPath);
                content = Bytes;
                return true;
            }
            content = [];
            return false;
        }
    }

    private sealed class Source : IResourceSource, IGameArchiveSource, IGameArchiveMetadata
    {
        internal const string Program = "field/sample/sample.jsm";
        internal const string Walkmesh = "field/sample/sample.id";
        private readonly Dictionary<ResourceKey, ResourceContent> entries = [];
        private long revision;
        public ResourceSourceDescriptor Descriptor { get; } = new("fixture", GameDataEdition.Classic, []);
        public Dictionary<string, int> Reads { get; } = [];

        internal Source()
        {
            Set("field/mapdata/maplist", "sample\n"u8.ToArray());
            Set(Program, [1, 2, 3]);
            Set(Walkmesh, [7, 8, 9]);
        }

        internal void Set(string path, byte[] bytes, long? selectedRevision = null, string provenance = "fixture", string? format = null)
        {
            ResourceKey key = new(path);
            entries[key] = new(key, format ?? Path.GetExtension(path), selectedRevision ?? ++revision, provenance, () =>
            {
                Reads[path] = Reads.GetValueOrDefault(path) + 1;
                return new MemoryStream(bytes, false);
            });
        }

        public ResourceContent? Find(ResourceKey key) => entries.GetValueOrDefault(key);
        public string? FindMemberPath(string archivePath, string basename) => archivePath + "/" + basename;
        public IReadOnlyList<string> ListMemberPaths(string archivePath) => [];
        public IFlArchive OpenArchive(string family) => throw new InvalidOperationException("Hashing must not load a field archive or its presentation.");
        public void Dispose() => entries.Clear();
    }
}
