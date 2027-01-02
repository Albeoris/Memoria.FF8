using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Mods;

internal static class Ff9AtlasAdapter
{
    internal static UnityTexture2D Texture(ModFile file)
    {
        string path = file.RelativePath;
        var image = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            ? ModImageDecoder.Decode(file).Image
            : ModImageDecoder.Decode(file.ReadBytes(), path + ".png").Image;
        return UnityTexture2D.FromRgba32(Path.GetFileNameWithoutExtension(path), image.Width, image.Height, MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
    }

    internal static UnityUiAtlas Apply(UnityUiAtlas basis, ModFile picture, ModFile? descriptor)
    {
        var layer = Read(picture, descriptor);
        UnityTexture2D texture = layer.Append ? basis.Texture : layer.Texture;
        if (layer.Sprites.Count == 0)
        {
            return basis with { Texture = texture };
        }
        Dictionary<string, UnityUiSprite> sprites = new(basis.Sprites, StringComparer.Ordinal);
        foreach (var sprite in layer.Sprites)
        {
            sprites[sprite.Key] = sprite.Value;
        }
        return basis with { Texture = texture, Sprites = sprites };
    }

    internal static (UnityTexture2D Texture, bool Append, Dictionary<string, UnityUiSprite> Sprites) Read(ModFile picture, ModFile? descriptor)
    {
        UnityTexture2D image = Texture(picture);
        if (descriptor == null)
        {
            return (image, false, []);
        }
        string[] lines = Encoding.UTF8.GetString(descriptor.ReadBytes()).TrimStart('\uFEFF').Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool append = lines.Any(line => line.Equals(":append=true", StringComparison.OrdinalIgnoreCase));
        Dictionary<string, UnityUiSprite> sprites = new(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            if (line[0] is ':' or '#' || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }
            string[] parts = line.Split("; ", 2)[0].Split(';');
            if (parts.Length < 7)
            {
                throw new InvalidDataException($"Invalid sprite in {descriptor.RelativePath}.");
            }
            int Integer(int index)
            {
                return int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : throw new InvalidDataException($"Invalid sprite dimension in {descriptor.RelativePath}.");
            }
            int x = Integer(1);
            int y = Integer(2);
            int w = Integer(3);
            int h = Integer(4);
            string name = parts[0].Replace("%3B", ";").Replace("%3A", ":").Replace("%23", "#").Replace("%25", "%");
            if (w >= 0 && h >= 0 && (w == 0 || h == 0))
            {
                // A zero-area entry deliberately suppresses a previously visible sprite.
                sprites[name] = new UnityUiSprite(0, 0, 1, 1, default, default) { Texture = UnityTexture2D.FromRgba32(name, 1, 1, new byte[4]) };
                continue;
            }
            if (w == image.Width && x < 0)
            {
                x = 0;
            }
            if (h == image.Height && y < 0)
            {
                y = 0;
            }
            if (x < 0 || y < 0 || w < 1 || h < 1 || w > image.Width - x || h > image.Height - y)
            {
                throw new InvalidDataException($"Sprite {parts[0]} lies outside {picture.RelativePath}.");
            }
            UnityInsets Insets(int index) => parts.Length >= index + 4 ? new(Integer(index), Integer(index + 1), Integer(index + 2), Integer(index + 3)) : default;
            sprites[name] = new UnityUiSprite(x, y, w, h, Insets(11), Insets(7)) { Texture = append ? image : null };
        }
        return (image, append, sprites);
    }
}
