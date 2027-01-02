using System.Globalization;
using System.Text;

namespace Memoria.FF9.Formats;

public readonly record struct FieldTitleRange(int Start, int Count);
public readonly record struct FieldDepthChange(int Overlay, int Sprite, int Value);

public sealed record FieldTitleLayout(int Width, int Height, int FirstOverlay, int LastOverlay, IReadOnlyDictionary<string, FieldTitleRange> Ranges)
{
    public FieldBackground Replace(FieldBackground scene, FieldBackground localized, FieldTitleRange range)
    {
        if (LastOverlay >= scene.Overlays.Count || LastOverlay >= localized.Overlays.Count)
        {
            throw new InvalidDataException("Title overlay outside the field background.");
        }
        FieldOverlay[] overlays = scene.Overlays.ToArray();
        int cell = range.Start;
        for (int i = FirstOverlay; i <= LastOverlay; i++)
        {
            FieldOverlay layer = localized.Overlays[i];
            if ((uint)layer.CameraIndex >= scene.Cameras.Count)
            {
                throw new InvalidDataException("Invalid localized title camera.");
            }
            FieldSprite[] sprites = layer.Sprites.ToArray();
            for (int j = 0; j < sprites.Length; j++)
            {
                sprites[j] = sprites[j] with { AtlasIndex = cell++ };
            }
            overlays[i] = layer with { Sprites = sprites };
        }
        if (cell - range.Start != range.Count)
        {
            throw new InvalidDataException("Mismatched localized title sprite count.");
        }
        return scene with { Overlays = overlays };
    }
}

/// <summary>Atlas cells for localized area titles, layer and tile depths, motion overrides and SPS slot offsets.</summary>
public sealed class FieldMapManifest
{
    private readonly Dictionary<string, FieldTitleLayout> titles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FieldDepthChange[]> layers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<int, int>> motion = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<int, int>> slots = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, FieldTitleLayout> Titles => titles;

    public int MoveDepth(string map, int overlay, int delta) => motion.TryGetValue(map, out var changes) ? changes.GetValueOrDefault(overlay, delta) : delta;
    public int SpriteDepth(string map, int slot) => slots.TryGetValue(map, out var changes) ? changes.GetValueOrDefault(slot) : 0;

    public static FieldMapManifest Parse(ReadOnlySpan<byte> titles, ReadOnlySpan<byte> offsets, ReadOnlySpan<byte> sprites)
    {
        FieldMapManifest manifest = new();
        foreach (string[] row in Rows(titles))
        {
            if (row.Length != 27)
            {
                throw new InvalidDataException("Invalid field title table.");
            }
            int width = Number(row, 1);
            int height = Number(row, 2);
            int first = Number(row, 3);
            int last = Number(row, 4);
            int uk = Number(row, 5);
            if (width <= 0 || height <= 0 || first < 0 || last < first || uk is not (0 or 1))
            {
                throw new InvalidDataException("Invalid field title layout.");
            }
            Dictionary<string, FieldTitleRange> ranges = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 6; i < row.Length; i += 3)
            {
                if (row[i] == "UK" && uk == 0)
                {
                    continue;
                }
                int start = Number(row, i + 1);
                int count = Number(row, i + 2);
                if (start < 0 || count < 0 || (long)start + count > (long)(width / 36) * (height / 36) || !ranges.TryAdd(row[i], new FieldTitleRange(start, count)))
                {
                    throw new InvalidDataException("Invalid title atlas range.");
                }
            }
            if (!manifest.titles.TryAdd(row[0], new FieldTitleLayout(width, height, first, last, ranges)))
            {
                throw new InvalidDataException("Duplicate field title layout.");
            }
        }

        foreach (string[] row in Rows(offsets))
        {
            if (row[0] == "mapName")
            {
                continue;
            }
            int count = Number(row, 1);
            if (Math.Abs((long)count) * 3 != row.Length - 2)
            {
                throw new InvalidDataException("Invalid field depth count.");
            }
            if (count < 0)
            {
                // A negative row count replaces the Z operand of a move, independent of initial layer depth.
                Dictionary<int, int> overrides = [];
                for (int i = 2; i < row.Length; i += 3)
                {
                    overrides[Number(row, i)] = (short)Number(row, i + 2);
                }
                if (!manifest.motion.TryAdd(row[0], overrides))
                {
                    throw new InvalidDataException("Duplicate overlay motion table.");
                }
                continue;
            }
            FieldDepthChange[] changes = new FieldDepthChange[count];
            for (int i = 0; i < count; i++)
            {
                changes[i] = new FieldDepthChange(Number(row, i * 3 + 2), Number(row, i * 3 + 3), Number(row, i * 3 + 4));
            }
            if (!manifest.layers.TryAdd(row[0], changes))
            {
                throw new InvalidDataException("Duplicate field depth table.");
            }
        }

        foreach (string[] row in Rows(sprites))
        {
            if (Number(row, 1) * 2L != row.Length - 2)
            {
                throw new InvalidDataException("Invalid field sprite offset count.");
            }
            Dictionary<int, int> values = [];
            for (int i = 2; i < row.Length; i += 2)
            {
                int slot = Number(row, i);
                if (slot >= 0)
                {
                    values[slot] = Number(row, i + 1);
                }
            }
            if (!manifest.slots.TryAdd(row[0], values))
            {
                throw new InvalidDataException("Duplicate field sprite depth table.");
            }
        }
        return manifest;
    }

    private static IEnumerable<string[]> Rows(ReadOnlySpan<byte> data)
    {
        string text = Encoding.UTF8.GetString(data).TrimStart('\ufeff');
        return text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line => line.Split(',', StringSplitOptions.TrimEntries));
    }

    private static int Number(string[] row, int i)
    {
        if (i >= row.Length || !int.TryParse(row[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            throw new InvalidDataException("Invalid field map manifest number.");
        }
        return value;
    }

    public FieldBackground ApplyDepth(string map, FieldBackground scene, (int Layer, int Sprite)? excluded = null)
    {
        if (!layers.TryGetValue(map, out FieldDepthChange[]? changes))
        {
            return scene;
        }
        FieldOverlay[] overlays = scene.Overlays.ToArray();
        foreach (FieldDepthChange change in changes)
        {
            int index = change.Overlay;
            if ((uint)index >= overlays.Length)
            {
                throw new InvalidDataException($"Invalid field depth layer {index} on {map}.");
            }

            FieldOverlay layer = overlays[index];
            if (change.Sprite is -1 or -2)
            {
                bool absolute = change.Sprite == -2;
                int depth = (ushort)((absolute ? 0 : layer.Depth) + change.Value);
                int origin = (ushort)((absolute ? 0 : layer.Origin.Depth) + change.Value);
                overlays[index] = layer with { Depth = depth, Origin = layer.Origin with { Depth = origin } };
            }
            else if (excluded != (index, change.Sprite))
            {
                if ((uint)change.Sprite >= layer.Sprites.Count)
                {
                    throw new InvalidDataException($"Invalid field tile {change.Sprite} on {map}.");
                }
                FieldSprite[] sprites = layer.Sprites.ToArray();
                FieldSprite sprite = sprites[change.Sprite];
                sprites[change.Sprite] = sprite with { Depth = sprite.Depth + change.Value };
                overlays[index] = layer with { Sprites = sprites };
            }
        }
        return scene with { Overlays = overlays };
    }
}
