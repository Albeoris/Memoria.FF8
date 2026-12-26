using System.Globalization;
using System.Text.Json;

namespace Memoria.FF9.Formats;

public sealed class EncounterMusic
{
    private readonly Dictionary<(int Map, int Encounter), int> tracks = [];

    public int Count => tracks.Count;

    public int? Track(int map, int encounter)
    {
        return tracks.TryGetValue((map, encounter), out int id) ? id : null;
    }

    public static EncounterMusic Read(ReadOnlyMemory<byte> data)
    {
        using JsonDocument document = JsonDocument.Parse(data);
        EncounterMusic music = new();
        foreach (JsonProperty scene in document.RootElement.EnumerateObject())
        {
            int map = Index(scene.Name);
            foreach (JsonProperty entry in scene.Value.EnumerateObject())
            {
                if (!music.tracks.TryAdd((map, Index(entry.Name)), Index(entry.Value.GetString())))
                {
                    throw new InvalidDataException($"Duplicate encounter music entry for map {map}.");
                }
            }
        }
        return music;
    }

    private static int Index(string? value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
        {
            throw new InvalidDataException("Invalid encounter music index.");
        }
        return index;
    }
}
