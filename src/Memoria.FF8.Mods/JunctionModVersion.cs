using System.Globalization;

namespace Memoria.FF8.Mods;

internal static class JunctionModVersion
{
    public static bool IsValid(string? version)
    {
        return ParseComponents(version) is not null;
    }

    public static int? TryCompare(string? left, string? right)
    {
        if (ParseComponents(left) is not { } a || ParseComponents(right) is not { } b)
        {
            return null;
        }

        // Junction orders 1.10 after 1.9 and treats absent trailing components as zero.
        return a.AsSpan().TrimEnd(0).SequenceCompareTo(b.AsSpan().TrimEnd(0));
    }

    private static int[]? ParseComponents(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        string[] components = version.Trim().Split(['.', ',']);
        int[] values = new int[components.Length];
        for (int i = 0; i < components.Length; i++)
        {
            if (!int.TryParse(components[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i]))
            {
                return null;
            }
        }
        return values;
    }
}
