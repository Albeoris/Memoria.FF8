using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class FieldCacheLifetimeTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void RebuildableVisualMayChangeOrDisappearWhileAnAcquiredProgramStaysPinned()
    {
        using InMemoryResourceSource source = new(new("fixture", GameDataEdition.Classic, []));
        ResourceService service = new(source);
        ResourceKey visual = new("field/entry/actor.glb");
        ResourceKey program = new("field/entry/entry.jsm");
        EncodedResource jsm = new(program, "jsm", 1, "package", [1]);
        service.Prepare(null, encodedResources: [jsm, new(visual, "glb", 1, "package", [2])]).Commit();
        Assert.Equal(new byte[] { 1 }, service.Read(program));
        Assert.Equal(new byte[] { 2 }, service.ReadPublishedEncoded(visual));

        service.Prepare(null, encodedResources: [jsm, new(visual, "glb", 2, "package", [3])]).Commit();
        Assert.Equal(new byte[] { 3 }, service.ReadPublishedEncoded(visual));
        service.Prepare(null, encodedResources: [jsm]).Commit();
        Assert.Null(service.ReadPublishedEncoded(visual));
        ResourceReloadRequiredException error = Assert.Throws<ResourceReloadRequiredException>(() => service.Prepare(null, encodedResources: [new(program, "jsm", 3, "package", [4])]));
        Assert.Equal(new[] { program }, error.Resources);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreparedFieldBindsLiveTexturesAndRejectsAnOlderCatalog(bool remastered)
    {
        string variable = remastered ? "MEMORIA_FF8_REMASTERED_DIR" : "MEMORIA_FF8_GAME_DIR";
        string? directory = Environment.GetEnvironmentVariable(variable);
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory), $"Set {variable} to run the installed field preparation check.");
        using IResourceSource source = GameDataSourceFactory.Open(directory!);
        ResourceService resources = new(source);
        using GameAssets assets = new(directory!, resources: resources);
        GameAssets.PreparedField prepared;
        using (IResourceSource detached = GameDataSourceFactory.Open(directory!))
        using (GameAssets worker = new(directory!, resources: new ResourceService(detached)))
        {
            prepared = Assert.IsType<GameAssets.PreparedField>(worker.PrepareField(139, CancellationToken.None));
        }

        FieldAssets presentation = Assert.IsType<FieldAssets>(prepared.Presentation);
        Assert.Equal(0, resources.ResidentTextureCount);
        long ArchiveOpens() => source is ClassicGameDataSource classic ? classic.ArchiveCacheUsage.Opens : ((RemasteredGameDataSource)source).ArchiveCacheUsage.Opens;
        long opensBefore = ArchiveOpens();
        ResourceKey script = new($"field/{presentation.Name}/{presentation.Name}.jsm");
        using (IDisposable lease = assets.PinField(139, prepared, out FieldAssets current))
        {
            Assert.Equal(opensBefore, ArchiveOpens());
            BackgroundTile detachedTile = presentation.Background[0];
            BackgroundTile liveTile = current.Background[0];
            Assert.NotSame(detachedTile.Texture, liveTile.Texture);
            Assert.Same(detachedTile.ResolvedImage, liveTile.ResolvedImage);
            Assert.Same(presentation.Jsm, current.Jsm);
            Assert.Same(presentation.Walkmesh, current.Walkmesh);
            GameAssets.PreparedField captured = Assert.IsType<GameAssets.PreparedField>(assets.CaptureCachedField(139));
            using (GameAssets validation = new(directory!, resources: new ResourceService(source)))
            using (validation.PinField(139, captured, out FieldAssets validateField))
            {
                Assert.Same(liveTile.ResolvedImage, validateField.Background[0].ResolvedImage);
                Assert.NotSame(liveTile.Texture, validateField.Background[0].Texture);
                Assert.Equal(opensBefore, ArchiveOpens());
            }
            TextureKey key = liveTile.Texture!.TextureKey!.Value;
            TextureBuildContext context = Assert.Single(resources.CaptureTextureContextsForPreparation(), item => item.Key == key);
            using (Stream encoded = context.EncodedSource!.OpenRead())
            {
                Assert.NotEqual(-1, encoded.ReadByte());
            }
            ReplaceOneTile modifier = new(key);
            resources.Prepare(modifier).Commit();
            Assert.Same(modifier.Image, liveTile.ResolvedImage);
            Assert.NotSame(modifier.Image, detachedTile.ResolvedImage);
            Assert.Throws<ResourceReloadRequiredException>(() => resources.Prepare(modifier, encodedResources: [new(script, "jsm", 2, "replacement", [0])]));
        }

        ResourceService changedResources = new(source);
        byte[] replacement = [.. presentation.Jsm, 0, 0, 0, 0];
        changedResources.Prepare(null, encodedResources: [new(script, "jsm", 2, "replacement", replacement)]).Commit();
        using GameAssets changedAssets = new(directory!, resources: changedResources);
        using IDisposable changed = changedAssets.PinField(139, prepared, out FieldAssets currentCatalog);
        Assert.Equal(replacement, currentCatalog.Jsm);
        Assert.NotSame(presentation.Background[0].ResolvedImage, currentCatalog.Background[0].ResolvedImage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstalledFieldUsesTheEditionArchiveCacheAndRevisitsWithTheSamePixels(bool remastered)
    {
        string variable = remastered ? "MEMORIA_FF8_REMASTERED_DIR" : "MEMORIA_FF8_GAME_DIR";
        string? directory = Environment.GetEnvironmentVariable(variable);
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory), $"Set {variable} to run the installed field cache check.");
        using IResourceSource source = GameDataSourceFactory.Open(directory!);
        ResourceService resources = new(source);
        using GameAssets assets = new(directory!, resources: resources);
        (int Count, long Bytes, long Opens, long ContentBytesRead) ReadArchives() => source switch
        {
            ClassicGameDataSource classic => classic.ArchiveCacheUsage,
            RemasteredGameDataSource remaster => remaster.ArchiveCacheUsage,
            _ => throw new InvalidOperationException("The installed test requires a stock archive source.")
        };

        using IDisposable active = assets.PinField(232, out FieldAssets classroom);
        var before = ReadArchives();
        string[] mapList = System.Text.Encoding.ASCII.GetString(resources.Read(new ResourceKey("field/mapdata/maplist"))).Replace("\r", "").Split('\n');
        string firstName = mapList[139];
        ResourceKey programKey = new($"field/{firstName}/{firstName}.jsm");
        Assert.Equal(8, resources.ReadPrefix(programKey, 8).Bytes.Length);
        Assert.Equal(before.Opens, ReadArchives().Opens);
        FieldAssets first = assets.LoadField(139);
        var after = ReadArchives();
        if (remastered)
        {
            // This stock field's selected members can be streamed directly from the parent archive.
            Assert.Equal(before, after);
        }
        else
        {
            Assert.Equal(1, after.Opens - before.Opens);
            using Stream fs = resources.Get(new ResourceKey($"field/{first.Name}.fs")).OpenRead();
            Assert.Equal(fs.Length, after.ContentBytesRead - before.ContentBytesRead);
        }
        Assert.Same(first, assets.LoadField(first.Id));
        Assert.Equal(after, ReadArchives());

        TextureKey firstKey = first.Background[0].Texture!.TextureKey!.Value;
        TextureKey activeKey = classroom.Background[0].Texture!.TextureKey!.Value;
        byte[] pixels = BackgroundHash(first);
        byte[] activePixels = BackgroundHash(classroom);

        // Visit more fields until the decoded texture is evicted while the classroom remains pinned.
        for (int fieldId = 106; fieldId <= 231 && resources.CaptureTextureContextsForPreparation().Any(context => context.Key == firstKey); fieldId++)
        {
            if (fieldId == first.Id || string.IsNullOrWhiteSpace(mapList[fieldId]) || assets.FindCatalogFieldId(mapList[fieldId]) != fieldId)
            {
                continue;
            }
            assets.LoadField(fieldId);
        }

        Assert.DoesNotContain(resources.CaptureTextureContextsForPreparation(), context => context.Key == firstKey);
        Assert.Contains(resources.CaptureTextureContextsForPreparation(), context => context.Key == activeKey);
        Assert.InRange(assets.FieldCacheUsage.ColdBytes, 1L, 64L * 1024 * 1024);
        Assert.Equal(assets.FieldCacheUsage.TextureKeys, resources.ResidentTextureCount);
        var retainedArchives = ReadArchives();
        Assert.InRange(retainedArchives.Count, remastered ? 0 : 1, 4);
        if (retainedArchives.Count == 0)
        {
            Assert.Equal(0, retainedArchives.Bytes);
        }
        if (retainedArchives.Count > 1)
        {
            Assert.InRange(retainedArchives.Bytes, 1L, 64L * 1024 * 1024);
        }
        Assert.Equal(activePixels, BackgroundHash(classroom));
        Assert.Equal(pixels, BackgroundHash(first));

        EncodedResource replacement = new(programKey, "jsm", 2, "replacement", first.Jsm.Concat(new byte[4]).ToArray());
        ResourceReloadRequiredException restart = Assert.Throws<ResourceReloadRequiredException>(() => resources.Prepare(null, encodedResources: [replacement]));
        Assert.Contains(programKey, restart.Resources);

        FieldAssets revisited = assets.LoadField(first.Id);
        Assert.NotSame(first, revisited);
        Assert.Equal(pixels, BackgroundHash(revisited));
        Assert.Contains(resources.CaptureTextureContextsForPreparation(), context => context.Key == firstKey);
        Assert.Equal(first.Jsm, revisited.Jsm);

        ResourceService restartedResources = new(source);
        restartedResources.Prepare(null, encodedResources: [replacement]).Commit();
        using GameAssets restarted = new(directory!, resources: restartedResources);
        Assert.Equal(first.Jsm.Concat(new byte[4]), restarted.LoadField(first.Id).Jsm);
    }

    private static byte[] BackgroundHash(FieldAssets field)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (BackgroundTile tile in field.Background)
        {
            PixelImage image = tile.ResolvedImage;
            hash.AppendData(MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
        }
        return hash.GetHashAndReset();
    }

    private sealed class ReplaceOneTile(TextureKey key) : ITextureReplacementResolver
    {
        internal PixelImage Image { get; } = new(16, 16);

        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            return context.Key == key ? new(Image, "test replacement", context.LogicalWidth, context.LogicalHeight) : null;
        }
    }
}
