using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Stable identities for occupied native slots whose meaning is supplied by a package.</summary>
public sealed record SavedStockIdentity([property: JsonRequired] ImmutableSortedDictionary<byte, string> Slots)
{
    public void Validate(int maximum)
    {
        if (Slots is null || Slots.Count == 0 || Slots.Keys.Any(id => id == 0 || id > maximum) || Slots.Values.Any(id => !IsNamespaced(id)) || Slots.Values.Distinct(StringComparer.Ordinal).Count() != Slots.Count)
        {
            throw new InvalidDataException("A saved stock identity table requires valid slots and unique namespaced identities.");
        }
    }

    internal static bool IsNamespaced(string? id)
    {
        return id is { Length: > 2 and <= 120 } && id.Split('/') is [var owner, var name] && Valid(owner) && Valid(name);

        static bool Valid(string part) => part.Length > 0 && part.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-');
    }

    public static HashSet<byte> Changes(SavedStockIdentity? saved, SavedStockIdentity? installed, int maximum)
    {
        saved?.Validate(maximum);
        installed?.Validate(maximum);
        if (saved is null && installed is null)
        {
            return [];
        }
        ImmutableSortedDictionary<byte, string> before = saved?.Slots ?? ImmutableSortedDictionary<byte, string>.Empty;
        ImmutableSortedDictionary<byte, string> after = installed?.Slots ?? ImmutableSortedDictionary<byte, string>.Empty;
        return before.Keys.Union(after.Keys).Where(id => before.GetValueOrDefault(id) != after.GetValueOrDefault(id)).ToHashSet();
    }
}
