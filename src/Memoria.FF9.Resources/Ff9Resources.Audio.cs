using System.Globalization;
using System.Text;
using System.Text.Json;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public enum Ff9SoundBank
{
    Effect,
    Music,
    Stream,
    Movie
}

/// <summary>A seekable Vorbis range in the user's UnityRaw installation.</summary>
public sealed record Ff9AudioSource(string Path, long Offset, AkbAudio Format);

public sealed partial class Ff9Resources
{
    private readonly Dictionary<Ff9SoundBank, Dictionary<int, string>> soundNames = [];
    private readonly Dictionary<(Ff9SoundBank Bank, int Id), Ff9AudioSource> audioSources = [];
    private EncounterMusic? fieldMusic;
    private EncounterMusic? worldMusic;

    public EncounterMusic ReadEncounterMusic(bool world)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ref EncounterMusic? table = ref (world ? ref worldMusic : ref fieldMusic);
        if (table == null)
        {
            UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
            string key = world ? "wldbtlencount" : "btlencount";
            table = EncounterMusic.Read(ReadBytes(embedded, $"embeddedasset/manifest/sounds/{key}bgmmetadata.txt"));
        }
        return table;
    }

    public Ff9AudioSource? MovieAudio(int movieId)
    {
        if (Catalog.Movies.TryGetValue(movieId, out string? movie))
        {
            string key = Catalog.MovieSounds.Resolve(movie);
            foreach ((int id, string name) in SoundNames(Ff9SoundBank.Movie))
            {
                if (name.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    return FindAudio(Ff9SoundBank.Movie, id);
                }
            }
        }
        return null;
    }

    public Ff9AudioSource? FindAudio(Ff9SoundBank bank, int id)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (audioSources.TryGetValue((bank, id), out Ff9AudioSource? known))
        {
            return known;
        }

        if (!SoundNames(bank).TryGetValue(id, out string? resource))
        {
            return null;
        }
        const string prefix = "Sounds";
        int separator = resource.IndexOf('/');
        if (separator <= prefix.Length || !resource.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !int.TryParse(resource.AsSpan(prefix.Length, separator - prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int group) || group is < 1 or > 3)
        {
            throw new InvalidDataException("Invalid sound archive group.");
        }

        int bundle = 60 + group;
        UnityArchive archive = Bundle(bundle);
        if (!archive.Assets.TryGetValue($"assets/resources/sounds/{resource}.akb.bytes", out UnityObject? asset))
        {
            return null;
        }

        AkbAudio audio = AkbAudio.Parse(archive.ReadTextAsset(asset));
        // UnityRaw stores the TextAsset verbatim after a length-prefixed aligned
        // UTF-8 name and the byte count. Preserve direct seeks into long movies.
        long nameBytes = Encoding.UTF8.GetByteCount(archive.ReadName(asset));
        long relative = 8 + ((nameBytes + 3) & ~3L) + AkbAudio.PayloadOffset;
        if (relative + audio.EncodedLength > asset.Size)
        {
            throw new InvalidDataException("Invalid sound stream range in Unity asset.");
        }
        Ff9AudioSource result = new(Path.Combine(streaming, $"p0data{bundle}.bin"), asset.Offset + relative, audio);
        audioSources.Add((bank, id), result);
        return result;
    }

    private Dictionary<int, string> SoundNames(Ff9SoundBank bank)
    {
        if (soundNames.TryGetValue(bank, out Dictionary<int, string>? known))
        {
            return known;
        }

        string manifest = bank switch
        {
            Ff9SoundBank.Effect => "soundeffect",
            Ff9SoundBank.Music => "music",
            Ff9SoundBank.Stream => "song",
            Ff9SoundBank.Movie => "movieaudio",
            _ => throw new ArgumentOutOfRangeException(nameof(bank))
        };
        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        Dictionary<int, string> names = [];
        ReadNames(manifest);
        if (bank == Ff9SoundBank.Effect)
        {
            ReadNames("soundeffectextended");
        }
        soundNames.Add(bank, names);
        return names;

        void ReadNames(string key)
        {
            using JsonDocument document = JsonDocument.Parse(ReadBytes(embedded, $"embeddedasset/manifest/sounds/{key}metadata.txt"));
            foreach (JsonElement entry in document.RootElement.GetProperty("data").EnumerateArray())
            {
                string? name = entry.GetProperty("name").GetString();
                if (string.IsNullOrEmpty(name) || !int.TryParse(entry.GetProperty("soundIndex").GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out int id) || !names.TryAdd(id, name))
                {
                    throw new InvalidDataException($"Invalid sound entry in {key}.");
                }
            }
        }
    }
}
