using System.Buffers.Binary;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Mods;

namespace Memoria.FF8.App.Tests;

public sealed class CatalogNativeMediaTests
{
    [Fact]
    public async Task DirectMusicPreviewRendersTheEntireAuthoredSegment()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var resources = GameDataSourceFactory.Open(TestResources.GameDirectory);
        if (resources is not IGameFileSource files)
        {
            Assert.Fail("The installed game has no file source.");
            return;
        }

        string segment = files.ResolveFile("music/dmusic/001s-win.sgt");
        string bank = files.ResolveFile("music/dmusic/ff8.dls");
        MusicSegment music = new(await File.ReadAllBytesAsync(segment, token));
        double seconds = music.SecondsAt(music.Length) - music.SecondsAt(music.PlayStart);
        uint expected = checked((uint)Math.Ceiling(seconds * 44100) * 4);
        using MemoryStream wave = new();
        ModPreviewMediaInput? input = CatalogNativeMedia.WithNativeDecoder(new("Victory", segment) { InstrumentBank = bank });
        Assert.NotNull(input?.WriteWave);
        await input.WriteWave(wave, token);
        byte[] result = wave.GetBuffer();

        Assert.Equal(expected + 44L, wave.Length);
        Assert.Equal(expected, BinaryPrimitives.ReadUInt32LittleEndian(result.AsSpan(40, 4)));
        Assert.Contains(result.AsSpan(44, checked((int)expected)).ToArray(), sample => sample != 0);
    }

    [Fact]
    public async Task DirectMusicComparisonKeepsTheInstalledBankFromItsFirstOpen()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var resources = GameDataSourceFactory.Open(TestResources.GameDirectory);
        IGameFileSource files = Assert.IsAssignableFrom<IGameFileSource>(resources);
        string segment = files.ResolveFile("music/dmusic/001s-win.sgt");
        string bank = files.ResolveFile("music/dmusic/ff8.dls");
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        string installedBank = Path.Combine(directory.FullName, "ff8.dls");
        string pendingBank = Path.Combine(directory.FullName, "pending.dls");
        try
        {
            File.WriteAllText(installedBank, "invalid bank at selection");
            ModPreviewMediaInput source = new("Victory", segment) { InstrumentBank = installedBank };
            var (before, after) = CatalogNativeMedia.WithNativeDecoders(source, source);
            File.Copy(bank, pendingBank);
            File.Move(pendingBank, installedBank, overwrite: true);

            using MemoryStream original = new();
            using MemoryStream replacement = new();
            await before!.WriteWave!(original, token);
            File.WriteAllText(pendingBank, "invalid replacement bank after first open");
            File.Move(pendingBank, installedBank, overwrite: true);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => after!.WriteWave!(replacement, new CancellationToken(canceled: true)));
            await after!.WriteWave!(replacement, token);
            Assert.Equal(original.ToArray(), replacement.ToArray());

            var (reopened, _) = CatalogNativeMedia.WithNativeDecoders(source, source);
            await Assert.ThrowsAsync<InvalidDataException>(() => reopened!.WriteWave!(Stream.Null, token));

            int reads = 0;
            var (_, package) = CatalogNativeMedia.WithNativeDecoders(source, source with
            {
                ReadInstrumentBank = () =>
                {
                    reads++;
                    return File.ReadAllBytes(bank);
                }
            });
            replacement.SetLength(0);
            await package!.WriteWave!(replacement, token);
            Assert.Equal(1, reads);
            Assert.Equal(original.ToArray(), replacement.ToArray());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
