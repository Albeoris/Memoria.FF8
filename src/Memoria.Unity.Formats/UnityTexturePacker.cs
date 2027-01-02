using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace Memoria.Unity.Formats;

/// <summary>TexturePacker JSON hash layout. Packed rectangles and source padding use a top-left origin.</summary>
public sealed record UnityTexturePacker(UnityTexture2D Texture, int Width, int Height, float PixelSize, IReadOnlyDictionary<string, UnityUiSprite> Sprites)
{
    /// <summary>Converts a source rectangle to top-left texel coordinates. Imported sheets can be downsampled by Unity.</summary>
    public Vector4 TexelRect(string sprite)
    {
        UnityUiSprite frame = Sprites[sprite];
        Vector4 rect = new(frame.X, frame.Y, frame.Width, frame.Height);
        return rect * ((float)Texture.Width / Width);
    }

    public static UnityTexturePacker Read(UnityTexture2D texture, ReadOnlyMemory<byte> json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement metadata = document.RootElement.GetProperty("meta");
            JsonElement size = metadata.GetProperty("size");
            string? name = metadata.GetProperty("image").GetString();
            int sheetWidth = size.GetProperty("w").GetInt32();
            int sheetHeight = size.GetProperty("h").GetInt32();
            if (name != texture.Name + ".png" || texture.Width <= 0 || texture.Height <= 0 || sheetWidth <= 0 || sheetHeight <= 0 || (long)sheetWidth * texture.Height != (long)sheetHeight * texture.Width)
            {
                throw new InvalidDataException($"Mismatched texture atlas '{name}'.");
            }
            string? scale = metadata.GetProperty("scale").GetString();
            if (!float.TryParse(scale, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value) || value <= 0)
            {
                throw new InvalidDataException("Invalid texture atlas scale.");
            }

            Dictionary<string, UnityUiSprite> sprites = new(StringComparer.Ordinal);
            foreach (JsonProperty property in document.RootElement.GetProperty("frames").EnumerateObject())
            {
                JsonElement item = property.Value;
                if (item.GetProperty("rotated").GetBoolean())
                {
                    throw new NotSupportedException($"Rotated sprite '{property.Name}' in atlas '{name}'.");
                }

                JsonElement frame = item.GetProperty("frame");
                JsonElement area = item.GetProperty("spriteSourceSize");
                JsonElement source = item.GetProperty("sourceSize");
                int x = frame.GetProperty("x").GetInt32();
                int y = frame.GetProperty("y").GetInt32();
                int width = frame.GetProperty("w").GetInt32();
                int height = frame.GetProperty("h").GetInt32();
                int left = area.GetProperty("x").GetInt32();
                int top = area.GetProperty("y").GetInt32();
                int totalWidth = source.GetProperty("w").GetInt32();
                int totalHeight = source.GetProperty("h").GetInt32();
                if (x < 0 || y < 0 || width < 1 || height < 1 || x > sheetWidth - width || y > sheetHeight - height ||
                    area.GetProperty("w").GetInt32() != width || area.GetProperty("h").GetInt32() != height ||
                    left < 0 || top < 0 || (long)left + width > totalWidth || (long)top + height > totalHeight)
                {
                    throw new InvalidDataException($"Invalid sprite bounds for '{property.Name}' in '{name}'.");
                }
                UnityInsets padding = new(left, totalWidth - left - width, top, totalHeight - top - height);
                if (!sprites.TryAdd(property.Name, new UnityUiSprite(x, y, width, height, default, padding)))
                {
                    throw new InvalidDataException($"Duplicate sprite '{property.Name}' in '{name}'.");
                }
            }
            return new UnityTexturePacker(texture, sheetWidth, sheetHeight, 1 / value, sprites);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"Invalid TexturePacker layout for '{texture.Name}'.", e);
        }
    }
}
