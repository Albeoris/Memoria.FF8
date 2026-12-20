using System.Globalization;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

/// <summary>Extended EYETX overrides. Zero eye indices leave the native blink and wink controls in charge.</summary>
public readonly record struct Ff7FieldExpression(byte Left, byte Right, byte Mouth)
{
    public static Ff7FieldExpression FromCommand(byte left, byte right, byte mouth)
    {
        return left > 2 && right > 2 ? new(left, right, mouth) : new(0, 0, mouth);
    }
}

internal sealed class Ff7FieldExpressionTextures
{
    private readonly Dictionary<byte, PcTexture> left;
    private readonly Dictionary<byte, PcTexture> right;
    private readonly Dictionary<byte, PcTexture> mouths;

    internal Ff7FieldExpressionTextures(LgpArchive archive, string model, int role, Ff7NativeEyeProfile profile)
    {
        string? leftName = Path.GetFileNameWithoutExtension(profile.ClosedLeft);
        string? rightName = Path.GetFileNameWithoutExtension(profile.ClosedRight);
        bool npc = role == 9;
        left = profile.Enabled ? Read(archive, $"eye_{model}", npc ? "npc_eye2" : leftName) : [];
        right = profile.Enabled ? Read(archive, $"eye_{model}r", npc ? "npc_eye2r" : rightName) : [];
        string? prefix = npc ? "npc" : rightName?.Split('_')[0];
        mouths = Read(archive, $"mouth_{model}", string.IsNullOrEmpty(prefix) ? null : prefix + "_mouth");
    }

    // Alternate costumes and ages share the party member's profile even when the PC role table lacks the HRC.
    internal static int Role(string model, int nativeRole)
    {
        return model.ToUpperInvariant() switch
        {
            "AAAA" or "AFIE" or "BHFF" or "BUGE" or "DLFB" or "EIHD" or "EKBF" or "ENAB" or "HTJE" => 0,
            "AAGB" or "AXJA" or "EQIB" or "BIDB" or "AGGB" or "BUAC" => 1,
            "AUFF" or "CAHC" or "AZBB" or "CQGA" or "DIFF" or "CPJF" => 2,
            "ACGD" or "FQCB" or "AYFB" or "AIBA" => 3,
            "ADDA" or "HVJF" => 4,
            "ABDA" or "AIHB" => 5,
            "AEHD" or "BIJD" => 6,
            "ABJB" or "FEEA" or "AHDF" => 7,
            "AEBC" => 8,
            _ => nativeRole
        };
    }

    internal PcTexture? Mouth(byte index) => mouths.GetValueOrDefault(index);

    internal (PcTexture? Left, PcTexture? Right) Eyes(byte nativeLeft, byte nativeRight, Ff7FieldExpression expression, PcTexture? closedLeft, PcTexture? closedRight)
    {
        if (expression.Left > 2 && expression.Right > 2)
        {
            PcTexture? customLeft = left.GetValueOrDefault(expression.Left);
            PcTexture? customRight = right.GetValueOrDefault(expression.Right);
            if (customLeft is not null || customRight is not null)
            {
                return (customLeft ?? closedLeft, customRight ?? closedRight);
            }
        }
        if (nativeLeft is not (1 or 2))
        {
            return default;
        }
        PcTexture? first = left.GetValueOrDefault(nativeLeft) ?? (nativeLeft == 2 ? closedLeft : null);
        if (nativeLeft == 2 && first is null)
        {
            return default;
        }
        PcTexture? second = right.GetValueOrDefault(nativeRight) ?? (nativeRight == 2 ? closedRight : null);
        return (first, second);
    }

    private static Dictionary<byte, PcTexture> Read(LgpArchive archive, string model, string? shared)
    {
        // Resolve precedence before decoding. The selected archive may close immediately after model loading.
        Dictionary<byte, LgpEntry> selected = [];
        foreach (LgpEntry entry in archive.Entries)
        {
            ReadOnlySpan<char> path = entry.FullPath;
            if (!path.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            int split = path.LastIndexOf('_');
            if (split < 1)
            {
                continue;
            }
            ReadOnlySpan<char> stem = path[..split];
            bool specific = stem.Equals(model, StringComparison.OrdinalIgnoreCase);
            if (!specific && !stem.Equals(shared, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            ReadOnlySpan<char> number = path[(split + 1)..^4];
            if (number is ['0', _, ..] || !byte.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out byte index))
            {
                continue;
            }
            if (specific || !selected.ContainsKey(index))
            {
                selected[index] = entry;
            }
        }
        Dictionary<byte, PcTexture> textures = [];
        foreach ((byte index, LgpEntry entry) in selected)
        {
            if (archive.Find(entry.FullPath).Count != 1)
            {
                throw new InvalidDataException($"Ambiguous FFVII facial texture '{entry.FullPath}'.");
            }
            textures.Add(index, archive.ReadTexture(entry));
        }
        return textures;
    }
}
