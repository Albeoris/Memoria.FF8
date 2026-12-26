using System.Text;

namespace Memoria.FF9.Formats;

/// <summary>Event animation manifests list shared clips first, then the bindings for each logical model.</summary>
public sealed record FieldAnimationManifest(IReadOnlySet<string> Clips, IReadOnlyDictionary<string, string[]> Bindings)
{
    public static FieldAnimationManifest Parse(ReadOnlySpan<byte> bytes)
    {
        using StringReader lines = new(Encoding.UTF8.GetString(bytes));
        string? header = lines.ReadLine();
        if (header != "animation" && header?.StartsWith("animation:", StringComparison.Ordinal) != true)
        {
            throw new InvalidDataException("A field animation list must start with an animation header.");
        }

        HashSet<string> clips = new(StringComparer.Ordinal);
        if (header.Length > 10)
        {
            foreach (string name in header[10..].Split(','))
            {
                if (!name.StartsWith("ANH_", StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Invalid field animation name {name}.");
                }
                clips.Add(name);
            }
        }

        Dictionary<string, string[]> bindings = new(StringComparer.Ordinal);
        HashSet<string> bound = new(StringComparer.Ordinal);
        while (lines.ReadLine() is { } line)
        {
            int separator = line.IndexOf(':');
            if (separator <= 4 || !line.StartsWith("GEO_", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Invalid field animation binding.");
            }
            string model = line[..separator];
            string[] names = line[(separator + 1)..].Split(',');
            if (!bindings.TryAdd(model, names))
            {
                throw new InvalidDataException($"Duplicate field model binding {model}.");
            }
            // A clip may occur on several models, or more than once in the same list.
            bound.UnionWith(names);
        }

        if (!bound.SetEquals(clips))
        {
            throw new InvalidDataException("Field animation bindings do not match the declared clips.");
        }
        return new FieldAnimationManifest(clips, bindings);
    }
}
