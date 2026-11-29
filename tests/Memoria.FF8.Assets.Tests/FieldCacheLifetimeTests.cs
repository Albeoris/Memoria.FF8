using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class FieldCacheLifetimeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstalledFieldOpensOnceColdAndRevisitsWithTheSamePixels(bool remastered)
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
        Assert.Equal(1, after.Opens - before.Opens);
        using (Stream fs = resources.Get(new ResourceKey($"field/{first.Name}.fs")).OpenRead())
        {
            Assert.Equal(fs.Length, after.ContentBytesRead - before.ContentBytesRead);
        }

        TextureKey firstKey = first.Background[0].Texture!.TextureKey!.Value;
        TextureKey activeKey = classroom.Background[0].Texture!.TextureKey!.Value;
        byte[] pixels = BackgroundHash(first);
        byte[] activePixels = BackgroundHash(classroom);

        // Visiting enough distinct fields exceeds both archive capacity and decoded field capacity.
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
        Assert.InRange(retainedArchives.Count, 1, 4);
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
}
