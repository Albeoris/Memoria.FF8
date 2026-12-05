using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public enum NativeRenzokukenOption
{
    Auto,
    Indicator
}

/// <summary>Saved Limit learning bytes1CFE76C/76E/772 and Angelo's native training counters.</summary>
public sealed record NativeLimitProgress([property: JsonRequired] string InitOutSha256, [property: JsonRequired] ushort BlueMagicFlags, [property: JsonRequired] ushort DuelFlags, [property: JsonRequired] byte AngeloFlags, [property: JsonRequired] byte TrainingSelection, [property: JsonRequired] ImmutableArray<byte> TrainingCounters)
{
    internal const ushort RenzokukenAutoMask = 1;
    internal const ushort RenzokukenIndicatorHiddenMask = 0x8000;

    public byte? SpecialMagicFlags { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? PetPalsFlags { get; init; }
    public ushort? Options978 { get; init; }

    public bool? ReadRenzokukenOption(NativeRenzokukenOption option)
    {
        return option switch
        {
            NativeRenzokukenOption.Auto => Options978 is ushort options ? (options & RenzokukenAutoMask) != 0 : null,
            NativeRenzokukenOption.Indicator => Options978 is ushort options ? (options & (RenzokukenAutoMask | RenzokukenIndicatorHiddenMask)) == 0 : null,
            _ => throw new ArgumentOutOfRangeException(nameof(option))
        };
    }

    public void Validate()
    {
        if (InitOutSha256 is not { Length: 64 } || InitOutSha256.Any(value => !Uri.IsHexDigit(value)) || TrainingCounters.IsDefault || TrainingCounters.Length != 8)
        {
            throw new InvalidDataException("Native Limit progression requires its authentic saved flags and eight Angelo counters.");
        }
    }
}
