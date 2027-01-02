using System.Globalization;

namespace Memoria.FF7.Resources;

public static class Ff7BattleTextureName
{
    internal const int FirstStagePrefix = 370;
    internal const int FirstTextureSuffix = 2;
    private const int StageCount = 90;

    public static string? ArchiveMember(string name)
    {
        bool stage = name.StartsWith("STAGE", StringComparison.OrdinalIgnoreCase);
        if (!stage && !name.StartsWith("ENEMY", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        int digits = stage ? 2 : 3;
        if (name.Length != 5 + digits + 4 || !name.AsSpan(^4..^1).Equals("_T0", StringComparison.OrdinalIgnoreCase) || !char.IsAsciiDigit(name[^1]))
        {
            return null;
        }
        if (!int.TryParse(name.AsSpan(5, digits), NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id >= (stage ? StageCount : FirstStagePrefix))
        {
            return null;
        }

        return EncodeName(stage ? FirstStagePrefix + id : id) + EncodeName(FirstTextureSuffix + name[^1] - '0');
    }

    public static string? EnemyName(string prefix, int textureIndex)
    {
        if (prefix.Length != 2 || !char.IsAsciiLetter(prefix[0]) || !char.IsAsciiLetter(prefix[1]) || (uint)textureIndex >= 10)
        {
            return null;
        }

        int id = (char.ToLowerInvariant(prefix[0]) - 'a') * 26 + (char.ToLowerInvariant(prefix[1]) - 'a');
        return id < FirstStagePrefix ? FormattableString.Invariant($"battle/ENEMY{id:D3}_T{textureIndex:D2}") : null;
    }

    internal static string EncodeName(int value)
    {
        return new([(char)('a' + value / 26), (char)('a' + value % 26)]);
    }
}
