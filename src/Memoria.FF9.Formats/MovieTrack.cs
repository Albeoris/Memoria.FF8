using System.Globalization;
using System.Text.Json;

namespace Memoria.FF9.Formats;

/// <summary>Paired 100-byte sector headers. The second sector supplies the presentation camera.</summary>
public sealed record MovieTrack(int DeclaredFrames, IReadOnlyList<MovieSample> Frames)
{
    public static MovieTrack Parse(ReadOnlySpan<byte> data)
    {
        const int stride = 200;
        if (data.Length < 4 + stride || (data.Length - 4) % stride != 0)
        {
            throw new InvalidDataException("A movie track requires complete sector pairs.");
        }

        // Some videos have a shorter data track than their declared frame count.
        int declared = data.I32(0);
        int count = (data.Length - 4) / stride;
        if (declared < count)
        {
            throw new InvalidDataException("The movie track exceeds its declared duration.");
        }

        MovieSample[] frames = new MovieSample[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> sector = data.Slice(104 + i * stride, 100);
            int type = sector.U16(18);
            if (sector.U16(0) != 352 || sector.U16(2) != 8 || type > 1 || (sector.U16(20) != 0) != (type == 1))
            {
                throw new InvalidDataException($"Invalid movie camera sector for frame {i}.");
            }

            FieldCamera? camera = type == 1 ? FieldCamera.ReadProjection(sector[20..], 320, 240) : null;
            frames[i] = new MovieSample(camera, (uint)sector.I32(92));
        }
        return new MovieTrack(declared, frames);
    }

    public FieldCamera? CameraAt(int frame)
    {
        return (uint)frame < Frames.Count ? Frames[frame].Camera : null;
    }
}

public readonly record struct MovieSample(FieldCamera? Camera, uint Feedback);

public readonly record struct MovieMask(int Sheet, int AtlasX, int AtlasY, int Width, int Height, int X, int Y, int CanvasWidth, int CanvasHeight)
{
    public static void ReadSheet(ReadOnlyMemory<byte> json, int sheet, IDictionary<int, MovieMask> frames)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            foreach (JsonProperty property in document.RootElement.GetProperty("frames").EnumerateObject())
            {
                JsonElement item = property.Value;
                JsonElement frame = item.GetProperty("frame");
                JsonElement area = item.GetProperty("spriteSourceSize");
                JsonElement size = item.GetProperty("sourceSize");
                MovieMask mask = new(sheet, Number(frame, "x"), Number(frame, "y"), Number(frame, "w"), Number(frame, "h"), Number(area, "x"), Number(area, "y"), Number(size, "w"), Number(size, "h"));
                if (item.GetProperty("rotated").GetBoolean() || mask.Width != Number(area, "w") || mask.Height != Number(area, "h") ||
                    mask.Width == 0 || mask.Height == 0 || mask.X > mask.CanvasWidth - mask.Width || mask.Y > mask.CanvasHeight - mask.Height)
                {
                    throw new InvalidDataException($"Invalid movie mask area {property.Name}.");
                }
                // Mask frame names use the one-based sector numbering.
                if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1 || !frames.TryAdd(number - 1, mask))
                {
                    throw new InvalidDataException($"Invalid or duplicate mask frame {property.Name}.");
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("Invalid movie mask sheet.", ex);
        }
    }

    private static int Number(JsonElement item, string key)
    {
        if (!item.GetProperty(key).TryGetInt32(out int value) || value < 0)
        {
            throw new InvalidDataException($"Invalid movie mask coordinate {key}.");
        }
        return value;
    }
}
