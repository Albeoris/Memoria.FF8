using System.Text.Json;

namespace EvilForest.FieldScripts;

/// <summary>Global resource IDs are scoped to one game and category.</summary>
public sealed class FieldCatalog
{
    private readonly Dictionary<(string Category, int Id), string> names = new();
    private readonly Dictionary<(int Disc, int Id), string> movies = new();

    public string? Movie(int disc, int id)
    {
        return movies.GetValueOrDefault((disc, id));
    }

    public string? Lookup(string category, int id)
    {
        if (names.TryGetValue((category, id), out string? name) || category != "movies")
        {
            return name;
        }
        var choices = movies.Where(pair => pair.Key.Id == id).OrderBy(pair => pair.Key.Disc).ToArray();
        return choices.Length switch
        {
            0 => null,
            _ when choices.All(pair => pair.Value == choices[0].Value) => choices[0].Value,
            _ => string.Join(" / ", choices.Select(pair => $"Disc {pair.Key.Disc}: {pair.Value}"))
        };
    }

    public static FieldCatalog Read(Stream input)
    {
        using JsonDocument document = JsonDocument.Parse(input);
        var catalog = new FieldCatalog();
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            if (property.NameEquals("moviesByDisc"))
            {
                int disc = 1;
                foreach (JsonElement entries in property.Value.EnumerateArray())
                {
                    foreach (JsonElement entry in entries.EnumerateArray())
                    {
                        if (entry.GetProperty("name").GetString() is string title)
                        {
                            catalog.movies.Add((disc, entry.GetProperty("id").GetInt32()), title);
                        }
                    }
                    disc++;
                }
                continue;
            }

            foreach (JsonElement row in property.Value.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("id", out JsonElement key) || key.ValueKind != JsonValueKind.Number || !row.TryGetProperty("name", out JsonElement name) || name.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                int id = key.GetInt32();
                if (!catalog.names.TryAdd((property.Name, id), name.GetString()!))
                {
                    throw new InvalidDataException($"Duplicate {property.Name} resource {id}.");
                }
            }
        }
        return catalog;
    }
}
