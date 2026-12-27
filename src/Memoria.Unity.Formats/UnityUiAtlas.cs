namespace Memoria.Unity.Formats;

public readonly record struct UnityInsets(int Left, int Right, int Top, int Bottom);
public sealed record UnityUiSprite(int X, int Y, int Width, int Height, UnityInsets Border, UnityInsets Padding)
{
    public UnityTexture2D? Texture { get; init; }
}

/// <summary>NGUI sprite table and its linked material. Sprite rectangles use top-left texture coordinates.</summary>
public sealed record UnityUiAtlas(UnityTexture2D Texture, float PixelSize, IReadOnlyDictionary<string, UnityUiSprite> Sprites)
{
    public static UnityUiAtlas Read(UnityAssetSet assets, UnityArchive file, UnityObject component)
    {
        HashSet<(UnityArchive, long)> visited = [];
        UnityField tree;
        while (true)
        {
            if (!visited.Add((file, component.PathId)))
            {
                throw new InvalidDataException("Cyclic UI atlas replacement.");
            }
            tree = assets.ReadTree(file, component);
            UnityReference replacement = tree["mReplacement"].Reference();
            if (replacement.IsNull)
            {
                break;
            }
            (file, component) = assets.Resolve(file, replacement);
        }
        (UnityArchive source, UnityObject material) = assets.Resolve(file, tree["material"].Reference());
        UnityMaterial properties = source.ReadMaterial(material);
        (UnityArchive images, UnityObject image) = assets.Resolve(source, properties.Textures["_MainTex"].Texture);
        UnityTexture2D texture = images.ReadTexture2D(image);
        float scale = tree["mPixelSize"].Single();
        if (!float.IsFinite(scale) || scale <= 0)
        {
            throw new InvalidDataException("Invalid atlas pixel scale.");
        }

        Dictionary<string, UnityUiSprite> sprites = new(StringComparer.Ordinal);
        foreach (UnityField sprite in tree["mSprites"].Elements())
        {
            Dictionary<string, UnityField> fields = sprite.Fields().ToDictionary(f => f.Node.Name, StringComparer.Ordinal);
            int Number(string name) => fields[name].Int32();
            UnityInsets ReadInsets(string prefix) => new(Number(prefix + "Left"), Number(prefix + "Right"), Number(prefix + "Top"), Number(prefix + "Bottom"));
            string name = fields["name"].String();
            UnityUiSprite rect = new(Number("x"), Number("y"), Number("width"), Number("height"), ReadInsets("border"), ReadInsets("padding"));
            if (rect.Width < 1 || rect.Height < 1 || rect.X < 0 || rect.Y < 0 || rect.X > texture.Width - rect.Width || rect.Y > texture.Height - rect.Height || !sprites.TryAdd(name, rect))
            {
                throw new InvalidDataException($"Invalid or duplicate sprite {name} in {texture.Name}.");
            }
        }
        return new UnityUiAtlas(texture, scale, sprites);
    }
}
