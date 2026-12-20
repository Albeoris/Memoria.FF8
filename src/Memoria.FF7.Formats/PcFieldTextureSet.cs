namespace Memoria.FF7.Formats;

public readonly record struct PcFieldTextureKey(int Page, int Palette, ulong? Frame = null);

/// <summary>External field pages stay encoded until a visible tile selects a palette and frame.</summary>
public sealed class PcFieldTextureSet
{
    private readonly Dictionary<PcFieldTextureKey, Func<PcTextureImage>> sources;
    private readonly HashSet<(int Page, int Palette)> animated;

    public PcFieldTextureSet(IReadOnlyDictionary<PcFieldTextureKey, Func<PcTextureImage>> sources)
    {
        this.sources = new(sources);
        animated = sources.Keys.Where(key => key.Frame.HasValue).Select(key => (key.Page, key.Palette)).ToHashSet();
    }

    public bool IsAnimated(int page, int palette)
    {
        return animated.Contains((page, palette)) || !sources.ContainsKey(new(page, palette)) && animated.Contains((page, 0));
    }

    public Func<PcTextureImage>? Find(int page, int palette, ulong? frame)
    {
        // Prefer the selected palette's static page to any fallback in palette zero.
        return Lookup(palette) ?? (palette == 0 ? null : Lookup(0));

        Func<PcTextureImage>? Lookup(int index)
        {
            if (frame.HasValue && sources.TryGetValue(new(page, index, frame), out Func<PcTextureImage>? load))
            {
                return load;
            }
            return sources.GetValueOrDefault(new(page, index));
        }
    }
}
