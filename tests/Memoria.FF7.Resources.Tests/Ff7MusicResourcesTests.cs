namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7MusicResourcesTests
{
    [Fact]
    public void SameStemCatalogWaveResolvesWithoutReplacingMissingOrdinaryTracks()
    {
        string root = Path.Combine(Path.GetTempPath(), "ff7-music-selection-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(root, "data");
        try
        {
            foreach (string directory in new[] { "field", "music", "music_ogg" })
            {
                Directory.CreateDirectory(Path.Combine(data, directory));
            }
            File.WriteAllBytes(Path.Combine(data, "field", "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(data, "field", "char.lgp"), []);
            File.WriteAllText(Path.Combine(data, "music", "music.idx"), "wind\nbat\n");
            string wave = Path.Combine(data, "music", "wind.wav");
            string ogg = Path.Combine(data, "music_ogg", "wind.ogg");
            File.WriteAllBytes(wave, []);
            File.WriteAllBytes(Path.Combine(data, "music", "unlisted.wav"), []);
            Ff7Installation installation = Ff7Installation.Discover(root);
            Assert.Equal(wave, Ff7MusicResources.ResolvePath(installation, "WIND"));
            Assert.Equal(Path.Combine(data, "music_ogg", "bat.ogg"), Ff7MusicResources.ResolvePath(installation, "bat"));
            Assert.Equal(Path.Combine(data, "music_ogg", "unlisted.ogg"), Ff7MusicResources.ResolvePath(installation, "unlisted"));
            Assert.Throws<InvalidDataException>(() => Ff7MusicResources.ResolvePath(installation, "../wind"));
            Assert.Empty(Ff7MusicResources.AvailableTitleTracks(installation, ["wind", "bat", "unlisted"]));
            File.WriteAllBytes(ogg, []);
            Assert.Equal(ogg, Ff7MusicResources.ResolvePath(installation, "wind"));
            Assert.Equal(new[] { "wind" }, Ff7MusicResources.AvailableTitleTracks(installation, ["WIND", "wind", "bat", "unlisted"]));
            string replacement = Path.Combine(root, "alternative.wav");
            File.WriteAllBytes(replacement, [1]);
            Ff7Installation modded = installation.WithReplacements(new Dictionary<string, string>
            {
                ["data/music_ogg/wind.ogg"] = wave,
                [@"MUSIC\VGMStream\Wind.wav"] = replacement,
                ["music/BAT.ogg"] = ogg
            });
            Assert.Equal(replacement, Ff7MusicResources.ResolvePath(modded, "WIND"));
            Assert.Equal(new[] { "wind", "bat" }, Ff7MusicResources.AvailableTitleTracks(modded, ["WIND", "wind", "bat", "unlisted"]));
            using Stream? original = modded.OpenOriginal("music/vgmstream/wind.wav");
            Assert.Equal(ogg, Assert.IsType<FileStream>(original).Name);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
