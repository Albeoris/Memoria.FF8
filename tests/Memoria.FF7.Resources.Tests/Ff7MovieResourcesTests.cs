using System.Text;

namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7MovieResourcesTests
{
    [Fact]
    public void AnOptionalPublisherMovieCanBeSuppliedByTheInstallationOrAStandaloneReplacement()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string field = temp.CreateSubdirectory("data/field").FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            string movies = temp.CreateSubdirectory("data/movies").FullName;
            Ff7Installation original = Ff7Installation.Discover(temp.FullName, "en");
            Assert.Null(Ff7MovieResources.FindOpeningMovie(original, "sqlogo"));
            Assert.Throws<ArgumentOutOfRangeException>(() => Ff7MovieResources.FindOpeningMovie(original, "../other"));
            string replacement = Path.Combine(temp.FullName, "replacement.mp4");
            string track = Path.Combine(temp.FullName, "audio.ogg");
            File.WriteAllBytes(replacement, [1]);
            File.WriteAllBytes(track, [2]);
            Ff7Installation selected = original.WithReplacements(new Dictionary<string, string> { ["movies/SQLOGO.mp4"] = replacement, ["movies/sqlogo.ogg"] = track });
            Ff7MovieResources clip = Assert.IsType<Ff7MovieResources>(Ff7MovieResources.FindOpeningMovie(selected, "sqlogo"));
            Assert.True(clip.IsVideoReplacement);
            Assert.Equal(replacement, clip.Path);
            Assert.Equal(track, clip.ExternalAudioPath);
            Assert.Null(clip.Cameras);
            string native = Path.Combine(movies, "SQLOGO.AVI");
            File.WriteAllBytes(native, [3]);
            Assert.Equal(native, Ff7MovieResources.FindOpeningMovie(original, "sqlogo")!.Path, ignoreCase: true);
            Assert.Equal(replacement, Ff7MovieResources.FindOpeningMovie(selected, "sqlogo")!.Path);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(0, "ogg")]
    [InlineData(36, "wav")]
    public void MovieAudioCanChangeWithoutReplacingVideoOrCameras(int id, string extension)
    {
        Ff7Installation installation = Installed();
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
        Ff7MovieResources original = Ff7MovieResources.Load(installation, id, native);
        Assert.Null(original.ExternalAudioPath);
        string audio = Path.GetTempFileName();
        try
        {
            string key = $"movies/{Path.GetFileNameWithoutExtension(native.MovieFiles[id]).ToUpperInvariant()}.{extension}";
            Ff7Installation selected = installation.WithReplacements(new Dictionary<string, string> { [key] = audio });
            Ff7MovieResources resource = Ff7MovieResources.Load(selected, id, native);
            Assert.Equal(audio, resource.ExternalAudioPath);
            Assert.False(resource.IsVideoReplacement);
            Assert.Equal(original.Path, resource.Path);
            Assert.Equal(original.Cameras, resource.Cameras);
        }
        finally
        {
            File.Delete(audio);
        }
    }

    [Fact]
    public void InstalledReachedMovieUsesSelectedLanguageVideoWithoutInventingCameraAlias()
    {
        Ff7Installation installation = Installed();
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
        Assert.Equal("jenova_e.avi", native.MovieFiles[36]);
        Ff7MovieResources movie = Ff7MovieResources.Load(installation, 36, native);
        Assert.Equal(Path.Combine(installation.DataDirectory, "lang-en", "movies", native.MovieFiles[36]), movie.Path);
        Assert.True(File.Exists(movie.Path));
        Assert.Null(movie.Cameras);
        Ff7MovieResources shared = Ff7MovieResources.Load(installation, 0, native);
        Assert.Equal(Path.Combine(installation.GetRequired(Ff7ResourceRole.Movies).Path, native.MovieFiles[0]), shared.Path);
        Assert.True(File.Exists(shared.Path));
    }

    [Fact]
    public void InstalledDiscTwoMovieUsesItsNativeVideoAndCameraTable()
    {
        Ff7Installation installation = Installed();
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
        Assert.Throws<InvalidDataException>(() => Ff7MovieResources.Load(installation, 57, native, disc: 1));
        Assert.Throws<InvalidDataException>(() => Ff7MovieResources.Load(installation, 61, native, disc: 2));
        Ff7MovieResources movie = Ff7MovieResources.Load(installation, 57, native, disc: 2);
        Assert.Equal("loslake1.avi", Path.GetFileName(movie.Path));
        Assert.True(File.Exists(movie.Path));
        Assert.Equal(237, movie.Cameras?.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovieLookupUsesSelectedLanguageThenSharedPreservesAbsentVideoAndRejectsAmbiguousCamera(bool nested)
    {
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(Installed());
        const string name = "loslake1.avi";
        string root = Path.Combine(Path.GetTempPath(), $"ff7-movie-resource-{Guid.NewGuid():N}");
        string data = nested ? Path.Combine(root, "ff7", "workingdir", "data") : Path.Combine(root, "data");
        try
        {
            foreach (string directory in new[] { "field", "cd", "movies", "lang-en/movies", "lang-fr/movies" })
            {
                Directory.CreateDirectory(Path.Combine(data, directory));
            }
            File.WriteAllBytes(Path.Combine(data, "field", "fflevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(data, "field", "char.lgp"), []);
            string archive = Path.Combine(data, "cd", "moviecam.lgp");
            WriteCameraArchive(archive, Path.ChangeExtension(name, ".cam"), 0);
            Ff7Installation installation = Ff7Installation.Discover(root, "fr");
            string selected = Path.Combine(data, "lang-fr", "movies", name);
            string otherLanguage = Path.Combine(data, "lang-en", "movies", name);
            string common = Path.Combine(data, "movies", name);
            File.WriteAllBytes(otherLanguage, []);
            Ff7MovieResources absent = Ff7MovieResources.Load(installation, 57, native, disc: 2);
            Assert.Equal(common, absent.Path);
            Assert.False(File.Exists(absent.Path));
            Assert.Null(absent.Cameras);
            File.WriteAllBytes(common, []);
            Assert.Equal(common, Ff7MovieResources.Load(installation, 57, native, disc: 2).Path);
            File.WriteAllBytes(selected, []);
            Assert.Equal(selected, Ff7MovieResources.Load(installation, 57, native, disc: 2).Path);
            string video = Path.Combine(root, "replacement.mp4");
            string camera = Path.Combine(root, "replacement.cam");
            File.WriteAllBytes(video, [1]);
            File.WriteAllBytes(camera, new byte[40]);
            Dictionary<string, string> replacements = new() { ["movies/LOSLAKE1.mp4"] = video, ["moviecam/loslake1.cam"] = camera };
            Ff7Installation modded = installation.WithReplacements(replacements);
            Ff7MovieResources movie = Ff7MovieResources.Load(modded, 57, native, disc: 2);
            Assert.True(movie.IsVideoReplacement);
            Assert.False(absent.IsVideoReplacement);
            Assert.Equal(video, movie.Path);
            Assert.Single(movie.Cameras!);
            using (Stream? original = modded.OpenOriginal("movies/loslake1.mp4"))
            {
                Assert.Equal(selected, Assert.IsType<FileStream>(original).Name);
            }
            WriteCameraArchive(archive, Path.ChangeExtension(name, ".cam"), 1, new byte[80]);
            byte[] interpolated = new byte[160];
            interpolated[78] = 3;
            File.WriteAllBytes(camera, interpolated);
            Assert.Equal(2, Ff7MovieResources.Load(installation.WithReplacements(replacements), 57, native, disc: 2).Cameras!.Count);
            interpolated[118] = 5;
            File.WriteAllBytes(camera, interpolated);
            IReadOnlyList<Memoria.FF7.Formats.PcMovieCamera> edited = Ff7MovieResources.Load(installation.WithReplacements(replacements), 57, native, disc: 2).Cameras!;
            Assert.Equal(4, edited.Count);
            Assert.Equal(5, edited[2].Flags);
            WriteCameraArchive(archive, Path.ChangeExtension(name, ".cam"), 2);
            Assert.Throws<InvalidDataException>(() => Ff7MovieResources.Load(installation, 57, native, disc: 2));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private static Ff7Installation Installed()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the bounded movie resource check.");
        return Ff7Installation.Discover(root);
    }

    private static void WriteCameraArchive(string path, string name, int count, byte[]? data = null)
    {
        using FileStream stream = File.Create(path);
        using BinaryWriter writer = new(stream, Encoding.ASCII);
        writer.Write((ushort)0);
        writer.Write(Encoding.ASCII.GetBytes("SQUARESOFT"));
        writer.Write(count);
        int dataStart = 16 + count * 27 + 3602;
        for (int index = 0; index < count; index++)
        {
            WriteName();
            writer.Write(dataStart + index * (24 + (data?.Length ?? 0)));
            writer.Write((byte)0);
            writer.Write((ushort)0);
        }
        writer.Write(new byte[3600]);
        writer.Write((ushort)0);
        for (int index = 0; index < count; index++)
        {
            WriteName();
            writer.Write(data?.Length ?? 0);
            writer.Write(data ?? []);
        }

        void WriteName()
        {
            byte[] bytes = Encoding.ASCII.GetBytes(name);
            writer.Write(bytes);
            writer.Write(new byte[20 - bytes.Length]);
        }
    }
}
