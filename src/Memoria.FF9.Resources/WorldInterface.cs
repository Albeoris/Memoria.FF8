using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed record WorldTitleGraphic(UnityTexture2D Text, UnityTexture2D Shadow);

public sealed partial class Ff9Resources
{
    private readonly Dictionary<string, UnityTexture2D> worldGraphics = new(StringComparer.Ordinal);

    public WorldTitleGraphic ReadWorldTitle(int index)
    {
        string region = index switch
        {
            0 => "mist",
            1 => "outer",
            2 => "forgotten",
            3 => "lost",
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        string language = Language == "UK" ? "us" : Language.ToLowerInvariant();
        string prefix = $"title_world_{region}";
        return new WorldTitleGraphic(ReadWorldGraphic($"{prefix}_{language}"), ReadWorldGraphic($"{prefix}_shadow_{language}"));
    }

    public UnityTexture2D ReadWorldMap(bool expanded) => ReadWorldGraphic(expanded ? "world_map_full_all" : "world_map_full_mistcontinent");

    private UnityTexture2D ReadWorldGraphic(string name)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (worldGraphics.TryGetValue(name, out UnityTexture2D? graphic))
        {
            return graphic;
        }

        // The default sprites referenced by the HUD live with the shared scene assets.
        foreach (string fileName in new[] { "resources.assets", "sharedassets2.assets" })
        {
            UnityArchive file = Archive(Path.Combine(data, fileName));
            foreach (UnityObject item in file.Objects.Values)
            {
                if (item.ClassId != 213 || file.ReadName(item) != name)
                {
                    continue;
                }

                UnitySprite sprite = file.ReadSprite(item);
                if (sprite.Texture.FileId != 0 || !file.Objects.TryGetValue(sprite.Texture.PathId, out UnityObject? source))
                {
                    throw new InvalidDataException($"Missing world sprite texture for {name}.");
                }
                graphic = file.ReadTexture2D(source);
                if (sprite.Rect.X != 0 || sprite.Rect.Y != 0 || sprite.Rect.Z != graphic.Width || sprite.Rect.W != graphic.Height || !sprite.Alpha.IsNull)
                {
                    throw new NotSupportedException($"Unsupported packed world sprite {name}.");
                }
                worldGraphics.Add(name, graphic);
                return graphic;
            }
        }
        throw new FileNotFoundException($"Missing world sprite {name}.");
    }
}
