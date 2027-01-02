using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public readonly record struct WorldPaletteCursor(float Offset, int Limit);
public readonly record struct WorldBeachCursor(bool Forward, int Frame, float Time, float Interval);
public readonly record struct WorldTextureSequence(UnityReference Material, IReadOnlyList<UnityReference> Textures, bool Enabled);
public readonly record struct WorldTextureTarget(UnityReference Target, UnityReference Material, UnityReference Texture, bool Enabled);
public readonly record struct WorldScrollLayer(UnityReference Material, float Offset, bool Enabled);

/// <summary>Initial component state before the world loader fills the scene's empty texture slots.</summary>
public sealed record WorldTextureBank(
    IReadOnlyDictionary<string, WorldTextureSequence> Sequences,
    IReadOnlyDictionary<string, WorldTextureTarget> Targets,
    IReadOnlyDictionary<string, WorldScrollLayer> Layers,
    IReadOnlyDictionary<string, WorldBeachCursor> Beaches,
    WorldPaletteCursor Sea, WorldPaletteCursor Sea6, WorldPaletteCursor River,
    int RiverFrame, int RiverJointFrame)
{
    internal static WorldTextureBank Read(UnityField tree)
    {
        Dictionary<string, UnityField> fields = tree.Fields().ToDictionary(field => field.Node.Name, StringComparer.Ordinal);
        Dictionary<string, WorldTextureSequence> sequences = new(StringComparer.Ordinal);
        Dictionary<string, WorldTextureTarget> targets = new(StringComparer.Ordinal);
        Dictionary<string, WorldScrollLayer> layers = new(StringComparer.Ordinal);
        Dictionary<string, WorldBeachCursor> beaches = new(StringComparer.Ordinal);
        foreach (string key in fields.Keys.Where(key => key.EndsWith("Textures", StringComparison.Ordinal)))
        {
            string name = key[..^"Textures".Length];
            UnityReference[] slots = fields[key].Elements().Select(entry => entry.Reference()).ToArray();
            sequences.Add(name, new WorldTextureSequence(Reference(name + "Material"), slots, Flag(name + "Enabled")));
        }
        foreach (string name in new[] { "VolcanoCrater1", "VolcanoLava1", "VolcanoCrater2", "VolcanoLava2" })
        {
            targets.Add(name, new WorldTextureTarget(Reference(name), Reference(name + "Material"), Reference(name + "Texture"), Flag(name + "Enabled")));
        }
        foreach (string name in new[] { "Falls", "Stream" })
        {
            layers.Add(name, new WorldScrollLayer(Reference(name), fields[name + "Offset"].Single(), Flag(name + "Enabled")));
        }
        foreach (string name in new[] { "Beach1", "Beach2" })
        {
            WorldBeachCursor beach = new(Flag("playingForward" + name), fields["currentFrame" + name].Int32(), fields["time" + name].Single(), fields["intervalTime" + name].Single());
            if ((uint)beach.Frame >= 4 || sequences[name].Textures.Count < 4)
            {
                throw new InvalidDataException($"Invalid world texture sequence '{name}'.");
            }
            beaches.Add(name, beach);
        }
        return new WorldTextureBank(sequences, targets, layers, beaches, Cursor("Sea"), Cursor("Sea6"), Cursor("River"), fields["currentFrameRiver1"].Int32(), fields["currentFrameRiverJoint1"].Int32());

        WorldPaletteCursor Cursor(string name)
        {
            float offset = fields[name + "_IndexOffset"].Single();
            int limit = fields[name + "_IndexOffsetMax"].Int32();
            if (!(offset >= 0 && offset < limit))
            {
                throw new InvalidDataException($"Invalid world texture offset for '{name}'.");
            }
            return new WorldPaletteCursor(offset, limit);
        }

        bool Flag(string key) => fields[key].Byte() != 0;
        UnityReference Reference(string key) => fields[key].Reference();
    }
}

/// <summary>Reproduces single-precision addition and remainder on each world tick, including rounding at texture boundaries.</summary>
internal sealed class WorldTextureScroll
{
    private readonly float initial;
    private readonly float speed;
    private readonly int? limit;
    private int frame;
    private float offset;

    // A material's own offset accumulates from its serialized value. Palette cursors
    // and the extra _Offset on stream shaders use a separate, wrapping counter.
    public bool IsMainOffset => !limit.HasValue;

    public WorldTextureScroll(float initial, float speed, int? limit = null)
    {
        this.initial = initial;
        this.speed = speed;
        this.limit = limit;
        offset = initial;
    }

    public float At(int elapsed)
    {
        if (elapsed < frame)
        {
            frame = 0;
            offset = initial;
        }

        int remaining = elapsed - frame;
        frame = elapsed;
        if (remaining <= 1)
        {
            if (remaining == 1)
            {
                Advance();
            }
            return offset;
        }

        // Skip repeated floating-point cycles when seeking to a distant saved tick.
        float anchor = offset;
        long span = 1;
        int length = 0;
        while (remaining > 0)
        {
            Advance();
            remaining--;
            length++;
            if (offset == anchor)
            {
                remaining %= length;
            }
            if (length == span)
            {
                anchor = offset;
                span *= 2;
                length = 0;
            }
        }
        return offset;
    }

    private void Advance()
    {
        offset += speed;
        if (limit is int modulus)
        {
            offset %= modulus;
        }
    }
}
