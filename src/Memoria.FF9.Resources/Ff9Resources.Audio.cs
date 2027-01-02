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
    Movie,
    Voice
}

/// <summary>A seekable Vorbis range in the user's UnityRaw installation.</summary>
public sealed record Ff9AudioSource(string Path, long Offset, AkbAudio Format);

public sealed record Ff9VoiceSettings(bool Enabled = true, bool StopVoiceWhenDialogDismissed = false, bool AutoDismissDialogAfterCompletion = false, int Volume = 100);

/// <summary>Identifies one line in the mounted generation, independently of its storage format.</summary>
public sealed class Ff9VoiceKey
{
}

public readonly record struct Ff9FieldVoiceRequest(string Language, int Zone, int Message, int Page, int PageCount, int? Actor, int? Option, string Text);
public readonly record struct Ff9BattleVoiceRequest(string Language, int? Battle, int Message);
public delegate Ff9VoiceKey? Ff9VoiceVariant(string language);

public interface IFf9VoiceCatalog
{
    Ff9VoiceKey? Find(Ff9FieldVoiceRequest request);
    Ff9VoiceKey? Find(Ff9BattleVoiceRequest request);
}

public sealed partial class Ff9Resources
{
    private readonly Dictionary<Ff9SoundBank, Dictionary<int, string>> soundNames = [];
    private readonly Dictionary<(Ff9SoundBank Bank, int Id), Ff9AudioSource> audioSources = [];
    private EncounterMusic? fieldMusic;
    private EncounterMusic? worldMusic;

    public Ff9VoiceSettings? Voice => content is { HasVoices: true, Voice.Enabled: true } ? content.Voice : null;
    public IReadOnlyList<BattleVoiceRule> BattleVoices => Voice == null ? [] : content!.BattleVoices;

    public Ff9VoiceKey? FieldVoice(FieldResources field, int message, int page, int? actor, int? option = null)
    {
        if (Voice == null || !Catalog.Locations.TryGetValue(field.Id, out int zone))
        {
            return null;
        }
        string text = FieldMessages.PlainText(field.Page(message, page).Source);
        return content!.VoiceCatalog?.Find(new Ff9FieldVoiceRequest(Language, zone, message, page, field.PageCount(message), actor, option, text));
    }

    public Ff9VoiceKey? BattleVoice(int? battle, int message)
    {
        return Voice == null ? null : content!.VoiceCatalog?.Find(new Ff9BattleVoiceRequest(Language, battle, message));
    }

    public Ff9VoiceKey? BattleVoice(Ff9VoiceVariant variant)
    {
        return Voice == null ? null : variant(Language);
    }

    public Ff9AudioSource? FindVoice(Ff9VoiceKey key)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Voice == null ? null : content!.ReadVoice(key);
    }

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
        return Catalog.Movies.TryGetValue(movieId, out string? movie) ? MovieAudio(movie) : null;
    }

    public Ff9AudioSource? MovieAudio(string movie)
    {
        return MovieAudioId(movie) is int id ? FindAudio(Ff9SoundBank.Movie, id) : null;
    }

    public int? MovieAudioId(string movie)
    {
        string key = Catalog.MovieSounds.Resolve(movie);
        foreach ((int id, string name) in SoundNames(Ff9SoundBank.Movie))
        {
            if (name.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return id;
            }
        }
        return null;
    }

    public bool HasMusicEntry(int id) => SoundNames(Ff9SoundBank.Music).ContainsKey(id);

    public Ff9AudioSource? FindAudio(Ff9SoundBank bank, int id)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (bank == Ff9SoundBank.Voice)
        {
            // Speech uses generation-specific keys instead of numeric sound indices.
            return null;
        }
        if (audioSources.TryGetValue((bank, id), out Ff9AudioSource? known))
        {
            return known;
        }

        if (!SoundNames(bank).TryGetValue(id, out string? resource))
        {
            return null;
        }
        if (content?.Sound(resource) is { } replacement)
        {
            audioSources.Add((bank, id), replacement);
            return replacement;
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
        Ff9AudioSource result = new(archive.SourcePath, asset.Offset + relative, audio);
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
